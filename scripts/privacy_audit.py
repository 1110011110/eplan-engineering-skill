"""Check a shareable EPLAN skill for private data, blocked files, and broken local links."""

from __future__ import annotations

import argparse
from html import unescape
from hashlib import sha256
from hmac import compare_digest
import json
import os
from pathlib import Path
import re
import subprocess
import unicodedata
from urllib.parse import unquote, urlsplit
from xml.etree import ElementTree
from zlib import crc32

if __package__:
    from ._common import configure_stdio
else:
    from _common import configure_stdio


SENSITIVE = {
    "personal-path": re.compile(
        r"(?i)(?:\b[A-Z]:[/\\](?:Users|Documents and Settings|Work|Workspaces?)[/\\]"
        r"|(?<![\w/])/(?:Users|home)/[^/\s'\"<>]+)"
    ),
    "software-install-path": re.compile(
        r"(?i)\b[A-Z]:[/\\]+(?:Program Files(?: \(x86\))?|Windows[/\\]+Microsoft[.]NET"
        r"|ProgramData[/\\]+EPLAN|EPLAN)(?:[/\\]|(?=$|[\s'\"<>),;`]))"
    ),
    "unc-path": re.compile(
        r"(?i)(?:\bfile:[/\\]{2,}|"
        r"""(?:^|(?<=[\s"'`()\[\]{},=;:<>，；：、（）【】]))(?<!\b[A-Z]:)"""
        r"\\{2,}(?:[?.]\\+UNC\\+)?)"
        r"[A-Z0-9._-]+[/\\]+[^/\\\s'\"<>]+"
    ),
    "local-agent-path": re.compile(r"(?i)(?:[.](?:codex|gemini|claude|cursor|agents)\b|\b[c]odex-runtimes\b)"),
    "github-token": re.compile(r"\b(?:gh[pousr]_[A-Za-z0-9_]{20,}|github_pat_[A-Za-z0-9_]{20,})\b"),
    "api-key": re.compile(r"\b(?:sk-[A-Za-z0-9_-]{16,}|AIza[A-Za-z0-9_-]{30,}|AKIA[A-Z0-9]{16})\b"),
    "bearer-token": re.compile(r"(?i)\bBearer\s+[A-Za-z0-9._~+/-]{8,}={0,2}\b"),
    "private-key": re.compile(r"-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY-----"),
    "internal-id": re.compile(r"(?i)\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b"),
}
BLOCKED = {
    ".dll", ".exe", ".alk", ".adb", ".elk", ".edb", ".zw1", ".zw6", ".zw9", ".fn1", ".ema",
    ".f18", ".emp", ".sdb", ".pdb", ".msi", ".lib", ".obj", ".so", ".dylib", ".zip", ".7z", ".gz", ".rar",
    ".pdf", ".xlsx", ".xls", ".docx", ".pptx", ".png", ".gif", ".jpg", ".jpeg", ".ico",
}
PREBUILT = {
    "eplan2027": frozenset({
        "EplanEngineering.DataPortalBridge.dll", "EplanApiLauncher.exe", "EplanApiLauncher.exe.config",
        "EplanApiRuntime.dll", "NativeLauncher.exe", "NativeLauncher.exe.config", "ProductionMergeWorker.dll",
        "MergeOperations.dll", "BackupActionOperations.dll",
    }),
}
REFERENCE_PREVIEW = re.compile(r"examples/r05-reference/page-(?:002|010|020|050|105|150|200|600|800)\.png")
PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"
MAX_PREVIEW_SIZE = 512 * 1024
PUBLIC_FRAME = "templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1"
PUBLIC_PANEL_FORM = "templates/forms/STANDARD_PANEL_4COL.f18"

