#!/usr/bin/env python3
"""Collect dependency attribution evidence from the exact resolved build inputs.

This is an inventory and evidence collector, not a legal compliance verdict.
Missing metadata or license files are made visible for maintainer review.
"""
from pathlib import Path
import json
import hashlib
import os
import re
import shutil
import subprocess
import xml.etree.ElementTree as ET

# Match license/notice documents, not arbitrary binaries containing these words.
DOC_NAME = re.compile(r"^(?:licen[cs]es?|copying|copyright|notice|notices|authors|credits|patents|unlicense|third[-_. ]?party[-_. ]?(?:notices?|licen[cs]es?))(?:$|[-_. ])",re.I)
DOC_DIR = re.compile(r"^(?:licen[cs]es?|notices?|third[-_. ]?party[-_. ]?(?:notices?|licen[cs]es?))$",re.I)
SUFFIXES = {"",".txt",".md",".rst",".html",".htm",".adoc",".text",".rtf",".xml",".json"}
# These are commonly used extensions for license names, e.g. LICENSE.MIT.
LICENSE_SUFFIXES = {".mit",".apache",".bsd",".mpl",".zlib",".unicode",".ofl",".cc0",".isc",".gpl",".lgpl"}
MAX_DOC_BYTES = 16*1024*1024
TRIPLES = {"linux-x64":"x86_64-unknown-linux-gnu","linux-arm64":"aarch64-unknown-linux-gnu","win-x64":"x86_64-pc-windows-msvc"}

def read_json(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))

def safe_name(s):
    return re.sub(r"[^a-zA-Z0-9._+-]","_",s)

def versioned_dir(out, kind, name, version):
    return out / kind / (safe_name(name) + "_" + safe_name(version))

def is_document(p):
    return bool(DOC_NAME.match(p.name)) and (p.suffix.lower() in SUFFIXES | LICENSE_SUFFIXES or p.name.upper().startswith(("LICENSE-","COPYING-","NOTICE-")))

def find_documents(source, explicit=()):
    """Preserve exact original bytes; never follow links outside a package."""
    source = source.resolve()
    found = set()
    for relative in explicit:
        if relative:
            p = (source / relative).resolve()
            if p.is_relative_to(source) and p.is_file():
                found.add(p)
    for path,dirs,files in os.walk(source,followlinks=False):
        dirs[:] = [d for d in dirs if not Path(path,d).is_symlink() and d not in (".git","target","obj","bin")]
        relative = Path(path).relative_to(source)
        in_license_dir = any(DOC_DIR.fullmatch(d) for d in relative.parts)
        for f in files:
            p = Path(path,f)
            if p.is_symlink() or not p.is_file(): continue
            if is_document(p) or (in_license_dir and p.suffix.lower() in SUFFIXES|LICENSE_SUFFIXES):
                found.add(p)
    return sorted(found)

def capture_documents(source, dest, explicit=()):
    if source is None or not source.is_dir(): return []
    copied=[]
    for p in find_documents(source,explicit):
        if p.stat().st_size == 0 or p.stat().st_size > MAX_DOC_BYTES: continue
        rel=p.relative_to(source.resolve())
        target=dest/rel
        target.parent.mkdir(parents=True,exist_ok=True)
        shutil.copyfile(p,target)
        target.chmod(0o644)
        copied.append(str(rel))
    return copied

def license_like(name):
    p=Path(name)
    return (re.match(r"^(?:licen[cs]e|copying|unlicense)(?:$|[-_. ])",p.name,re.I) is not None
            or any(DOC_DIR.fullmatch(x) and "licen" in x.lower() for x in p.parts[:-1]))

