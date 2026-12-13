#!/usr/bin/env python3
"""Verify exact fork contents against the bundled upstream archive and ordered patches."""
import hashlib
from pathlib import Path
import subprocess, sys, tempfile
ROOT=Path(__file__).resolve().parents[1]
def manifest(folder):
    return {p.relative_to(folder).as_posix():hashlib.sha256(p.read_bytes()).hexdigest()
            for p in folder.rglob('*') if p.is_file() and '.git' not in p.relative_to(folder).parts}
if __name__=='__main__':
    with tempfile.TemporaryDirectory() as tmp:
        reconstructed=Path(tmp)/'candidate'
        subprocess.run([sys.executable,str(ROOT/'tools/Prepare-TigerVNC.py'),'--output',str(reconstructed)],check=True)
        a,b=manifest(reconstructed),manifest(ROOT/'engine-source')
        diff=[k for k in sorted(a.keys()|b.keys()) if a.get(k)!=b.get(k)]
        if diff:
            print('Different paths:',*diff,sep='\n');sys.exit(1)
        print(f'Fork reproducible: {len(a)} identical files')
