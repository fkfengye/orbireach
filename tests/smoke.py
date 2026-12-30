"""Local-only HTTP smoke test. Synthetic signaling, no capture or input."""
import json, os, pathlib, secrets, socket, subprocess, time, urllib.error, urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
EXE = ROOT / ("remote-hub.exe" if os.name == "nt" else "remote-hub")
if os.name == "nt":
    canonical = ROOT / "artifacts" / "windows" / "x64" / "hub" / "remote-hub.exe"
    archive = ROOT / "artifacts" / "windows" / "x64" / "archive" / "legacy-hub" / "remote-hub.exe"
    pointer=ROOT / "artifacts" / "windows" / "x64" / "latest-dev.txt"
    latest=pointer.parent / pointer.read_text().strip() / "remote-hub.exe" if pointer.is_file() else canonical
    if latest.is_file(): EXE=latest
    elif canonical.is_file(): EXE = canonical
    elif archive.is_file(): EXE = archive
# Optional explicit build under test; the default legacy launcher remains unchanged.
if os.environ.get("ORBIREACH_HUB_EXE"):
    EXE = pathlib.Path(os.environ["ORBIREACH_HUB_EXE"]).resolve()
with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]
secret = secrets.token_hex(24)
base = f"http://127.0.0.1:{port}"
env = dict(os.environ, REMOTE_OWNER_SECRET=secret)
p = subprocess.Popen([str(EXE), "-listen", f"127.0.0.1:{port}"], cwd=ROOT, env=env,
                     stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                     creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
checks = []
def verify(condition, name):
    if not condition:
        raise AssertionError(name)
    checks.append(name)
    print("PASS", name)
def req(path, body=None, token=None, expected=200):
    data = json.dumps(body).encode() if body is not None else None
    headers = {"Content-Type": "application/json"} if data is not None else {}
    if token:
        headers["Authorization"] = "Bearer " + token
    try:
        with urllib.request.urlopen(urllib.request.Request(base+path,data=data,headers=headers),timeout=5) as resp:
            status, raw = resp.status, resp.read()
    except urllib.error.HTTPError as e:
        status, raw = e.code, e.read()
    if status != expected:
        raise AssertionError(f"{path}: expected {expected}, got {status}")
    return json.loads(raw) if path.startswith("/api/") else raw
try:
    for _ in range(50):
        try:
            index = req("/")
            break
        except (OSError, urllib.error.URLError):
            if p.poll() is not None: raise RuntimeError("server exited")
            time.sleep(0.1)
    else: raise RuntimeError("server did not start")
    verify(b'app.js' in index and b'style.css' in index, "Windows executable serves the UI")
    verify(b'getDisplayMedia' in req("/app.js"), "Embedded browser client available")
    verify(len(req("/style.css")) > 1000, "Embedded style available")
    req("/api/poll", expected=401)
    verify(True, "Unauthorized poll denied")
    req("/api/register", {"secret":"bad", "name":"bad","canShare":False},expected=401)
    verify(True, "Wrong enrollment key rejected")
    def register(name,share): return req("/api/register",{"secret":secret,"name":name,"canShare":share},expected=201)
    a,b,c=register("viewer",False),register("host",True),register("other",True)
    verify(len({a["token"],b["token"],c["token"]})==3,"Unique temporary tokens")
    verify(len(req("/api/poll",token=a["token"])["devices"])==3,"Device discovery")
    verify(len({x["device"]["code"] for x in (a,b,c)})==3 and all(len(x["device"]["code"])==9 and x["device"]["code"].isdigit() for x in (a,b,c)),"Unique user-friendly device codes")
    s=req("/api/request",{"target":b["device"]["code"]},a["token"],201)
    verify(s["state"]=="requested","Session requested")
    req("/api/signal",{"id":s["id"],"kind":"offer","sdp":"v=0"},a["token"],409)
    verify(True,"Signaling before consent denied")
    req("/api/decide",{"id":s["id"],"accept":True},c["token"],404)
    verify(True,"Unrelated approval denied")
    host=req("/api/poll",token=b["token"])
    verify(host["events"][0]["type"]=="requested","Host receives invitation")
    ss=req("/api/decide",{"id":s["id"],"accept":True},b["token"])
    verify(ss["scope"]=="view" and ss["state"]=="accepted","Host grants read-only session")
    req("/api/signal",{"id":s["id"],"kind":"offer","sdp":"v=0\r\n"},a["token"])
    verify(req("/api/poll",token=b["token"])["events"][0]["type"]=="offer","Synthetic offer relayed")
    req("/api/signal",{"id":s["id"],"kind":"answer","sdp":"v=0\r\n"},b["token"])
    verify([e["type"] for e in req("/api/poll",token=a["token"])["events"]]==["accepted","answer"],"Synthetic answer relayed")
    req("/api/end",{"id":s["id"]},b["token"])
    verify(req("/api/poll",token=a["token"])["sessions"][0]["state"]=="closed","Host stop closes session")
    req("/api/signal",{"id":s["id"],"kind":"offer","sdp":"v=0"},a["token"],409)
    verify(True,"Signaling after closure rejected")
    req("/api/logout",{},b["token"])
    req("/api/poll",token=b["token"],expected=401)
    verify(True,"Logout revokes token")
    print(f"{len(checks)} checks passed; media capture was not exercised.")
finally:
    p.terminate()
    try: p.wait(timeout=6)
    except subprocess.TimeoutExpired: p.kill();p.wait()
