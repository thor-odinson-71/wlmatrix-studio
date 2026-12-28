"""Portable tests for the Windows installer receipt builder."""
import hashlib
from pathlib import Path, PureWindowsPath
import tempfile
import unittest

from windows.prepare_payload import HEADER, inventory, safe_relative


class WindowsPayloadTests(unittest.TestCase):
    def test_hashes_and_sort_order(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "folder").mkdir()
            (root / "folder" / "LICENSE.txt").write_bytes(b"license\n")
            (root / "app.exe").write_bytes(b"application")
            self.assertEqual(inventory(root), [HEADER,
                hashlib.sha256(b"application").hexdigest() + "|app.exe",
                hashlib.sha256(b"license\n").hexdigest() + "|folder\\LICENSE.txt"])

    def test_dangerous_paths(self):
        for name in (r"C:\file", r"..\file", "CON.txt", "payload-manifest.txt",
                     "unins000.exe", "payload-manifest.txt.new", "foo.", "foo ", "x:y", "a|b", "LPT2", "NUL.abc"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                safe_relative(PureWindowsPath(name))

    def test_case_collisions(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "A.txt").write_bytes(b"one")
            (root / "a.txt").write_bytes(b"two")
            if len(list(root.iterdir())) == 1:
                self.skipTest("Case-insensitive filesystem")
            with self.assertRaisesRegex(ValueError, "collision"):
                inventory(root)

    def test_empty_payload(self):
        with tempfile.TemporaryDirectory() as tmp, self.assertRaisesRegex(ValueError, "Empty"):
            inventory(Path(tmp))

    def test_links_are_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "file").write_bytes(b"test")
            try:
                (root / "link").symlink_to(root / "file")
            except OSError:
                self.skipTest("Cannot create symlinks on this host")
            with self.assertRaisesRegex(ValueError, "Link"):
                inventory(root)


if __name__ == "__main__":
    unittest.main()
