"""Offline R05 regressions. The optional compiled-rules test never starts EPLAN."""

import importlib.util
import io
import json
import os
from pathlib import Path
import shutil
from subprocess import CompletedProcess, run
from tempfile import TemporaryDirectory
import unittest
from contextlib import redirect_stdout
from unittest.mock import patch

from scripts import check_source_coverage as source
from scripts import qa_pdf_visual as pdf_qa
from scripts import release_gate as release


def write(path, value):
    path.write_text(json.dumps(value), encoding="utf-8")
    return path


def native_page(name, page_type="Circuit", *tags):
    return {"page": name, "type": page_type, "devices": [{"name": tag, "symbol": "M3"} for tag in tags]}


def wire(page, name, peer=None):
    return {"source": {"page": page, "name": name}, "target": {"page": peer or page, "name": name + "-feed"}}


def inspect(pages, connections):
    return {"result": {"pages": pages, "connections": connections}}


def block(ident, original, *targets, **fields):
    return {"id": ident, "sourcePage": original, "targetPages": list(targets), **fields}


def manifest(*blocks, source_pages=None):
    return {"schemaVersion": 1, "sourcePages": source_pages or list(dict.fromkeys(row["sourcePage"] for row in blocks)),
            "blocks": list(blocks)}


def findings(report):
    return {row["code"] for row in report["repairHints"]}


class SourceCoverageTests(unittest.TestCase):
    def test_native_circuit_overview_panel_and_approved_skip_pass(self):
        motor = "=CELL+C1-150M1"
        circuit = native_page("+C1/150", "Circuit", motor)
        overview = native_page("+C1/105", "Overview", "=CELL+C1-105S1")
        panel = native_page("+C1/800", "PanelLayout")
        panel["devices"] = [{"symbol": "PAN"}, {"symbol": "PANP", "name": motor, "articlePartNr": "TEST.MOTOR"}]
        inventory = manifest(
            block("A1", "old/3", "+C1/150", kind="driveAxis", requiredDeviceTags=[motor], pendingArticles=[motor]),
            block("overview", "old/5", "+C1/105"),
            block("mountingPanel", "old/8", "+C1/800"),
            block("cover", "old/1", skipped=True, skipReason="Legacy cover superseded"),
        )
        report = source.evaluate(inventory, inspect([circuit, overview, panel],
                                 [wire("+C1/150", motor), wire("+C1/105", "=CELL+C1-105S1")]))
        self.assertTrue(report["passed"], report)
        self.assertEqual((report["requiredBlocks"], report["coverageRatio"], report["skippedBlocks"]), (3, 1, 1))
        self.assertEqual(report["blocks"][2]["pages"][0]["connectionEvidence"], "schematicConnectionsOfPlacedDevices")
        self.assertEqual(report["blocks"][2]["pages"][0]["nativeConnectionCount"], 1)

    def test_structural_and_empty_graph_evidence_fails(self):
        inventory = manifest(block("graphics", "old/3", "+C1/11"),
                             block("missing", "old/4", "+C1/25"),
                             block("no-wire", "old/5", "+C1/86", unresolvedItems=["missingFunction"]),
                             source_pages=["old/3", "old/4", "old/5", "old/6"])
        readback = inspect([native_page("+C1/11", "Graphics", "DEVICE"),
                            native_page("+C1/86", "Circuit", "DEVICE")],
                           [{"source": {"page": "+C1/86", "name": "DEVICE"}, "target": None}])
        report = source.evaluate(inventory, readback)
        self.assertFalse(report["passed"])
        self.assertEqual(findings(report), {"unmappedSourcePage", "invalidNativePageType", "missingNativePage",
                                            "emptyNativeFunctionBlock", "unresolvedBlock"})

    def test_same_page_requires_distinct_devices_with_own_connection_evidence(self):
        tags = ["=CELL+C1-M1", "=CELL+C1-M2"]
        page = "+C1/150"
        inventory = manifest(*(block(f"axis-{i}", f"old/{i}", page, kind="driveAxis", requiredDeviceTags=[tag])
                               for i, tag in enumerate(tags)))
        report = source.evaluate(inventory, inspect([native_page(page, "Circuit", *tags)],
                                                    [wire(page, tag) for tag in tags]))
        self.assertTrue(report["passed"], report)
        report = source.evaluate(inventory, inspect([native_page(page, "Circuit", *tags)], [wire(page, tags[0])]))
        self.assertEqual(findings(report), {"disconnectedNativeBlock"})
        inventory["blocks"][1]["requiredDeviceTags"] = tags[:1]
        report = source.evaluate(inventory, inspect([native_page(page, "Circuit", *tags)], [wire(page, tags[0])]))
        self.assertEqual(findings(report), {"sharedPageWithoutBlockEvidence"})

    def test_cli_returns_two_and_writes_report_for_invalid_inventory(self):
        with TemporaryDirectory() as directory:
            root = Path(directory)
            input_path = write(root / "source-manifest.json", manifest(block("axis", "old/1", skipped=True)))
            readback = write(root / "inspect.json", inspect([], []))
            output = root / "coverage.json"
            self.assertEqual(source.main(["--source-manifest", str(input_path), "--inspect", str(readback),
                                          "--output", str(output)]), 2)
            self.assertEqual(findings(json.loads(output.read_text())), {"invalidCoverageEvidence"})


