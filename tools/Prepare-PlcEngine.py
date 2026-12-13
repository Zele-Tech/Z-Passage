#!/usr/bin/env python3
"""Copy the maintained, already integrated engine into an isolated build tree."""
import argparse
from pathlib import Path
import shutil
ROOT=Path(__file__).resolve().parents[1]
if __name__=='__main__':
    p=argparse.ArgumentParser(); p.add_argument('--output',type=Path,required=True); a=p.parse_args()
    src=ROOT/'engine-source'; target=a.output.resolve()
    if target.exists(): raise SystemExit(f'Will not overwrite: {target}')
    if not (src/'LICENCE.TXT').is_file() or not (src/'vncviewer/PlcNativeDialog.h').is_file():
        raise SystemExit('Integrated PLC engine missing')
    if target.is_relative_to(src): raise SystemExit('Build directory cannot be inside source')
    shutil.copytree(src,target)
    print(f'Integrated PLC engine prepared: {target}')
