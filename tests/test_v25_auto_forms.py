"""Offline C# 5 and cross-language form discovery tests for EplanProjectCli.AutoForms.cs."""

from __future__ import annotations

import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest

from scripts import privacy_audit


REPO = Path(__file__).resolve().parents[1]
KIT = REPO / "runtime" / "eplan-api-kit"
AUTOFORMS_CS = KIT / "EplanProjectCli.AutoForms.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"


def strip_comments_and_strings(cs_text: str) -> str:
    pattern = re.compile(
        r"//[^\n]*|/\*.*?\*/|@\"(?:\"\"|[^\"])*\"|\"(?:\\.|[^\"\\])*\"|'(?:\\.|[^'\\])*'",
        re.S,
    )
    return pattern.sub(" ", cs_text)


def extract_offline_body(cs_path: Path, stop_marker: str) -> str:
    text = cs_path.read_text(encoding="utf-8-sig")
    start = text.index("    public static partial class EplanProjectCli\n    {")
    open_brace = text.index("{", start) + 1
    end = text.index(stop_marker, open_brace)
    return text[open_brace:end]


def find_interpolated_strings(cs_text: str) -> list[str]:
    token_re = re.compile(
        r"(?P<comment>//[^\n]*|/\*.*?\*/)"
        r"|(?P<interp>(?:\$@|@\$|\$)\")"
        r"|(?P<vstr>@\"(?:\"\"|[^\"])*\")"
        r"|(?P<str>\"(?:\\.|[^\"\\])*\")"
        r"|(?P<chr>'(?:\\.|[^'\\])*')",
        re.S,
    )
    return [m.group("interp") for m in token_re.finditer(cs_text) if m.group("interp")]


