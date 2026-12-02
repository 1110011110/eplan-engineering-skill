"""Shared configuration discovery and UTF-8 console handling for the CLI tools."""

from __future__ import annotations

from dataclasses import dataclass
import json
import os
from pathlib import Path
import re
import sys


SKILL_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_PORTAL_REGION = "cn"


def configure_stdio() -> None:
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")


def resolve_setting(value: object, base: Path, key: str) -> Path | None:
    if value is None:
        return None
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{key} must be a path string or null")
    expanded = os.path.expandvars(value)
    expanded = re.sub(r"%([^%/\\]+)%", lambda m: os.environ.get(m[1], m[0]), expanded)
    return (base / Path(expanded).expanduser()).resolve()


@dataclass(frozen=True)
class SkillConfig:
    values: dict
    path: Path | None
    source: str
    cwd: Path

    @property
    def project_root(self) -> Path:
        configured_root = self.values.get("projectRoot")
        if configured_root is None and self.source in {"user", "installed", "legacy"}:
            return self.cwd
        base = self.path.parent if self.path else self.cwd
        return resolve_setting(configured_root, base, "projectRoot") or base

    def path_for(self, key: str, cli: Path | str | None = None, env: str | None = None) -> Path | None:
        if cli is not None:
            return resolve_setting(str(cli), self.cwd, key)
        if env and (override := os.environ.get(env)):
            return resolve_setting(override, self.cwd, env)
        return resolve_setting(self.values.get(key), self.project_root, key)


def discover_config(cwd: Path, skill_root: Path):
    for directory in (cwd, *cwd.parents):
        yield directory / ".eplan-skill.local.json", "project"
    if os.name == "nt" and (appdata := os.environ.get("APPDATA")):
        user_root = Path(appdata)
    else:
        user_root = Path(os.environ.get("XDG_CONFIG_HOME") or Path.home() / ".config")
    yield user_root / "eplan-skill" / "config.local.json", "user"
    yield skill_root / "config" / "eplan-skill.config.json", "installed"
    yield skill_root / "config" / "eplan-skill.config.local.json", "legacy"


def load_config(
    explicit: Path | str | None = None, *, cwd: Path | None = None, skill_root: Path | None = None
) -> SkillConfig:
    """Read one settings file, leaving higher-priority per-field overrides to the caller."""
    workdir = (cwd or Path.cwd()).resolve()
    skill_dir = (skill_root or SKILL_ROOT).resolve()
    if explicit is not None:
        path = resolve_setting(str(explicit), workdir, "--config")
        source = "cli"
    elif env_path := os.environ.get("EPLAN_SKILL_CONFIG"):
        path = resolve_setting(env_path, workdir, "EPLAN_SKILL_CONFIG")
        source = "environment"
    else:
        path, source = next(
            ((candidate.resolve(), label) for candidate, label in discover_config(workdir, skill_dir) if candidate.is_file()),
            (None, "none"),
        )
    if path is None:
        return SkillConfig({}, None, source, workdir)
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(data, dict):
        raise ValueError("The settings file must contain a JSON object")
    return SkillConfig(data, path, source, workdir)