TEXT_SUFFIXES = {
    ".md", ".py", ".txt", ".json", ".yaml", ".yml", ".xml", ".toml", ".ini", ".csv", ".ps1", ".cs",
    ".csproj", ".props", ".targets", ".config", ".sha256", ".cmd", ".bat", ".sh", ".html",
}
JOB_PATHS = re.compile(r"(?i)\b(?:jobs?|transactions?)[/\\]+[a-f0-9]{24,64}\b")
ASCII_STRING = re.compile(rb"[\x20-\x7e]{4,}")
UNICODE_STRING = re.compile(r"[^\x00-\x1f\x7f-\x9f\ud800-\udfff\ufffe\uffff]{4,}")
FENCE = re.compile(r"^ {0,3}(~{3,}|" + chr(96) + r"{3,})(.*)$")
HEADING = re.compile(r"^ {0,3}#{1,6}\s+(.+?)\s*#*\s*$")
SETEXT = re.compile(r"^ {0,3}(?:=+|-+)\s*$")
LABEL_CONTENT = r"(?:\\.|[^\[\]\\]|\[(?:\\.|[^\[\]\\]|\[[^\[\]]*\])*\])*"
DESTINATION = r"(<[^>\n]+>|(?:\\.|[^()\s\\]|\([^()\n]*\))*)"
DIRECT_LINK = re.compile(
    rf"(?<!\\)!?\[{LABEL_CONTENT}\]\(\s*{DESTINATION}"
    r'''(?:[ \t]+(?:"[^"\n]*"|'[^'\n]*'|\([^)\n]*\)))?[ \t]*\)'''
)
LINK_DEFINITION = re.compile(r"^ {0,3}\[[^][]+\]:[ \t]*(.*)$")
DEFINITION_TARGET = re.compile(r"^\s*(<[^>\n]+>|\S+)")
HTML_LINK = re.compile(r"""<(?:a|img)\b[^>]*\s(?:href|src)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))""", re.IGNORECASE)
HTML_ANCHOR = re.compile(r"""<\w+\b[^>]*\b(?:id|name)=["']([^"']+)["']""", re.IGNORECASE)


def validate_public_frame(content):
    if content is None or re.search(r"<!DOCTYPE|<!ENTITY", content, re.IGNORECASE):
        raise ValueError("Expected a standalone native plot-frame XML asset")
    root = ElementTree.fromstring(content)
    name = "STANDARD_IEC_A4_LANDSCAPE"
    frame = root.find("O21")
    if (root.tag != "EplanPxfRoot" or root.get("Type") != "Frame" or root.get("Name") != name
            or root.get("Source") or root.get("SourceProject")
            or frame is None or frame.get("A902") != name):
        raise ValueError("The public plot frame has unexpected identity or source metadata")


def validate_public_panel_form(content: str | None) -> ElementTree.Element:
    if content is None or re.search(r"<!DOCTYPE|<!ENTITY|<\?(?!xml\s)", content, re.IGNORECASE):
        raise ValueError("Expected a standalone native panel-form XML asset")
    root = ElementTree.fromstring(content)
    name = "STANDARD_PANEL_4COL"
    if (root.tag != "EplanPxfRoot" or root.get("Type") != "Form" or root.get("Name") != name
            or any(root.get(key) != "" for key in ("Source", "SourceProject", "Description"))
            or len(root) != 1 or root[0].tag != "O51"):
        raise ValueError("The public panel form has unexpected identity or source metadata")
    form = root[0]
    settings = form.findall("P11")
    placeholders = [(field.get("A941"), field.get("A943"), field.get("A942"))
                    for field in form.findall("O52")]
    if (form.get("A902") != name or form.get("A901") != "29" or len(settings) != 1
            or settings[0].get("P18061") != "4"
            or any(settings[0].get(key) != "EPL" for key in ("P14020", "P14022"))
            or tuple(placeholders) not in {
                (("20450", "20000", "0"), ("20008", "20063", "0"), ("20011", "20000", "0"), ("22002", "117", "0")),
                (("20450", "20000", "0"), ("20008", "20063", "0"), ("20011", "20063", "0"), ("22002", "117", "0")),
            }
            or any(node.tag not in {"P11", "O30", "O31", "O52", "O53", "O128"} for node in form)
            or any([child.tag for child in node] != (["S54x505"] if node.tag in {"O30", "O52", "O53"} else [])
                   for node in form)
            or any(len(node) for node in form.iter("S54x505"))
            or any((node.text or "").strip() or (node.tail or "").strip() for node in root.iter())):
        raise ValueError("The public panel form must contain the four native enclosure-legend columns")
    return root


def scan_text(path: Path) -> str | None:
    data = path.read_bytes()
    if data.startswith((b"\xff\xfe", b"\xfe\xff")):
        return data.decode("utf-16")
    try:
        decoded = data.decode("utf-8-sig")
    except UnicodeError:
        if path.suffix.lower() in TEXT_SUFFIXES or b"\0" not in data:
            raise ValueError("Text file is not valid UTF-8 or BOM-marked UTF-16")
        return None
    if "\0" in decoded:
        if path.suffix.lower() in TEXT_SUFFIXES:
            raise ValueError("NUL byte in a text file")
        return None
    return decoded


