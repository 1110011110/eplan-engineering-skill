"""Offline preflight regression tests with fabricated installations and project settings."""

import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from scripts import preflight_env as preflight
from scripts._common import load_config


class PreflightTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.env = patch.object(os, "environ", {"HOME": str(self.root), "USERPROFILE": str(self.root)})
        self.env.start()
        self.addCleanup(self.env.stop)
        self.hints = preflight.RegistryPaths()
        registry = patch.object(preflight, "registry_paths", return_value=self.hints)
        registry.start()
        self.addCleanup(registry.stop)
        self.drive_d = self.root / "alternate-drive"
        drives = patch.object(preflight, "fixed_drive_roots", return_value=[self.drive_d])
        drives.start()
        self.addCleanup(drives.stop)

    def write_file(self, path, content=b"offline fixture"):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content)
        return path.resolve()

    def write_json(self, path, document):
        return self.write_file(path, json.dumps(document, ensure_ascii=False).encode("utf-8"))

    def platform(self, version, *, complete=True):
        binary = self.drive_d / "EPLAN" / "Platform" / version / "Bin"
        for filename in preflight.PLATFORM_FILES if complete else preflight.PLATFORM_FILES[:1]:
            self.write_file(binary / filename)
        return binary.resolve()

    def inspect(self, *options):
        return preflight.inspect(preflight.parse_args(list(options)))

    def test_alternate_drive_future_and_past_version_prefixes(self):
        old = self.platform("2024.0.1")
        latest = self.platform("2028.0.3")
        self.platform("2028.0.30", complete=False)
        result = self.inspect("--eplan-version", "auto")
        self.assertEqual(result["platformBin"], str(latest))
        self.assertEqual(result["detectedVersionDirectory"], "2028.0.3")
        self.assertEqual(result["versionSupportLevel"], "untested_advisory")
        self.assertTrue(result["staticPrerequisitesPassed"])
        self.assertFalse(result["runtimeVerified"])
        self.assertTrue(any("variant" in item for item in result["advisories"]))
        candidates = result["detectedInstallations"]
        self.assertEqual(candidates[0]["version"], "2028.0.30")
        self.assertFalse(candidates[0]["requiredFilesPresent"])

        past = self.inspect("--eplan-version", "2024")
        self.assertEqual(past["platformBin"], str(old))
        self.assertTrue(past["staticPrerequisitesPassed"])
        exact = self.inspect("--eplan-version", "2028.0.3")
        self.assertEqual([row["version"] for row in exact["detectedInstallations"]], ["2028.0.3"])

    def test_registry_platform_variant_and_localized_master_data(self):
        platform = self.platform("2027.0.3")
        variant = self.write_file(self.root / "custom-install" / "CPM" / "native-bin" / "W3u.exe").parent
        self.hints.platforms.append(("2027.0.3", platform))
        self.hints.variants.append(("2027.0.3", "CPM", variant))
        data = self.root / "master"
        self.hints.data_roots.append(("2027.0.3", data))
        for name in ("部件", "Macros", "表格", "Plot frames", "Projects", "符号", "模板", "Bilder"):
            (data / name).mkdir(parents=True)
        (data / "符号" / "example-company" / "IEC_symbol.sdb").mkdir(parents=True)
        special = self.write_file(data / "符号" / "SPECIAL.sdb")
        override = data / "custom-forms"
        override.mkdir()
        config = self.write_json(self.root / "project" / "settings.local.json", {
            "companySubdir": "example-company",
            "masterDataDirs": {"forms": "custom-forms"},
            "eplanDataRoot": str(data),
        })
        result = self.inspect("--config", str(config))
        self.assertTrue(result["staticPrerequisitesPassed"])
        self.assertEqual(result["variantBin"], str(variant))
        self.assertEqual(result["detectedVariants"][0]["product"], "CPM")
        self.assertEqual(result["versionSupportLevel"], "verified")
        self.assertEqual(result["versionSupportBasis"], "reference_version_family_only")
        details = result["masterData"]
        self.assertTrue(all(item["present"] for item in details["directories"].values()))
        self.assertTrue(details["directories"]["symbols"]["companyPresent"])
        self.assertEqual(details["directories"]["forms"]["path"], str(override))
        self.assertEqual(details["directories"]["forms"]["source"], "override")
        self.assertEqual(details["symbolLibraries"]["SPECIAL"], [str(special)])
        self.assertEqual(len(details["symbolLibraries"]["IEC_symbol"]), 1)

        self.assertEqual(preflight._registry_path("BIN=" + str(platform) + "/?-r"), platform)

    def test_config_layers_and_path_environment_expansion(self):
        user_dir = self.root / "user"
        user_config = self.write_json(user_dir / "eplan-skill" / "config.local.json", {})
        current_dir = self.root / "project" / "nested"
        current_dir.mkdir(parents=True)
        skill_root = self.root / "skill"
        legacy = self.write_json(skill_root / "config" / "eplan-skill.config.local.json", {})
        platform = self.platform("2028.0.3")
        path_env = {"APPDATA": str(user_dir), "XDG_CONFIG_HOME": str(user_dir)}
        with patch.dict(os.environ, path_env):
            default = load_config(cwd=current_dir, skill_root=skill_root)
            self.assertEqual((default.source, default.path), ("user", user_config))
        default = load_config(cwd=current_dir, skill_root=skill_root)
        self.assertEqual((default.source, default.path), ("legacy", legacy))

        project = self.write_json(current_dir.parent / ".eplan-skill.local.json", {})
        env_path = self.write_json(self.root / "selected.local.json", {
            "eplanPlatformBin": "%EPLAN_FIXTURE_BIN%",
            "eplanVersion": "2028",
        })
        with patch.dict(os.environ, path_env):
            discover = load_config(cwd=current_dir, skill_root=skill_root)
            self.assertEqual((discover.source, discover.path), ("project", project))
        with patch.dict(os.environ, {"EPLAN_SKILL_CONFIG": str(env_path), "EPLAN_FIXTURE_BIN": str(platform)}):
            result = self.inspect()
            self.assertEqual(result["platformBin"], str(platform))
            self.assertEqual(result["configSource"], str(env_path))
            self.assertEqual(result["configSourceKind"], "environment")
            explicit = self.inspect("--config", str(project), "--platform-bin", str(platform))
            self.assertEqual(explicit["configSourceKind"], "cli")
            self.assertEqual(explicit["configSource"], str(project))

        with patch.dict(os.environ, {"EPLAN_PLATFORM_BIN": str(platform)}):
            result = self.inspect("--config", str(project))
            self.assertTrue(result["staticPrerequisitesPassed"])
            self.assertEqual(result["platformBin"], str(platform))
            invalid = self.inspect("--platform-bin", str(self.root / "missing"))
            self.assertFalse(invalid["staticPrerequisitesPassed"])

    def test_stale_managed_paths_are_diagnosed_without_changing_state(self):
        platform = self.platform("2027")
        library = self.write_file(self.root / "current" / "Library.alk")
        library.with_suffix(".adb").mkdir()
        old = self.root / "former"
        macro = self.write_file(library.parent / "graphics" / "outline.ema")
        managed = library.parent / "managed"
        relative_resource = self.write_file(managed / "graphics" / "connector.ema")
        state_file = self.write_json(managed / "state.json", {
            "schemaVersion": 1,
            "database": str(old / library.name),
            "entities": {"one": {"resources": [
                {"path": str(old / "graphics" / macro.name)},
                {"path": relative_resource.relative_to(managed).as_posix()},
            ]}},
        })
        before = state_file.read_bytes()
        result = self.inspect("--platform-bin", str(platform), "--database", str(library), "--managed-dir", str(managed))
        self.assertFalse(result["staticPrerequisitesPassed"])
        self.assertFalse(result["runtimeVerified"])
        state = result["managedState"]
        self.assertTrue(state["staleMachinePathSuspected"])
        self.assertIn("hashes", state["migrationAdvice"])
        self.assertEqual(state["resourceReferences"], 2)
        finding = {row["field"]: row["candidates"] for row in state["relocationCandidates"]}
        self.assertEqual(finding, {"database": [str(library)], "resource": [str(macro)]})
        self.assertEqual(before, state_file.read_bytes())

    def test_optional_features_and_explicit_invalid_paths(self):
        platform = self.platform("2027")
        inspect = self.inspect("--platform-bin", str(platform))
        self.assertTrue(inspect["staticPrerequisitesPassed"])
        self.assertTrue(inspect["advisories"])
        compiler = self.write_file(self.root / "native tools" / "csc.exe")
        valid = self.inspect("--platform-bin", str(platform), "--dotnet-compiler", str(compiler))
        self.assertEqual(valid["compiler"]["path"], str(compiler))
        self.assertTrue(valid["staticPrerequisitesPassed"])
        invalid = self.inspect("--platform-bin", str(platform), "--data-root", str(self.root / "missing"))
        self.assertFalse(invalid["staticPrerequisitesPassed"])
        self.assertTrue(any("working master data root" in item for item in invalid["blockers"]))


    def test_framework_csc_uses_descending_numeric_version_order(self):
        windows = self.root / "system"
        framework = windows / "Microsoft.NET" / "Framework64"
        old = self.write_file(framework / "v2.0.50727" / "csc.exe")
        middle = self.write_file(framework / "v3.5" / "csc.exe")
        recent = self.write_file(framework / "v4.0.30319" / "csc.exe")
        newer = self.write_file(framework / "v4.9.1" / "csc.exe")
        newest = self.write_file(framework / "v4.10.1" / "csc.exe")
        with patch.dict(os.environ, {"SystemRoot": str(windows)}), patch.object(
            preflight.shutil, "which", return_value=None
        ):
            compiler = preflight.inspect_compiler(None)
        self.assertEqual(compiler["path"], str(newest))
        self.assertEqual(compiler["candidates"], list(map(str, (newest, newer, recent, middle, old))))

    def test_data_root_candidates_preserve_precedence_and_sort_other_revisions(self):
        exact = self.root / "selected-version"
        exact_alt = self.root / "selected-version-alt"
        newer = self.root / "later-revision"
        older = self.root / "earlier-revision"
        public = self.root / "public"
        program_data = self.root / "program-data"
        installation = self.root / "installed"
        shared = self.drive_d / "Users" / "Public" / "EPLAN" / "Data"
        self.hints.data_roots = [
            ("2026.0.9", older), ("2027.0.3", exact), ("2026.0.10", newer),
            ("2027.0.3", exact_alt), ("2025.0.1", older),
        ]
        with patch.dict(os.environ, {"PUBLIC": str(public), "ProgramData": str(program_data)}):
            candidates = preflight.data_root_candidates("2027.0.3", self.hints, [installation])
        self.assertEqual(candidates, [
            exact, exact_alt, newer, older, public / "EPLAN" / "Data",
            program_data / "EPLAN" / "Data", shared, installation / "Data",
        ])

    def test_master_data_shared_public_folder_on_another_fixed_drive(self):
        primary_drive = self.root / "primary-drive"
        platform = primary_drive / "EPLAN" / "Platform" / "2027.0.3" / "Bin"
        for filename in preflight.PLATFORM_FILES:
            self.write_file(platform / filename)
        shared = self.drive_d / "Users" / "Public" / "EPLAN" / "Data"
        (shared / "Macros").mkdir(parents=True)
        (primary_drive / "EPLAN" / "Data").mkdir()
        with patch.object(preflight, "fixed_drive_roots", return_value=[primary_drive, self.drive_d]):
            result = self.inspect()
        self.assertEqual(result["platformBin"], str(platform))
        self.assertEqual(result["masterData"]["root"], str(shared))
        self.assertTrue(result["masterData"]["directories"]["macros"]["present"])
        self.assertTrue(result["staticPrerequisitesPassed"])

    def test_populated_data_root_outscores_empty_primary_data_root(self):
        platform = self.platform("2027.0.3")
        primary_drive = self.root / "primary-drive"
        empty_primary = primary_drive / "Users" / "Public" / "EPLAN" / "Data"
        (empty_primary / "Macros").mkdir(parents=True)
        (empty_primary / "Parts").mkdir(parents=True)
        populated_alt = self.drive_d / "Users" / "Public" / "EPLAN" / "Data"
        self.write_file(populated_alt / "Parts" / "ACME.Co" / "main.alk")
        (populated_alt / "Parts" / "ACME.Co" / "main.adb").mkdir(parents=True)
        self.write_file(populated_alt / "Macros" / "ACME.Co" / "panel.ema")
        (populated_alt / "Templates").mkdir(parents=True)
        (populated_alt / "Images").mkdir(parents=True)
        with patch.object(preflight, "fixed_drive_roots", return_value=[primary_drive, self.drive_d]):
            result = self.inspect("--platform-bin", str(platform))
        self.assertEqual(result["masterData"]["root"], str(populated_alt))
        self.assertTrue(result["masterData"]["directories"]["templates"]["present"])
        self.assertTrue(result["masterData"]["directories"]["images"]["present"])
        self.assertEqual(len(result["masterData"]["partsDatabases"]), 1)
        self.assertEqual(result["masterData"]["partsDatabases"][0]["path"],
                         str((populated_alt / "Parts" / "ACME.Co" / "main.alk").resolve()))

    def test_parts_database_inventory_emits_advisory_for_multiple_libraries_and_skips_backups(self):
        platform = self.platform("2027.0.3")
        data = self.root / "master-multi"
        parts = data / "Parts"
        for rel in ("ACME.Co/main.alk", "ACME.Co/Nested/extra.alk", "backup/old.alk", "demo-lib/sample.alk"):
            alk = self.write_file(parts / rel)
            alk.with_suffix(".adb").mkdir()
        result = self.inspect("--platform-bin", str(platform), "--data-root", str(data))
        found_names = sorted(Path(entry["path"]).name for entry in result["masterData"]["partsDatabases"])
        self.assertEqual(found_names, ["extra.alk", "main.alk"])
        self.assertTrue(any("Multiple .alk parts databases" in msg for msg in result["advisories"]))


if __name__ == "__main__":
    unittest.main()
