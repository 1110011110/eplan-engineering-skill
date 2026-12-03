"""Rebuild fake panel rectangles from the same four native segment endpoints as the audit."""

import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1] / "runtime/eplan-api-kit"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"


@unittest.skipUnless(CSC.is_file(), "Windows C# compiler is required for the native geometry rules")
class PanelLineTests(unittest.TestCase):
    def test_mixed_panel_and_real_layout_features(self):
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory)
            source, exe = folder / "Cases.cs", folder / "Cases.exe"
            source.write_text(CASES, encoding="utf-8")
            subprocess.run([str(CSC), "/nologo", "/codepage:65001", "/langversion:5", f"/out:{exe}",
                            str(ROOT / "PanelLineRectangles.cs"), str(ROOT / "R05GateRules.cs"), str(source)],
                           check=True, capture_output=True)
            run = subprocess.run([str(exe)], capture_output=True, text=True, timeout=20)
            self.assertEqual(run.returncode, 0, run.stdout + run.stderr)


CASES = r"""
using System;
using System.Linq;
using System.Collections.Generic;
using EplanEngineering.Runtime;
using Segment = System.Tuple<double, double, double, double>;

class Cases {
    static Segment[] Box(double x, double y, double x1, double y1) {
        return new[] { Tuple.Create(x1, y, x, y), Tuple.Create(x1, y1, x1, y),
                       Tuple.Create(x, y1, x1, y1), Tuple.Create(x, y, x, y1) };
    }
    static void Main() {
        var board = new PanelShapeBounds(0, 0, 650, 850);
        var outlines = new[] { Box(20, 30, 80, 90), Box(120, 30, 180, 90),
            Box(0, 0, 650, 850), Box(10, 300, 640, 320), Box(240, 400, 420, 500) };
        var boardLines = new List<Segment>();
        // Interleave devices and repeated strokes. Direction and creation order are irrelevant.
        for (int side = 0; side < 4; side++)
            foreach (var box in outlines) boardLines.Add(box[side]);
        boardLines.Add(outlines[1][1]);
        boardLines.AddRange(Box(250, 35, 290, 90).Take(3));
        boardLines.Add(Tuple.Create(250d, 35d, 290d, 90d));
        // Nearby rail lines and a third border do not close the open device box.
        for (int i = 0; i < 3000; i++) boardLines.Add(Tuple.Create(1000d, 1d+i, 1150d, 1d+i));
        var boxes = PanelLineRectangles.Find(boardLines).ToArray();
        if (boxes.Length != outlines.Length) throw new Exception("open box, duplicate or rail counted");
        var labels = new[] { Tuple.Create("QS1 / QF1 / G1", 30d, 55d), Tuple.Create("A5 · 规格待核", 130d, 55d),
            Tuple.Create("DIN rail 1", 15d, 311d), Tuple.Create("I/O 扩展预留", 255d, 460d),
            Tuple.Create("QF9", 265d, 58d), Tuple.Create("4", 60d, 311d) };
        var suspicious = R05GateRules.HandDrawnLabels(boxes, new[] { board }, labels);
        var findings = R05GateRules.FakePanelReasons(6, true, 0, boardLines.Count, labels.Length, false)
            .Concat(R05GateRules.LabelledPanelReasons(suspicious.Length)).ToArray();
        if (suspicious.Length != 2 || !findings.SequenceEqual(new[] { "handDrawnPanelDevices" }))
            throw new Exception("mixed outlined panel did not fail exactly once");
        var features = R05GateRules.HandDrawnLabels(boxes, new[] { board }, labels.Skip(2));
        if (features.Length != 0) throw new Exception("legitimate infrastructure flagged");
    }
}
"""
