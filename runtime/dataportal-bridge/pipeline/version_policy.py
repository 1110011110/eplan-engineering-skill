"""Pure policy for EPLAN snapshots; no API calls, database writes or state writes.

Native snapshot input is ProductionMergeWorker's snapshot.xml. Entity keys are
JSON arrays (part, number, variant), or (kind, name, class). All comparisons are
case-sensitive; callers must not merge brands or variants by model alone.

decide_entity consumes snapshot records plus incoming.sourceFingerprint,
incoming.sourceUtc (integer UTC seconds or None), and optional portalVersion.
Managed state comes from make_managed_state AFTER an independent native readback.
portalVersion is opaque: neither numeric nor lexical ordering is used.

The decision is per entity, NOT permission to bypass family/shared-object checks.
A part snapshot contains shared parent data plus one real child variant. Callers
must validate sibling variants and shared-object users as one write plan. Native
XML hashes omit resource bytes; callers should supply resourceGraphHash for both
local and incoming records so the persisted baseline also detects file edits.
"""
from __future__ import annotations

from copy import deepcopy
import hashlib
import json
from pathlib import Path, PureWindowsPath
import re
from typing import Any, Mapping
import xml.etree.ElementTree as ET


SCHEMA_VERSION = 1
IDENTITY_FIELDS = ("manufacturer", "uniqueId", "portalRegion", "portalId")
_SHA256 = re.compile(r"[0-9a-fA-F]{64}\Z")


def _canonical_json(value: Any) -> str:
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"), allow_nan=False)


def _hash(value: Any) -> str:
    return hashlib.sha256(_canonical_json(value).encode("utf-8")).hexdigest()


def _digest(value: Any, field: str) -> str:
    if not isinstance(value, str) or not _SHA256.fullmatch(value):
        raise ValueError(f"{field} must be a SHA256 hex digest")
    return value.lower()


def _utc(value: Any) -> int | None:
    if value is None or value == "":
        return None
    if isinstance(value, bool) or not isinstance(value, (str, int)):
        raise ValueError("sourceUtc must be integer UTC seconds or None")
    if isinstance(value, str) and not re.fullmatch(r"[0-9]+", value):
        raise ValueError("sourceUtc must be integer UTC seconds or None")
    result = int(value)
    if result < 0:
        raise ValueError("sourceUtc must be nonnegative")
    return result


def entity_key(kind: str, *, number: str = "", variant: str = "", name: str = "", entity_class: str = "") -> str:
    """Unambiguous, JSON-serializable key; no delimiter escaping assumptions."""
    if not isinstance(kind, str) or not kind:
        raise ValueError("Entity kind is required")
    values = (kind, number, variant) if kind == "part" else (kind, name, entity_class)
    required = values if kind == "part" else values[:2]
    if not all(isinstance(v, str) and v for v in required) or not all(isinstance(v, str) for v in values):
        raise ValueError("An explicit part number/variant or named entity is required")
    return _canonical_json(list(values))


def _element(value: ET.Element | str) -> ET.Element:
    return value if isinstance(value, ET.Element) else ET.fromstring(value)


def part_variant_keys(part: ET.Element | str) -> list[str]:
    """Enumerate every DIRECT child variant; never fall back to first/default."""
    part = _element(part)
    if part.tag != "part":
        raise ValueError("Expected native part XML")
    keys = [entity_key("part", number=part.get("P_ARTICLE_PARTNR", ""),
                       variant=variant.get("P_ARTICLE_VARIANT", ""))
            for variant in part.findall("variant")]
    if not keys or len(keys) != len(set(keys)):
        raise ValueError("Part must contain distinct, explicitly named child variants")
    return keys


