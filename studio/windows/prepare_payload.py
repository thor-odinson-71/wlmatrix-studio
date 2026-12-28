#!/usr/bin/env python3
"""Stage a Windows x64 candidate from the actual self-contained publish."""
import argparse
import base64
import hashlib
import re
import shutil
import stat
import struct
import sys
from pathlib import Path

STUDIO = Path(__file__).resolve().parents[1]
ROOT = STUDIO.parent
HEADER = "MatrixStudio Windows receipt v1"
RECEIPT = "payload-manifest.txt"


def safe_relative(relative):
    parts = relative.parts
    if not parts or relative.is_absolute():
        raise ValueError(f"Invalid payload path: {relative}")
    for part in parts:
        if (part in (".", "..") or part.endswith((".", " "))
                or not re.fullmatch(r"[A-Za-z0-9._+() @-]+", part)
                or re.fullmatch(r"(?i)(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\..*)?", part)):
            raise ValueError(f"Unsupported Windows payload path: {relative}")
    if parts[0].lower() in (RECEIPT, RECEIPT + ".new") or parts[0].lower().startswith("unins"):
        raise ValueError(f"Reserved installer path: {relative}")
    return "\\".join(parts)


def inventory(payload):
    rows = []
    seen = set()
    for path in sorted(payload.rglob("*")):
        attrs = path.lstat()
        if path.is_symlink() or getattr(attrs, "st_file_attributes", 0) & 0x400:
            raise ValueError(f"Link or reparse point in payload: {path}")
        if path.is_dir():
            continue
        if not stat.S_ISREG(attrs.st_mode):
            raise ValueError(f"Not a regular file: {path}")
        name = safe_relative(path.relative_to(payload))
        if name.lower() in seen:
            raise ValueError(f"Case-insensitive collision: {name}")
        seen.add(name.lower())
        with path.open("rb") as f:
            digest = hashlib.file_digest(f, "sha256").hexdigest()
        rows.append(f"{digest}|{name}")
    if not rows:
        raise ValueError("Empty payload")
    return [HEADER, *rows]


def prepare(publish, staging):
    if staging.exists():
        raise ValueError("Staging directory must not already exist")
    for filename in ("MatrixStudio.Desktop.exe", "wlmatrix.exe", "wlmatrix.scr",
                     "MatrixStudio.Desktop.deps.json"):
        if not (publish / filename).is_file():
            raise ValueError(f"Missing published file: {filename}")
    # Inspect before copying (including reparse points).
    inventory(publish)
    payload = staging / "payload"
    shutil.copytree(publish, payload)
    shutil.copytree(STUDIO / "credits", payload / "credits")
    shutil.copyfile(ROOT / "NOTICE.md", payload / "credits/NOTICE.md")
    # Retain exact upstream licensing of the installer compiler, separately
    # from the Rust/.NET runtime inventory. The CI compiler version is pinned.
    inno_license = STUDIO / "license-evidence/inno-setup-6.7.1/LICENSE.TXT"
    data = inno_license.read_bytes()
    blob = hashlib.sha1(b"blob " + str(len(data)).encode() + b"\x00" + data).hexdigest()
    if blob != "ac4dfe9e6543a360c5422b6f1fb88075e8b6073d":
        raise ValueError("Inno Setup license evidence hash mismatch")
    (payload / "credits/LICENSE.innosetup").write_bytes(data)
    (payload / "credits/INSTALLER_CREDITS.md").write_text(
        "# Windows installer\n\n"
        "Built with Inno Setup 6.7.1 by Jordan Russell and Martijn Laan.\n"
        "https://jrsoftware.org/\n"
        "Source license: https://github.com/jrsoftware/issrc/blob/is-6_7_1/license.txt\n",
        encoding="utf-8")
    icon_source = STUDIO / "src/MatrixStudio.Desktop/Integration/StudioTrayIcon.cs"
    match = re.search(r'Convert\.FromBase64String\("([A-Za-z0-9+/=]+)"\)', icon_source.read_text(encoding="utf-8"))
    if not match:
        raise ValueError("Studio icon not found")
    png = base64.b64decode(match[1], validate=True)
    (payload / "matrix-studio.ico").write_bytes(
        struct.pack("<HHHBBBBHHII", 0, 1, 1, 32, 32, 0, 0, 1, 32, len(png), 22) + png)
    sys.path.insert(0, str(STUDIO))
    from collect_licenses import collect
    collect(STUDIO, ROOT, payload, "win-x64")
    rows = inventory(payload)
    (staging / RECEIPT).write_text("\n".join(rows) + "\n", encoding="ascii")
    print(f"Staged {len(rows) - 1} verified Windows payload files")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("publish", type=Path)
    parser.add_argument("staging", type=Path)
    args = parser.parse_args()
    prepare(args.publish.resolve(), args.staging.resolve())
