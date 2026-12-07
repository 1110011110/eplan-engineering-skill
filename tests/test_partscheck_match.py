"""Offline coverage of catalog policy, transport failures, and local settings."""

from contextlib import redirect_stdout
from io import BytesIO, StringIO
import json
import os
from pathlib import Path
import ssl
from tempfile import TemporaryDirectory
from threading import Barrier
import unittest
from unittest.mock import Mock, call, patch
from urllib.error import HTTPError, URLError

from scripts import inspect_intake, partscheck_match as matcher


class Reply(BytesIO):
    status = 200

    def __init__(self, data):
        super().__init__(json.dumps({"data": data}).encode("utf-8"))


class ModelPolicyTests(unittest.TestCase):
    def test_generic_cable_filter_is_shared_with_intake(self):
        sheet = "电缆网络"
        id_header, model_header = inspect_intake.SOURCE_FIELDS[sheet]
        self.assertIs(matcher.GENERIC_CABLE, inspect_intake.GENERIC_CABLE)
        models = ("RVVP 3×0.5", "TRVV 5×6", "TRVVP3x0.75", "CAT6", "CAT6A", "PROFINET", "M12")
        items = []
        for model in models:
            with self.subTest(model=model):
                report = {"issues": []}
                fields = {id_header: "W01", model_header: model}
                inspect_intake._inspect_source_row(sheet, 7, fields, {}, report)
                self.assertEqual([issue["reason"] for issue in report["issues"]],
                                 ["model_requires_exact_order_number_review"])
                items.append({"requestedModel": model, "manufacturer": "", "sourceKind": "formal"})
        catalog = Mock(spec=matcher.Catalog)
        self.assertEqual(matcher.match_items(items, catalog, matcher.BRAND_CODES), (0, {}))
        self.assertEqual([item["matchStatus"] for item in items], ["incomplete_model"] * len(models))
        catalog.match_single.assert_not_called()
        self.assertIsNone(matcher.validate_model({"requestedModel": "6XV1870-3QH10"}))

    def test_concurrent_2d_keeps_identity_order_and_deduplicates(self):
        catalog = Mock(spec=matcher.Catalog)
        catalog.match_single.side_effect = lambda model: {"candidates": [
            {"portalId": int(model[-2:]), "partNumber": model, "manufacturerCode": "SIE"}]}
        barrier = Barrier(2)

        def two_d(part_id):
            barrier.wait(timeout=5)
            return {"status": "available", "has2d": True, "id": part_id}

        catalog.inspect_2d.side_effect = two_d
        items = [{"requestedModel": model, "manufacturer": "SIE", "sourceKind": "formal"}
                 for model in ["Device99", "Device42", "Device99"]]
        count, results = matcher.match_items(items, catalog, matcher.BRAND_CODES, check_2d=True, concurrency=2)
        self.assertEqual(count, 2)
        self.assertEqual(list(results), [99, 42])
        self.assertEqual([item["portalId"] for item in items], [99, 42, 99])
        self.assertEqual(catalog.inspect_2d.call_count, 2)

    def test_metadata_cache_rejects_stale_failures_and_wrong_region(self):
        with TemporaryDirectory() as directory:
            file = Path(directory) / "meta.json"
            result = {"status": "available", "has2d": True, "dataTypes": ["2d_graphical_data"]}
            matcher.MetadataCache(file, "cn", 1, clock=lambda: 1000).remember({
                5: result, 8: {"status": "query_failed", "has2d": None}})
            self.assertEqual(matcher.MetadataCache(file, "cn", 1, clock=lambda: 1050).get(5), result)
            self.assertIsNone(matcher.MetadataCache(file, "cn", 1, clock=lambda: 1050).get(8))
            self.assertIsNone(matcher.MetadataCache(file, "global", 1, clock=lambda: 1050).get(5))
            self.assertIsNone(matcher.MetadataCache(file, "cn", 1, clock=lambda: 5000).get(5))
            file.write_text("unreadable JSON", encoding="utf-8")
            self.assertIsNone(matcher.MetadataCache(file, "cn", 1).get(5))