def entry(out, kind, name, version, source, expression, repository, explicit=(), license_url=None):
    target=versioned_dir(out,kind,name,version)
    # Normalize declared license paths inside the package and never publish
    # machine-specific absolute package-cache paths in the report.
    normalized=[]
    invalid_explicit=False
    for f in explicit:
        if not f: continue
        p=Path(f)
        if p.is_absolute():
            if source is not None and p.resolve().is_relative_to(source.resolve()):
                p=p.resolve().relative_to(source.resolve())
            else:
                invalid_explicit=True
                continue
        if ".." in p.parts:
            invalid_explicit=True
            continue
        normalized.append(str(p))
    explicit=normalized
    files=capture_documents(source,target,explicit)
    def relative(p):return (target/p).relative_to(out).as_posix()
    flags=[]
    if invalid_explicit: flags.append("declared license file path outside package")
    if source is None or not source.is_dir(): flags.append("package source or pack not located")
    if not expression and not license_url and not explicit: flags.append("license declaration not found")
    if not any(license_like(f) for f in files) and not any(str(Path(f)) in files for f in explicit if f):
        flags.append("license text not located in package")
    # Flag an explicit file that was missing from the package.
    for f in explicit:
        if f and str(Path(f)) not in files: flags.append("declared license file not found: "+str(f))
    return {"ecosystem":kind,"name":name,"version":version,"license":expression,
            "license_url":license_url,"repository":repository,
            "documents":[relative(f) for f in files],"review":flags}

def cargo_entries(meta, out):
    packages={p["id"]:p for p in meta["packages"]}
    resolve=meta.get("resolve") or {}
    nodes={n["id"]:n for n in resolve.get("nodes",[])}
    roots=set(meta.get("workspace_members",[]))
    if resolve.get("root"): roots.add(resolve["root"])
    if not roots or not nodes: raise ValueError("Cargo metadata lacks dependency resolution.")
    todo=list(roots); reachable=set()
    while todo:
        pkg=todo.pop()
        if pkg in reachable: continue
        reachable.add(pkg)
        if pkg not in nodes: raise ValueError("Incomplete Cargo resolve graph.")
        # Include build/development dependencies conservatively; proc macros or
        # generated code can influence the binary. Scope recorded in the report.
        todo.extend(nodes[pkg].get("dependencies",[]))
    result=[]
    for pid in sorted(reachable-roots):
        p=packages[pid]
        source=Path(p["manifest_path"]).parent
        explicit=[p.get("license_file")] if p.get("license_file") else []
        # Cargo's license_file must be package-relative or absolute within source.
        item=entry(out,"cargo",p["name"],p["version"],source,p.get("license"),p.get("repository"),explicit)
        if "MPL-" in (p.get("license") or ""):
            # Include the exact original registry archive to make covered source
            # available alongside the executable, without applying Studio's MIT.
            filename=p["name"]+"-"+p["version"]+".crate"
            archive=source.parents[2]/"cache"/source.parent.name/filename
            dest=versioned_dir(out,"cargo",p["name"],p["version"])/"source"/filename
            if archive.is_file():
                dest.parent.mkdir(parents=True,exist_ok=True)
                shutil.copyfile(archive,dest)
                item["source_archive"]=dest.relative_to(out).as_posix()
                item["source_sha256"]=hashlib.sha256(dest.read_bytes()).hexdigest()
            else:
                item["review"].append("MPL-covered original source archive unavailable")
        result.append(item)
    return result

def nuspec_metadata(directory):
    if directory is None: return None,None,None,[]
    specs=sorted(directory.glob("*.nuspec"))
    if not specs: return None,None,None,[]
    root=ET.parse(specs[0]).getroot()
    metadata=root.find("{*}metadata")
    if metadata is None: return None,None,None,[]
    license_node=metadata.find("{*}license")
    expression=None; explicit=[]
    if license_node is not None and license_node.text:
        v=license_node.text.strip()
        if license_node.get("type") == "expression": expression=v
        elif license_node.get("type") == "file": explicit=[v.replace("\\","/")]
    license_url=metadata.findtext("{*}licenseUrl")
    if license_url and "aka.ms/deprecateLicenseUrl" in license_url: license_url=None
    repo=metadata.find("{*}repository")
    repository=repo.get("url") if repo is not None else metadata.findtext("{*}projectUrl")
    return expression,license_url,repository,explicit

