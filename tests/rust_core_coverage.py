#!/usr/bin/env python3
"""Measure production Rust line coverage using shared integration tests only."""

import json
import os
import subprocess
from pathlib import Path
from tempfile import mkdtemp

ROOT = Path(__file__).resolve().parents[1]
PACKAGES = (
    ("protocol", "shared_directory"),
    ("session", "shared_lease"),
)
MIN_COVERAGE = 80


def run(args, **kwargs):
    return subprocess.run([str(arg) for arg in args], check=True, **kwargs)


def coverage_tools():
    sysroot = Path(run(["rustc", "--print", "sysroot"], capture_output=True, encoding="utf-8").stdout.strip())
    version = run(["rustc", "-vV"], capture_output=True, encoding="utf-8").stdout
    host = next(line.split(": ", 1)[1] for line in version.splitlines() if line.startswith("host: "))
    tools = sysroot / "lib" / "rustlib" / host / "bin"
    suffix = ".exe" if os.name == "nt" else ""
    profdata, cov = (tools / (name + suffix) for name in ("llvm-profdata", "llvm-cov"))
    if not profdata.is_file() or not cov.is_file():
        raise RuntimeError("Matching Rust LLVM tools missing; install llvm-tools-preview")
    return profdata, cov


def build_integration_test(package, target, env):
    args = [
        "cargo", "test", "--manifest-path", ROOT / "core/Cargo.toml", "--locked",
        "--offline", "-p", "orbireach-" + package, "--test", target, "--no-run",
        "--message-format=json",
    ]
    output = subprocess.run([str(arg) for arg in args], env=env, stdout=subprocess.PIPE, encoding="utf-8")
    if output.returncode:
        print(output.stdout)
        output.check_returncode()
    artifacts = (json.loads(line) for line in output.stdout.splitlines())
    executables = [
        Path(entry["executable"]) for entry in artifacts
        if entry.get("reason") == "compiler-artifact" and entry.get("executable")
        and entry.get("target", {}).get("name") == target
    ]
    if len(executables) != 1:
        raise RuntimeError(f"Expected exactly one executable for {target}")
    return executables[0]


def report_core_coverage(report):
    files = {
        Path(file["filename"]).resolve(): file["summary"]["lines"]
        for data in report["data"] for file in data["files"]
    }
    for package, _ in PACKAGES:
        expected = set((ROOT / "core" / package / "src").rglob("*.rs"))
        if not expected or not expected.issubset(files):
            raise RuntimeError(f"Missing production coverage files for {package}")
        total = sum(files[path]["count"] for path in expected)
        covered = sum(files[path]["covered"] for path in expected)
        ratio = 100 * covered / total if total else 0
        print(f"Rust {package}: {covered}/{total} lines ({ratio:.2f}%)")
        if not total or 100 * covered < MIN_COVERAGE * total:
            raise RuntimeError(f"Rust {package} production line coverage below 80%")


def main():
    profdata, cov = coverage_tools()
    cache = Path(os.environ.get("CARGO_TARGET_DIR", ROOT / ".cache/rust-coverage"))
    cache.mkdir(parents=True, exist_ok=True)
    directory = Path(mkdtemp(prefix="quality-coverage-", dir=cache))
    env = dict(
        os.environ, CARGO_TARGET_DIR=str(directory / "target"),
        RUSTFLAGS="-C instrument-coverage",
        LLVM_PROFILE_FILE=str(directory / "test-%p-%m.profraw"),
    )
    executables = [build_integration_test(package, target, env) for package, target in PACKAGES]
    for executable in executables:
        run([executable], env=env, cwd=ROOT / "core")
    profiles = sorted(directory.glob("*.profraw"))
    if not profiles:
        raise RuntimeError("No Rust coverage profiles produced")
    merged = directory / "merged.profdata"
    run([profdata, "merge", "-sparse", *profiles, "-o", merged])
    output = run(
        [cov, "export", "--summary-only", f"-instr-profile={merged}",
         executables[0], "-object", executables[1]],
        capture_output=True, encoding="utf-8",
    )
    report_path = directory / "coverage.json"
    report_path.write_text(output.stdout, encoding="utf-8")
    report_core_coverage(json.loads(output.stdout))
    print("PASS Rust production integration line coverage")


if __name__ == "__main__":
    main()