def verified_prebuilt(directory: Path, *, require_complete: bool = False) -> dict[str, Path]:
    """Accept only regular, explicitly permitted files with an exact adjacent manifest entry."""
    allowed = PREBUILT.get(directory.name)
    if allowed is None:
        raise ValueError("Unknown prebuilt target")
    manifest = directory / "checksums.sha256"
    if manifest.is_symlink() or manifest.resolve().parent != directory.resolve():
        raise ValueError("Prebuilt manifest must be local")
    assets = {}
    for line in manifest.read_text(encoding="ascii").splitlines():
        row = re.fullmatch(r"([0-9a-fA-F]{64}) [ *]([A-Za-z0-9_.-]+)", line)
        if not row or row[2] not in allowed or row[2] in assets:
            raise ValueError("Invalid, duplicate or disallowed prebuilt manifest entry")
        path = directory / row[2]
        if path.is_symlink() or not path.is_file() or path.resolve().parent != directory.resolve():
            raise ValueError(f"Missing or unsafe prebuilt asset: {path.name}")
        payload = path.read_bytes()
        if path.suffix in {".dll", ".exe"} and not payload.startswith(b"MZ"):
            raise ValueError(f"Expected a Windows executable: {path.name}")
        if not compare_digest(sha256(payload).hexdigest(), row[1].lower()):
            raise ValueError(f"SHA256 mismatch for {path.name}")
        assets[path.name] = path
    if not assets or (require_complete and set(assets) != allowed):
        raise ValueError("Incomplete prebuilt manifest")
    for path in directory.iterdir():
        if path.name not in assets and path.name not in {"checksums.sha256", "BUILD_PROVENANCE.md"}:
            raise ValueError(f"Unlisted prebuilt entry: {path.name}")
    return assets


def binary_hits(data: bytes, patterns: dict[str, re.Pattern]) -> set[str]:
    # Metadata strings may be UTF-8, and UTF-16LE string pools are not necessarily aligned.
    hits = set()
    texts = [m[0].decode("ascii") for m in ASCII_STRING.finditer(data)]
    texts += [data.decode("utf-8", errors="replace")]
    for alignment in (0, 1):
        wide = data[alignment:].decode("utf-16-le", errors="replace")
        texts.extend(m[0] for m in UNICODE_STRING.finditer(wide))
    for kind, pattern in patterns.items():
        if any(pattern.search(fragment) for fragment in texts):
            hits.add(kind)
    return hits


def markdown_lines(text: str):
    fence = None
    for number, line in enumerate(text.splitlines(), start=1):
        match = FENCE.match(line)
        if match:
            marker, tail = match.groups()
            if fence is None:
                fence = marker
                continue
            if marker[0] == fence[0] and len(marker) >= len(fence) and not tail.strip():
                fence = None
                continue
        if fence is None:
            yield number, line


def heading_anchor(value: str) -> str:
    value = re.sub(r"!?\[([^]]+)\]\([^)]*\)", r"\1", value)
    value = unescape(re.sub(r"<[^>]*>", "", value)).strip().lower()
    value = re.sub(r"(?<!\w)(_{1,3})(?=\S)(.+?)(?<=\S)\1(?!\w)", r"\2", value)
    return "".join(
        "-" if char.isspace() else char
        for char in value
        if char.isspace() or char in "_-" or unicodedata.category(char)[0] in "LMN"
    )


def anchors(text: str) -> set[str]:
    slugs: set[str] = set()
    previous_number, previous_line = 0, ""
    frontmatter = text.startswith("---\n") or text.startswith("---\r\n")
    for number, line in markdown_lines(text):
        if frontmatter:
            if number > 1 and line.strip() == "---":
                frontmatter = False
            continue
        heading = HEADING.match(line)
        slug = ""
        if heading:
            slug = heading_anchor(heading[1])
        elif SETEXT.match(line) and previous_number == number - 1 and previous_line.strip():
            slug = heading_anchor(previous_line)
        if slug:
            base, suffix = slug, 1
            while slug in slugs:
                slug = f"{base}-{suffix}"
                suffix += 1
            slugs.add(slug)
        slugs.update(HTML_ANCHOR.findall(line))
        previous_number, previous_line = number, line
    return slugs


