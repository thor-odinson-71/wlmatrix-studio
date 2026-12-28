"""Portable regression tests for the CI-only same-source release gate."""
import hashlib
import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest

import release_candidate as rc

IDENTITY = {"repository": "owner/repo", "commit": "a" * 40, "run_id": "123", "version": "0.2.0"}
REQUIRED = {"credits/LICENSE.wlmatrix", "credits/LICENSE.studio",
            "credits/NOTICE.studio.md", "credits/UPSTREAM_NOTICE.md"}
DOCUMENT = "cargo/example/LICENSE"


class CandidateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.linux = self.root / "linux"
        self.windows = self.root / "windows"
        self.output = self.root / "candidate"

    def fixture(self, path, rid, *, review=None, different_scr=False, wrong_rid=False,
                missing_doc=False, changed_notice=False):
        path.mkdir()
        record = {"schema": 1, "rid": "wrong" if wrong_rid else rid, "packages": [{
            "ecosystem": "cargo", "name": "example", "version": "1.0.0",
            "license": "MIT", "documents": [DOCUMENT], "review": review or []}]}
        rc.write_json(path / "THIRD_PARTY_INVENTORY.json", record)
        (path / "THIRD_PARTY_NOTICES.md").write_bytes(b"Notices\n")
        payload = {name: b"Original license\n" for name in REQUIRED}
        if not missing_doc:
            payload["credits/third-party-licenses/" + DOCUMENT] = b"MIT\n"
        payload["credits/third-party-licenses/inventory.json"] = (path / "THIRD_PARTY_INVENTORY.json").read_bytes()
        payload["credits/THIRD_PARTY_NOTICES.md"] = (
            b"Unrelated notices\n" if changed_notice else (path / "THIRD_PARTY_NOTICES.md").read_bytes())
        binary = path / rc.NAMES[rid]
        if rid == "linux-x64":
            payload["manifest.json"] = b'{"rid":"linux-x64"}'
            with tarfile.open(binary, "w:gz") as archive:
                for name, data in payload.items():
                    info = tarfile.TarInfo("payload/" + name)
                    info.size = len(data)
                    archive.addfile(info, io.BytesIO(data))
        else:
            for name in ("INSTALLER_CREDITS.md", "LICENSE.innosetup"):
                (path / name).write_bytes(b"Installer credit\n")
                payload["credits/" + name] = (path / name).read_bytes()
            payload["credits/NOTICE.md"] = b"Project notice\n"
            payload["wlmatrix.exe"] = b"Renderer"
            payload["wlmatrix.scr"] = b"Different" if different_scr else b"Renderer"
            (path / "payload-manifest.txt").write_text(
                "MatrixStudio Windows receipt v1\n" + "\n".join(
                    hashlib.sha256(data).hexdigest() + "|" + name.replace("/", "\\")
                    for name, data in payload.items()) + "\n", encoding="ascii")
            binary.write_bytes(b"Setup fixture, not executable")
        (path / "SHA256SUMS").write_text(f"{rc.sha(binary)}  {binary.name}\n", encoding="ascii")

    def both(self):
        for path, rid in ((self.linux, "linux-x64"), (self.windows, "win-x64")):
            self.fixture(path, rid)
            rc.stamp(path, rid, IDENTITY, "1")

    def test_assemble_both_platforms_publication_remains_blocked(self):
        self.both()
        rc.assemble(self.linux, self.windows, self.output, IDENTITY)
        manifest = rc.read_json(self.output / "RELEASE_MANIFEST.json")
        self.assertEqual(set(manifest["platforms"]), set(rc.NAMES))
        self.assertIs(manifest["official_publication_allowed"], False)
        self.assertIn("antivirus_vendor_review", manifest["pending_acceptance"])
        self.assertEqual(len((self.output / "SHA256SUMS").read_text().splitlines()), 2)
        for rid, binary in rc.NAMES.items():
            self.assertEqual(rc.sha(self.output / binary), manifest["platforms"][rid]["sha256"][binary])

    def test_tampered_package_rejected(self):
        self.both()
        (self.windows / rc.NAMES["win-x64"]).write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "Package checksum mismatch"):
            rc.assemble(self.linux, self.windows, self.output, IDENTITY)
        self.assertFalse(self.output.exists())

    def test_mixed_commit_rejected(self):
        self.both()
        stamp = rc.read_json(self.windows / rc.STAMP)
        stamp["commit"] = "b" * 40
        rc.write_json(self.windows / rc.STAMP, stamp)
        with self.assertRaisesRegex(ValueError, "Build provenance mismatch"):
            rc.assemble(self.linux, self.windows, self.output, IDENTITY)

    def test_mixed_runs_rejected(self):
        self.both()
        stamp = rc.read_json(self.linux / rc.STAMP)
        stamp["run_id"] = "456"
        rc.write_json(self.linux / rc.STAMP, stamp)
        with self.assertRaisesRegex(ValueError, "Build provenance mismatch"):
            rc.assemble(self.linux, self.windows, self.output, IDENTITY)

    def test_missing_platform_rejected(self):
        self.fixture(self.linux, "linux-x64")
        rc.stamp(self.linux, "linux-x64", IDENTITY, "1")
        with self.assertRaisesRegex(ValueError, "Missing input"):
            rc.assemble(self.linux, self.windows, self.output, IDENTITY)
        self.assertFalse(self.output.exists())

    def test_license_review_flag_rejected(self):
        self.fixture(self.windows, "win-x64", review=["no license"])
        with self.assertRaisesRegex(ValueError, "Unresolved dependency evidence"):
            rc.stamp(self.windows, "win-x64", IDENTITY, "1")

    def test_wrong_inventory_rid_rejected(self):
        self.fixture(self.linux, "linux-x64", wrong_rid=True)
        with self.assertRaisesRegex(ValueError, "Invalid inventory RID"):
            rc.stamp(self.linux, "linux-x64", IDENTITY, "1")

    def test_missing_document_rejected_on_both_platforms(self):
        for path, rid in ((self.linux, "linux-x64"), (self.windows, "win-x64")):
            with self.subTest(rid=rid):
                self.fixture(path, rid, missing_doc=True)
                with self.assertRaisesRegex(ValueError, "Missing .*file|Missing Windows evidence"):
                    rc.stamp(path, rid, IDENTITY, "1")

    def test_unrelated_notices_rejected(self):
        for path, rid in ((self.linux, "linux-x64"), (self.windows, "win-x64")):
            with self.subTest(rid=rid):
                self.fixture(path, rid, changed_notice=True)
                with self.assertRaisesRegex(ValueError, "differs from"):
                    rc.stamp(path, rid, IDENTITY, "1")

    def test_renderer_hash_disagreement_rejected(self):
        self.fixture(self.windows, "win-x64", different_scr=True)
        with self.assertRaisesRegex(ValueError, "Renderer and native screen saver hashes differ"):
            rc.stamp(self.windows, "win-x64", IDENTITY, "1")

    def test_unexpected_files_rejected(self):
        self.fixture(self.windows, "win-x64")
        (self.windows / "unexpected.exe").write_bytes(b"foreign")
        with self.assertRaisesRegex(ValueError, "Unexpected or missing files"):
            rc.stamp(self.windows, "win-x64", IDENTITY, "1")

    def test_no_overwriting_output(self):
        self.both()
        self.output.mkdir()
        (self.output / "existing").write_text("keep")
        with self.assertRaisesRegex(ValueError, "Output exists"):
            rc.assemble(self.linux, self.windows, self.output, IDENTITY)
        self.assertEqual((self.output / "existing").read_text(), "keep")


if __name__ == "__main__":
    unittest.main()