class CatalogTransportTests(unittest.TestCase):
    def test_transient_failures_back_off_then_match(self):
        failures = (
            TimeoutError("read timed out"),
            URLError(TimeoutError("read timed out")),
            ConnectionResetError("connection reset"),
            URLError(ConnectionResetError("connection reset")),
            URLError(OSError("temporary network failure")),
            HTTPError("https://example.invalid", 503, "unavailable", {}, None),
        )
        for failure in failures:
            with self.subTest(reason=type(failure).__name__):
                reply = Reply([{"partid": 82, "partnr": "SIE.ABC123", "ordernr": "ABC123", "data_supplier": "SIE"}])
                opener = Mock()
                opener.open.side_effect = [failure, failure, reply]
                catalog = matcher.Catalog("cn", 4, opener=opener)
                with patch.object(matcher.time, "sleep") as sleep:
                    result = catalog.match_single("ABC123")
                self.assertEqual(result["candidates"][0]["portalId"], 82)
                self.assertEqual(opener.open.call_count, 3)
                self.assertEqual([entry.kwargs["timeout"] for entry in opener.open.call_args_list], [4, 4, 4])
                self.assertEqual(sleep.call_args_list, [call(1), call(2)])

    def test_timeout_stops_after_bounded_attempts(self):
        opener = Mock()
        opener.open.side_effect = URLError(TimeoutError("read timed out"))
        catalog = matcher.Catalog("cn", 1, opener=opener)
        with patch.object(matcher.time, "sleep"):
            result = catalog.match_single("ABC123")
        self.assertEqual(opener.open.call_count, 3)
        self.assertEqual(result["error"], "URLError")
        self.assertEqual(result["errorKind"], "timeout")

    def test_2d_metadata_retries_transient_failures(self):
        opener = Mock()
        opener.open.side_effect = [
            URLError(TimeoutError("read timed out")),
            HTTPError("https://example.invalid", 503, "unavailable", {}, None),
            Reply({"attributes": {"data_types": ["2d_graphical_data"]}}),
        ]
        catalog = matcher.Catalog("cn", 4, opener=opener)
        with patch.object(matcher.time, "sleep") as sleep:
            result = catalog.inspect_2d(82)
        self.assertEqual(result, {"status": "available", "httpStatus": 200, "has2d": True,
                                  "dataTypes": ["2d_graphical_data"]})
        self.assertEqual(sleep.call_args_list, [call(1), call(2)])
        self.assertEqual(opener.open.call_count, 3)
        for attempt in opener.open.call_args_list:
            self.assertTrue(attempt.args[0].full_url.endswith(
                "/parts/82?include=data_types,graphic_macro,group_symbol_macro"))
            self.assertEqual(attempt.kwargs["timeout"], 4)

    def test_2d_metadata_retry_limit_and_failure_status(self):
        opener = Mock()
        opener.open.side_effect = URLError(TimeoutError("read timed out"))
        catalog = matcher.Catalog("cn", 1, opener=opener)
        with patch.object(matcher.time, "sleep") as sleep:
            result = catalog.inspect_2d(82)
        self.assertEqual(result, {"status": "query_failed", "httpStatus": None, "has2d": None,
                                  "error": "URLError", "errorKind": "timeout"})
        self.assertEqual(opener.open.call_count, 3)
        self.assertEqual(sleep.call_args_list, [call(1), call(2)])

    def test_2d_metadata_404_is_not_retried(self):
        opener = Mock()
        opener.open.side_effect = HTTPError("https://example.invalid", 404, "not found", {}, None)
        catalog = matcher.Catalog("cn", 1, opener=opener)
        with patch.object(matcher.time, "sleep") as sleep:
            result = catalog.inspect_2d(82)
        self.assertEqual(result, {"status": "query_failed", "httpStatus": 404, "has2d": None,
                                  "error": "http_404", "errorKind": "http"})
        opener.open.assert_called_once()
        sleep.assert_not_called()

    def test_certificate_and_proxy_failures_are_distinct(self):
        failures = (
            (URLError(ssl.SSLCertVerificationError("certificate verify failed")), "ssl"),
            (URLError(OSError("Tunnel connection failed: 407 Proxy Authentication Required")), "proxy"),
            (HTTPError("https://example.invalid", 407, "Proxy Authentication Required", {}, None), "proxy"),
        )
        for failure, kind in failures:
            with self.subTest(kind=kind), patch.object(matcher.time, "sleep") as sleep:
                opener = Mock()
                opener.open.side_effect = failure
                catalog = matcher.Catalog("cn", 1, opener=opener)
                self.assertEqual(catalog.match_single("ABC123")["errorKind"], kind)
                opener.open.assert_called_once()
                self.assertEqual(catalog.inspect_2d(82)["errorKind"], kind)
                sleep.assert_not_called()

    def test_ca_bundle_keeps_context_validation_and_system_roots(self):
        system_context = ssl.create_default_context()
        ca_certs = system_context.get_ca_certs(binary_form=True)
        if not ca_certs:
            self.skipTest("No preloaded system roots available for the offline certificate fixture")
        with TemporaryDirectory() as temp:
            bundle = Path(temp) / "additional.pem"
            bundle.write_text(ssl.DER_cert_to_PEM_cert(ca_certs[0]), encoding="ascii")
            with patch.object(matcher, "HTTPSHandler", wraps=matcher.HTTPSHandler) as handler:
                matcher.catalog_opener(bundle)
            context = handler.call_args.kwargs["context"]
            self.assertTrue(context.check_hostname)
            self.assertEqual(context.verify_mode, ssl.CERT_REQUIRED)
            self.assertLessEqual(set(ca_certs), set(context.get_ca_certs(binary_form=True)))
            with self.assertRaisesRegex(ValueError, "readable PEM"):
                matcher.catalog_opener(Path(temp) / "missing.pem")


