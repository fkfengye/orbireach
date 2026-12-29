"""Two isolated browser contexts, real WebRTC media of a generated test canvas only."""
import os,pathlib,secrets,socket,subprocess,time,urllib.request
from playwright.sync_api import sync_playwright

ROOT=pathlib.Path(__file__).resolve().parent.parent
EDGE=pathlib.Path(r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")
EXE=ROOT/"remote-hub.exe"
with socket.socket() as sock:
    sock.bind(("127.0.0.1",0));port=sock.getsockname()[1]
secret=secrets.token_hex(24);base=f"http://127.0.0.1:{port}"
server=subprocess.Popen([str(EXE),"-listen",f"127.0.0.1:{port}"],cwd=ROOT,
    env=dict(os.environ,REMOTE_OWNER_SECRET=secret),stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,
    creationflags=subprocess.CREATE_NO_WINDOW if os.name=="nt" else 0)
INIT="(() => {\n  const original = navigator.mediaDevices;\n  if (!original) throw new Error(\"mediaDevices missing\");\n  // Test-only generator: this returns only an in-memory painted canvas.\n  // It never invokes the real desktop capture chooser or accesses user content.\n  Object.defineProperty(original, \"getDisplayMedia\", {\n    configurable: true,\n    value: async function() {\n      const c = document.createElement(\"canvas\");\n      c.width=640; c.height=360;\n      const ctx=c.getContext(\"2d\");\n      let tick=0;\n      const paint=()=>{ctx.fillStyle=tick++%2?\"#16a085\":\"#3366aa\";ctx.fillRect(0,0,c.width,c.height);ctx.font=\"32px sans-serif\";ctx.fillStyle=\"white\";ctx.fillText(\"SYNTHETIC TEST / \"+tick,30,80);};\n      paint();\n      const interval=setInterval(paint,80);\n      const source=c.captureStream(12);\n      window.__testSource=source;\n      window.__testCaptureStarted=true;\n      window.__testCleanup=()=>clearInterval(interval);\n      return source;\n    }\n  });\n})();"
try:
    for _ in range(50):
        try:
            urllib.request.urlopen(base,timeout=1).close();break
        except OSError:
            if server.poll() is not None:raise RuntimeError("server exited")
            time.sleep(.1)
    else:raise RuntimeError("server never started")
    with sync_playwright() as p:
        browser=p.chromium.launch(executable_path=str(EDGE),headless=True)
        ctx_a=browser.new_context(viewport={"width":1280,"height":900})
        ctx_b=browser.new_context(viewport={"width":1280,"height":900})
        ctx_b.add_init_script(INIT)
        viewer,host=ctx_a.new_page(),ctx_b.new_page()
        errors=[]
        for page in (viewer,host):page.on("pageerror",lambda e: errors.append(str(e)))
        def register(page,name,can_share):
            page.goto(base)
            page.locator("#deviceName").fill(name)
            page.locator("#secret").fill(secret)
            page.locator("#canShare").set_checked(can_share)
            page.locator("#register button").click()
            page.locator("#workspace").wait_for(state="visible")
        register(viewer,"test-viewer",False);register(host,"test-host",True)
        row=viewer.locator(".device").filter(has_text="test-host")
        row.get_by_role("button",name="请求观看").click()
        host.locator("#incoming").wait_for(state="visible")
        assert not host.evaluate("Boolean(window.__testCaptureStarted)")
        print("PASS consent precedes capture")
        host.locator("#accept").click()
        for i in range(100):
            info=viewer.evaluate("() => { const v=document.querySelector('#video');return {width:v.videoWidth,ready:v.readyState,time:v.currentTime,error:document.querySelector('#error').textContent,status:document.querySelector('#sessionTitle').textContent}; }")
            if info["width"]>=320 and info["ready"]>=2 and info["time"]>.1: break
            viewer.wait_for_timeout(300)
        else:
            print("viewer",info)
            print("host",host.locator("#sessionTitle").inner_text(),host.locator("#error").inner_text())
            print("page errors",errors)
            raise AssertionError("no decoded synthetic video")
        assert host.evaluate("window.__testSource.getVideoTracks().length===1")
        print("PASS actual generated video decoded by viewer via WebRTC")
        viewer.locator("#video").screenshot(path=str(ROOT/".cache"/"synthetic-view.png"))
        host.locator("#end").click()
        host.locator("#video").wait_for(state="hidden")
        viewer.locator("#video").wait_for(state="hidden",timeout=15000)
        assert host.evaluate("window.__testSource.getTracks().every(t=>t.readyState==='ended')")
        host.evaluate("window.__testCleanup()")
        print("PASS local stop releases test track and closes viewer")
        assert not errors,errors
        print("PASS browser JS no uncaught errors")
        browser.close()
finally:
    server.terminate()
    try:server.wait(6)
    except subprocess.TimeoutExpired:server.kill();server.wait()
