#!/usr/bin/env python3
"""生产源码质量的低成本基线检查。文本规则是启发式信号，不代替语法分析或评审。"""

import argparse
import re
import subprocess
from pathlib import Path

SOURCE_SUFFIXES = {".go", ".cs", ".java", ".js", ".rs", ".dart"}
IGNORED_PARTS = {"tests", "test", "artifacts", "releases", "vendor", ".cache"}
MAX_LINE_WIDTH = 160
IGNORED_CATCH = re.compile(r"catch\s*(?:\([^)]*\))?\s*\{\s*\}|catch\s*\([^)]*\bignored\b")


def source_files(root):
    raw = subprocess.check_output(
        ["git", "ls-files", "--cached", "--others", "--exclude-standard", "-z"],
        cwd=root,
    )
    for name in sorted(set(raw.decode("utf-8").split("\0")) - {""}):
        relative = Path(name)
        if relative.suffix not in SOURCE_SUFFIXES:
            continue
        if set(relative.parts) & IGNORED_PARTS or name.endswith("_test.go"):
            continue
        if (root / relative).is_file():
            yield relative


def inspect(root, relative):
    lines = (root / relative).read_text(encoding="utf-8-sig").splitlines()
    return {
        "path": relative.as_posix(),
        "lines": len(lines),
        "long_lines": sum(len(line) > MAX_LINE_WIDTH for line in lines),
        "max_width": max(map(len, lines), default=0),
        "catch_flags": sum(bool(IGNORED_CATCH.search(line)) for line in lines),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--strict", nargs="*", default=[], metavar="SOURCE",
                        help="仅对已重构的明确文件执行门禁，不阻断其他历史债务")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    rows = [inspect(root, relative) for relative in source_files(root)]
    print("Production source files:", len(rows))
    print("Lines over 160 characters:", sum(row["long_lines"] for row in rows))
    print("Potential empty or ignored catch lines:", sum(row["catch_flags"] for row in rows))
    for row in sorted(rows, key=lambda item: (-item["long_lines"], -item["max_width"], item["path"]))[:15]:
        print("{long_lines:3} long | {max_width:4} max | {catch_flags:2} catch | {path}".format(**row))
    by_path = {row["path"]: row for row in rows}
    failed = []
    for source in args.strict:
        name = Path(source).as_posix()
        row = by_path.get(name)
        if row is None or row["long_lines"] or row["catch_flags"]:
            failed.append(name)
    if failed:
        print("Strict quality gate failed:", ", ".join(failed))
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