def read_snapshot(source: str | Path | ET.Element) -> dict:
    """Read an existing snapshot; returns metadata and records indexed by key.

    Native hashes are preserved, not recomputed with a different serializer.
    Pass an Element for in-memory tests; strings/Paths identify existing files.
    """
    root = source if isinstance(source, ET.Element) else ET.parse(source).getroot()
    if root.tag != "snapshot" or not root.get("hashAlgorithm"):
        raise ValueError("Expected versioned native snapshot")
    entities = {}
    for node in root.findall("entity"):
        kind = node.get("kind", "")
        data_wrapper = node.find("data")
        if data_wrapper is None or len(data_wrapper) != 1:
            raise ValueError("Snapshot entity must contain one native XML element")
        data = data_wrapper[0]
        record = {"kind": kind, "nativeHash": _digest(node.get("hash"), "nativeHash"),
                  "hashAlgorithm": root.get("hashAlgorithm"),
                  "dataXml": ET.tostring(data, encoding="unicode")}
        if kind == "part":
            record.update(number=node.get("number", ""), variant=node.get("variant", ""))
            key = entity_key(kind, number=record["number"], variant=record["variant"])
            if part_variant_keys(data) != [key]:
                raise ValueError("Snapshot wrapper and native part/variant disagree")
            record.update(manufacturer=data.get("P_ARTICLE_MANUFACTURER", ""),
                          uniqueId=data.get("P_ARTICLE_UNIQUEID", ""),
                          sourceUtc=_utc(data.get("P_PART_LASTCHANGE_DATE_UTC")))
        else:
            record.update(name=node.get("name", ""), **{"class": node.get("class", "")})
            key = entity_key(kind, name=record["name"], entity_class=record["class"])
            if data.tag != kind:
                raise ValueError("Snapshot wrapper and native entity kind disagree")
        if key in entities:
            raise ValueError("Duplicate native snapshot entity key")
        record["key"] = key
        entities[key] = record
    return {"schemaVersion": SCHEMA_VERSION, "database": root.get("database", ""),
            "hashAlgorithm": root.get("hashAlgorithm"), "entities": entities}


def resource_graph_manifest(resources: list[Mapping[str, Any]]) -> dict:
    """Content-addressed manifest; ignores run paths, names and input order.

    Each resource requires type, relative locator, sha256, bytes. Windows path
    separators/case are normalized; conflicting aliases fail, exact aliases
    deduplicate. Caller computes hashes from actual verified files beforehand.
    Returned data is a new structure and never mutates the caller's objects.
    """
    indexed = {}
    for resource in resources:
        kind, locator = resource.get("type"), resource.get("locator")
        if not isinstance(kind, str) or not kind or not isinstance(locator, str) or not locator:
            raise ValueError("Resource type and locator are required")
        path = PureWindowsPath(locator)
        if path.drive or path.root or not path.parts or any(p in (".", "..") or ":" in p for p in path.parts):
            raise ValueError("Resource locator must stay relative")
        length = resource.get("bytes")
        if isinstance(length, bool) or not isinstance(length, int) or length < 0:
            raise ValueError("Resource bytes must be a nonnegative integer")
        item = {"type": kind, "locator": "/".join(path.parts).casefold(),
                "sha256": _digest(resource.get("sha256"), "resource sha256"), "bytes": length}
        key = (item["type"], item["locator"])
        if key in indexed and indexed[key] != item:
            raise ValueError("Conflicting resource bytes for one immutable locator")
        indexed[key] = item
    payload = {"schemaVersion": SCHEMA_VERSION,
               "files": [indexed[key] for key in sorted(indexed)]}
    return {**payload, "sha256": _hash(payload)}


def source_fingerprint(*, source_xml_sha256: str, resource_graph_sha256: str) -> str:
    """Fingerprint source bytes, never temporary absolute destinations or time."""
    return _hash({"schemaVersion": SCHEMA_VERSION,
                  "sourceXmlSha256": _digest(source_xml_sha256, "source XML sha256"),
                  "resourceGraphSha256": _digest(resource_graph_sha256, "resource graph sha256")})


def _identity_conflicts(first: Mapping, second: Mapping) -> list[str]:
    return [key for key in IDENTITY_FIELDS
            if first.get(key) not in (None, "") and second.get(key) not in (None, "")
            and str(first[key]) != str(second[key])]


def _known_source_utc(state: Mapping | None) -> int | None:
    if not state:
        return None
    values = [_utc(state.get("sourceUtc")), _utc(state.get("sourceUtcHighWatermark"))]
    values.extend(_utc(row.get("sourceUtc")) for row in state.get("sourceHistory", []))
    known = [value for value in values if value is not None]
    return max(known) if known else None


