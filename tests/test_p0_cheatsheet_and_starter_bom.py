"""Offline contract tests for symbol geometry evidence and provisional part selection."""

import json
import math
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
CATALOG = ROOT / "catalog"
DSL = ROOT / "runtime" / "eplan-api-kit" / "EplanSchematicDsl.cs"
QUERY = ROOT / "scripts" / "query_catalog.py"


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


class SymbolCheatsheetTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.sheet = read_json(CATALOG / "symbol-pin-cheatsheet.json")
        cls.rows = {(row["library"], row["symbol"]): row for row in cls.sheet["symbols"]}
        cls.dsl = DSL.read_text(encoding="utf-8-sig")

    def test_required_symbols_fields_and_evidence(self):
        required = {
            "IEC_symbol": "FA1 FA2 FA3 K S O M3_1 Y1 SSD SOD SONOT2 H SSLR SOLR X2_NB X2_PE",
            "SPECIAL": "TDEF DC DCP PLCCP NWB1CPPO BP BPIN CO TLRU TLRO TOUR TOUL CDPNG CABDL SC COST TST TS",
        }
        self.assertEqual(self.sheet["schemaVersion"], 1)
        self.assertEqual(len(self.rows), len(self.sheet["symbols"]))
        for library, names in required.items():
            self.assertLessEqual({(library, name) for name in names.split()}, self.rows.keys())
        for key, row in self.rows.items():
            with self.subTest(key=key):
                self.assertIn("dslHelper", row)
                self.assertTrue(row["role"] and row["pitfalls"] and row["evidence"])
                self.assertIsInstance(row["defaultPins"], list)
                self.assertTrue(all(isinstance(pin, str) and pin for pin in row["defaultPins"]))
                count = row["pinCount"]
                self.assertTrue(count is None or (type(count) is int and count >= len(row["defaultPins"])))
                for evidence in row["evidence"]:
                    source = ROOT / evidence["path"]
                    self.assertTrue(source.is_relative_to(ROOT) and source.is_file(), evidence)
                    self.assertTrue(evidence["anchor"])
                    self.assertIn(evidence["anchor"], source.read_text(encoding="utf-8-sig"), evidence)

    def test_pin_designations_and_default_variant_match_dsl(self):
        cases = {
            "AddMotor3Phase": {"M3_1": ["U", "V", "W", "PE"]},
            "AddSolenoidValve": {"Y1": ["1", "2"]},
            "AddCoil": {"K": ["A1", "A2"]},
            "AddContactNO": {"S": ["13", "14"]}, "AddContactNC": {"O": ["21", "22"]},
            "AddPushButton": {"SSD": ["13", "14"], "SOD": ["21", "22"]},
            "AddEmergencyStop": {"SONOT2": ["11", "12"]}, "AddPilotLamp": {"H": ["X1", "X2"]},
            "AddSensor3Wire": {"SSLR": ["1", "4", "3"], "SOLR": ["1", "4", "3"]},
            "AddBreaker": {f"FA{p}": [str(n) for n in range(1, 2 * p + 1)] for p in (1, 2, 3)},
        }
        for helper, symbols in cases.items():
            start = self.dsl.index(f"public static Function {helper}(")
            method = self.dsl[start:self.dsl.index("\n        }", start)]
            default_variant = int(re.search(r"\bint variant = (\d+)", method).group(1))
            for name, pins in symbols.items():
                with self.subTest(name=name):
                    row = self.rows["IEC_symbol", name]
                    self.assertEqual(row["dslHelper"], helper)
                    self.assertIn(default_variant, {v["variant"] for v in row["recommendedVariants"]})
                    self.assertEqual(row["defaultPins"], pins)
                    self.assertEqual(row["pinCount"], len(pins))
                    if helper == "AddBreaker":
                        self.assertIn('string symbol = "FA" + poles.', method)
                        self.assertIn("Enumerable.Range(1, 2 * poles)", method)
                    else:
                        self.assertIn(f'"{name}"', method)
                        self.assertIn(", ".join(json.dumps(pin) for pin in pins), method)

    def test_topology_variant_mappings(self):
        calls = re.findall(
            r'public static InterruptionPoint (AddInterruption\w+)\([^)]*\)\s*'
            r'\{ return AddInterruption\(page, name, origin, "(\w+)", (\d+),', self.dsl)
        self.assertEqual(len(calls), 4)
        for helper, name, variant in calls:
            row = self.rows["SPECIAL", name]
            by_number = {v["variant"]: v for v in row["recommendedVariants"]}
            entry = by_number[int(variant)]
            self.assertEqual(entry.get("dslHelper", row["dslHelper"]), helper)
            arrow = helper.removeprefix("AddInterruption")
            opposite = {"Left": "Right", "Right": "Left", "Up": "Down", "Down": "Up"}
            self.assertEqual(row["pinDirections"][variant], [opposite[arrow]])
            self.assertEqual(row["directionOrder"], "nativeIndex")
        self.assertEqual(self.rows["SPECIAL", "DCP"]["pinDirections"]["2"], ["Down"])
        network = self.rows["SPECIAL", "NWB1CPPO"]
        self.assertEqual(network["pinDirections"], {"0": ["Up"], "1": ["Left"], "2": ["Down"], "3": ["Right"]})
        self.assertEqual(network["directionOrder"], "nativeIndex")
        self.assertEqual(self.rows["SPECIAL", "CO"]["directionOrder"], "openSides")
        expected = {"CO": {0, 1, 2, 3}, "COST": {0, 2, 4, 6}, "TST": {0, 2}, "TS": {0, 2}}
        for name, variants in expected.items():
            self.assertLessEqual(variants, {v["variant"] for v in self.rows["SPECIAL", name]["recommendedVariants"]})

    def test_tee_stems_match_native_witness(self):
        calls = re.findall(r'case TeeStem\.(\w+): return AddTee\(page, origin, "(\w+)", (\d+)\);', self.dsl)
        expected = {
            "Up":    ("TLRO", ["Up", "Left", "Right"], 2),
            "Down":  ("TLRU", ["Down", "Left", "Right"], 2),
            "Left":  ("TOUL", ["Down", "Up", "Left"], -2),
            "Right": ("TOUR", ["Down", "Up", "Right"], 2),
        }
        self.assertCountEqual(calls, [(stem, name, "0") for stem, (name, _, _) in expected.items()])
        for name, directions, last_x in expected.values():
            with self.subTest(symbol=name):
                row = self.rows["SPECIAL", name]
                variant, = row["recommendedVariants"]
                self.assertEqual(variant["variant"], 0)
                self.assertEqual((row["pinCount"], row["directionOrder"]), (3, "nativeIndex"))
                self.assertEqual(row["pinDirections"], {"0": directions})
                self.assertEqual(row["pinOffsetsMm"], {"0": [[0, 0], [0, 0], [last_x, 0]]})
                checked = variant["nativeCheck"]
                self.assertEqual(checked["eplanVersion"], "2027.0.3.27481")
                edges = {frozenset(pair) for pair in checked["connectedSidePairs"]}
                self.assertEqual(len(edges), 2)
                self.assertTrue(all(len(edge) == 2 for edge in edges))
                self.assertEqual(set.union(set(), *edges), set(directions))
                self.assertEqual(set(expected) - set(directions), {checked["unconnectedSide"]})

    def test_geometry_requires_variant_specific_probe(self):
        for (library, name), row in self.rows.items():
            with self.subTest(library=library, symbol=name):
                variants = row["recommendedVariants"]
                self.assertTrue(variants)
                ids = [v["variant"] for v in variants]
                self.assertEqual(len(ids), len(set(ids)))
                self.assertIn("pinDirections", row)
                if row["pinOffsetsMm"] is not None:
                    self.assertEqual(set(row["pinOffsetsMm"]), {
                        str(v["variant"]) for v in variants if v.get("nativeCheck")})
                    self.assertEqual(row["directionOrder"], "nativeIndex")
                self.assertIs(row["probeRequired"], True)
                self.assertIn(row["probeCommand"], [v["probeCommand"] for v in variants])
                for variant in variants:
                    number = variant["variant"]
                    self.assertIs(type(number), int)
                    self.assertIn(number, range(8))
                    self.assertTrue(variant["use"].strip())
                    self.assertIsNone(variant.get("pinOffsetsMm"))
                    command = variant["probeCommand"].split()
                    self.assertEqual(command[:2], ["EplanApiLauncher.exe", "probe-geometry"])
                    self.assertTrue(command[2].endswith(".elk") and command[3].endswith(".json"))
                    self.assertEqual(command[4:], ["--library", library, "--symbol", name, "--variant", str(number)])


class StarterBomTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bom = read_json(CATALOG / "starter-bom.json")
        cls.parts = {f"{p['brand']}.{p['orderNumber']}": p
                     for p in read_json(CATALOG / "verified-parts.json")["parts"]}

    def test_each_candidate_is_exact_dimensioned_and_pending(self):
        self.assertEqual(self.bom["schemaVersion"], 1)
        seen = set()
        for item in self.bom["items"]:
            with self.subTest(role=item["role"], catalogKey=item["catalogKey"]):
                identity = (item["role"], item["catalogKey"])
                self.assertNotIn(identity, seen)
                seen.add(identity)
                part = self.parts[item["catalogKey"]]
                self.assertEqual((item["brand"], item["orderNumber"]), (part["brand"], part["orderNumber"]))
                self.assertIs(part["exact"], True)
                dims = part["dimensionsMm"]
                self.assertEqual(dims.keys(), {"width", "height", "depth"})
                for value in dims.values():
                    self.assertTrue(type(value) in (float, int) and math.isfinite(value) and value > 0)
                self.assertTrue(part["macroProfile"]["category"])
                self.assertEqual(item["defaultStatus"], "待核（公版初选）")
                self.assertTrue(item["selectionCondition"].strip() and item["replaceNote"].strip())
                if "breaker" in item["role"]:
                    self.assertNotIn("disconnector", part["name"])
                    self.assertIn(item["role"][-2:].upper(), part["name"])

    def test_candidate_roles_and_power_levels(self):
        roles = {item["role"] for item in self.bom["items"]}
        self.assertLessEqual(set("""
            main-breaker-3p branch-breaker-3p branch-breaker-2p branch-breaker-1p power-supply-24v
            safety-relay interface-relay service-socket distribution-block-4p protective-earth-bar
            plc-cpu remote-io-coupler digital-input-module digital-io-module ethernet-switch protocol-gateway
            hmi vfd servo-drive feed-through-terminal pe-terminal
        """.split()), roles)
        sizes = {r["orderNumber"] for r in self.bom["items"] if r["role"] == "power-supply-24v"}
        self.assertLessEqual({f"NDR-{watts}-24" for watts in (75, 120, 240, 480)}, sizes)

    def test_reference_cables_match_drawing_rules(self):
        rules = read_json(ROOT / "rules" / "default-drawing-rules.json")["cableDefaults"]
        expected = {
            "cable-power-flexible": rules["dragChainPowerCandidate"],
            "cable-power-fixed": rules["fixedPowerCandidate"],
            "cable-control-shielded": rules["shieldedControlCandidate"],
            "cable-network-shielded": rules["flexibleNetwork"]["cableType"],
        }
        references = {r["role"]: r for r in self.bom["cableReferences"]}
        for role, spec in expected.items():
            with self.subTest(role=role):
                ref = references[role]
                self.assertEqual(ref["specification"], spec)
                source, pointer = ref["source"].split("#")
                value = read_json(ROOT / source)
                for field in pointer.removeprefix("/").split("/"):
                    value = value[field]
                self.assertEqual(value, spec)
                self.assertTrue(ref["selectionCondition"].strip() and ref["replaceNote"].strip())
                self.assertNotIn("catalogKey", ref)
                self.assertNotIn("orderNumber", ref)
                self.assertEqual(ref["defaultStatus"], "待核（公版初选）")


