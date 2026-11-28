from __future__ import annotations

import io
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from scripts._common import DEFAULT_PORTAL_REGION, SKILL_ROOT, SkillConfig, configure_stdio, load_config, resolve_setting


class ConfigurationTests(unittest.TestCase):
    def test_project_root_depends_on_config_source_only_when_unset(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp).resolve()
            workdir = root / "project" / "nested"
            config_path = root / "settings" / "config.local.json"
            for source in ("user", "legacy", "project", "cli", "environment"):
                with self.subTest(source=source):
                    settings = {"projectRoot": None, "partsDatabase": "libraries/parts.alk"}
                    config = SkillConfig(settings, config_path, source, workdir)
                    base = workdir if source in ("user", "legacy") else config_path.parent
                    self.assertEqual(config.path_for("partsDatabase"), base / "libraries" / "parts.alk")

                    explicit = SkillConfig({**settings, "projectRoot": "selected"}, config_path, source, workdir)
                    self.assertEqual(
                        explicit.path_for("partsDatabase"),
                        config_path.parent / "selected" / "libraries" / "parts.alk",
                    )

    def test_file_and_field_precedence(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp).resolve()
            project = root / "project"
            workdir = project / "nested" / "cwd"
            workdir.mkdir(parents=True)
            user = root / "user"
            skill = root / "skill"
            project_config = project / ".eplan-skill.local.json"
            user_config = user / "eplan-skill" / "config.local.json"
            legacy_config = skill / "config" / "eplan-skill.config.local.json"
            environment_config = root / "environment.json"
            explicit_config = root / "explicit.json"
            files = [
                (legacy_config, "legacy"),
                (user_config, "user"),
                (project_config, "project"),
                (environment_config, "environment"),
                (explicit_config, "cli"),
            ]
            for path, name in files:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(json.dumps({"name": name, "partsDatabase": "library/parts.alk"}), encoding="utf-8")
            env = {"APPDATA": str(user), "XDG_CONFIG_HOME": str(user), "EPLAN_SKILL_CONFIG": str(environment_config)}
            context = {"cwd": workdir, "skill_root": skill}
            with patch.object(os, "environ", env.copy()):
                self.assertEqual(load_config(explicit_config, **context).source, "cli")
                self.assertEqual(load_config(**context).path, environment_config)
                del os.environ["EPLAN_SKILL_CONFIG"]
                selected = load_config(**context)
                self.assertEqual(selected.values["name"], "project")
                self.assertEqual(selected.path_for("partsDatabase"), project / "library" / "parts.alk")
                os.environ["EPLAN_PARTS_DB"] = "override.alk"
                self.assertEqual(selected.path_for("partsDatabase", env="EPLAN_PARTS_DB"), workdir / "override.alk")
                self.assertEqual(selected.path_for("partsDatabase", "cli.alk", "EPLAN_PARTS_DB"), workdir / "cli.alk")
                project_config.unlink()
                self.assertEqual(load_config(**context).source, "user")
                user_config.unlink()
                self.assertEqual(load_config(**context).source, "legacy")
                legacy_config.unlink()
                self.assertEqual(load_config(**context).source, "none")

    def test_environment_expansions(self):
        base = Path.cwd().resolve()
        with patch.object(os, "environ", {**os.environ, "EPLAN_TEST_ROOT": str(base)}):
            for token in ("%EPLAN_TEST_ROOT%", "$EPLAN_TEST_ROOT", "${EPLAN_TEST_ROOT}"):
                with self.subTest(token=token):
                    self.assertEqual(resolve_setting(f"{token}/data", base, "path"), base / "data")

    def test_example_region_matches_code(self):
        path = SKILL_ROOT / "config" / "eplan-skill.config.example.json"
        self.assertEqual(json.loads(path.read_text(encoding="utf-8"))["portalRegion"], DEFAULT_PORTAL_REGION)

    def test_utf8_on_legacy_windows_streams_and_string_io(self):
        output = io.BytesIO()
        errors = io.BytesIO()
        with io.TextIOWrapper(output, encoding="cp936", newline="\n") as stdout, io.TextIOWrapper(
            errors, encoding="cp936"
        ) as stderr:
            with patch("sys.stdout", stdout), patch("sys.stderr", stderr):
                configure_stdio()
                print("× ≥ μ —")
                stderr.write("中文路径 × ≥ μ —")
                stdout.flush()
                stderr.flush()
                self.assertEqual(output.getvalue().decode("utf-8"), "× ≥ μ —\n")
                self.assertEqual(errors.getvalue().decode("utf-8"), "中文路径 × ≥ μ —")
        with patch("sys.stdout", io.StringIO()), patch("sys.stderr", io.StringIO()):
            configure_stdio()
