import json
import unittest
from pathlib import Path


class ReferenceIoWiringTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        path = Path(__file__).resolve().parents[1] / "templates" / "project-spec.r05-reference.json"
        cls.spec = json.loads(path.read_text(encoding="utf-8"))

    @staticmethod
    def endpoint(row):
        return row["id"], row.get("pin", row.get("pinIndex"))

    def routes(self, page):
        return {frozenset((self.endpoint(wire["from"]), self.endpoint(wire["to"])))
                for wire in page["wireRoutes"]}

    def assert_wired(self, wires, a, b):
        self.assertIn(frozenset((a, b)), wires)

    def test_two_pole_input_continuous_earth_and_dc_distribution(self):
        page, = self.spec["powerPages"]
        rows = {row["id"]: row for row in page["placements"]}
        wires = self.routes(page)
        self.assertEqual(rows["ac-breaker"]["symbol"], "FA2")
        for phase, pin_in, pin_out in (("L", "1", "2"), ("N", "3", "4")):
            self.assert_wired(wires, ("in-" + phase.lower(), None), ("ac-breaker", pin_in))
            self.assert_wired(wires, ("ac-breaker", pin_out), ("psu-" + phase.lower(), "AC/" + phase))
        self.assert_wired(wires, ("in-pe", None), ("psu-pe", "FG"))
        self.assert_wired(wires, ("supply-positive", "+V"), ("dc-protection", "1"))
        self.assertEqual(page["distribution"]["positiveFeed"], {"id": "dc-protection", "pin": "2"})
        self.assertEqual((page["distribution"]["returnFeed"]["id"], page["distribution"]["returnFeed"]["pin"]),
                         ("supply-return", "-V"))
        branch_wires = [w for w in page["wireRoutes"] if w.get("crossSectionMm2") == 1.5]
        self.assertEqual(len(branch_wires), 12)
        self.assertTrue(all(w.get("color") == "BU" and w.get("showGaugeTick") is True for w in branch_wires))
        vertical = [a["text"] for a in page["annotations"] if a.get("rotationDegrees") == 90]
        self.assertEqual(len(vertical), 14)
        self.assertEqual({r["number"] for r in rows.values() if r["role"] == "terminal"},
                         {str(i) for i in range(1, 15)})
        self.assertEqual({r["number"] for r in rows.values() if r.get("description") == "备用"},
                         {"7", "14"})

    def test_plc_sensor_and_button_physical_pins(self):
        page, = self.spec["plcModulePages"]
        rows = {row["id"]: row for row in page["placements"]}
        wires = self.routes(page)
        button = rows["field-di0"]
        self.assertEqual((button["library"], button["symbol"]), ("IEC_symbol", "SSD"))
        self.assert_wired(wires, ("field-di0", "13"), ("button-feed", None))
        self.assert_wired(wires, ("field-di0", "14"), ("xt-di0", 1))
        for channel in (1, 2):
            sensor = "field-di" + str(channel)
            self.assertEqual((rows[sensor]["library"], rows[sensor]["symbol"]), ("IEC_symbol", "SSLR"))
            self.assertEqual(rows[sensor]["pins"], ["Brown", "Black", "Blue"])
            for pin, potential in (("Brown", "24V010601"), ("Blue", "0V010601")):
                supply = pin.lower() + str(channel)
                self.assertEqual(rows[supply]["tag"], potential)
                self.assert_wired(wires, (sensor, pin), (supply, None))
            self.assert_wired(wires, (sensor, "Black"), ("xt-di" + str(channel), 1))
            self.assert_wired(wires, ("xt-di" + str(channel), 0), ("di" + str(channel), str(4 + channel)))
        terminals = {point["pin"]: point for point in page["points"]}
        for pin, potential in (("X10:3", "0V010101"), ("X12:2", "24V010101"), ("X12:3", "0V010101")):
            point = terminals[pin]
            feed = point["id"] + "-supply"
            self.assertEqual(rows[feed]["tag"], potential)
            self.assert_wired(wires, (feed, None), (point["id"], pin.split(":")[1]))

    def test_two_cable_cores_join_each_valve_to_physical_terminals(self):
        page, = self.spec["fieldPages"]
        rows = {row["id"]: row for row in page["placements"]}
        wires = self.routes(page)
        rail, = page["commonRails"]
        self.assertEqual(rows[rail["feed"]["id"]]["tag"], "0V010501")
        returns = {self.endpoint(branch) for branch in rail["branches"]}
        terminal_numbers = set()
        for i, cable in enumerate(page["valveCables"], 1):
            k = str(i)
            coil, contact, valve, source, drain = ("coil"+k, "contact"+k, "valve"+k, "v-pos"+k, "v-rt"+k)
            self.assertEqual([rows[item]["symbol"] for item in (coil, contact, valve)], ["K", "S", "Y1"])
            self.assertEqual(rows[contact]["deviceId"], rows[coil]["deviceId"])
            self.assert_wired(wires, ("cmd"+k, None), (coil, "A1"))
            self.assertIn((coil, "A2"), returns)
            self.assert_wired(wires, ("switch-supply-"+k, None), (contact, "11"))
            self.assert_wired(wires, (contact, "14"), (source, 0))
            self.assertEqual([self.endpoint(cable[leg][end]) for leg, end in
                              (("upper", "from"), ("upper", "to"), ("lower", "from"), ("lower", "to"))],
                             [(source, 1), (valve, "+"), (valve, "-"), (drain, 0)])
            self.assertIn((drain, 1), returns)
            self.assertEqual(cable["wireCount"], 2)
            self.assertEqual(cable["lengthMeters"], 3)
            for endpoint in (source, drain):
                self.assertEqual(rows[endpoint]["deviceId"], "valve-xt")
                terminal_numbers.add(rows[endpoint]["number"])
        self.assertEqual(terminal_numbers, {str(i) for i in range(1, 9)})