class R05ReleaseTests(unittest.TestCase):
    def setUp(self):
        scratch = TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.root = Path(scratch.name)
        self.project = self.root / "project.elk"
        self.launcher = self.root / "launcher.exe"
        self.workbook = self.root / "intake.xlsx"
        for path in (self.project, self.launcher, self.workbook):
            path.touch()
        self.project.with_suffix(".edb").mkdir()
        self.plan = write(self.root / "plan.json", {"schemaVersion": 1})
        self.check = write(self.root / "check.json", {"result": {"countsBySeverity": {"Error": 0, "Warning": 1}}})
        self.audit = {gate: [] for gate in release.NATIVE_SUBSTANCE_GATES}
        self.readback = inspect([native_page("+C1/150", "Circuit", "M1")], [wire("+C1/150", "M1")])
        self.readback["result"]["reportQuality"] = {"passed": True, "issues": [], "quantities": [{"page": "/910", "objectId": "18", "quantity": 3}]}
        self.native_status = 0
        self.calls = []

    def simulate_launcher(self, command, **kwargs):
        self.calls.append(command)
        if Path(command[0]).name.casefold() == self.launcher.name.casefold():
            verb, target = command[1], Path(command[3])
            if verb == "verify-panel-form":
                write(target, {"result": {"passed": True}})
            else:
                target.mkdir()
                if verb == "create-seed":
                    (target / self.project.name).touch()
                    database = target / self.project.with_suffix(".edb").name
                    database.mkdir()
                    (database / "IEC_symbol.slk").touch()
                    write(target / "seed-report.json", {"result": {}})
                elif verb == "verify-all":
                    passed = self.native_status == 0
                    write(target / "verify-all.json", {"result": {"passed": passed}})
                    write(target / "audit.json", {"result": {"passed": passed, "deliverables": {
                        "planChecked": True, "designReviewReady": passed, "fullReleaseReady": passed,
                        "designPdfPageIndexes": [1], "schematicPdfPageIndexes": [1],
                        **self.audit,
                    }}})
                    write(target / "inspect.json", self.readback)
                    (target / "project.pdf").touch()
                    return CompletedProcess(command, self.native_status, "", "")
                elif verb == "build-reports":
                    (target / "project.zw1").touch()
                    (target / "project.zw9").touch()
                    write(target / "build-reports.json", {"result": {"passed": True, "restoreVerified": True,
                                                                     "baseVerified": True}})
        else:
            output = Path(command[command.index("--output") + 1])
            write(output, {"passed": True, "jumpCheckSkipped": False,
                           "jumpCoverage": {"enabled": True, "passed": True, "covered": 1}})
        return CompletedProcess(command, 0, "", "")

    def execute(self, mode, inventory=None):
        output = self.root / f"output-{len(self.calls)}"
        flags = ["--project", str(self.project), "--plan", str(self.plan), "--launcher", str(self.launcher),
                 "--delivery-mode", mode, "--output-dir", str(output), "--eplan-check", str(self.check)]
        if mode == "full-release":
            flags += ["--workbook", str(self.workbook)]
        if inventory is not None:
            flags += ["--source-manifest", str(write(self.root / "source-manifest.json", inventory))]
        with patch.object(release.subprocess, "run", side_effect=self.simulate_launcher), redirect_stdout(io.StringIO()):
            code = release.main(flags)
        return code, json.loads((output / "release-gate.json").read_text(encoding="utf-8")), output

    def test_release_rejects_disconnected_safety_and_malformed_tags_even_with_successful_native_exit(self):
        self.audit["topologyFailures"] = [{"reason": "missingInterruptionPoints", "interruptionPoints": 0}]
        self.audit["safetyCircuitFailures"] = [{"page": "+C1/30", "reason": "missingConnectedSafetyChannels"}]
        self.audit["malformedDeviceTags"] = [{"deviceTag": "=CELL+-A8", "reason": "emptyLocationIdentifier"}]
        self.audit["missingPlannedCables"] = [{"deviceTag": "=CELL+C1-W1"}]
        self.audit["terminalRoleFailures"] = [{"deviceTag": "=CELL+C1-XAC"}]
        code, report, output = self.execute("design-review")
        self.assertEqual(code, 2, report)
        step = next(row for row in report["steps"] if row["step"] == "verify-design-review")
        for key in ("topologyFailures", "safetyCircuitFailures", "malformedDeviceTags",
                    "missingPlannedCables", "terminalRoleFailures"):
            self.assertEqual(step["evidence"][key], self.audit[key])
        self.assertFalse((output / "release.zip").exists())

    def test_r05_evidence_and_zero_native_errors_pass_both_modes(self):
        inventory = manifest(block("drive", "old/1", "+C1/150", requiredDeviceTags=["M1"], kind="driveAxis"))
        for mode in ("design-review", "full-release"):
            with self.subTest(mode=mode):
                code, report, output = self.execute(mode, inventory)
                self.assertEqual(code, 0, report)
                self.assertEqual(report["exitCode"], 0)
                self.assertTrue((output / "release.zip").is_file())
                self.assertTrue((output / "deliverables/source-coverage.json").is_file())
                self.assertTrue((output / "deliverables/eplan-check.json").is_file())
                visual = next(call for call in reversed(self.calls) if "--render-dir" in call)
                self.assertEqual(Path(visual[visual.index("--render-dir") + 1]).name, "png-review")

    def test_hand_drawn_panel_and_discrete_blackboxes_block_with_named_evidence(self):
        self.audit["fakeGraphicPanelOrLegend"] = [
            {"page": "+C1/800", "reason": "graphicPanelDevices", "panp": 0, "closedShapes": 4},
            {"page": "+C1/800", "reason": "graphicEquipmentLegend", "lines": 15, "freeTexts": 13},
            {"page": "+C1/800", "reason": "truncatedEquipmentLegend",
             "truncatedText": ["其余 33 件详见部件汇总报表"]},
        ]
        self.audit["blackboxStandardDeviceAbuse"] = [
            {"page": "+C1/150", "deviceTag": f"=CELL+C1-150{tag}", "symbol": "DC", "standardIecSymbols": 0}
            for tag in ("QF1", "M1", "YV1")
        ]
        code, report, output = self.execute("design-review")
        self.assertEqual((code, report["exitCode"]), (2, 2), report)
        native = next(row for row in report["steps"] if row["step"] == "verify-design-review")
        for gate in ("fakeGraphicPanelOrLegend", "blackboxStandardDeviceAbuse"):
            self.assertEqual(native["evidence"][gate], self.audit[gate])
        self.assertFalse(any(row["step"] == "pdf-visual" for row in report["steps"]))
        self.assertFalse((output / "release.zip").exists())

    def test_each_native_finding_independently_blocks_even_with_zero_launcher_status(self):
        for gate in self.audit:
            with self.subTest(gate=gate):
                self.audit[gate] = [{"repairHint": "Complete the native design."}]
                code, report, output = self.execute("design-review")
                self.assertEqual(code, 2, report)
                step = next(row for row in report["steps"] if row["step"] == "verify-design-review")
                self.assertEqual(step["exitCode"], 2)
                self.assertEqual(step["evidence"][gate], self.audit[gate])
                self.assertFalse((output / "release.zip").exists())
                self.audit[gate] = []

    def test_cli_requires_native_check_evidence(self):
        flags = ["--project", str(self.project), "--plan", str(self.plan), "--launcher", str(self.launcher),
                 "--delivery-mode", "design-review", "--output-dir", str(self.root / "out")]
        with patch("sys.stderr", new=io.StringIO()), self.assertRaises(SystemExit) as rejected:
            release.main(flags)
        self.assertEqual(rejected.exception.code, 2)

    def test_native_twelve_errors_alone_block_both_modes(self):
        write(self.check, {"countsBySeverity": {"Error": 12}, "messages": [{"text": "设备无主功能"}]})
        for mode in ("design-review", "full-release"):
            with self.subTest(mode=mode):
                code, report, output = self.execute(mode)
                self.assertEqual(code, 2, report)
                receipt = next(row for row in report["steps"] if row["step"] == "native-project-check")
                self.assertEqual(receipt["evidence"]["countsBySeverity"]["Error"], 12)
                self.assertFalse((output / "release.zip").exists())

    def test_missing_or_malformed_native_evidence_cannot_pass(self):
        for document in ({}, {"countsBySeverity": {"Error": False}}, {"countsBySeverity": {"Error": -1}},
                         {"countsBySeverity": {"Warning": 1}}, {"result": []}):
            with self.subTest(document=document):
                self.assertFalse(release.native_check_error_gate(write(self.check, document))["passed"])
        write(self.check, {"countsBySeverity": {"Error": 0}})
        del self.audit["graphicsPagesInCircuitRange"]
        code, report, _ = self.execute("design-review")
        self.assertEqual(code, 2, report)
        self.assertIn("Rebuild", report["error"])

    def test_legacy_shortcuts_fail_together_with_actionable_receipts(self):
        names = [f"+C1/{number}" for number in (11, 25, 86, 105, 210, 215, 220)]
        self.audit["graphicsPagesInCircuitRange"] = [{"page": name, "reason": "graphicsPage"} for name in names]
        self.audit["zeroConnectionTerminals"] = [
            {"device": {"page": "+C1/12", "name": f"-X1:{i}"}, "internalConnections": 0, "externalConnections": 0}
            for i in range(10)]
        devices = [f"=CELL+C1-D{i}" for i in range(8)]
        self.audit["panelCoverageFailures"] = [{"cabinet": "C1", "schematicCabinetDevices": devices,
            "placedPanelDevices": devices[:2], "missingPanelDevices": devices[2:], "coverageRatio": .25}]
        graphics = [native_page(name, "Graphics", "PLACEHOLDER") for name in names]
        self.readback["result"]["pages"].extend(graphics)
        self.native_status = 2
        write(self.check, {"countsBySeverity": {"Error": 12}})
        inventory = manifest(
            *(block(f"graphic-{i}", f"old/{i}", name) for i, name in enumerate(names)),
            *(block(f"drive-{i}", f"old/drive-{i}", "+C1/150", kind="driveAxis", requiredDeviceTags=[f"M{i}"])
              for i in range(1, 8)),
        )
        code, report, output = self.execute("full-release", inventory)
        self.assertEqual(code, 2, report)
        steps = {step["step"]: step for step in report["steps"]}
        audit = steps["verify-design-review"]["evidence"]
        self.assertEqual(len(audit["graphicsPagesInCircuitRange"]), 7)
        self.assertEqual(len(audit["zeroConnectionTerminals"]), 10)
        self.assertEqual(len(audit["panelCoverageFailures"][0]["placedPanelDevices"]), 2)
        self.assertEqual(steps["native-project-check"]["evidence"]["countsBySeverity"]["Error"], 12)
        coverage = steps["source-coverage"]["evidence"]
        self.assertEqual(steps["source-coverage"]["exitCode"], 2)
        missing = [row["blockId"] for row in coverage["repairHints"] if row["code"] == "missingNativeBlockDevice"]
        self.assertEqual(missing, [f"drive-{i}" for i in range(2, 8)])
        self.assertFalse((output / "release.zip").exists())