def markdown_targets(text: str):
    backtick = chr(96)
    pending_definition = None
    for number, line in markdown_lines(text):
        line = re.sub(r"(" + backtick + r"+).*?\1", "", line)
        if pending_definition == number - 1 and line.strip():
            match = DEFINITION_TARGET.match(line)
            if match:
                yield pending_definition, match[1].removeprefix("<").removesuffix(">")
        pending_definition = None
        definition = LINK_DEFINITION.match(line)
        if definition:
            match = DEFINITION_TARGET.match(definition[1])
            if match:
                yield number, match[1].removeprefix("<").removesuffix(">")
            else:
                pending_definition = number
        for match in DIRECT_LINK.finditer(line):
            yield number, match[1].removeprefix("<").removesuffix(">")
        for match in HTML_LINK.finditer(line):
            yield number, next(value for value in match.groups() if value is not None)


def verify_links(
    root: Path, path: Path, text: str, entries: set[str], anchor_map: dict[Path, set[str]], errors: list[dict]
) -> int:
    checked = 0
    for number, value in markdown_targets(text):
        try:
            value = unescape(re.sub(r"\\([()<>])", r"\1", value))
            local_drive = re.match(r"^[A-Za-z]:[/\\]", value)
            url = urlsplit(value)
            if not local_drive and ((url.scheme and url.scheme.lower() != "file") or (url.netloc and not url.scheme)):
                continue
            checked += 1
            relative = unquote(url.path)
            if url.scheme or relative.startswith(("/", "\\")) or re.match(r"^[A-Za-z]:", relative):
                raise ValueError("use a repository-relative link")
            lexical_target = Path(os.path.abspath(path.parent / relative)) if relative else path
            target = lexical_target.resolve()
            if (not lexical_target.is_relative_to(root) or not target.is_relative_to(root)
                    or lexical_target.relative_to(root).as_posix() not in entries):
                raise ValueError("target does not exist inside the repository")
            fragment = unquote(url.fragment)
            if fragment:
                if target.is_dir():
                    target = target / "README.md"
                if fragment not in anchor_map.get(target, set()):
                    raise ValueError("heading anchor is missing")
        except (OSError, ValueError, RuntimeError) as error:
            key = "anchor" if str(error) == "heading anchor is missing" else "link"
            errors.append({"path": path.relative_to(root).as_posix(), "line": number,
                           "kind": key, "reason": str(error)})
    return checked


