"""Read network auto-layout evidence from isolated EPLAN QA fixtures.

Set EPLAN_NATIVE_NETWORK_QA to a directory containing the generation JSON
reports for the reviewed three-link overlay, the embedded switch port,
and the intentionally oversized endpoint card.
"""

import json
import os
from pathlib import Path
import unittest


EVIDENCE = os.environ.get("EPLAN_NATIVE_NETWORK_QA")


@unittest.skipUnless(EVIDENCE, "Requires saved native network generation reports")
class NativeAutoNetworkTests(unittest.TestCase):
    def load_page(self, name, counter):
        report = json.loads((Path(EVIDENCE) / name).read_text(encoding="utf-8"))
        self.assertEqual(report["command"], "generate-pages")
        pages = report["result"]["generation"]["pages"]
        return next(page for page in pages if page["page"].endswith(f"/{counter}"))

    def check_generated(self, page, expected_links):
        self.assertEqual(page["state"], "generated", page)
        self.assertEqual(page["unresolvedItems"], [])
        self.assertEqual(page["nativeConnections"], expected_links)
        layout = page["layoutEvidence"]
        self.assertEqual(layout["mode"], "auto")
        self.assertEqual(layout["expectedConnections"], expected_links)
        self.assertEqual(len(layout["links"]), expected_links)
        self.assertGreater(layout["grid"], 0)
        bounds = layout["workingArea"]
        for link in layout["links"]:
            route = link["route"]
            self.assertEqual(route[0], link["nativeSwitchPin"])
            self.assertEqual(route[-1], link["nativeEndpointPin"])
            for point in route:
                self.assertGreaterEqual(point["x"], bounds["left"])
                self.assertLessEqual(point["x"], bounds["right"])
                self.assertGreaterEqual(point["y"], bounds["bottom"])
                self.assertLessEqual(point["y"], bounds["top"])
            for first, last in zip(route, route[1:]):
                self.assertTrue((first["x"] == last["x"]) ^ (first["y"] == last["y"]), route)
        return layout["links"]

    def test_overlay_uses_actual_ports_and_nonintersecting_lanes(self):
        page = self.load_page("network-auto-generation.json", 105)
        links = self.check_generated(page, 3)
        self.assertEqual({len(link["route"]) for link in links}, {2, 4})
        self.assertEqual({link["nativeEndpointPin"]["x"] > link["nativeSwitchPin"]["x"] for link in links},
                         {False, True})
        for index, link in enumerate(links):
            route = link["route"]
            for peer in links[index + 1:]:
                other = peer["route"]
                for first, last in zip(route, route[1:]):
                    for a, b in zip(other, other[1:]):
                        self.assertFalse(all(
                            max(min(first[axis], last[axis]), min(a[axis], b[axis])) <=
                            min(max(first[axis], last[axis]), max(a[axis], b[axis]))
                            for axis in ("x", "y")
                        ), (route, other))

    def test_embedded_native_rj45(self):
        page = self.load_page("network-auto-embedded-generation.json", 110)
        link, = self.check_generated(page, 1)
        self.assertEqual(link["switchPort"], "P1")
        self.assertEqual(len(link["route"]), 2)

    def test_oversized_card_refuses_staged_drawing(self):
        page = self.load_page("network-auto-no-fit-generation.json", 115)
        self.assertEqual(page["state"], "failed")
        self.assertEqual(page["nativeFunctions"], 0)
        self.assertEqual(page["nativeConnections"], 0)
        self.assertEqual(page["failedStage"], "auto-layout-networkPages")
        self.assertTrue(any("no clear corridor" in item for item in page["unresolvedItems"]))


if __name__ == "__main__":
    unittest.main()
