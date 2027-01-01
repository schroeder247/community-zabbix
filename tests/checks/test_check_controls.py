# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
"""Exercise the CI gate with temporary Microsoft.Testing.Platform-style TRX reports."""

import io
import tempfile
import unittest
import xml.etree.ElementTree as ET
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

import check_controls


class ControlGateTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.directory = Path(temp.name)
        controls = patch.object(check_controls, "CONTROLS", "Example\nClientTests.Check\nPS.CommandTests.Check")
        controls.start()
        self.addCleanup(controls.stop)
        for target in ("net10.0", "net11.0"):
            for suite in ("Zabbix.Tests", "Zabbix.PowerShell.Tests"):
                self.write_report(suite, target)

    def write_report(self, suite, target, *, outcome="Passed", method="Check", assembly_target=None):
        root = ET.Element("TestRun", xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010")
        definitions = ET.SubElement(root, "TestDefinitions")
        results = ET.SubElement(root, "Results")
        storage = f"/Release/{assembly_target or target}/{suite.lower()}.dll"
        cls = "ClientTests" if suite == "Zabbix.Tests" else "CommandTests"
        # Two parameterized rows can share one definition. A pass must never hide the other outcome.
        test = ET.SubElement(definitions, "UnitTest", id="1", storage=storage)
        ET.SubElement(test, "TestMethod", className=f"Community.{suite}.{cls}", name=method)
        for status in ("Passed", outcome):
            ET.SubElement(results, "UnitTestResult", testId="1", outcome=status, testName="private arguments")
        ET.SubElement(ET.SubElement(root, "ResultSummary"), "Counters", total="2")
        path = self.directory / f"{suite}_{target}_x64.trx"
        ET.ElementTree(root).write(path)
        return path

    def check(self, expected):
        output = io.StringIO()
        with redirect_stdout(output):
            self.assertEqual(check_controls.verify(self.directory), expected)
        self.assertNotIn("private arguments", output.getvalue())
        return output.getvalue()

    def test_complete(self):
        self.assertIn("Example | 2 | 4 | 4", self.check(0))

    def test_a_single_bad_row_on_either_target_blocks_the_build(self):
        for suite, target, outcome in (("Zabbix.Tests", "net10.0", "Failed"),
                                       ("Zabbix.PowerShell.Tests", "net11.0", "NotExecuted")):
            with self.subTest(suite=suite, target=target):
                self.write_report(suite, target, outcome=outcome)
                self.assertIn(target, self.check(1))
                self.write_report(suite, target)

    def test_missing_method_even_if_total_is_unchanged(self):
        self.write_report("Zabbix.PowerShell.Tests", "net10.0", method="Other")
        self.assertIn("net10.0 PS.CommandTests.Check", self.check(1))

    def test_missing_or_duplicate_report(self):
        path = self.write_report("Zabbix.Tests", "net11.0")
        duplicate = path.with_name("Zabbix.Tests_net11.0_other.trx")
        duplicate.write_bytes(path.read_bytes())
        with self.assertRaisesRegex(ValueError, "found 2"):
            self.check(0)
        duplicate.unlink()
        path.unlink()
        with self.assertRaisesRegex(ValueError, "found 0"):
            self.check(0)

    def test_wrong_framework_in_report(self):
        self.write_report("Zabbix.Tests", "net11.0", assembly_target="net10.0")
        with self.assertRaisesRegex(ValueError, "Unexpected assembly"):
            self.check(0)

    def test_incomplete_report(self):
        path = self.write_report("Zabbix.PowerShell.Tests", "net11.0")
        path.write_bytes(path.read_bytes().replace(b'total="2"', b'total="3"'))
        with self.assertRaisesRegex(ValueError, "Incomplete report"):
            self.check(0)

    def test_empty_topic(self):
        with patch.object(check_controls, "CONTROLS", "Example"), self.assertRaises(ValueError):
            self.check(0)


if __name__ == "__main__":
    unittest.main()
