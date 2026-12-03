"""Exercise the production C# decisions on synthetic negatives and saved R05 positive evidence."""

from pathlib import Path
import shutil
import subprocess
import unittest


ROOT = Path(__file__).resolve().parents[1]
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


@unittest.skipUnless(POWERSHELL, "PowerShell compiler is required for the offline C# decisions")
class CircuitPanelRulesTests(unittest.TestCase):
    def test_circuit_topology_labels_native_contours_and_coverage(self):
        command = (
            "$ErrorActionPreference = 'Stop'\n"
            "Add-Type -Path 'runtime/eplan-api-kit/R05GateRules.cs', 'runtime/eplan-api-kit/CableTerminalRules.cs', "
            "'tests/fixtures/r05_circuit_panel_smoke.cs'\n"
            "[CircuitPanelSmoke]::Run()"
        )
        result = subprocess.run(
            [POWERSHELL, "-NoProfile", "-NonInteractive", "-Command", command],
            cwd=ROOT, capture_output=True, encoding="utf-8", errors="replace", timeout=45, check=False,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
