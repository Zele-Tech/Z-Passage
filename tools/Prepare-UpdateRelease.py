#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Prepare an offline signed update directory. Requires Python 3 and a supported OpenSSL 3.x or 4.x on PATH.
Never generates, copies or uploads a private key; never overwrites an output directory.
The caller must independently verify both installers on their target architectures.
"""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

ORIGIN = 'https://z-passage.zele-tech.com/updates/'
MAX_SIZE = 512 * 1024 * 1024


def openssl(*args):
    subprocess.run(['openssl', *map(str, args)], check=True)


def prepare(version, arm64, x64, notes, private_key, public_key, output):
    if not re.fullmatch(r'(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})', version):
        raise ValueError('Expected stable version MAJOR.MINOR.PATCH')
    output = Path(output).resolve()
    if output.exists():
        raise FileExistsError(output)
    root = Path(__file__).resolve().parents[1]
    private_key = Path(private_key).resolve(strict=True)
    public_key = Path(public_key).resolve(strict=True)
    if private_key.is_relative_to(root) or private_key.is_relative_to(output):
        raise ValueError('Private key must stay outside the project and output')
    if len(notes.encode('utf-16-le')) // 2 > 20000:
        raise ValueError('Release notes too long')
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.zp-release-', dir=output.parent) as temp:
        stage = Path(temp) / 'release'
        stage.mkdir()
        assets = []
        for arch, source in [('ARM64', arm64), ('x64', x64)]:
            name = f'Z-Passage-V{(version[:-2] if version.endswith('.0') else version)}-Setup-{arch}.exe'
            source = Path(source)
            major, minor, patch = map(int, version.split('.'))
            human = f'Z-Passage-V{major}.{minor:02d}' + (f'.{patch}' if patch else '') + f'-Setup-{arch}.exe'
            if source.name not in (name, human) or not source.is_file() or not 0 < source.stat().st_size <= MAX_SIZE:
                raise ValueError(f'Invalid installer: {name}')
            target = stage / name
            shutil.copyfile(source, target)
            size = target.stat().st_size
            if not 0 < size <= MAX_SIZE:
                raise ValueError('Invalid copied installer size')
            digest = hashlib.sha256()
            with target.open('rb') as stream:
                if stream.read(2) != b'MZ':
                    raise ValueError('Installer lacks MZ header')
                stream.seek(0)
                for chunk in iter(lambda: stream.read(1024 * 1024), b''):
                    digest.update(chunk)
            assets.append(dict(architecture=arch, filename=name, url=ORIGIN + name, size=size, sha256=digest.hexdigest()))
        manifest = stage / 'stable.json'
        signature = stage / 'stable.sig'
        manifest.write_bytes(json.dumps(dict(schema=1, product='Z-Passage', channel='stable', version=version, notes=notes, assets=assets), ensure_ascii=False, indent=2).encode('utf-8'))
        # .NET RSASignaturePadding.Pss uses a salt the size of the digest.
        options = ('-sigopt', 'rsa_padding_mode:pss', '-sigopt', 'rsa_pss_saltlen:digest')
        openssl('dgst', '-sha256', '-sign', private_key, *options, '-out', signature, manifest)
        openssl('dgst', '-sha256', '-verify', public_key, *options, '-signature', signature, manifest)
        (stage / 'stable.bundle.json').write_text(json.dumps({
            'manifest': base64.b64encode(manifest.read_bytes()).decode('ascii'),
            'signature': base64.b64encode(signature.read_bytes()).decode('ascii')
        }, separators=(',', ':')), encoding='utf-8')
        if output.exists():
            raise FileExistsError(output)
        stage.rename(output)
    return output


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for arg in ('version', 'arm64', 'x64', 'notes-file', 'private-key', 'public-key', 'output'):
        p.add_argument('--' + arg, required=True)
    a = p.parse_args()
    print(prepare(a.version, a.arm64, a.x64, Path(a.notes_file).read_text(encoding='utf-8'), a.private_key, a.public_key, a.output))

if __name__ == '__main__':
    main()