class CatalogCliTests(unittest.TestCase):
    def run_query(self, *args, cwd=ROOT, expected_code=0):
        proc = subprocess.run([sys.executable, "-B", str(QUERY), *args], cwd=cwd, capture_output=True,
                              encoding="utf-8", timeout=15)
        self.assertEqual(proc.returncode, expected_code, proc.stderr)
        if expected_code == 0:
            return json.loads(proc.stdout)

    def test_symbol_query_filters(self):
        sheet = read_json(CATALOG / "symbol-pin-cheatsheet.json")
        self.assertEqual(self.run_query("--symbol-cheatsheet")["symbols"], sheet["symbols"])
        opts = ("--symbol-cheatsheet", "--library", "iec_SYMBOL")
        self.assertEqual(self.run_query(*opts)["symbols"], [r for r in sheet["symbols"] if r["library"] == "IEC_symbol"])
        self.assertEqual([r["symbol"] for r in self.run_query(*opts, "--symbol", "fa1")["symbols"]], ["FA1"])
        self.assertEqual(self.run_query("--symbol-cheatsheet", "--library", "SPECIAL", "--symbol", "FA1")["symbols"], [])
        socket = self.run_query(*opts, "--symbol", "xu")
        self.assertEqual(socket["symbols"], [])
        self.assertEqual([r["symbols"] for r in socket["unresolvedMentions"]], [["XU"]])
        self.assertEqual(self.run_query("--symbol-cheatsheet", "--symbol", "unused-name")["unresolvedMentions"], [])

    def test_starter_query_returns_public_part_and_filters_references(self):
        bom = read_json(CATALOG / "starter-bom.json")
        parts = {f"{p['brand']}.{p['orderNumber']}": p for p in read_json(CATALOG / "verified-parts.json")["parts"]}
        data = self.run_query("--starter-bom")
        self.assertEqual(data["items"], [{**r, "verifiedPart": parts[r["catalogKey"]]} for r in bom["items"]])
        self.assertEqual(data["cableReferences"], bom["cableReferences"])
        for role in ("plc-cpu", "cable-power-fixed", "unknown-role"):
            filtered = self.run_query("--starter-bom", "--role", role.upper())
            for key in ("items", "cableReferences"):
                self.assertEqual(filtered[key], [r for r in data[key] if r["role"] == role])

    def test_starter_queries_ignore_project_override_and_keep_legacy_lookup(self):
        part = {"brand": "MW", "orderNumber": "NDR-120-24", "dimensionsMm": {"width": 999}}
        with tempfile.TemporaryDirectory(dir=ROOT) as temp:
            (Path(temp) / "project-parts.local.json").write_text(
                json.dumps({"schemaVersion": 1, "parts": [part]}), encoding="utf-8")
            legacy, = self.run_query("--brand", "Mean Well", "--model", "ndr-120-24", cwd=temp)["parts"]
            self.assertEqual(legacy["dimensionsMm"]["width"], 999)
            compact, = self.run_query("--l", "--model", "ndr-120-24", cwd=temp)["parts"]
            self.assertNotIn("dimensionsMm", compact)
            rows = self.run_query("--starter-bom", "--role", "power-supply-24v", cwd=temp)["items"]
            public, = [r["verifiedPart"] for r in rows if r["orderNumber"] == part["orderNumber"]]
            self.assertEqual(public["dimensionsMm"]["width"], 40)

    def test_conflicting_modes_and_filters_fail(self):
        for args in (("--symbol-cheatsheet", "--starter-bom"), ("--starter-bom", "--symbol", "FA1"),
                     ("--symbol-cheatsheet", "--role", "plc-cpu"), ("--starter-bom", "--list"),
                     ("--role", "plc-cpu")):
            with self.subTest(args=args):
                self.run_query(*args, expected_code=2)


if __name__ == "__main__":
    unittest.main()
