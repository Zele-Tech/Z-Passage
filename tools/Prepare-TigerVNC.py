#!/usr/bin/env python3
"""Reconstruct a clean TigerVNC tree and apply the ordered patch series.
A candidate upgrade requires an explicit archive SHA256; never overwrite.
"""
import argparse
import hashlib
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
ARCHIVE = ROOT / 'upstream' / 'tigervnc-1.16.2.zip'
SHA256 = 'f3e59267053065462fc17f86952bfed3b02f79cd7102b46be3de1ad42c484537'

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, default=ROOT / 'work' / 'tigervnc-1.16.2')
    parser.add_argument('--archive', type=Path, default=ARCHIVE)
    parser.add_argument('--sha256', help='Required for any non-bundled archive')
    args = parser.parse_args()
    target = args.output.resolve()
    if target.exists():
        raise SystemExit(f'Will not overwrite: {target}')
    digest = args.sha256 or (SHA256 if args.archive.resolve() == ARCHIVE.resolve() else None)
    if not digest or not re.fullmatch(r'[0-9a-fA-F]{64}', digest):
        raise SystemExit('Provide expected SHA256 for candidate archive')
    if hashlib.sha256(args.archive.read_bytes()).hexdigest() != digest.lower():
        raise SystemExit('Upstream archive SHA256 mismatch')
    patches = sorted((ROOT/'patches').glob('[0-9][0-9][0-9][0-9]-*.patch'))
    if not patches:
        raise SystemExit('No patches found')
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as temp:
        with zipfile.ZipFile(args.archive) as archive:
            roots=set()
            for entry in archive.infolist():
                path = PurePosixPath(entry.filename)
                if (not path.parts or path.is_absolute() or '..' in path.parts or '\\' in entry.filename
                    or ':' in entry.filename or stat.S_ISLNK(entry.external_attr >> 16)):
                    raise SystemExit(f'Unexpected archive path: {entry.filename}')
                roots.add(path.parts[0])
            if len(roots)!=1 or not re.fullmatch(r'tigervnc-[A-Za-z0-9.\-]+', next(iter(roots))):
                raise SystemExit('Expected one TigerVNC source root')
            archive.extractall(temp)
        src = Path(temp) / roots.pop()
        if not (src/'vncviewer'/'CConn.cxx').is_file() or not (src/'LICENCE.TXT').is_file():
            raise SystemExit('Not a TigerVNC source tree')
        for patch in patches:
            print(f'Checking {patch.name}', flush=True)
            subprocess.run(['git','apply','--check',str(patch)], cwd=src, check=True)
            subprocess.run(['git','apply',str(patch)], cwd=src, check=True)
        shutil.copyfile(ROOT / "manager/ZPassage/Assets/Z-Passage.ico", src / "media/icons/z-passage.ico")
        # The integrated 1.16.2 fork ships these four text files with CRLF.
        # Reproduce exact bytes after applying LF patches, without changing code.
        if digest.lower() == SHA256:
            for rel in ('FORK_CHANGES.md', 'vncviewer/DesktopWindow.cxx', 'vncviewer/PlcAuthDialog.h', 'vncviewer/PlcWindowAppearance.h'):
                file = src / rel
                file.write_bytes(file.read_bytes().replace(b'\r\n', b'\n').replace(b'\n', b'\r\n'))
        shutil.move(str(src), str(target))
    print(f'Patched upstream: {target}')
    print('Patch success does NOT prove build or runtime compatibility.')

if __name__ == '__main__':
    main()
