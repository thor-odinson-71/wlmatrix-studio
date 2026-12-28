#!/usr/bin/env python3
"""Verify platform packages and assemble a CI-only, same-source release candidate."""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import tarfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent.parent
NAMES = {
    "linux-x64": "MatrixStudio-linux-x64.tar.gz",
    "win-x64": "MatrixStudio-windows-x64-Setup.exe",
}
BASE_EVIDENCE = ("THIRD_PARTY_INVENTORY.json", "THIRD_PARTY_NOTICES.md")
WIN_EVIDENCE = ("INSTALLER_CREDITS.md", "LICENSE.innosetup", "payload-manifest.txt")
STAMP = "BUILD.json"
CLASSIFICATION = "development-candidate-not-a-release"
DIGEST = re.compile(r"[0-9a-f]{64}")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write_json(path, data):
    path.write_text(json.dumps(data, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def evidence_names(rid):
    require(rid in NAMES, f"Unsupported RID: {rid}")
    return BASE_EVIDENCE + (WIN_EVIDENCE if rid == "win-x64" else ())


def input_names(rid):
    return (NAMES[rid], "SHA256SUMS", *evidence_names(rid))


def regular(path):
    require(path.is_file() and not path.is_symlink(), f"Missing or nonregular file: {path}")
    require(path.stat().st_size > 0, f"Empty file: {path}")


def check_layout(directory, rid, stamped):
    expected = set(input_names(rid))
    if stamped:
        expected.add(STAMP)
    require(directory.is_dir() and not directory.is_symlink(), f"Missing input: {directory}")
    require({p.name for p in directory.iterdir()} == expected,
            f"Unexpected or missing files in {rid}: {sorted(p.name for p in directory.iterdir())}")
    for name in expected:
        regular(directory / name)


def doc_path(value):
    require(isinstance(value, str) and "\\" not in value, "Invalid evidence path")
    path = PurePosixPath(value)
    require(not path.is_absolute() and path.parts and all(
        part not in (".", "..") and ":" not in part for part in path.parts
    ) and str(path) == value, f"Invalid evidence path: {value}")
    return "credits/third-party-licenses/" + value


def inventory(directory, rid):
    data = read_json(directory / BASE_EVIDENCE[0])
    require(data.get("schema") == 1 and data.get("rid") == rid, f"Invalid inventory RID: {rid}")
    packages = data.get("packages")
    require(isinstance(packages, list) and packages, f"Empty inventory: {rid}")
    seen, docs, sources = set(), set(), {}
    for package in packages:
        key = tuple(package.get(k) for k in ("ecosystem", "name", "version"))
        require(all(isinstance(k, str) and k for k in key) and key not in seen,
                f"Invalid or duplicate dependency: {key}")
        seen.add(key)
        require(package.get("review") == [], f"Unresolved dependency evidence: {key}")
        paths = package.get("documents")
        require(isinstance(paths, list) and paths, f"Missing evidence documents: {key}")
        docs.update(doc_path(p) for p in paths)
        if "MPL-" in (package.get("license") or ""):
            source = doc_path(package.get("source_archive"))
            digest = package.get("source_sha256", "")
            require(DIGEST.fullmatch(digest) is not None, f"Invalid covered-source hash: {key}")
            sources[source] = digest
    return len(packages), docs, sources


def verify_linux(directory, docs, sources):
    with tarfile.open(directory / NAMES["linux-x64"], "r:gz") as archive:
        members = archive.getmembers()
        by_name = {m.name: m for m in members}
        require(len(by_name) == len(members), "Duplicate Linux archive member")
        def member(name):
            item = by_name.get(name)
            require(item is not None and item.isfile() and item.size > 0, f"Missing archive file: {name}")
            return item
        for path in sorted(docs | set(sources) | {"credits/LICENSE.wlmatrix", "credits/LICENSE.studio",
                                                 "credits/UPSTREAM_NOTICE.md", "credits/NOTICE.studio.md"}):
            member("payload/" + path)
        for external, internal in (
                (BASE_EVIDENCE[0], "credits/third-party-licenses/inventory.json"),
                (BASE_EVIDENCE[1], "credits/THIRD_PARTY_NOTICES.md")):
            with archive.extractfile(member("payload/" + internal)) as stream:
                require(stream.read() == (directory / external).read_bytes(), f"Linux {external} differs from payload")
        with archive.extractfile(member("payload/manifest.json")) as stream:
            require(json.load(stream).get("rid") == "linux-x64", "Linux manifest RID mismatch")
        for path, digest in sources.items():
            with archive.extractfile(member("payload/" + path)) as stream:
                require(hashlib.file_digest(stream, "sha256").hexdigest() == digest,
                        f"Linux covered-source hash mismatch: {path}")


def verify_windows(directory, docs, sources):
    lines = (directory / "payload-manifest.txt").read_text(encoding="ascii").splitlines()
    require(lines and lines[0] == "MatrixStudio Windows receipt v1", "Invalid Windows payload receipt")
    files = {}
    for line in lines[1:]:
        digest, sep, path = line.partition("|")
        path = path.replace("\\", "/")
        require(sep and DIGEST.fullmatch(digest) and path not in files, "Invalid or duplicate Windows receipt entry")
        files[path] = digest
    require(files.get("wlmatrix.exe") and files.get("wlmatrix.exe") == files.get("wlmatrix.scr"),
            "Renderer and native screen saver hashes differ")
    for path in docs | {"credits/LICENSE.wlmatrix", "credits/LICENSE.studio",
                        "credits/UPSTREAM_NOTICE.md", "credits/NOTICE.studio.md", "credits/NOTICE.md"}:
        require(path in files, f"Missing Windows evidence: {path}")
    for path, digest in sources.items():
        require(files.get(path) == digest, f"Covered-source receipt mismatch: {path}")
    for external, internal in (
            (BASE_EVIDENCE[0], "credits/third-party-licenses/inventory.json"),
            (BASE_EVIDENCE[1], "credits/THIRD_PARTY_NOTICES.md"),
            ("INSTALLER_CREDITS.md", "credits/INSTALLER_CREDITS.md"),
            ("LICENSE.innosetup", "credits/LICENSE.innosetup")):
        require(files.get(internal) == sha(directory / external), f"Windows {external} differs from receipt")
    return files["wlmatrix.exe"]


def verify_platform(directory, rid, stamped=False):
    check_layout(directory, rid, stamped)
    binary = NAMES[rid]
    hashes = {name: sha(directory / name) for name in input_names(rid)}
    expected_line = f"{hashes[binary]}  {binary}"
    require((directory / "SHA256SUMS").read_text(encoding="ascii").splitlines() == [expected_line],
            f"Package checksum mismatch: {rid}")
    count, docs, sources = inventory(directory, rid)
    renderer_hash = None
    if rid == "linux-x64":
        verify_linux(directory, docs, sources)
    else:
        renderer_hash = verify_windows(directory, docs, sources)
    return hashes, count, renderer_hash


def ci_identity():
    commit = subprocess.run(["git", "rev-parse", "HEAD"], cwd=ROOT, check=True,
                            capture_output=True, text=True).stdout.strip()
    require(re.fullmatch(r"[a-f0-9]{40}", commit) and commit == os.environ.get("GITHUB_SHA"),
            "Checkout does not match GitHub build commit")
    project = ROOT / "studio/src/MatrixStudio.Desktop/MatrixStudio.Desktop.csproj"
    version = ET.parse(project).findtext("PropertyGroup/Version")
    require(version and re.fullmatch(r"\d+\.\d+\.\d+", version), "Invalid Studio version")
    iss = (ROOT / "studio/windows/MatrixStudio.iss").read_text(encoding="utf-8-sig")
    require(re.search(r'^#define Version "' + re.escape(version) + r'"\s*$', iss, re.M),
            "Studio and installer versions disagree")
    return {"repository": os.environ["GITHUB_REPOSITORY"], "commit": commit,
            "run_id": os.environ["GITHUB_RUN_ID"], "version": version}


def stamp(directory, rid, identity, attempt):
    hashes, count, renderer_hash = verify_platform(directory, rid)
    write_json(directory / STAMP, {"schema": 1, **identity, "run_attempt": attempt, "rid": rid,
               "classification": CLASSIFICATION, "dependency_count": count, "sha256": hashes,
               "windows_renderer_sha256": renderer_hash})
    if renderer_hash:
        print(f"Windows renderer SHA-256: {renderer_hash}")
    print(f"Verified {rid}: {count} dependencies, {hashes[NAMES[rid]]}")


def assemble(linux, windows, output, identity):
    require(not output.exists(), f"Output exists: {output}")
    inputs = {}
    for rid, directory in (("linux-x64", linux), ("win-x64", windows)):
        hashes, count, renderer_hash = verify_platform(directory, rid, stamped=True)
        record = read_json(directory / STAMP)
        require(record.get("schema") == 1 and record.get("rid") == rid and
                record.get("classification") == CLASSIFICATION and
                all(record.get(key) == value for key, value in identity.items()) and
                isinstance(record.get("run_attempt"), str) and record["run_attempt"].isdigit() and
                record.get("dependency_count") == count and record.get("sha256") == hashes and
                record.get("windows_renderer_sha256") == renderer_hash,
                f"Build provenance mismatch: {rid}")
        inputs[rid] = (directory, record)
    output.mkdir(parents=True)
    platforms = {}
    checksum_lines = []
    for rid, (directory, record) in inputs.items():
        binary = NAMES[rid]
        shutil.copyfile(directory / binary, output / binary)
        evidence = output / "license-review" / rid
        evidence.mkdir(parents=True)
        for name in ("SHA256SUMS", STAMP, *evidence_names(rid)):
            shutil.copyfile(directory / name, evidence / name)
        checksum_lines.append(f"{record['sha256'][binary]}  {binary}")
        platforms[rid] = record
    (output / "SHA256SUMS").write_text("\n".join(checksum_lines) + "\n", encoding="ascii")
    write_json(output / "RELEASE_MANIFEST.json", {
        "schema": 1, **identity, "classification": CLASSIFICATION,
        "official_publication_allowed": False,
        "pending_acceptance": ["manual_license_review", "windows_11_live_acceptance",
                               "antivirus_vendor_review", "explicit_maintainer_release_approval"],
        "platforms": platforms,
    })
    (output / "RELEASE_CANDIDATE.md").write_text(
        f"# Matrix Screensaver Studio {identity['version']} - development candidate\n\n"
        "Both platforms passed CI and were assembled from the same commit and workflow run. "
        "These files are not an official release. Windows Setup is unsigned. "
        "The Bitdefender Atc4.Detection investigation and live Windows 11 acceptance remain pending. "
        "Do not override antivirus protection. Automated license evidence checks do not replace manual review.\n\n"
        f"Source: {identity['commit']}\n"
        f"CI run: https://github.com/{identity['repository']}/actions/runs/{identity['run_id']}\n",
        encoding="utf-8")
    print(f"Assembled same-source {identity['version']} candidate; publication remains blocked.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    single = sub.add_parser("stamp")
    single.add_argument("rid", choices=NAMES)
    single.add_argument("directory", type=Path)
    joint = sub.add_parser("assemble")
    joint.add_argument("linux", type=Path)
    joint.add_argument("windows", type=Path)
    joint.add_argument("output", type=Path)
    args = parser.parse_args()
    identity = ci_identity()
    if args.command == "stamp":
        stamp(args.directory, args.rid, identity, os.environ["GITHUB_RUN_ATTEMPT"])
    else:
        assemble(args.linux, args.windows, args.output, identity)


if __name__ == "__main__":
    main()
