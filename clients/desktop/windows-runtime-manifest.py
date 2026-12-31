"""Clean Windows development bundle manifest and isolated test copy."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import re
import uuid
import zipfile

RUNTIME_V1 = {
    "RemoteLink.exe", "RemoteLink.exe.config", "remote-hub.exe",
    "certificate-inspect.exe", "enrollment-lab.exe",
    "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll",
    "WebView2Loader.dll", "WebView2-LICENSE.txt", "WebView2-NOTICE.txt",
    "media/index.html", "media/media.css", "media/media.js",
}
RUNTIME_V2 = RUNTIME_V1 | {"service-trust.exe"}
RUNTIME = RUNTIME_V2 | {"orbireach_ffi.dll"}
OPTIONAL_LEGACY = {"certificate-inspect.exe", "enrollment-lab.exe", "service-trust.exe"}

def manifest_runtime(manifest):
    schema = manifest.get("schema")
    if type(schema) is not int or schema not in (1, 2, 3):
        raise ValueError("Unknown runtime manifest schema")
    return {1: RUNTIME_V1, 2: RUNTIME_V2, 3: RUNTIME}[schema]

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def checked_file(root, name):
    # Fixed allowlist, never copy runtime state, keys, receipts, or arbitrary
    # paths named in an untrusted manifest.
    if name not in RUNTIME:
        raise ValueError(f"Unexpected runtime filename: {name}")
    path = root / name
    if path.is_symlink() or not path.is_file() or not path.resolve().is_relative_to(root.resolve()):
        raise ValueError(f"Missing or invalid runtime file: {name}")
    return path

def create(root, label, full_date):
    actual = {p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file()}
    dirs = {p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_dir()}
    if actual != RUNTIME or dirs != {"media"}:
        raise ValueError("Unexpected staging contents")
    files = []
    for name in sorted(RUNTIME):
        p = checked_file(root, name)
        if p.stat().st_size == 0:
            raise ValueError(f"Empty runtime file: {name}")
        files.append({"path": name, "size": p.stat().st_size, "sha256": digest(p)})
    manifest = {
        "schema": 3, "product": "OrbiReach", "versionLabel": label,
        "fullLocalDate": full_date, "platform": "windows", "architecture": "x64",
        "kind": "development-runnable-folder",
        "sourceCommit": subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip(),
        "sourceDirty": bool(subprocess.check_output(["git", "status", "--porcelain"])),
        "files": files,
    }
    (root / "build-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")

def copy_verified(source, dest, legacy=False):
    # Require a new destination; never mix into a previous running app.
    if dest.exists():
        raise ValueError("Destination must not exist")
    manifest_path = source / "build-manifest.json"
    if manifest_path.is_file():
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        entries = manifest.get("files")
        expected = manifest_runtime(manifest)
        if not isinstance(entries, list):
            raise ValueError("Invalid manifest")
        names = [e.get("path") for e in entries]
        if len(names) != len(expected) or set(names) != expected:
            raise ValueError("Unexpected manifest file list")
        for e in entries:
            p = checked_file(source, e["path"])
            if p.stat().st_size != e["size"] or digest(p) != e["sha256"]:
                raise ValueError(f"Manifest mismatch: {e['path']}")
    elif legacy:
        names = sorted(n for n in RUNTIME_V2 if n not in OPTIONAL_LEGACY or (source / n).is_file())
        for name in names:
            checked_file(source, name)
    else:
        raise ValueError("New build manifest required")
    dest.mkdir(parents=True)
    for name in names:
        src = checked_file(source, name)
        dst = dest / name
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src, dst)
        if digest(src) != digest(dst):
            raise ValueError(f"Copy mismatch: {name}")
    if manifest_path.is_file():
        shutil.copy2(manifest_path, dest / manifest_path.name)
    print(f"Verified {len(names)} runtime files; no runtime profiles or unlisted files copied")


def package(source, dest):
    label = source.name
    if not re.fullmatch(r"dist-v[0-9]\.[0-9]{2}\.[0-9]{2}\.[0-9]{2}-dev(?:-[a-z0-9]+)*", label):
        raise ValueError("Only date-versioned development bundles can be packaged")
    manifest_path = source / "build-manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    entries = manifest["files"]
    runtime = manifest_runtime(manifest)
    if manifest.get("versionLabel") != label or len(entries) != len(runtime) or {e["path"] for e in entries} != runtime:
        raise ValueError("Unexpected manifest or package label")
    sidecar = dest.with_name(dest.name + ".sha256")
    if dest.exists() or sidecar.exists():
        raise ValueError("Package already exists; not overwriting")
    tmp = dest.with_name(".stage-" + uuid.uuid4().hex + ".zip")
    try:
        with zipfile.ZipFile(tmp, "x", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as z:
            for e in entries:
                p = checked_file(source, e["path"])
                if p.stat().st_size != e["size"] or digest(p) != e["sha256"]:
                    raise ValueError("Manifest mismatch: " + e["path"])
                z.write(p, label + "/" + e["path"])
            z.write(manifest_path, label + "/build-manifest.json")
        with zipfile.ZipFile(tmp) as z:
            expected = {label + "/" + n for n in runtime | {"build-manifest.json"}}
            if set(z.namelist()) != expected or len(z.namelist()) != len(expected) or z.testzip() is not None:
                raise ValueError("Unexpected or damaged ZIP contents")
            for e in entries:
                if hashlib.sha256(z.read(label + "/" + e["path"])).hexdigest() != e["sha256"]:
                    raise ValueError("ZIP content hash mismatch")
        if dest.exists() or sidecar.exists():
            raise ValueError("Package destination appeared during creation")
        tmp.rename(dest)
        with sidecar.open("x", encoding="ascii") as f:
            f.write(digest(dest) + "  " + dest.name + "\n")
        print(f"Verified ZIP with {len(runtime)} runtime files and build manifest; no private/runtime data")
        print("SHA-256: " + digest(dest))
    finally:
        if tmp.exists():
            tmp.unlink()

def main():
    parser = argparse.ArgumentParser()
    pars = parser.add_subparsers(dest="command", required=True)
    make = pars.add_parser("create")
    make.add_argument("root", type=Path)
    make.add_argument("label")
    make.add_argument("date")
    copy = pars.add_parser("copy")
    copy.add_argument("source", type=Path)
    copy.add_argument("dest", type=Path)
    copy.add_argument("--allow-legacy", action="store_true")
    bundle = pars.add_parser("package")
    bundle.add_argument("source", type=Path)
    bundle.add_argument("dest", type=Path)
    args = parser.parse_args()
    if args.command == "create":
        create(args.root, args.label, args.date)
    elif args.command == "copy":
        copy_verified(args.source, args.dest, args.allow_legacy)
    else:
        package(args.source, args.dest)

if __name__ == "__main__":
    main()
