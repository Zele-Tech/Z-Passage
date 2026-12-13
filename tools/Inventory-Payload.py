#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Record exact distributed payload hashes and native DLL package owners for licence review."""
import argparse, hashlib, json, subprocess
from pathlib import Path

def inventory(payload, prefix, pacman, arch):
    entries=[]
    for f in sorted(payload.rglob('*')):
        if not f.is_file(): continue
        if f.is_symlink(): raise ValueError(f'Unexpected payload symlink: {f}')
        rel=f.relative_to(payload).as_posix()
        entry={'path':rel,'size':f.stat().st_size,'sha256':hashlib.sha256(f.read_bytes()).hexdigest()}
        if rel.lower().startswith('engine/') and f.suffix.lower()=='.dll':
            source=prefix/'bin'/f.name
            if source.is_file() and hashlib.sha256(source.read_bytes()).hexdigest()==entry['sha256']:
                query=subprocess.run([str(pacman),'-Qoq',f'/{prefix.name}/bin/{f.name}'],capture_output=True,text=True,check=False)
                owner=query.stdout.strip().splitlines()
                if query.returncode==0 and len(owner)==1:
                    version=subprocess.run([str(pacman),'-Q',owner[0]],capture_output=True,text=True,check=False)
                    if version.returncode==0: entry['msys2_package']=version.stdout.strip()
            if 'msys2_package' not in entry: entry['review_required']='Native DLL owner/version not verified'
        entries.append(entry)
    return {'schema':1,'architecture':arch,'status':'development-only; dependency licence/source review required','files':entries}

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--payload',type=Path,required=True);p.add_argument('--prefix',type=Path,required=True);p.add_argument('--pacman',type=Path,required=True);p.add_argument('--arch',choices=['ARM64','x64'],required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args()
    if not a.payload.is_dir(): raise SystemExit('Missing payload')
    report=inventory(a.payload,a.prefix,a.pacman,a.arch)
    a.output.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(f'Inventory: {len(report["files"])} files; {sum("review_required" in x for x in report["files"])} unresolved native DLLs. NOT release approval.')
