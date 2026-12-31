#!/usr/bin/env python3
"""质量基线与 Go 核心覆盖率门禁：不允许新增欠债。"""

import argparse
import json
from collections import defaultdict
from pathlib import Path

from code_quality_audit import inspect, source_files

CORE_PACKAGES = (
    "universalremote/internal/domain",
    "universalremote/internal/application",
    "universalremote/internal/ports",
)
MIN_COVERAGE = 80


def source_regressions(rows, baseline):
    actual = {
        row["path"]: {key: row[key] for key in ("long_lines", "catch_flags")}
        for row in rows if row["long_lines"] or row["catch_flags"]
    }
    # 欠债按文件固定；降低后同步收紧，避免日后重新引入。
    return [
        f"{path}: expected {baseline.get(path, {})}, actual {actual.get(path, {})}"
        for path in sorted(set(actual) | set(baseline))
        if actual.get(path) != baseline.get(path)
    ]


def coverage_totals(lines):
    if not lines or lines[0].strip() not in ("mode: set", "mode: count", "mode: atomic"):
        raise ValueError("Missing or invalid Go coverage header")
    totals = defaultdict(lambda: [0, 0])
    for line in lines[1:]:
        location, statements, hits = line.split()
        package = location.rsplit("/", 1)[0]
        statements, hits = int(statements), int(hits)
        if statements < 0 or hits < 0:
            raise ValueError("Invalid coverage counts")
        totals[package][0] += statements
        totals[package][1] += statements if hits else 0
    return totals


def coverage_failures(totals):
    failures = []
    for package in CORE_PACKAGES:
        total, covered = totals.get(package, (0, 0))
        if not total or 100 * covered < MIN_COVERAGE * total:
            failures.append(package)
    return failures


def check_sources(root):
    rows = [inspect(root, path) for path in source_files(root)]
    if not rows:
        raise ValueError("No production source files")
    baseline = json.loads((root / "tests/quality-debt.json").read_text(encoding="utf-8"))
    errors = source_regressions(rows, baseline)
    print(f"Source files: {len(rows)}, baseline debt files: {len(baseline)}")
    for error in errors:
        print(error)
    return not errors


def check_coverage(path):
    totals = coverage_totals(path.read_text(encoding="utf-8-sig").splitlines())
    for package in CORE_PACKAGES:
        total, covered = totals.get(package, (0, 0))
        ratio = 100 * covered / total if total else 0
        print(f"{package}: {covered}/{total} statements ({ratio:.2f}%)")
    failures = coverage_failures(totals)
    if failures:
        print("Coverage below 80% or missing: " + ", ".join(failures))
    return not failures


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--go-coverage", type=Path)
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    if args.go_coverage is not None:
        return 0 if check_coverage(args.go_coverage) else 1
    return 0 if check_sources(root) else 1


if __name__ == "__main__":
    raise SystemExit(main())