def decide_entity(*, local: Mapping | None, incoming: Mapping, managed: Mapping | None = None,
                  fresh_portal_confirmed: bool = False, semantic_equivalent: bool = False) -> dict:
    """Return insert/skip/adopt/update/content-change, conflict or reject_downgrade.

    same_revision_content_changed is writable ONLY with confirmed fresh portal
    input. That flag must mean this candidate's source identity/revision was
    checked around the actual download, not that any portal request succeeded.
    semantic_equivalent is a caller's exact semantic proof, not fuzzy matching.
    Identity/local-edit/history/downgrade guards always precede this escape hatch.
    """
    if not isinstance(fresh_portal_confirmed, bool) or not isinstance(semantic_equivalent, bool):
        raise ValueError("Confirmation flags must be actual booleans")
    key = incoming.get("key")
    if not isinstance(key, str) or not key:
        raise ValueError("Incoming entity key is required")
    incoming_hash = _digest(incoming.get("nativeHash"), "incoming nativeHash")
    fingerprint = _digest(incoming.get("sourceFingerprint"), "sourceFingerprint")
    incoming_utc = _utc(incoming.get("sourceUtc"))
    if incoming.get("resourceGraphHash") is not None:
        _digest(incoming["resourceGraphHash"], "incoming resourceGraphHash")

    def outcome(action, reason, writable=False, **extra):
        return {"key": key, "action": action, "canWrite": writable,
                "requiresBackup": writable, "reason": reason, **extra}

    if local is not None:
        if local.get("key") != key:
            return outcome("conflict", "local_key_mismatch")
        if local.get("hashAlgorithm") and incoming.get("hashAlgorithm") and local["hashAlgorithm"] != incoming["hashAlgorithm"]:
            return outcome("conflict", "hash_algorithm_changed")
        _digest(local.get("nativeHash"), "local nativeHash")
        conflicts = _identity_conflicts(local, incoming)
        if conflicts:
            return outcome("conflict", "identity_conflict", identityFields=conflicts)
    if managed is not None:
        if managed.get("key") != key:
            return outcome("conflict", "managed_key_mismatch")
        for record in (local, incoming):
            if record and managed.get("hashAlgorithm") and record.get("hashAlgorithm") and managed["hashAlgorithm"] != record["hashAlgorithm"]:
                return outcome("conflict", "hash_algorithm_changed")
        conflicts = _identity_conflicts(managed.get("identity", {}), incoming)
        if conflicts:
            return outcome("conflict", "managed_identity_conflict", identityFields=conflicts)
        baseline = _digest(managed.get("baselineNativeHash"), "baselineNativeHash")
        if local is not None and local["nativeHash"].lower() != baseline:
            return outcome("conflict", "local_modified")
        baseline_graph = managed.get("baselineResourceGraphHash")
        if baseline_graph is not None and local is not None:
            baseline_graph = _digest(baseline_graph, "baselineResourceGraphHash")
            local_graph = local.get("resourceGraphHash")
            if local_graph is None:
                return outcome("conflict", "local_resource_graph_unavailable")
            if _digest(local_graph, "local resourceGraphHash") != baseline_graph:
                return outcome("conflict", "local_resources_modified")
        old_fingerprint = _digest(managed.get("sourceFingerprint"), "managed sourceFingerprint")
        # Compare history by content, never ordering opaque portalVersion tokens.
        history = {_digest(row["sourceFingerprint"], "history sourceFingerprint")
                   for row in managed.get("sourceHistory", [])}
        if fingerprint != old_fingerprint and fingerprint in history:
            return outcome("reject_downgrade", "retired_source_fingerprint")
        baseline_utc = _known_source_utc(managed)
        if incoming_utc is not None and baseline_utc is not None and incoming_utc < baseline_utc:
            return outcome("reject_downgrade", "source_utc_regressed")
        if local is not None and fingerprint == old_fingerprint:
            return outcome("skip", "source_unchanged_and_local_matches_baseline")
        if incoming_utc is None and baseline_utc is not None:
            return outcome("conflict", "changed_source_utc_unavailable")
    if local is None:
        return outcome("insert", "record_missing", True)
    if managed is None:
        local_graph, incoming_graph = local.get("resourceGraphHash"), incoming.get("resourceGraphHash")
        if local_graph is not None:
            local_graph = _digest(local_graph, "local resourceGraphHash")
        if incoming_graph is not None:
            incoming_graph = _digest(incoming_graph, "incoming resourceGraphHash")
        if local_graph != incoming_graph:
            return outcome("unmanaged_conflict", "unmanaged_resource_graph_differs_or_missing")
        if local["nativeHash"].lower() == incoming_hash or semantic_equivalent:
            return outcome("adopt", "unmanaged_record_proven_equivalent")
        return outcome("unmanaged_conflict", "existing_record_has_no_matching_managed_baseline")
    if not fresh_portal_confirmed:
        return outcome("conflict", "changed_source_requires_fresh_portal_confirmation")
    old_utc = _utc(managed.get("sourceUtc"))
    same_time = incoming_utc is not None and old_utc is not None and incoming_utc == old_utc
    old_version, new_version = managed.get("portalVersion"), incoming.get("portalVersion")
    same_version = old_version is not None and new_version is not None and str(old_version) == str(new_version)
    if same_time or same_version:
        return outcome("same_revision_content_changed", "fresh_current_portal_content_changed", True)
    return outcome("update", "fresh_current_portal_revision_no_known_regression", True)


