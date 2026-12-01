import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

PIPELINE_DIR = Path(__file__).resolve().parents[1] / "runtime" / "dataportal-bridge" / "pipeline"
sys.path.insert(0, str(PIPELINE_DIR))
import import_online
import merge_into_existing


class PortalPipelineTests(unittest.TestCase):
    def test_cross_region_plan_fails_before_catalog_access(self):
        plan = {"operation": "catalog_match_only", "region": "global", "items": [{"sourceKind": "formal"}]}
        with patch.object(merge_into_existing.matcher, "Catalog") as catalog:
            with self.assertRaisesRegex(ValueError, "China catalog match plan"):
                merge_into_existing.selected_sources(plan)
        catalog.assert_not_called()

    def test_post_download_catalog_revision_must_match(self):
        candidate = {"portalId": 101, "partNumber": "EXAMPLE.DEMO", "partVersion": "2", "manufacturerCode": "EXAMPLE"}
        plan = {
            "operation": "catalog_match_only", "region": "cn",
            "portalBase": merge_into_existing.matcher.PORTALS["cn"],
            "items": [{"sourceKind": "formal", "requestedModel": "DEMO", "matchStatus": "matched",
                       "eligibleForProject": True, "portalId": 101, "partNumber": "EXAMPLE.DEMO",
                       "query": {"candidates": [candidate]}}],
            "summary": {"eligibleUniquePortalIds": [101]},
        }
        with patch.object(merge_into_existing.matcher, "Catalog") as catalog:
            lookup = catalog.return_value.match_single
            lookup.return_value = {"candidates": [candidate], "queryMethod": "GET"}
            result = merge_into_existing.selected_sources(plan)
            self.assertEqual(result["EXAMPLE.DEMO"]["identity"]["portalVersion"], "2")
            lookup.return_value = {"candidates": [{**candidate, "partVersion": "3"}]}
            with self.assertRaisesRegex(ValueError, "revision changed"):
                merge_into_existing.selected_sources(plan)

    def test_incomplete_receipt_cannot_create_candidate(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            receipt = root / "receipt.json"
            receipt.write_text(json.dumps({"success": False, "completeFilesDownloaded": False}), encoding="utf-8")
            output = root / "stage"
            with self.assertRaisesRegex(ValueError, "not complete"):
                import_online.prepare([receipt], output)
            self.assertFalse(output.exists())


if __name__ == "__main__":
    unittest.main()
