"""Offline privacy checks for private path patterns and Git ignore scope."""

import json
from hashlib import sha256
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

from scripts.privacy_audit import PUBLIC_PANEL_FORM, audit


SCRIPT = Path(__file__).resolve().parents[1] / "scripts" / "privacy_audit.py"


def software_path():
    return "\\".join(("C:", "Program Files", "EPLAN"))


class PrivacyAuditTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.workdir = Path(temporary.name)
        self.root = self.workdir / "skill"
        self.root.mkdir()
        (self.root / "SKILL.md").write_text(
            "---\nname: demo-skill\ndescription: Sample skill for offline checks\n---\n\n# Examples\n",
            encoding="utf-8",
        )

    def test_install_and_unc_and_agent_paths(self):
        backslash = chr(92)
        share = backslash * 2 + backslash.join(("fileserver", "team", "resources"))
        local_tools = [f"tools/{chr(46)}{agent}/config.json" for agent in ("claude", "cursor", "agents")]
        content = [
            software_path(),
            "/".join(("X:", "Program Files (x86)", "GenericApp")),
            backslash.join(("Q:", "Windows", "Microsoft.NET", "Framework64")),
            share,
            json.dumps(share),
            *local_tools,
            "https://example.org/docs/reference",
            "//example.org/docs/reference",
            "paths/Program Files/EPLAN",
        ]
        (self.root / "paths.txt").write_text("\n".join(content), encoding="utf-8")
        report = audit(self.root)
        self.assertFalse(report["passed"])
        self.assertEqual(
            {(finding["line"], finding["kind"]) for finding in report["findings"]},
            {
                (1, "software-install-path"), (2, "software-install-path"), (3, "software-install-path"),
                (4, "unc-path"), (5, "unc-path"), (6, "local-agent-path"), (7, "local-agent-path"),
                (8, "local-agent-path"),
            },
        )

    def test_unc_requires_start_or_separator_before_backslashes(self):
        backslash = chr(92)
        relative = backslash.join(("sub", "dir", "file.txt"))
        share = backslash * 2 + backslash.join(("server", "share"))
        unc_uri = "file:" + "/" * 2 + "server/share"
        content = [
            json.dumps(relative),
            (backslash * 2).join(("a", "b", "c")),
            json.dumps(backslash.join((".", "sub", "dir", "file.txt"))),
            json.dumps(backslash.join(("C:", "Windows", "System32"))),
            json.dumps(backslash.join(("Q:", "Users", "sample", "report.txt"))),
            share,
            json.dumps(share),
            f"value={share}",
            f"first,({share})",
            unc_uri,
        ]
        (self.root / "paths.txt").write_text("\n".join(content), encoding="utf-8")
        report = audit(self.root)
        self.assertEqual(
            {(finding["line"], finding["kind"]) for finding in report["findings"]},
            {(5, "personal-path"), *((line, "unc-path") for line in range(6, 11))},
        )

    @unittest.skipUnless(shutil.which("git"), "The optional Git ignore mode uses Git")
    def test_ignore_only_untracked_files_when_explicitly_requested(self):
        init = subprocess.run(["git", "init", "-q", str(self.root)], capture_output=True, check=False)
        self.assertEqual(init.returncode, 0, init.stderr.decode("utf-8", errors="replace"))
        (self.root / ".gitignore").write_text("*.local.json\n", encoding="utf-8")
        local = self.root / "本地设置.local.json"
        local.write_text(json.dumps({"eplanPlatformBin": software_path()}), encoding="utf-8")

        full = audit(self.root)
        self.assertFalse(full["passed"])
        self.assertEqual(full["ignoredPathsSkipped"], 0)
        self.assertTrue(any(finding["path"] == local.name for finding in full["findings"]))

        filtered = audit(self.root, respect_gitignore=True)
        self.assertTrue(filtered["passed"])
        self.assertEqual(filtered["ignoredPathsSkipped"], 1)

        subprocess.run(["git", "-C", str(self.root), "add", "-f", "--", local.name], capture_output=True, check=True)
        filtered = audit(self.root, respect_gitignore=True)
        self.assertFalse(filtered["passed"])
        self.assertEqual(filtered["ignoredPathsSkipped"], 0)
        self.assertTrue(any(finding["path"] == local.name for finding in filtered["findings"]))

    def test_cli_from_other_directory_with_legacy_console_encoding(self):
        private = self.root / "含非公开路径🧰.txt"
        private.write_text(software_path(), encoding="utf-8")
        result = subprocess.run(
            [sys.executable, "-B", str(SCRIPT), "--root", str(self.root)],
            cwd=self.workdir, env={**os.environ, "PYTHONIOENCODING": "cp936"},
            capture_output=True, check=False,
        )
        self.assertEqual(result.returncode, 2)
        self.assertEqual(json.loads(result.stdout)["findings"][0]["path"], private.name)
        self.assertEqual(result.stderr, b"")

    def add_prebuilt(self, name, payload):
        folder = self.root / "runtime" / "prebuilt" / "eplan2027"
        folder.mkdir(parents=True)
        binary = folder / name
        binary.write_bytes(payload)
        (folder / "checksums.sha256").write_text(f"{sha256(payload).hexdigest()}  {name}\n", encoding="ascii")
        return binary

    def test_approved_prebuilt_requires_checksum_and_no_companions(self):
        binary = self.add_prebuilt("EplanApiRuntime.dll", b"MZ\0clean fixture\0")
        self.assertEqual(audit(self.root)["binaryFilesChecked"], 1)
        self.assertTrue(audit(self.root)["passed"])
        binary.write_bytes(b"MZ\0tampered")
        self.assertIn("prebuilt-manifest", {f["kind"] for f in audit(self.root)["findings"]})
        binary.write_bytes(b"MZ\0clean fixture\0")
        binary.with_suffix(".pdb").touch()
        self.assertIn("blocked-file", {f["kind"] for f in audit(self.root)["findings"]})

    def test_reference_preview_allows_only_image_chunks_at_reviewed_paths(self):
        import struct
        from zlib import compress, crc32

        def chunk(name, data):
            payload = name + data
            return struct.pack(">I", len(data)) + payload + struct.pack(">I", crc32(payload))

        header = chunk(b"IHDR", struct.pack(">IIBBBBB", 1, 1, 8, 0, 0, 0, 0))
        pixels = chunk(b"IDAT", compress(b"\x00\xff"))
        end = chunk(b"IEND", b"")
        preview = self.root / "examples/r05-reference/page-010.png"
        preview.parent.mkdir(parents=True)
        signature = b"\x89PNG\r\n\x1a\n"
        preview.write_bytes(signature + header + pixels + end)
        self.assertTrue(audit(self.root)["passed"])

        preview.write_bytes(signature + header + chunk(b"tEXt", b"Author\0private") + pixels + end)
        self.assertIn("invalid-reference-preview", {f["kind"] for f in audit(self.root)["findings"]})

    def test_unapproved_dll_and_arbitrary_binary_are_rejected(self):
        self.add_prebuilt("Eplan.EplApi.Example.dll", b"MZ\0clean")
        (self.root / "data.bin").write_bytes(b"\x01\0\0")
        self.assertEqual({f["kind"] for f in audit(self.root)["findings"]},
                         {"prebuilt-manifest", "blocked-file", "unregistered-binary"})

    def test_only_the_bundled_panel_form_path_is_allowed(self):
        public_form = self.root / PUBLIC_PANEL_FORM
        public_form.parent.mkdir(parents=True)
        shutil.copyfile(SCRIPT.parents[1] / PUBLIC_PANEL_FORM, public_form)
        self.assertTrue(audit(self.root)["passed"])
        shutil.copyfile(public_form, self.root / public_form.name)
        self.assertEqual(audit(self.root)["findings"], [{"path": public_form.name, "kind": "blocked-file"}])

    def test_bundled_panel_form_rejects_invalid_xml_and_sensitive_values(self):
        public_form = self.root / PUBLIC_PANEL_FORM
        public_form.parent.mkdir(parents=True)
        original = (SCRIPT.parents[1] / PUBLIC_PANEL_FORM).read_text(encoding="utf-8")
        encoded_path = "".join(f"&#{ord(char)};" for char in software_path())
        for changed, expected in (
            (original.replace('Type="Form"', 'Type="Frame"'), "unreadable"),
            (original.replace('SourceProject=""', 'SourceProject="LocalProject"'), "unreadable"),
            (original.replace('A941="22002"', 'A941="22003"'), "unreadable"),
            (original.replace("<EplanPxfRoot", "<!DOCTYPE EplanPxfRoot>\n<EplanPxfRoot"), "unreadable"),
            (original.replace('A4017=""', f'A4017="{encoded_path}"', 1), "software-install-path"),
            (original.replace("Table title & Form name", "Table title " + software_path()), "software-install-path"),
        ):
            with self.subTest(expected=expected):
                public_form.write_text(changed, encoding="utf-8")
                self.assertIn(expected, {item["kind"] for item in audit(self.root)["findings"]})

    def test_binary_strings_ascii_and_unaligned_utf16le(self):
        private_ascii = software_path()
        private_unicode = "内部词条示例"
        payload = b"MZ\0" + private_ascii.encode() + b"\0\0\xff" + private_unicode.encode("utf-16le") + b"\0\0"
        self.add_prebuilt("NativeLauncher.exe", payload)
        result = audit(self.root, [private_unicode])
        self.assertEqual(result["binaryFilesChecked"], 1)
        self.assertEqual(result["binarySensitiveFindings"], 2)
        self.assertEqual({row["kind"] for row in result["findings"]}, {"software-install-path", "local-blocklist"})


if __name__ == "__main__":
    unittest.main()