def make_managed_state(*, incoming: Mapping, verified_local: Mapping, previous: Mapping | None = None,
                       run_id: str, observed_at: str) -> dict:
    """Build, but DO NOT persist, baseline only after caller verifies successful write/adopt.

    Fresh native readback can differ from staged XML due to native normalization;
    the caller must prove equivalence before calling. Every prior source snapshot
    remains in history. Resource evidence must accompany readback if input had it.
    """
    if not run_id or not observed_at or incoming.get("key") != verified_local.get("key"):
        raise ValueError("Verified identity, run_id and observed_at are required")
    if _identity_conflicts(incoming, verified_local):
        raise ValueError("Verified native source identity differs")
    if incoming.get("hashAlgorithm") and verified_local.get("hashAlgorithm") and incoming["hashAlgorithm"] != verified_local["hashAlgorithm"]:
        raise ValueError("Verified native hash algorithm differs")
    key = incoming["key"]
    if previous is not None and previous.get("key") != key:
        raise ValueError("Previous managed key differs")
    state = {"schemaVersion": SCHEMA_VERSION, "key": key,
             "baselineNativeHash": _digest(verified_local.get("nativeHash"), "verified nativeHash"),
             "sourceFingerprint": _digest(incoming.get("sourceFingerprint"), "sourceFingerprint"),
             "sourceUtc": _utc(incoming.get("sourceUtc")),
             "portalVersion": deepcopy(incoming.get("portalVersion")),
             "identity": {field: deepcopy(incoming[field]) for field in IDENTITY_FIELDS if incoming.get(field) not in (None, "")},
             "lastSuccessfulRun": run_id, "observedAt": observed_at,
             "sourceHistory": deepcopy(previous.get("sourceHistory", [])) if previous else []}
    if verified_local.get("hashAlgorithm"):
        state["hashAlgorithm"] = verified_local["hashAlgorithm"]
    prior_utc = _known_source_utc(previous)
    known_dates = [value for value in (prior_utc, state["sourceUtc"]) if value is not None]
    state["sourceUtcHighWatermark"] = max(known_dates) if known_dates else None
    graph = verified_local.get("resourceGraphHash")
    if (incoming.get("resourceGraphHash") is not None or (previous and previous.get("baselineResourceGraphHash") is not None)) and graph is None:
        raise ValueError("Verified resource graph is required")
    if graph is not None:
        state["baselineResourceGraphHash"] = _digest(graph, "verified resourceGraphHash")
    records = []
    if previous:
        records.append({"sourceFingerprint": previous["sourceFingerprint"], "sourceUtc": previous.get("sourceUtc"),
                        "portalVersion": deepcopy(previous.get("portalVersion")), "observedAt": previous.get("observedAt")})
    records.append({key: deepcopy(state[key]) for key in ("sourceFingerprint", "sourceUtc", "portalVersion", "observedAt")})
    known = {row["sourceFingerprint"] for row in state["sourceHistory"]}
    for row in records:
        row["sourceFingerprint"] = _digest(row["sourceFingerprint"], "history sourceFingerprint")
        if row["sourceFingerprint"] not in known:
            state["sourceHistory"].append(row)
            known.add(row["sourceFingerprint"])
    return state