@unittest.skipUnless(importlib.util.find_spec("pymupdf"), "PyMuPDF is optional")
class NativePdfSubstanceTests(unittest.TestCase):
    def test_native_scope_blocks_centered_toy_and_keeps_graphics_out_of_jump_denominator(self):
        import pymupdf as pdf

        with TemporaryDirectory() as directory, pdf.open() as document:
            root = Path(directory)
            circuit = document.new_page(width=842, height=595)
            document.new_page(width=842, height=595)
            circuit = document[0]
            reference = document[1]
            reference.insert_text((403, 300), "Graphic")
            circuit.draw_rect(pdf.Rect(20, 20, 822, 575), width=.5)
            for x in (406, 421, 436):
                circuit.draw_circle((x, 304), 4, width=.5)
            circuit.draw_line((395, 293), (447, 293), width=.5)
            circuit.insert_text((403, 286), "Drive 1", fontsize=10)
            widget = pdf.Widget()
            widget.field_name = "Reference"
            widget.field_type = pdf.PDF_WIDGET_TYPE_BUTTON
            widget.rect = pdf.Rect(390, 320, 430, 337)
            circuit.add_widget(widget)
            document.xref_set_key(next(circuit.widgets()).xref, "A",
                                  f"<< /S /GoTo /D [{reference.xref} 0 R /Fit] >>")
            filename = root / "check.pdf"
            document.save(filename)
            audit = write(root / "audit.json", {"result": {"deliverables": {"designPages": [
                {"type": "Circuit", "pdfPageIndex": 1}, {"type": "Graphics", "pdfPageIndex": 2}],
                "schematicPdfPageIndexes": [1]}}})
            report_path = root / "visual.json"
            flags = [str(filename), "--native-audit", str(audit), "--jump-pages", "1,2", "--output", str(report_path)]
            self.assertEqual(pdf_qa.main(flags), 2)
            report = json.loads(report_path.read_text(encoding="utf-8"))
            self.assertEqual([row["page"] for row in report["hollowSchematicPages"]], [1])
            self.assertIn("lowContentCoverage", report["hollowSchematicPages"][0]["reasons"])
            self.assertTrue(report["jumpCoverage"]["passed"])
            self.assertEqual(report["jumpCoverage"]["eligiblePages"], [1])
            overrides = write(root / "overrides.json", {"qa": {"visual": {"minContentCoverageRatio": .005}}})
            self.assertEqual(pdf_qa.main([*flags, "--overrides", str(overrides)]), 0)
            for y in (175, 420):
                circuit.draw_rect(pdf.Rect(225, y - 10, 250, y + 10), width=.5)
                circuit.draw_line((250, y), (592, y), width=.5)
                circuit.draw_rect(pdf.Rect(592, y - 10, 617, y + 10), width=.5)
            complete = root / "complete.pdf"
            document.save(complete)
            self.assertEqual(pdf_qa.main([str(complete), *flags[1:]]), 0)


