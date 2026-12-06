"""Offline contracts and optional native readback for examples/r05-constructor-builder.cs."""

from collections import Counter
import ipaddress
import json
import os
from pathlib import Path
import re
import unittest

from scripts import privacy_audit


ROOT = Path(__file__).resolve().parents[1]
BUILDER = ROOT / "examples/r05-constructor-builder.cs"
LEGACY_BUILDER = ROOT / "examples/r05-full-reference-builder.cs"
REQUIRED_CONSTRUCTORS = (
    "AddMainAcInlet",
    "AddPower24VComb",
    "BuildDrivePages",
    "AddEthernetSwitchTopology",
    "BuildPlcPages",
    "BuildCabinetPanels",
    "FinishProject",
)
FORBIDDEN_LOW_LEVEL_BOILERPLATE = (
    "PlaceAlignedArticle",
    "EmbedPanelLegend",
    "NumberPanelRows",
    "AddDinRail",
    "AddWireDuct",
    "DocumentType.Graphics",
)


class R05ConstructorBuilderOfflineContract(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.source = BUILDER.read_text(encoding="utf-8-sig")
        cls.lines = cls.source.splitlines()

    def test_concise_declarative_size_and_entry_point(self):
        self.assertGreaterEqual(len(self.lines), 100)
        self.assertLessEqual(len(self.lines), 195, "Keep the constructor example concise (~120-190 lines).")
        self.assertRegex(
            self.source,
            r"\bpublic\s+static\s+void\s+Build\s*\(\s*Project\b[^,]*,\s*string\b",
            "run-builder requires public static void Build(Project, string).",
        )

    def test_uses_all_v24_universal_constructors_without_manual_panel_boilerplate(self):
        for symbol in REQUIRED_CONSTRUCTORS:
            with self.subTest(constructor=symbol):
                self.assertRegex(self.source, rf"\b{re.escape(symbol)}\s*\(")
        for forbidden in FORBIDDEN_LOW_LEVEL_BOILERPLATE:
            with self.subTest(forbidden=forbidden):
                self.assertNotIn(forbidden, self.source)

    def test_covers_all_six_line01_pages_without_common_or_private_data(self):
        self.assertNotRegex(self.source, r'(?i)=\s*COMMON\b|"\s*COMMON\s*"')
        for marker in ('"10"', '"20"', "StartPageCounter = 50", '"105"', "StartPageNumber = 150"):
            self.assertIn(marker, self.source)
        self.assertIn("BuildCabinetPanels", self.source)
        ips = re.findall(r"\b\d{1,3}(?:\.\d{1,3}){3}\b", self.source)
        self.assertTrue(ips, "Expected RFC 5737 documentation IP addresses in switch topology.")
        doc_net = ipaddress.ip_network("192.0.2.0/24")
        for addr in ips:
            self.assertIn(ipaddress.ip_address(addr), doc_net, f"Use RFC 5737 documentation IPs, got {addr}")
        for name, pattern in privacy_audit.SENSITIVE.items():
            with self.subTest(pattern=name):
                self.assertIsNone(pattern.search(self.source))
        self.assertNotRegex(self.source, r"(?i)(?<![a-z])(?:[a-z]:[\\/]|file:[/\\]{2})")

    def test_legacy_full_reference_builder_remains_intact(self):
        self.assertTrue(LEGACY_BUILDER.is_file())
        self.assertIn("public static class R05FullReferenceBuilder", LEGACY_BUILDER.read_text(encoding="utf-8-sig"))

    def test_example_explicitly_documents_procedural_opt_in_while_production_defaults_false(self):
        # Offline zero-library benchmark must explicitly opt into AllowProceduralFallback = true with rationale comment.
        self.assertEqual(self.source.count("AllowProceduralFallback = true"), 2)
        self.assertIn("production code keeps default false", self.source)

        # Verify production C# config defaults enforce NO silent procedural fallback.
        kit = ROOT / "runtime/eplan-api-kit"
        panel_src = (kit / "EplanSchematicDsl.PanelBuilder.cs").read_text(encoding="utf-8-sig")
        self.assertIn("AllowProceduralFallback = false;", panel_src)
        net_src = (kit / "EplanSchematicDsl.NetworkAndFinish.cs").read_text(encoding="utf-8-sig")
        self.assertRegex(net_src, r"public\s+bool\s+AllowProceduralFallback\s*\{\s*get;\s*set;\s*\}")
        self.assertNotIn("AllowProceduralFallback = true;", net_src)
        door_src = (kit / "EplanSchematicDsl.OperatorAndDoorBuilder.cs").read_text(encoding="utf-8-sig")
        self.assertRegex(door_src, r"public\s+bool\s+AllowProceduralFallback\s*\{\s*get;\s*set;\s*\}")
        self.assertNotIn("AllowProceduralFallback = true;", door_src)
        hydrate_src = (kit / "EplanSchematicDsl.AutoBalanceAndHydrate.cs").read_text(encoding="utf-8-sig")
        self.assertIn("ThrowOnNeedsUserDecision = true;", hydrate_src)

    def test_v24_constructor_docs_match_public_csharp_api(self):
        dsl_sources = sorted((ROOT / "runtime/eplan-api-kit").glob("EplanSchematicDsl*.cs"))
        self.assertTrue(dsl_sources)
        enums = {}
        types = set()
        methods = set()
        for src in dsl_sources:
            text = src.read_text(encoding="utf-8-sig")
            for match in re.finditer(r"\bpublic\s+enum\s+(\w+)\s*\{([^}]*)\}", text, re.S):
                members = [
                    item.split("=")[0].strip()
                    for item in match.group(2).split(",")
                    if item.strip()
                ]
                enums[match.group(1)] = set(members)
            for match in re.finditer(r"\bpublic\s+(?:sealed\s+|static\s+|partial\s+)*(?:class|struct)\s+(\w+)\b", text):
                types.add(match.group(1))
            for match in re.finditer(r"\bpublic\s+static\s+(?:[\w.<>, \[\]]+?)\s+(\w+)\s*\(", text):
                methods.add(match.group(1))

        all_enum_members = {m for members in enums.values() for m in members}
        known_api = set(enums) | all_enum_members | types | methods

        doc_path = ROOT / "references/07-dsl-circuit-blocks.md"
        doc_text = doc_path.read_text(encoding="utf-8-sig")
        changelog_text = (ROOT / "CHANGELOG.md").read_text(encoding="utf-8-sig")

        # Guard against previously misstated enum/topology names returning to docs or changelog.
        for stale in (
            "ThreePhaseFourWire",
            "3P+PE",
            "TwoWireCurrent4to20mA",
            "FourWireCurrent4to20mA",
            "ThreeWireVoltage0to10V",
            "SplitLeftRight",
        ):
            self.assertNotIn(stale, doc_text, f"Stale API identifier '{stale}' in {doc_path.name}")
            self.assertNotIn(stale, changelog_text, f"Stale API identifier '{stale}' in CHANGELOG.md")

        # Every public member of the key documented v2.4.0 enums must appear accurately in 07-dsl-circuit-blocks.md.
        documented_enums = {
            "AcInletSystem": {"SinglePhaseThreeWire", "ThreePhaseFiveWire"},
            "AnalogSignalKind": {
                "TwoWire4To20mA",
                "FourWire4To20mA",
                "Voltage0To10V",
                "RtdPt100ThreeWire",
                "AnalogOutput4To20mA",
            },
            "SwitchPortDistribution": {"Bilateral", "LeftOnly", "RightOnly"},
        }
        for enum_name, expected_members in documented_enums.items():
            self.assertIn(enum_name, enums)
            self.assertTrue(
                expected_members.issubset(enums[enum_name]),
                f"{enum_name} source members {enums[enum_name]} missing {expected_members - enums[enum_name]}",
            )
            self.assertIn(f"`{enum_name}`", doc_text)
            for member in expected_members:
                self.assertIn(f"`{member}`", doc_text, f"Missing enum member `{member}` in {doc_path.name}")

        # Every C# PascalCase identifier in the v2.4.0 constructor section must exist in EplanSchematicDsl*.cs.
        v24_marker = "## v2.4.0 品牌无关通用工程构造器"
        self.assertIn(v24_marker, doc_text)
        v24_section = doc_text[doc_text.index(v24_marker):]
        # External EPLAN / IEC tokens intentionally referenced inside backticks in the v2.4.0 guide.
        external_tokens = {
            "Up", "Down", "Left", "Right",
            "PLCC", "PLCCP", "PANP", "LIYCY", "VF", "INV", "SH", "PE", "N",
            "INT", "BOOL", "WORD",
        }
        code_spans = re.findall(r"`([^`]+)`", v24_section)
        checked = set()
        for span in code_spans:
            if not re.fullmatch(r"[A-Z][A-Za-z0-9]+", span):
                continue
            if span in external_tokens or span.isupper():
                continue
            checked.add(span)
            self.assertIn(
                span,
                known_api,
                f"Documented C# identifier `{span}` in 07-dsl-circuit-blocks.md not found in EplanSchematicDsl*.cs",
            )
        # Sanity check that all core v2.4.0 methods and configs were indeed verified.
        for required in (
            "AddMainAcInlet", "MainAcInletConfig", "MainAcSpdConfig",
            "AddAcFeederComb", "BuildAcFeederPages", "PlanAcFeederPagination", "AcFeederCombConfig",
            "AddVfdDrivePage", "VfdDriveConfig", "VfdBrakeResistorConfig", "VfdControlPin", "DriveNetworkPort",
            "AddServoDrivePage", "ServoDriveConfig", "ServoBrakeConfig", "ServoEncoderConfig", "ServoStoConfig",
            "AddReversingStarterColumn", "AddStarDeltaStarter",
            "BuildDrivePages", "PlanDrivePagination", "DriveBatchConfig", "DriveBatchEntry",
            "BuildPlcPages", "PlanPlcPagination", "PlcStationConfig",
            "AddAnalogChannelLoop", "AnalogChannelConfig",
            "AddEthernetSwitchTopology", "PlanSwitchTopologyLayout", "SwitchTopologyConfig",
            "AddCableWithCores", "ApplyPendingCableCrossings",
            "FinalizeTerminalStrip", "AddFieldLocationBox",
            "FinishProject", "FinishProjectOptions",
            "BuildCabinetPanels", "BuildCabinetPanelPage", "PlanPanelFlowRows", "CabinetPanelOptions",
        ):
            self.assertIn(required, checked, f"Expected `{required}` to be documented and verified")


@unittest.skipUnless(
    os.environ.get("EPLAN_V24_CONSTRUCTOR_SMOKE_DIR"),
    "Requires live EPLAN 2027 Smoke A outputs in EPLAN_V24_CONSTRUCTOR_SMOKE_DIR",
)
class NativeConstructorReadback(unittest.TestCase):
    def report(self, *parts):
        path = Path(os.environ["EPLAN_V24_CONSTRUCTOR_SMOKE_DIR"], *parts)
        return json.loads(path.read_text(encoding="utf-8-sig"))

    def test_saved_cables_and_power_comb(self):
        wires = self.report("verify", "inspect.json")["result"]["connections"]
        cabinet = "=LINE01+c01-"
        expected = {"L1": "BN", "L2": "BK", "L3": "GY", "N": "BU", "PE": "GNYE"}
        cable = [w for w in wires if w["cable"] == cabinet + "10W1"]
        self.assertEqual(len(cable), len(expected))
        for designation, core in expected.items():
            ends = {cabinet + "10XT1:" + designation, "=LINE01+f01-10X1:" + designation}
            self.assertTrue(
                any({w["source"]["name"], w["target"]["name"]} == ends and w["core"] == core for w in cable),
                (designation, core),
            )
        for rail, first, branch1_count in (("0V01", 1, 1), ("24V01", 5, 2)):
            terminals = {cabinet + "20XT1:" + str(first + i) for i in range(4)}
            actual = Counter()
            jumpers = 0
            for wire in wires:
                src, dst = wire["source"]["name"], wire["target"]["name"]
                if src in terminals and dst in terminals:
                    jumpers += 1
                elif src in terminals or dst in terminals:
                    actual[wire["designation"]] += 1
            self.assertEqual(jumpers, 3)
            self.assertEqual(
                actual,
                Counter({rail: 1, rail + "01": branch1_count, rail + "02": 1, rail + "03": 1}),
            )

    def test_all_gates_panel_form_and_zero_duct_intersections(self):
        import pymupdf

        self.assertTrue(self.report("run-builder.json")["result"]["passed"])
        self.assertTrue(self.report("verify", "verify-all.json")["result"]["passed"])
        self.assertEqual(self.report("eplan-check.json")["result"]["countsBySeverity"].get("Error", 0), 0)
        qa = self.report("qa-visual.json")
        self.assertTrue(qa["passed"])
        self.assertEqual(qa.get("issues", {}), {})
        self.assertEqual(len(qa.get("repairHints", [])), 0)

        pf = self.report("panel-form.json")["result"]
        self.assertTrue(pf["passed"])
        self.assertEqual(pf["pages"][0]["matchedLegendRows"], 14)

        page, = self.report("verify", "probe-panel.json")["result"]["pages"]
        self.assertEqual(page["page"], "=LINE01+c01/800")
        evidence = page["panelOutlineEvidence"]
        self.assertEqual(len(evidence), 31)
        self.assertTrue(all(e["reason"] is None and e["interiorGraphics"] >= 2 for e in evidence))

        pdf_path = Path(os.environ["EPLAN_V24_CONSTRUCTOR_SMOKE_DIR"], "LINE01-constructor.pdf")
        with pymupdf.open(pdf_path) as doc:
            self.assertEqual(len(doc), 6)
            pg = doc[5]
            hlines, blues = [], []
            for d in pg.get_drawings():
                r = d["rect"]
                col = d.get("color") or d.get("fill")
                if col is None:
                    continue
                red, green, blue = col[0], col[1], col[2]
                if r.width > 200 and r.height < 0.5 and 100 < r.x0 < 200 and r.x1 < 480 and red < 0.2 and green < 0.2 and blue < 0.2:
                    hlines.append(r)
                if blue > 0.5 and red < 0.3 and green < 0.3 and r.x0 < 480 and r.y0 > 30 and r.y1 < 540:
                    if not (r.width > 280 or r.height > 280):
                        blues.append(r)
            hlines = sorted({(round(r.x0, 2), round(r.y0, 2), round(r.x1, 2)) for r in hlines}, key=lambda t: t[1])
            ducts, used = [], set()
            for i in range(len(hlines)):
                if i in used:
                    continue
                for j in range(i + 1, len(hlines)):
                    if j in used:
                        continue
                    if abs(hlines[i][0] - hlines[j][0]) < 1.0 and abs(hlines[i][2] - hlines[j][2]) < 1.0:
                        if 4.0 <= hlines[j][1] - hlines[i][1] <= 10.0:
                            ducts.append(pymupdf.Rect(hlines[i][0], hlines[i][1], hlines[i][2], hlines[j][1]))
                            used.add(i)
                            used.add(j)
                            break
            self.assertEqual(len(ducts), 4)
            intersections = sum(
                1 for d in ducts for b in blues if not (d & b).is_empty and ((d & b).width > 0.1 or (d & b).height > 0.1)
            )
            self.assertEqual(intersections, 0)


if __name__ == "__main__":
    unittest.main()
