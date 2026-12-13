#!/usr/bin/env python3
"""Collect missing upstream notices from the previously verified exact MSYS2 sources.
Not legal clearance. Fail closed for changed versions or missing sources.
"""
import argparse, hashlib, json, os, re, subprocess, tempfile
from pathlib import Path, PurePosixPath

NAMES = {"gmp", "gnutls", "nettle", "libidn2", "p11-kit"}
ARCHIVE = re.compile(r"\.(?:tar(?:\.(?:gz|bz2|xz|zst|lz|lzma))?|tgz|tbz2|txz)$", re.I)
NOTICE = re.compile(r"^(?:COPYING|LICEN[CS]E|NOTICE|COPYRIGHT|AUTHORS)(?:[._-].*)?$", re.I)
def sha(path):
    h=hashlib.sha256()
    with path.open("rb") as f:
        for b in iter(lambda:f.read(1024*1024), b""): h.update(b)
    return h.hexdigest()
def run(tar, *args):
    return subprocess.check_output([str(tar), *map(str,args)])
def members(tar, archive):
    return run(tar, "-tf", archive).decode("utf-8").splitlines()
def extract(tar, archive, name):
    return run(tar, "-xOf", archive, "--", name)
def collect(tar, archive, dest, package):
    count=0
    with tempfile.TemporaryDirectory() as td:
        for i, name in enumerate(members(tar,archive)):
            base=PurePosixPath(name).name
            if not ARCHIVE.search(base): continue
            inner=Path(td)/f"{i}-{base}"
            inner.write_bytes(extract(tar,archive,name))
            for member in members(tar,inner):
                q=PurePosixPath(member)
                if q.is_absolute() or ".." in q.parts or not NOTICE.fullmatch(q.name): continue
                if member.endswith("/") or "\\" in member or ":" in member: continue
                # Preserve directory context; include full upstream notices, not excerpts.
                data=extract(tar,inner,member)
                if not data: continue
                target=dest/f"{i}-{base}"/Path(*q.parts)
                target.parent.mkdir(parents=True,exist_ok=True)
                target.write_bytes(data)
                count+=1
        if not count: raise ValueError(f"No upstream licence texts found: {package}")
    return count
def main():
    p=argparse.ArgumentParser()
    p.add_argument("--inventory",type=Path,required=True)
    p.add_argument("--notices",type=Path,required=True)
    p.add_argument("--tar",type=Path,required=True)
    a=p.parse_args()
    manifest=json.loads(Path(__file__).with_name("Verified-Dependency-Sources.json").read_text())
    project=Path(__file__).resolve().parents[1]
    configured=os.environ.get("ZPASSAGE_DEPENDENCY_SOURCES")
    candidates=[Path(configured)] if configured else [project.parent/"Dependency-Sources", project/"Dependency-Sources"]
    root=next((d for d in candidates if d.is_dir()),None)
    if root is None:
        raise ValueError("Dependency-Sources folder not found. Extract this complete project next to Dependency-Sources inside PRIVATE-COMPLETE, or set ZPASSAGE_DEPENDENCY_SOURCES.")
    inv=json.loads(a.inventory.read_text(encoding="utf-8-sig"))
    packages={x["msys2_package"] for x in inv["files"] if "msys2_package" in x}
    if any("review_required" in x for x in inv["files"]): raise ValueError("Unresolved native DLL")
    records=[]
    for pkg in sorted(packages):
        ident,version=pkg.split()
        short=re.sub(r"^mingw-w64-(?:clang-aarch64|ucrt-x86_64)-","",ident)
        if short not in NAMES: continue
        matches=[s for s in manifest["sources"] if ident in s["packages"] and s["file"]==f"mingw-w64-{short}-{version}.src.tar.zst"]
        if len(matches)!=1: raise ValueError(f"New dependency version requires review: {pkg}")
        s=matches[0]
        archive=root/s["file"]
        sig=root/(s["file"]+".sig")
        if sha(archive)!=s["sha256"] or sha(sig)!=s["signature_sha256"]:
            raise ValueError(f"Source/signature hash mismatch: {pkg}")
        count=collect(a.tar,archive,a.notices/"MSYS2-licenses"/short, pkg)
        records.append({"package":pkg,"source":s["file"],"sha256":s["sha256"],"notice_files":count})
        print(f"PASS: {pkg}: {count} upstream notice files")
    if len(records)!=5: raise ValueError("Expected five previously reviewed missing-notice packages")
    (a.notices/"Supplemental-Notices.json").write_text(json.dumps(records,indent=2)+"\n",encoding="utf-8")
if __name__=="__main__": main()