@unittest.skipUnless(os.environ.get("EPLAN_R05_OFFLINE_RUNTIME"), "Set the offline-compiled runtime DLL path")
class CompiledNativeR05RulesTests(unittest.TestCase):
    def test_native_compiled_decisions(self):
        runtime = Path(os.environ["EPLAN_R05_OFFLINE_RUNTIME"]).resolve(strict=True)
        powershell = shutil.which("pwsh") or shutil.which("powershell")
        self.assertIsNotNone(powershell)
        script = r"""
$ErrorActionPreference = 'Stop'
$r05 = [Reflection.Assembly]::LoadFrom($env:EPLAN_R05_OFFLINE_RUNTIME).GetType('EplanEngineering.Runtime.R05GateRules', $true)
$flags = [Reflection.BindingFlags]'NonPublic,Static'
$page = $r05.GetMethod('CircuitPageFailure', $flags)
$terminal = $r05.GetMethod('HasZeroTerminalConnections', $flags)
$panel = $r05.GetMethod('MeasurePanelDeviceCoverage', $flags)
$fake = $r05.GetMethod('FakePanelReasons', $flags)
$truncated = $r05.GetMethod('IsTruncatedPanelText', $flags)
$blackbox = $r05.GetMethod('BlackboxFailure', $flags)
$panelLabel = $r05.GetMethod('IsPanelDeviceLabel', $flags)
$iecFn = $r05.GetMethod('IsElectricalIecFunction', $flags)
$cabMain = $r05.GetMethod('IsCabinetPowerMain', $flags)
$fieldLoc = $r05.GetMethod('IsFieldLocation', $flags)
$netPin = $r05.GetMethod('IsNetworkProtocolPin', $flags)
$doorPage = $r05.GetMethod('IsDoorPanelPage', $flags)
$knownMod = $r05.GetMethod('HasKnownModuleInterface', $flags)
$numbers = @(11, 25, 86, 105, 210, 215, 220)
$devices = @(1..11 | ForEach-Object {"-D$_"})
$placed = @("-D1", "-D2", "-d2", "-Other")
[ordered]@{
    graphics = @($numbers | Where-Object { $page.Invoke($null, @([int]$_, "Graphics", $true)) -eq "graphicsPage" })
    exclusions = @(@(1, 9, 800, 805) | Where-Object { $null -eq $page.Invoke($null, @([int]$_, "Graphics", $false)) })
    emptyCircuit = $page.Invoke($null, @(799, "Circuit", $false))
    validOverview = $page.Invoke($null, @(105, "Overview", $true))
    disconnected = @(1..10 | Where-Object { $terminal.Invoke($null, @($false, 0, 0)) })
    spare = $terminal.Invoke($null, @($true, 0, 0))
    singleSide = $terminal.Invoke($null, @($false, 1, 0))
    hollowPanel = $panel.Invoke($null, @("C1", [string[]]$devices, [string[]]$placed, [double].90))
    thresholdExceededWithMissing = $panel.Invoke($null, @("C1", [string[]]$devices, [string[]]$devices[0..9], [double].90))
    completePanel = $panel.Invoke($null, @("C1", [string[]]$devices, [string[]]$devices, [double].90))
    adjustedTwoDevicePanel = $panel.Invoke($null, @("C2", [string[]]@("-D1", "-D2"), [string[]]@("-d1"), [double].50))
    fakePanel = $fake.Invoke($null, @(0, $false, 4, 15, 13, $true))
    realPanel = $fake.Invoke($null, @(1, $true, 10, 20, 17, $false))
    nearThreshold = $fake.Invoke($null, @(0, $false, 3, 14, 12, $false))
    truncated = @(@('其余 33 件详见部件汇总报表', '省略 3 件', 'remaining 5 items see BOM', 'truncated', 'All items listed') |
        ForEach-Object { $truncated.Invoke($null, @( [string]$_ )) })
    discrete = @(@('QF1','M1','YV1','KM1','SB1','HL1','SQ1') |
        ForEach-Object { $blackbox.Invoke($null, @("=DEMO+C1-150$_", 0)) })
    legal = @(@('PS1','SD1','UF1','VFD1','PLC1','PLC_1','IM1','SW1','GW1','HMI1','KAS1','RB1','XP1',
                'QA1','QB1','KF1','KH1','PF1','PG1','TA1','TC1','FA1','FB1','ENC1','YB1',
                'DI1','DO1','AI1','AO1','FDI1','FDO1','SSR1','FR1','HA1','FJ1','JR1','WK1',
                'EL1','PA1','PV1','PM1','CPU1','PSU1','UPS1','DRV1','SRV1','SV_X1','VI1','VM1','LC1','CAM1','BCR1','U1') |
        Where-Object { $null -ne $blackbox.Invoke($null, @("=DEMO+C1-150$_", 0)) })
    ksrKnownModule = $knownMod.Invoke($null, @("=DEMO+C1-600KSR1", 4))
    mixedPage = $blackbox.Invoke($null, @("=DEMO+C1-150M1", 5))
    unknownOnlyPage = $blackbox.Invoke($null, @("=DEMO+C1-150DEVICE1", 0))
    specLabelsIgnored = @(@('24V','380V','40x60','40×60','IP54','M6','CAT6','CAT6A','C16','D6','230V','50Hz') |
        Where-Object { $panelLabel.Invoke($null, @( [string]$_ )) })
    realDeviceLabelsCaught = @(@('QF1','QS1 / QF1','QF1 C16 230V','A5 · 待核') |
        Where-Object { -not $panelLabel.Invoke($null, @( [string]$_ )) })
    iecLibrariesAccepted = @(@('IEC_symbol','GB_symbol','NFPA_symbol','GOST_symbol','IEC_single_symbol','ESS_fluid','CUSTOM_CORP_LIB') |
        Where-Object { -not $iecFn.Invoke($null, @([string]$_, 'CircuitBreaker', 'QF1', $true)) })
    iecSpecialRejected = $iecFn.Invoke($null, @('SPECIAL', 'CircuitBreaker', 'QF1', $true))
    cabinetsRecognized = @(@('MCC1','A1','CAB1','JB01','PCC1','PLC1','E01') |
        Where-Object { -not $cabMain.Invoke($null, @("=P+$_-QF1", [string]$_, "C01")) -or $fieldLoc.Invoke($null, @([string]$_)) })
    fieldsRecognized = @(@('f01','FLD01','FIELD','MACH1','ST01','LINE1') |
        Where-Object { $cabMain.Invoke($null, @("=P+$_-QF1", [string]$_, [string]$_)) -or -not $fieldLoc.Invoke($null, @([string]$_)) })
    netPinsAccepted = @(@('MODBUS','CC-LINK','SERCOS','IO-LINK','X1P1','X2 P1','CN3') |
        Where-Object { -not $netPin.Invoke($null, @([string]$_)) })
    doorPages = @(
        $doorPage.Invoke($null, @(805, '=P+c01/805', '')),
        $doorPage.Invoke($null, @(810, '=P+c01/810', '柜门正面布置与开孔图')),
        $doorPage.Invoke($null, @(812, '=P+c01/812', 'Cabinet Door Layout')),
        $doorPage.Invoke($null, @(802, '=P+c01_DOOR/802', 'Layout')),
        $doorPage.Invoke($null, @(800, '=P+c01/800', '主控制柜安装板布局'))
    )
} | ConvertTo-Json -Depth 4 -Compress
"""
        result = run([powershell, "-NoProfile", "-NonInteractive", "-Command", script],
                     env={**os.environ, "EPLAN_R05_OFFLINE_RUNTIME": str(runtime)}, timeout=30,
                     capture_output=True, encoding="utf-8", check=False)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        report = json.loads(result.stdout)
        self.assertEqual(len(report["graphics"]), 7)
        self.assertEqual(report["exclusions"], [1, 9, 800, 805])
        self.assertEqual(report["emptyCircuit"], "noNativeElectricalContent")
        self.assertIsNone(report["validOverview"])
        self.assertEqual(len(report["disconnected"]), 10)
        self.assertFalse(report["spare"])
        self.assertFalse(report["singleSide"])
        self.assertAlmostEqual(report["hollowPanel"]["coverageRatio"], 2 / 11)
        self.assertEqual(len(report["hollowPanel"]["missingPanelDevices"]), 9)
        self.assertTrue(report["hollowPanel"]["failed"])
        self.assertGreater(report["thresholdExceededWithMissing"]["coverageRatio"], .90)
        self.assertTrue(report["thresholdExceededWithMissing"]["failed"])
        self.assertFalse(report["completePanel"]["failed"])
        self.assertFalse(report["adjustedTwoDevicePanel"]["failed"])
        self.assertEqual(report["fakePanel"], ["graphicPanelDevices", "graphicEquipmentLegend",
                                               "truncatedEquipmentLegend"])
        self.assertEqual(report["realPanel"], [])
        self.assertEqual(report["nearThreshold"], [])
        self.assertEqual(report["truncated"], [True, True, True, True, False])
        self.assertEqual(report["discrete"], ["standardDeviceOnBlackboxOnlyPage"] * 7)
        self.assertEqual(report["legal"], [])
        self.assertTrue(report["ksrKnownModule"])
        self.assertEqual(report["mixedPage"], "standardDeviceInBlackbox")
        self.assertEqual(report["unknownOnlyPage"], "unclassifiedBlackboxOnlyPage")
        self.assertEqual(report["specLabelsIgnored"], [])
        self.assertEqual(report["realDeviceLabelsCaught"], [])
        self.assertEqual(report["iecLibrariesAccepted"], [])
        self.assertFalse(report["iecSpecialRejected"])
        self.assertEqual(report["cabinetsRecognized"], [])
        self.assertEqual(report["fieldsRecognized"], [])
        self.assertEqual(report["netPinsAccepted"], [])
        self.assertEqual(report["doorPages"], [True, True, True, True, False])