class AutoFormsSourceContractTests(unittest.TestCase):
    def test_csharp5_compliance_and_entrypoints(self):
        raw = AUTOFORMS_CS.read_text(encoding="utf-8-sig")
        self.assertEqual(find_interpolated_strings(raw), [], "Interpolated string literal is C# 6+")
        cleaned = strip_comments_and_strings(raw)
        self.assertNotIn("?.", cleaned, "Null-conditional operator ?. is C# 6+")
        self.assertNotIn("?[", cleaned, "Null-conditional indexer ?[ is C# 6+")
        self.assertNotRegex(cleaned, r"\bnameof\s*\(", "nameof() is C# 6+")
        self.assertNotIn("??=", cleaned, "Null-coalescing assignment ??= is C# 8+")
        self.assertNotRegex(cleaned, r"\bout\s+var\b", "out var is C# 7+")
        self.assertNotRegex(
            cleaned,
            r"\b(?:public|private|internal|protected)\s+(?:static\s+)?[A-Za-z0-9_<>\[\].,\s]+\([^;]*\)\s*=>",
            "Expression-bodied method is C# 6+",
        )

        self.assertIn("namespace EplanEngineering.Runtime", raw)
        self.assertIn("public static partial class EplanProjectCli", raw)
        for symbol in (
            "RankFormCandidates(",
            "SelectBestFormCandidates(",
            "CollectFormFilesFromDirectories(",
            "DiscoverMasterDataFormDirectories(",
            "DiscoverBestReportForms(",
            "ApplyAutoReportForms(",
            "STANDARD_PANEL_4COL.f18",
            "表格",
            "Forms",
            "Formulare",
        ):
            self.assertIn(symbol, raw)

        for kind, pattern in privacy_audit.SENSITIVE.items():
            self.assertIsNone(pattern.search(raw), f"Sensitive pattern '{kind}' matched in {AUTOFORMS_CS.name}")


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler (csc.exe)")
class AutoFormsOfflineRankingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.workdir = Path(tmp.name)
        cls.exe = cls.workdir / "V25AutoFormsOfflineTests.exe"

        autoforms_body = extract_offline_body(
            AUTOFORMS_CS,
            "        // --- Live EPLAN API Integration",
        )
        harness = (
            "using System;\n"
            "using System.Collections.Generic;\n"
            "using System.Globalization;\n"
            "using System.IO;\n"
            "using System.Linq;\n"
            "using System.Text;\n"
            "using System.Text.RegularExpressions;\n"
            "using System.Web.Script.Serialization;\n\n"
            "namespace EplanEngineering.Runtime\n"
            "{\n"
            "    public static partial class EplanProjectCli\n"
            "    {\n"
            + autoforms_body
            + "\n"
            "        public static int Main(string[] args)\n"
            "        {\n"
            "            try\n"
            "            {\n"
            "                var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit = 192 };\n"
            "                string cmd = args[0];\n"
            "                object output;\n"
            "                if (cmd == \"rank-forms\")\n"
            "                {\n"
            "                    var files = json.Deserialize<string[]>(File.ReadAllText(args[1], Encoding.UTF8));\n"
            "                    string locale = args.Length > 2 ? args[2] : null;\n"
            "                    output = SelectBestFormCandidates(files, locale, null);\n"
            "                }\n"
            "                else if (cmd == \"scan-forms\")\n"
            "                {\n"
            "                    var dirs = json.Deserialize<string[]>(File.ReadAllText(args[1], Encoding.UTF8));\n"
            "                    string locale = args.Length > 2 ? args[2] : null;\n"
            "                    var files = CollectFormFilesFromDirectories(dirs);\n"
            "                    output = SelectBestFormCandidates(files, locale, dirs);\n"
            "                }\n"
            "                else\n"
            "                {\n"
            "                    throw new ArgumentException(\"Unknown test command: \" + cmd);\n"
            "                }\n"
            "                Console.OutputEncoding = new UTF8Encoding(false);\n"
            "                Console.WriteLine(json.Serialize(output));\n"
            "                return 0;\n"
            "            }\n"
            "            catch (Exception ex)\n"
            "            {\n"
            "                Console.Error.WriteLine(ex.Message);\n"
            "                return 1;\n"
            "            }\n"
            "        }\n"
            "    }\n"
            "}\n"
        )
        cs_file = cls.workdir / "V25AutoFormsOfflineTests.cs"
        cs_file.write_text(harness, encoding="utf-8")
        compiled = subprocess.run(
            [
                str(CSC), "/nologo", "/codepage:65001", "/langversion:5", "/warnaserror+",
                "/reference:System.Web.Extensions.dll", "/out:" + str(cls.exe), str(cs_file),
            ],
            capture_output=True, text=True, encoding="utf-8", errors="replace", check=False,
        )
        if compiled.returncode != 0:
            raise AssertionError("Offline C# 5 compile failed:\n" + compiled.stdout + compiled.stderr)

    def _write_json(self, name: str, payload) -> Path:
        path = self.workdir / name
        path.write_text(json.dumps(payload, ensure_ascii=False), encoding="utf-8")
        return path

    def _run(self, *args):
        proc = subprocess.run([str(self.exe), *[str(a) for a in args]], capture_output=True, check=False)
        stdout = proc.stdout.decode("utf-8", errors="replace")
        stderr = proc.stderr.decode("utf-8", errors="replace")
        self.assertEqual(proc.returncode, 0, f"Harness failed: {stderr}")
        return json.loads(stdout)

    def test_ranking_across_chinese_english_german_and_bundled_panel_form(self):
        zh_files = [
            "mock-masterdata/表格/CM/F01_001.f01",
            "mock-masterdata/表格/CM/F02_001.f02",
            "mock-masterdata/表格/CM/F02_001_en_US.f02",
            "mock-masterdata/表格/CM/F02_002.f02",
            "mock-masterdata/表格/CM/F06_001.f06",
            "mock-masterdata/表格/CM/F06_001_en_US.f06",
            "mock-masterdata/表格/CM/F09_001.f09",
            "mock-masterdata/表格/CM/F10_001.f10",
            "mock-masterdata/表格/CM/F11_001.f11",
            "mock-masterdata/表格/CM/F12_001.f12",
            "mock-masterdata/表格/CM/F13_001.f13",
            "mock-masterdata/表格/CM/F14_001.f14",
            "mock-masterdata/表格/CM/F15_001.f15",
            "mock-masterdata/表格/CM/F18_001.f18",
            "mock-masterdata/表格/CM/F19_001.f19",
            "mock-masterdata/表格/CM/F20_001.f20",
            "mock-masterdata/表格/CM/F24_001.f24",
            "mock-masterdata/表格/CM/F26_001.f26",
            "mock-masterdata/表格/CM/F27_001.f27",
            "templates/forms/STANDARD_PANEL_4COL.f18",
        ]
        zh = self._run("rank-forms", self._write_json("forms_zh.json", zh_files), "zh_CN")
        self.assertEqual(zh["MissingRequiredExtensions"], [])
        self.assertEqual(zh["SelectedByExtension"][".f02"]["FileName"], "F02_001.f02")
        self.assertEqual(zh["SelectedByExtension"][".f06"]["FileName"], "F06_001.f06")
        self.assertEqual(zh["SelectedByExtension"][".f18"]["FileName"], "STANDARD_PANEL_4COL.f18")
        self.assertEqual(zh["SelectedByCategory"]["PanelLayoutCaption"]["FileName"], "STANDARD_PANEL_4COL.f18")
        self.assertEqual(zh["SelectedByCategory"]["PartsSumList"]["FileName"], "F02_001.f02")
        self.assertEqual(zh["SelectedByCategory"]["TerminalDiagram"]["FileName"], "F13_001.f13")
        self.assertEqual(zh["SelectedByCategory"]["PartsList"]["FileName"], "F01_001.f01")
        self.assertEqual(zh["SelectedByCategory"]["ConnectionList"]["FileName"], "F27_001.f27")

        # Missing .f13 or .f01 must be flagged in MissingRequiredExtensions
        without_f13_f01 = [p for p in zh_files if not p.endswith((".f13", ".f01"))]
        miss = self._run("rank-forms", self._write_json("forms_missing_f13_f01.json", without_f13_f01), "zh_CN")
        self.assertIn(".f01", miss["MissingRequiredExtensions"])
        self.assertIn(".f13", miss["MissingRequiredExtensions"])

        en_files = [
            "mock-masterdata/Forms/CM/F02_001.f02",
            "mock-masterdata/Forms/CM/F02_001_en_US.f02",
            "mock-masterdata/Forms/CM/F02_002_en_US.f02",
            "mock-masterdata/Forms/CM/F02_001_NFPA.f02",
            "mock-masterdata/Forms/CM/F02_001_bak.f02",
            "mock-masterdata/Forms/CM/F06_001_en_US.f06",
            "mock-masterdata/Forms/CM/F18_001_en_US.f18",
            "templates/forms/STANDARD_PANEL_4COL.f18",
        ]
        en = self._run("rank-forms", self._write_json("forms_en.json", en_files), "en_US")
        self.assertEqual(en["SelectedByExtension"][".f02"]["FileName"], "F02_001_en_US.f02")
        self.assertEqual(en["SelectedByExtension"][".f06"]["FileName"], "F06_001_en_US.f06")
        self.assertEqual(en["SelectedByExtension"][".f18"]["FileName"], "STANDARD_PANEL_4COL.f18")
        ranked_f02 = [item["FileName"] for item in en["RankedByExtension"][".f02"]]
        self.assertEqual(ranked_f02[-1], "F02_001_bak.f02")

        de_files = [
            "mock-masterdata/Formulare/EPLAN/F02_001_de_DE.f02",
            "mock-masterdata/Formulare/EPLAN/F02_001_en_US.f02",
            "mock-masterdata/Formulare/EPLAN/F06_001.f06",
            "mock-masterdata/Formulare/EPLAN/F06_001_en_US.f06",
            "mock-masterdata/Formulare/EPLAN/F18_001_de_DE.f18",
            "templates/forms/STANDARD_PANEL_4COL.f18",
        ]
        de = self._run("rank-forms", self._write_json("forms_de.json", de_files), "de_DE")
        self.assertEqual(de["SelectedByExtension"][".f02"]["FileName"], "F02_001_de_DE.f02")
        self.assertEqual(de["SelectedByExtension"][".f06"]["FileName"], "F06_001.f06")
        self.assertEqual(de["SelectedByExtension"][".f18"]["FileName"], "STANDARD_PANEL_4COL.f18")

    def test_filesystem_scan_across_localized_roots(self):
        with tempfile.TemporaryDirectory() as root_str:
            root = Path(root_str)
            for rel in (
                "表格/CM/F02_001.f02",
                "表格/CM/F02_001_en_US.f02",
                "表格/CM/F18_001.f18",
                "Forms/CM/F06_001_en_US.f06",
                "Formulare/EPLAN/F11_001_de_DE.f11",
                "templates/forms/STANDARD_PANEL_4COL.f18",
            ):
                target = root / rel
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_text("<EplanPxfRoot/>", encoding="utf-8")

            dirs = [str(root), str(root / "templates" / "forms")]
            dirs_json = self._write_json("scan_dirs.json", dirs)

            zh_scan = self._run("scan-forms", dirs_json, "zh_CN")
            self.assertEqual(zh_scan["SelectedByExtension"][".f02"]["FileName"], "F02_001.f02")
            self.assertEqual(zh_scan["SelectedByExtension"][".f18"]["FileName"], "STANDARD_PANEL_4COL.f18")
            self.assertEqual(zh_scan["SelectedByExtension"][".f06"]["FileName"], "F06_001_en_US.f06")
            self.assertEqual(zh_scan["SelectedByExtension"][".f11"]["FileName"], "F11_001_de_DE.f11")

            en_scan = self._run("scan-forms", dirs_json, "en_US")
            self.assertEqual(en_scan["SelectedByExtension"][".f02"]["FileName"], "F02_001_en_US.f02")
            self.assertEqual(en_scan["SelectedByExtension"][".f18"]["FileName"], "STANDARD_PANEL_4COL.f18")

    def test_scan_supports_localized_company_subfolders_and_depth2_recursion(self):
        with tempfile.TemporaryDirectory() as root_str:
            root = Path(root_str)
            for rel in (
                "表格/公司名称/F13_001.f13",
                "表格/公司名称/NestedA/F01_001.f01",
                "Formulare/Firmenname/SubIEC/F02_001_de_DE.f02",
                "Forms/Company name/Tier1/Tier2/F06_001_en_US.f06",
                # Depth 3 under Company name must NOT be scanned infinitely
                "Forms/Company name/Tier1/Tier2/Tier3/F24_001.f24",
            ):
                target = root / rel
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_text("<EplanPxfRoot/>", encoding="utf-8")

            dirs_json = self._write_json("scan_depth2.json", [str(root)])
            scan = self._run("scan-forms", dirs_json, "de_DE")
            self.assertEqual(scan["SelectedByExtension"][".f13"]["FileName"], "F13_001.f13")
            self.assertEqual(scan["SelectedByExtension"][".f01"]["FileName"], "F01_001.f01")
            self.assertEqual(scan["SelectedByExtension"][".f02"]["FileName"], "F02_001_de_DE.f02")
            self.assertEqual(scan["SelectedByExtension"][".f06"]["FileName"], "F06_001_en_US.f06")
            self.assertNotIn(".f24", scan["SelectedByExtension"])


if __name__ == "__main__":
    unittest.main()