def nuget_entries(deps, assets, out, rid, sdk_pack_roots=()):
    libraries=deps.get("libraries")
    if not isinstance(libraries,dict): raise ValueError("Published dependency manifest lacks libraries.")
    target=deps.get("runtimeTarget",{}).get("name")
    if not target or not target.endswith("/"+rid):
        raise ValueError("Published dependency manifest RID is not "+rid)
    folders=[Path(x) for x in assets.get("packageFolders",{})]
    if not folders: raise ValueError("NuGet packageFolders missing from assets.")
    assets_libs=assets.get("libraries",{})
    items={}
    runtime_versions=set()
    for key,info in libraries.items():
        typ=info.get("type")
        if typ not in ("package","runtimepack"): continue
        name,version=key.rsplit("/",1)
        if typ=="runtimepack" and name.lower().startswith("runtimepack."):
            name=name[len("runtimepack."):]
        if name.lower()==("microsoft.netcore.app.runtime."+rid).lower(): runtime_versions.add(version)
        items[(name.lower(),version)]=(name,version,typ,key)
    # Runtime-pack payload includes an apphost. Collect host pack evidence even
    # when the native host is not represented as a runtime library in deps.json.
    for version in runtime_versions:
        name="Microsoft.NETCore.App.Host."+rid
        items.setdefault((name.lower(),version),(name,version,"hostpack",name+"/"+version))
    result=[]
    for name,version,typ,key in sorted(items.values(),key=lambda x:(x[0].lower(),x[1])):
        relative=assets_libs.get(key,{}).get("path") or name.lower()+"/"+version.lower()
        source=None
        for folder in folders:
            candidate=folder/relative
            if candidate.is_dir() and candidate.resolve().is_relative_to(folder.resolve()):
                source=candidate.resolve(); break
        if source is None and typ in ("hostpack","runtimepack"):
            for folder in sdk_pack_roots:
                candidate=Path(folder)/name/version
                if candidate.is_dir():
                    source=candidate.resolve(); break
        expression,license_url,repository,explicit=nuspec_metadata(source)
        item=entry(out,"nuget",name,version,source,expression,repository,explicit,license_url)
        item["kind"]=typ
        result.append(item)
    return result

def apply_supplements(root, out, entries):
    """Version-scoped, explicitly reviewed documents recorded in the source tree."""
    evidence=root/"license-evidence"
    supplements=read_json(evidence/"supplements.json")
    by_key={(p["ecosystem"],p["name"],p["version"]):p for p in supplements}
    for p in entries:
        s=by_key.get((p["ecosystem"],p["name"],p["version"]))
        if s is None: continue
        if p["license"] and p["license"]!=s["license"]:
            p["review"].append("supplement declaration differs from resolved metadata")
            continue
        dest=versioned_dir(out,p["ecosystem"],p["name"],p["version"])/"upstream"
        sources=[]
        for d in s["documents"]:
            path=(evidence/d["file"]).resolve()
            if not path.is_relative_to(evidence.resolve()):
                raise ValueError("Invalid license evidence path")
            data=path.read_bytes()
            # Git blob identifier verifies the exact checked-in upstream bytes.
            sha=hashlib.sha1(b"blob "+str(len(data)).encode()+b"\x00"+data).hexdigest()
            if sha!=d["blob"]:
                raise ValueError("Upstream document checksum mismatch: "+d["file"])
            target=dest/d["file"]
            target.parent.mkdir(parents=True,exist_ok=True)
            target.write_bytes(data)
            p["documents"].append(target.relative_to(out).as_posix())
            sources.append({"document":target.relative_to(out).as_posix(),"source":d["source"],"git_blob":sha})
        p["supplement_sources"]=sources
        p["supplement_note"]=s["note"]
        if not p["license"]: p["license"]=s["license"]
        # Never clear unrelated review flags, e.g. missing package or invalid paths.
        p["review"]=[f for f in p["review"] if f not in (
            "license declaration not found","license text not located in package")]

def rust_toolchain_entry(out):
    version=subprocess.run(["rustc","--version"],check=True,stdout=subprocess.PIPE,text=True).stdout.split()[1]
    sysroot=Path(subprocess.run(["rustc","--print","sysroot"],check=True,stdout=subprocess.PIPE,text=True).stdout.strip())
    name="Rust standard library"
    dest=versioned_dir(out,"toolchain",name,version)
    files=[]
    for base in (sysroot/"share"/"doc"/"rust",sysroot/"share"/"doc"/"rust"/"html"):
        if not base.is_dir(): continue
        for path in sorted(base.iterdir()):
            if path.is_file() and not path.is_symlink() and is_document(path) and 0<path.stat().st_size<=MAX_DOC_BYTES:
                target=dest/("distribution-"+base.name)/path.name
                target.parent.mkdir(parents=True,exist_ok=True)
                shutil.copyfile(path,target)
                files.append(target.relative_to(out).as_posix())
    return {"ecosystem":"toolchain","name":name,"version":version,"license":"MIT OR Apache-2.0",
            "license_url":None,"repository":"https://github.com/rust-lang/rust",
            "documents":files,"review":[] if any(license_like(f) for f in files) else ["license text not located in package"]}