class LocalSettingsTests(unittest.TestCase):
    def test_default_region_matches_example_and_can_be_overridden(self):
        root = Path(__file__).resolve().parent.parent
        example = json.loads((root / "config" / "eplan-skill.config.example.json").read_text(encoding="utf-8"))
        with patch.object(os, "environ", {}):
            self.assertEqual(matcher.settings({}, None)[0], "cn")
            self.assertEqual(matcher.settings(example, None)[0], "cn")
            self.assertEqual(matcher.settings({"portalRegion": "global"}, None)[0], "global")
        with patch.object(os, "environ", {**os.environ, "EPLAN_PORTAL_REGION": "global"}):
            self.assertEqual(matcher.settings({"portalRegion": "cn"}, None)[0], "global")
            self.assertEqual(matcher.settings({"portalRegion": "global"}, "cn")[0], "cn")

    def test_reports_selected_config_and_keeps_ca_cli_precedence(self):
        with TemporaryDirectory() as temp:
            root = Path(temp).resolve()
            config = root / "settings.json"
            config.write_text(json.dumps({"portalRegion": "cn", "caBundle": "certs/config.pem"}), encoding="utf-8")
            cli_bundle = root / "override.pem"
            for options, expected_bundle in (([], root / "certs" / "config.pem"),
                                             (["--ca-bundle", str(cli_bundle)], cli_bundle)):
                with self.subTest(options=options):
                    opener = Mock()
                    opener.open.return_value = Reply([])
                    stdout = StringIO()
                    env = {"EPLAN_SKILL_CONFIG": str(config), "EPLAN_PORTAL_REGION": "global"}
                    with (patch.object(os, "environ", env.copy()),
                          patch.object(matcher, "catalog_opener", return_value=opener) as build,
                          redirect_stdout(stdout)):
                        self.assertEqual(matcher.main(["--model", "ABC123", *options]), 0)
                    build.assert_called_once_with(expected_bundle)
                    report = json.loads(stdout.getvalue())
                    self.assertEqual(report["configSource"], str(config))
                    self.assertEqual(report["configSourceKind"], "environment")
                    self.assertEqual(report["region"], "global")


