import json
from copy import deepcopy
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
from xml.etree import ElementTree as ET

PIPELINE_DIR = Path(__file__).resolve().parents[1] / "runtime" / "dataportal-bridge" / "pipeline"
sys.path.insert(0, str(PIPELINE_DIR))
import import_online
import merge_into_existing


class PortalPipelineTests(unittest.TestCase):
    def test_combined_host_binds_separate_target_and_candidate_snapshots(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            database = root / 'target.alk'
            staged_xml = root / 'source.xml'
            staged_xml.write_text('<partsmanagement/>', encoding='utf-8')
            job = root / 'combined'

            def finish_native(command, **options):
                self.assertEqual(command[-1], str(job / 'native-plan.xml'))
                plan = ET.parse(command[-1]).getroot()
                self.assertEqual(plan.get('operation'), 'snapshot-and-stage')
                self.assertEqual(plan.get('database'), str(database))
                self.assertEqual(plan.find('file').get('sha256'), merge_into_existing.sha(staged_xml))
                ET.ElementTree(ET.Element('nativeMergeResult', success='true', ownHostExited='true')).write(
                    job / 'native-result.xml')
                for name, path in (('snapshot.xml', database),
                                   ('staged-snapshot.xml', job / 'candidate' / 'Candidate.alk')):
                    ET.ElementTree(ET.Element('snapshot', database=str(path), hashAlgorithm='test')).write(job / name)
                return type('Completed', (), {'pid': 7, 'wait': lambda self, timeout: 0})()

            with patch.object(merge_into_existing.subprocess, 'Popen', side_effect=finish_native):
                before, after = merge_into_existing.native_job(job, 'snapshot-and-stage', database, [staged_xml])
            self.assertEqual(before['database'], str(database))
            self.assertEqual(after['database'], str(job / 'candidate' / 'Candidate.alk'))

    def test_skip_requires_exact_current_revision_native_hash_and_resource(self):
        with tempfile.TemporaryDirectory() as directory:
            macro = Path(directory) / 'fixture.txt'
            macro.write_text('fixture', encoding='utf-8')
            number, supplier = 'EXAMPLE.DEMO', 'EXAMPLE'
            key = merge_into_existing.policy.entity_key('part', number=number, variant='1')
            record = {'key': key, 'kind': 'part', 'number': number, 'manufacturer': supplier, 'uniqueId': 'local-id',
                      'nativeHash': 'a' * 64, 'hashAlgorithm': 'test', 'dataXml': ET.tostring(
                ET.Element('part', P_ARTICLE_MACRO=str(macro)), encoding='unicode')}
            resources = merge_into_existing.actual_resource_files(record, {})
            graph = merge_into_existing.policy.resource_graph_manifest(resources)['sha256']
            entry = {'portalVersion': '3', 'key': key, 'hashAlgorithm': 'test', 'sourceFingerprint': 'b' * 64,
                     'baselineNativeHash': record['nativeHash'], 'lastSuccessfulRun': 'first',
                     'baselineResourceGraphHash': graph, 'resources': resources,
                     'identity': {'manufacturer': supplier, 'portalRegion': 'cn', 'portalId': 101,
                                  'uniqueId': 'local-id'}}
            match = {number: {'identity': {'partNumber': number, 'manufacturer': supplier,
                                           'portalRegion': 'cn', 'portalId': 101, 'portalVersion': '3'}}}
            state = {'entities': {key: entry}}
            snap = {'entities': {key: record}}
            decide = merge_into_existing.verified_managed_skips
            self.assertEqual(decide(match, state, snap, {}), match)
            for field, value in (('portalVersion', '4'), ('portalId', 102), ('manufacturer', 'OTHER')):
                changed = deepcopy(match)
                changed[number]['identity'][field] = value
                self.assertEqual(decide(changed, state, snap, {}), {})
            self.assertEqual(decide(match, state, {'entities': {key: dict(record, nativeHash='c' * 64)}}, {}), {})
            second = merge_into_existing.policy.entity_key('part', number=number, variant='2')
            self.assertEqual(decide(match, state, {'entities': {key: record, second: dict(record, key=second)}}, {}), {})
            macro.write_text('changed', encoding='utf-8')
            self.assertEqual(decide(match, state, snap, {}), {})
            macro.unlink()
            self.assertEqual(decide(match, state, snap, {}), {})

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
