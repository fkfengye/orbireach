import unittest

from quality_gate import CORE_PACKAGES, coverage_failures, coverage_totals, source_regressions


class SourceDebtTest(unittest.TestCase):
    def test_existing_debt_only(self):
        baseline = {"old.cs": {"long_lines": 1, "catch_flags": 0}}
        rows = [{"path": "old.cs", **baseline["old.cs"]}]
        self.assertEqual(source_regressions(rows, baseline), [])
        self.assertTrue(source_regressions(rows + [
            {"path": "new.cs", "long_lines": 0, "catch_flags": 1}
        ], baseline))
        self.assertTrue(source_regressions([
            {"path": "old.cs", "long_lines": 2, "catch_flags": 0}
        ], baseline))
        self.assertTrue(source_regressions([], baseline))


class CoverageTest(unittest.TestCase):
    def test_exact_threshold_and_missing_package(self):
        lines = ["mode: set"]
        for package in CORE_PACKAGES:
            lines += [f"{package}/x.go:1.1,1.2 80 1", f"{package}/x.go:2.1,2.2 20 0"]
        lines.append(f"{CORE_PACKAGES[0]}/x.go:3.1,3.2 0 0")
        totals = coverage_totals(lines)
        self.assertEqual(coverage_failures(totals), [])
        totals[CORE_PACKAGES[0]] = [100, 79]
        del totals[CORE_PACKAGES[1]]
        self.assertEqual(coverage_failures(totals), list(CORE_PACKAGES[:2]))

    def test_reject_empty_or_bad_report(self):
        for lines in ([], ["mode: invalid"], ["mode: set", "invalid"]):
            with self.assertRaises(ValueError):
                coverage_totals(lines)
        self.assertEqual(coverage_failures(coverage_totals(["mode: set"])), list(CORE_PACKAGES))


if __name__ == "__main__":
    unittest.main()