def write_inventory(credits, entries, rid):
    entries=sorted(entries,key=lambda p:(p["ecosystem"],p["name"].lower(),p["version"]))
    report={"schema":1,"rid":rid,
            "scope":"Cargo resolved target graph (including build/dev dependencies conservatively) and self-contained .NET published dependency manifest plus native host pack and Rust distribution attribution.",
            "packages":entries}
    out=credits/"third-party-licenses"
    (out/"inventory.json").write_text(json.dumps(report,indent=2,ensure_ascii=False)+"\n",encoding="utf-8")
    lines=["# Third-party dependency notices","",
           "This file records package declarations and the original license/notice documents found in the resolved build inputs.",
           "It is not a legal compliance certification. The maintainer must review every dependency and any flagged missing evidence before an official release.",
           "",f"Target: {rid}","",f"Inventory: {len(entries)} dependencies. Review flags: {sum(bool(p['review']) for p in entries)}.",""]
    for p in entries:
        label=p["license"] or p["license_url"] or "No declaration found"
        lines.extend([f"## {p['ecosystem']}: {p['name']} {p['version']}","",f"Declared license: {label}"])
        if p["repository"]:lines.append("Repository: "+p["repository"])
        if p["documents"]:
            lines.append("Included original documents:")
            lines.extend("- "+f"third-party-licenses/{f}" for f in p["documents"])
        if p.get("supplement_note"):
            lines.append("Supplement: "+p["supplement_note"])
            lines.extend("- Source: "+d["source"]+" ("+d["document"]+")" for d in p["supplement_sources"])
        if p.get("source_archive"):
            lines.append("Original covered source, under its own MPL license: third-party-licenses/"+p["source_archive"])
            lines.append("Source SHA-256: "+p["source_sha256"])
        if p["review"]:lines.extend("- REVIEW: "+f for f in p["review"])
        lines.append("")
    (credits/"THIRD_PARTY_NOTICES.md").write_text("\n".join(lines)+"\n",encoding="utf-8")
    from collections import Counter
    for (ecosystem,declared),count in sorted(Counter(
            (p["ecosystem"],p["license"] or p["license_url"] or "unknown") for p in entries).items()):
        print(f"LICENSE DECLARATION: {ecosystem} {declared} | {count}",flush=True)
    print(f"Third-party license inventory: {len(entries)} entries, {sum(bool(p['review']) for p in entries)} need review.",flush=True)
    for p in entries:
        if p["review"]:print(f"LICENSE REVIEW: {p['ecosystem']} {p['name']} {p['version']} ({p['license'] or p['license_url'] or 'unknown'}): {'; '.join(p['review'])}",flush=True)
    return report

def collect(root, renderer, payload, rid):
    """Called after Rust build and dotnet publish, before payload hashing."""
    credits=payload/"credits"
    out=credits/"third-party-licenses"
    out.mkdir(parents=True,exist_ok=False)
    cargo=subprocess.run(["cargo","metadata","--locked","--format-version","1",
                          "--manifest-path",str(renderer/"Cargo.toml"),"--filter-platform",TRIPLES[rid]],
                         check=True,stdout=subprocess.PIPE,text=True)
    meta=json.loads(cargo.stdout)
    deps=read_json(payload/"MatrixStudio.Desktop.deps.json")
    assets=read_json(root/"src/MatrixStudio.Desktop/obj/project.assets.json")
    dotnet=Path(shutil.which("dotnet") or "/nonexistent").resolve()
    sdk_pack_roots=[dotnet.parent/"packs"]
    # Hosted SDK layouts may expose DOTNET_ROOT separate from the launcher.
    for env in ("DOTNET_ROOT","DOTNET_ROOT_X64","DOTNET_ROOT_ARM64"):
        if os.environ.get(env):sdk_pack_roots.append(Path(os.environ[env])/"packs")
    records=cargo_entries(meta,out)+nuget_entries(deps,assets,out,rid,sdk_pack_roots)
    if not records: raise ValueError("Dependency inventory is unexpectedly empty.")
    records.append(rust_toolchain_entry(out))
    apply_supplements(root,out,records)
    return write_inventory(credits,records,rid)
