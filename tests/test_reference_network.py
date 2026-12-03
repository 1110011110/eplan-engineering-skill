import ipaddress
import json
from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parents[1]


class ReferenceNetwork(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        spec = json.loads((ROOT / "templates/project-spec.r05-reference.json").read_text("utf-8"))
        cls.device = {row["id"]: row for row in spec["devices"]}
        cls.schedule, cls.switch = spec["networkPages"]
        cls.recipe = json.loads((ROOT / "examples/r05-reference/xb008-schematic.json").read_text("utf-8"))

    def test_eight_ethernet_cords_match_the_physical_endpoints_and_schedule(self):
        links = self.switch["links"]
        addresses = {(row["deviceId"], row["interface"]): row for row in self.schedule["ipTable"]}
        self.assertEqual([link["sourcePort"] for link in links], [f"P{i}" for i in range(1, 9)])
        self.assertEqual(len({link["targetDeviceId"] for link in links}), 8)
        self.assertEqual(len({link["cableTag"] for link in links}), 8)
        access_subnet = ipaddress.ip_network("192.0.2.0/25")
        for link in links:
            peer = addresses[link["targetDeviceId"], link["targetPort"]]
            self.assertEqual(peer["address"], link["targetIp"])
            self.assertIn(ipaddress.ip_address(peer["address"]), access_subnet)
            self.assertEqual(peer["detailPage"], link["targetCard"]["detailPage"])
            self.assertEqual((link["partNumber"], link["lengthMeters"], link["wireCount"]),
                             ("SIE.6XV1870-4BH30", 3, 8))
            self.assertTrue(self.device[link["targetDeviceId"]]["orderNumber"])
        self.assertEqual(len({link["targetIp"] for link in links}), 8)
        bridge, = self.schedule["links"]
        service_subnet = ipaddress.ip_network("192.0.2.128/30")
        for end in ("source", "target"):
            self.assertEqual(bridge[end + "Port"], "X2 P1")
            self.assertIn(ipaddress.ip_address(bridge[end + "Ip"]), service_subnet)
        self.assertFalse(access_subnet.overlaps(service_subnet))

    def test_switch_anchors_face_real_cards_and_separate_the_power_feeds(self):
        macro = self.switch["placements"][0]
        self.assertEqual((self.recipe["representation"], self.recipe["portCount"], macro["macroVariant"]),
                         ("schematic", 8, self.recipe["variant"]))
        self.assertEqual(self.recipe["earthTerminalLabel"], "FE")
        self.assertEqual(self.recipe["powerConnectorLabel"], "24 V DC")
        edge_y = {}
        for index, link in enumerate(self.switch["links"]):
            right = index >= 4
            self.assertEqual(link["sourceVariant"], 3 if right else 1)
            self.assertEqual(link["sourceX"], macro["x"] + (self.recipe["widthMm"] if right else 0))
            self.assertEqual(link["targetX"] > link["sourceX"], right)
            self.assertEqual(link["targetCard"]["x"] if right else link["targetCard"]["x"] + link["targetCard"]["width"], link["targetX"])
            edge_y.setdefault(right, []).append(link["sourceY"])
        self.assertEqual(edge_y[True], edge_y[False])
        self.assertEqual(len(set(edge_y[True])), 4)
        pins = [p for p in self.switch["placements"] if p.get("symbol") == "DCP"]
        self.assertEqual({p["pins"][0] for p in pins}, {"FE", "M", "L+"})
        self.assertEqual({p["id"] for p in pins}, {wire["from"]["id"] for wire in self.switch["wireRoutes"]})
        self.assertEqual({p["tag"] for p in self.switch["placements"] if p["role"] == "interruption"},
                         {"PE-6", "0V010301", "24V010301"})
