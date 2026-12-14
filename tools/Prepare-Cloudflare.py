#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Prepare a signed candidate locally, never deploy or upload anything."""
import importlib.util
import os
from pathlib import Path
import shutil
import sys

ROOT=Path(__file__).resolve().parents[1]

def load(name):
    spec=importlib.util.spec_from_file_location(name,ROOT/'tools'/f'{name}.py')
    module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
    return module

def main():
    checks=load('Release-Checks'); draft=load('GitHub-Draft'); publisher=load('Publish-Release')
    version,display,files=draft.verify_export(checks,publisher)
    marker=checks.jsonfile(ROOT/'installer_output/github-export.json')
    cf=Path(marker['cloudflare'])
    if cf.is_symlink() or not cf.is_dir(): raise ValueError('Missing Cloudflare staging folder')
    expected_cf=files[0].parent.parent/'ZA-CLOUDFLARE'
    if not expected_cf.is_dir() or not cf.samefile(expected_cf):
        raise ValueError('Cloudflare staging folder does not match the build')
    r2=cf/'R2-PRIVATE'
    for arch,source in zip(('ARM64','x64'),files[:2]):
        name=f'Z-Passage-V{version}-Setup-{arch}.exe'
        if checks.digest(r2/name)!=checks.digest(source) or checks.digest(r2/name)!=marker['cloudflare_sha256'][name]:
            raise ValueError('Cloudflare asset hash differs: '+name)
    if not shutil.which('openssl'): raise ValueError('OpenSSL is required on PATH; use the existing installation')
    key=Path(os.environ['LOCALAPPDATA'])/'Zele-Tech/Z-Passage-ReleaseKeys/zp-update-private.pem'
    if not key.is_file():
        value=input('Full path to the EXISTING encrypted update signing PEM: ').strip().strip('"')
        if not value: raise ValueError('No existing key selected; nothing generated')
        key=Path(value)
    if not key.is_file(): raise ValueError('Existing signing key not found; do not create another')
    output=cf/'POTPISANI-KANDIDAT-NE-OBJAVLJIVATI'
    if output.exists(): raise ValueError('Signed candidate already exists; inspect it, no overwrite')
    print('Local preparation only; stable metadata will NOT be uploaded.')
    if input('Type SIGN to confirm: ').strip()!='SIGN': return
    notes=f'Z-Passage {display}: versioned release candidate and corrected password-key service.'
    prepare=load('Prepare-UpdateRelease')
    prepare.prepare(version,files[0],files[1],notes,key,ROOT/'branding/update-public.pem',output)
    publisher.run(sys.executable,ROOT/'tools/Verify-UpdateRelease.py','--public-key',ROOT/'branding/update-public.pem','--directory',output)
    print('PASS: signed candidate verified locally. Do not upload stable metadata before public-release review.')

if __name__=='__main__':
    try: main()
    except Exception as exc:
        print('ERROR: '+str(exc),file=sys.stderr);sys.exit(1)