class BrandExpansionAndCaseInsensitiveMatchTests(unittest.TestCase):
    def test_brand_codes_cover_over_forty_industrial_brands_and_normalize_suffixes(self):
        canonical_brands = set(matcher.BRAND_CODES.values())
        self.assertGreaterEqual(len(canonical_brands), 40)
        expected_pairs = (
            ("Siemens AG", "SIE"),
            ("西门子（中国）有限公司", "SIE"),
            ("Schneider Electric Co., Ltd.", "SE"),
            ("Phoenix Contact GmbH & Co. KG", "PXC"),
            ("Rockwell Automation, Inc.", "AB"),
            ("Allen-Bradley", "AB"),
            ("RA", "AB"),
            ("Mitsubishi Electric Automation", "MIT"),
            ("Keyence Corporation", "KEY"),
            ("SMC Corporation", "SMC"),
            ("Festo SE & Co. KG", "FESTO"),
            ("FES", "FESTO"),
            ("Beckhoff Automation GmbH", "BEC"),
            ("Weidmüller GmbH", "WEI"),
            ("Eaton Electric", "EAT"),
            ("正泰电器股份有限公司", "CHINT"),
            ("Delixi Electric Ltd.", "DLX"),
            ("Delta Electronics, Inc.", "DEL"),
            ("Yaskawa Electric Corporation", "YAS"),
            ("SICK AG", "SICK"),
            ("ifm electronic GmbH", "IFM"),
            ("Turck GmbH", "TURCK"),
            ("Pepperl+Fuchs GmbH", "PF"),
            ("Wieland Electric GmbH", "WIE"),
            ("HARTING Technology Group", "HAR"),
            ("Moxa Inc.", "MOXA"),
            ("SEW-EURODRIVE GmbH", "SEW"),
            ("Danfoss A/S", "DAN"),
            ("B&R Industrial Automation GmbH", "BR"),
            ("Panasonic Electric", "PAN"),
            ("Fuji Electric Co., Ltd.", "FUJI"),
            ("Finder", "FIN"),
            ("IDEC Corporation", "IDEC"),
            ("Legrand", "LEG"),
            ("Autonics", "AUT"),
            ("LS Electric", "LS"),
            ("Mean Well Enterprises Co., Ltd.", "MW"),
            ("MWP", "MW"),
            ("明纬", "MW"),
        )
        for raw, expected in expected_pairs:
            with self.subTest(raw=raw):
                self.assertEqual(matcher.normalize_brand(raw, matcher.BRAND_CODES), expected)
        self.assertIsNone(matcher.normalize_brand("Unknown Vendor Ltd.", matcher.BRAND_CODES))

    def test_apply_match_aligns_mw_mwp_ab_ra_festo_and_corporate_suffixes(self):
        cases = (
            ("Mean Well", "MWP", "MWP.NDR-120-24"),
            ("MW", "MWP", "MWP.NDR-120-24"),
            ("MWP", "MW", "MW.NDR-120-24"),
            ("Rockwell Automation, Inc.", "RA", "RA.1756-L81E"),
            ("Allen-Bradley", "AB", "AB.1756-L81E"),
            ("Festo GmbH", "FES", "FES.VTUG-10"),
            ("Siemens AG", "SIE", "SIE.6ES7515-2AM02-0AB0"),
        )
        for manufacturer, portal_code, part_nr in cases:
            with self.subTest(manufacturer=manufacturer, portal_code=portal_code):
                item = {"requestedModel": "M123", "manufacturer": manufacturer, "sourceKind": "formal"}
                result = {"candidates": [{"portalId": 101, "partNumber": part_nr, "manufacturerCode": portal_code}]}
                matcher.apply_match(item, result, matcher.BRAND_CODES)
                self.assertEqual(item["matchStatus"], "matched")
                self.assertEqual(item["portalId"], 101)
                self.assertTrue(item["eligibleForProject"])

        unknown_item = {"requestedModel": "M123", "manufacturer": "Mystery Controls Ltd.", "sourceKind": "formal"}
        matcher.apply_match(
            unknown_item,
            {"candidates": [{"portalId": 102, "partNumber": "SIE.M123", "manufacturerCode": "SIE"}]},
            matcher.BRAND_CODES,
        )
        self.assertEqual(unknown_item["matchStatus"], "manufacturer_requires_review")

    def test_normalize_matches_is_case_insensitive_and_whitespace_tolerant(self):
        rows = [
            {"partid": 501, "partnr": "SE.LC1D09BD", "ordernr": "lc1d09bd ", "typenr": "LC1D09BD", "data_supplier": "SE"},
            {"partid": 502, "partnr": "SE.LC1D09BD-EXTRA", "ordernr": "LC1D09BD-EXTRA", "data_supplier": "SE"},
        ]
        matched = matcher.normalize_matches("  LC1D09BD ", rows, "GET", 200)
        self.assertEqual(len(matched["candidates"]), 1)
        self.assertEqual(matched["candidates"][0]["portalId"], 501)
        self.assertEqual(matched["rejectedNonExactCount"], 1)

        lower_query = matcher.normalize_matches("se.lc1d09bd", rows, "GET", 200)
        self.assertEqual([c["portalId"] for c in lower_query["candidates"]], [501])


if __name__ == "__main__":
    unittest.main()