def skill_metadata(text: str) -> None:
    """Validate the repository's two-field YAML frontmatter without a third-party parser."""
    lines = text.splitlines()
    if not lines or lines[0] != "---" or "---" not in lines[1:]:
        raise ValueError("SKILL.md must begin with a closed YAML frontmatter block")
    fields = {}
    for line in lines[1:lines.index("---", 1)]:
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        field = re.fullmatch(r"(name|description):[ \t]+(.+)", line)
        if not field or field[1] in fields:
            raise ValueError("Expected distinct top-level name and description string fields")
        key, value = field[1], field[2].strip()
        if not value:
            raise ValueError(f"Empty skill field: {key}")
        if value.startswith('"'):
            value = json.loads(value)
        elif value.startswith("'"):
            if not re.fullmatch(r"'(?:[^']|'')*'", value):
                raise ValueError(f"Invalid quoted YAML value: {key}")
            value = value[1:-1].replace("''", "'")
        elif (re.search(r":(?:\s|$)|\s#", value) or value[0] in "-?:,[]{}#&*!|>'\"%@"
              or re.fullmatch(r"(?i)(?:true|false|yes|no|on|off|null|~|\d+)", value)):
            raise ValueError(f"Quote the YAML string value: {key}")
        if not isinstance(value, str) or not value.strip():
            raise ValueError(f"Empty skill field: {key}")
        fields[key] = value
    if (set(fields) != {"name", "description"} or len(fields["name"]) > 64
            or not re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", fields["name"])):
        raise ValueError("SKILL.md requires a kebab-case name and a description")
    if len(fields["description"]) > 1024 or any(char in fields["description"] for char in "<>"):
        raise ValueError("Skill description must be at most 1024 characters without angle brackets")


def git_ignored_files(root: Path) -> set[str]:
    """List ignored untracked files, keeping index or commit content in scope."""
    try:
        result = subprocess.run(
            ["git", "-C", str(root), "ls-files", "--others", "--ignored", "--exclude-standard", "-z", "--", "."],
            capture_output=True,
            check=True,
        )
    except (OSError, subprocess.CalledProcessError) as error:
        raise ValueError("--respect-gitignore requires Git and a readable Git worktree") from error
    return {os.fsdecode(path) for path in result.stdout.split(b"\0") if path}


def validate_reference_preview(path: Path) -> None:
    """Admit reviewed page rasters with no PNG text, profiles, or embedded files."""
    with path.open("rb") as handle:
        image = handle.read(MAX_PREVIEW_SIZE + 1)
    if len(image) > MAX_PREVIEW_SIZE or not image.startswith(PNG_SIGNATURE):
        raise ValueError("Expected a PNG preview no larger than 512 KiB")
    offset = len(PNG_SIGNATURE)
    seen_data = False
    while offset + 12 <= len(image):
        length = int.from_bytes(image[offset:offset + 4], "big")
        tag_start = offset + 4
        tag = image[tag_start:tag_start + 4]
        data_end = offset + 8 + length
        if data_end + 4 > len(image):
            break
        crc = int.from_bytes(image[data_end:data_end + 4], "big")
        if crc32(image[tag_start:data_end]) != crc:
            raise ValueError("Invalid PNG chunk checksum")
        first = offset == len(PNG_SIGNATURE)
        offset = data_end + 4
        if first:
            if tag != b"IHDR" or length != 13:
                break
            continue
        if tag == b"IDAT":
            seen_data = seen_data or length > 0
        elif tag == b"IEND" and length == 0 and offset == len(image) and seen_data:
            return
        elif tag != b"pHYs" or length != 9 or seen_data:
            raise ValueError("Unexpected PNG chunk in a public reference preview")
    raise ValueError("Incomplete PNG preview")


def audit(root: Path, extra_terms=(), *, respect_gitignore: bool = False) -> dict:
    root = root.resolve()
    ignored_files = git_ignored_files(root) if respect_gitignore else set()
    ignored_count = 0
    findings: list[dict] = []
    markdown: dict[Path, str] = {}
    entries = {"."}
    files_checked = 0
    text_checked = 0
    binaries_checked = 0
    patterns = SENSITIVE.copy()
    patterns["internal-job-path"] = JOB_PATHS
    terms = {value.strip() for value in extra_terms if value.strip()}
    if terms:
        patterns["local-blocklist"] = re.compile("|".join(map(re.escape, sorted(terms))), re.IGNORECASE)
    permitted_binaries = set()
    prebuilt_root = root / "runtime" / "prebuilt"
    if prebuilt_root.is_dir() and not prebuilt_root.is_symlink() and prebuilt_root.resolve().is_relative_to(root):
        for target in sorted(prebuilt_root.iterdir()):
            try:
                if target.is_symlink() or not target.is_dir() or not target.resolve().is_relative_to(root):
                    raise ValueError("Expected a local prebuilt target directory")
                permitted_binaries.update(verified_prebuilt(target).values())
            except (OSError, ValueError) as error:
                findings.append({"path": target.relative_to(root).as_posix(), "kind": "prebuilt-manifest",
                                 "reason": str(error)})
    for current, folders, files in os.walk(root):
        folders[:] = sorted(name for name in folders if name.lower() != ".git")
        for name in sorted(set(folders) | set(files)):
            if name.lower() == ".git":
                continue
            path = Path(current) / name
            shown = path.relative_to(root).as_posix()
            if name in files and shown in ignored_files:
                ignored_count += 1
                continue
            for kind, pattern in patterns.items():
                if pattern.search(name):
                    findings.append({"path": Path(current).relative_to(root).as_posix(), "kind": kind,
                                     "reason": "sensitive file or directory name"})
            try:
                unsafe_path = path.is_symlink() or not path.resolve().is_relative_to(root)
            except (OSError, RuntimeError):
                unsafe_path = True
            if unsafe_path:
                findings.append({"path": shown, "kind": "symbolic-link"})
                if name in folders:
                    folders.remove(name)
                continue
            if name in files and REFERENCE_PREVIEW.fullmatch(shown):
                files_checked += 1
                binaries_checked += 1
                try:
                    validate_reference_preview(path)
                    entries.add(shown)
                except (OSError, ValueError) as error:
                    findings.append({"path": shown, "kind": "invalid-reference-preview", "reason": str(error)})
                continue
            if path.suffix.lower() in BLOCKED and path not in permitted_binaries and not (
                name in files and shown in {PUBLIC_FRAME, PUBLIC_PANEL_FORM}
            ):
                findings.append({"path": shown, "kind": "blocked-file"})
                if name in folders:
                    folders.remove(name)
                continue
            entries.add(shown)
            if name in folders or not path.is_file():
                continue
            files_checked += 1
            if path in permitted_binaries and path.suffix in {".dll", ".exe"}:
                binaries_checked += 1
                try:
                    for kind in sorted(binary_hits(path.read_bytes(), patterns)):
                        findings.append({"path": shown, "kind": kind, "binary": True})
                except OSError as error:
                    findings.append({"path": shown, "kind": "unreadable", "reason": str(error)})
                continue
            try:
                content = scan_text(path)
                if shown == PUBLIC_FRAME:
                    validate_public_frame(content)
                elif shown == PUBLIC_PANEL_FORM:
                    form = validate_public_panel_form(content)
                    # XML character references can hide sensitive strings from the raw scan.
                    for kind, pattern in patterns.items():
                        if any(pattern.search(value) for node in form.iter() for value in node.attrib.values()):
                            findings.append({"path": shown, "kind": kind, "reason": "panel form XML attribute"})
            except (OSError, ValueError, ElementTree.ParseError) as error:
                findings.append({"path": shown, "kind": "unreadable", "reason": str(error)})
                continue
            if content is None:
                findings.append({"path": shown, "kind": "unregistered-binary"})
                continue
            text_checked += 1
            if path.suffix.lower() == ".md":
                markdown[path] = content
            for number, line in enumerate(content.splitlines(), start=1):
                normalized_line = re.sub(r"\\{2,}", lambda _match: "\\", line)
                for kind, pattern in patterns.items():
                    if pattern.search(line) or (normalized_line != line and pattern.search(normalized_line)):
                        findings.append({"path": shown, "line": number, "kind": kind})

    anchor_map = {path: anchors(content) for path, content in markdown.items()}
    links = sum(verify_links(root, path, content, entries, anchor_map, findings) for path, content in markdown.items())
    try:
        skill_metadata(markdown.get(root / "SKILL.md", ""))
    except ValueError as error:
        findings.append({"path": "SKILL.md", "kind": "frontmatter", "reason": str(error)})
    return {
        "passed": not findings,
        "filesChecked": files_checked,
        "textFilesChecked": text_checked,
        "binaryFilesChecked": binaries_checked,
        "binarySensitiveFindings": sum(item.get("binary", False) for item in findings),
        "respectGitignore": respect_gitignore,
        "ignoredPathsSkipped": ignored_count,
        "localLinksChecked": links,
        "privacyViolations": sum(item["kind"] not in {"link", "anchor", "frontmatter"} for item in findings),
        "brokenLinks": sum(item["kind"] == "link" for item in findings),
        "brokenAnchors": sum(item["kind"] == "anchor" for item in findings),
        "skillFrontmatterValid": not any(item["kind"] == "frontmatter" for item in findings),
        "findings": findings,
    }


def main() -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path("."), help="Repository or skill root (default: .)")
    parser.add_argument("--blocklist-file", type=Path, action="append", default=[],
                        help="Read additional literal terms, one per line, from a local file outside the repository")
    parser.add_argument("--extra-term", action="append", default=[], help="Add one literal term for this scan")
    parser.add_argument("--respect-gitignore", action="store_true",
                        help="Skip ignored untracked files for a local audit. Omit for publication checks.")
    args = parser.parse_args()
    root = args.root.resolve()
    if not root.is_dir():
        parser.error("--root must be an existing directory")
    terms = list(args.extra_term)
    try:
        for path in args.blocklist_file:
            source = path.resolve(strict=True)
            if source.is_relative_to(root):
                raise ValueError("Keep the local blocklist file outside the audited repository")
            terms.extend(source.read_text(encoding="utf-8-sig").splitlines())
        report = audit(root, terms, respect_gitignore=args.respect_gitignore)
    except (OSError, ValueError, RuntimeError) as error:
        parser.error(str(error))
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if report["passed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
