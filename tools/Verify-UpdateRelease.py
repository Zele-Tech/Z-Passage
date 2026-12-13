#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Verify an offline release or the fixed production HTTPS feed using the public key only.
No upload, login, executable launch or installation; no redirects. Remote verification
streams installers to hash them without storing them. Run after deployment.
"""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import re
import subprocess
import tempfile
import urllib.request

ORIGIN = 'https://z-passage.zele-tech.com/updates/'
MAX_ASSET = 512 * 1024 * 1024


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('Duplicate manifest property')
        result[key] = value
    return result


def verify(public_key, directory=None):
    public_key = Path(public_key).resolve(strict=True)
    if not public_key.is_file() or not 0 < public_key.stat().st_size <= 16384:
        raise ValueError('Invalid public key size')
    raw_key = public_key.read_bytes()
    if not re.fullmatch(rb'-----BEGIN PUBLIC KEY-----\s+[A-Za-z0-9+/=\r\n]+\s*-----END PUBLIC KEY-----\s*', raw_key):
        raise ValueError('Expected public SPKI PEM only')
    if directory is not None:
        directory = Path(directory).resolve(strict=True)
        if not directory.is_dir():
            raise ValueError('Expected release directory')
    opener = urllib.request.build_opener(NoRedirect())

    def open_file(name):
        if not re.fullmatch(r'[A-Za-z0-9.\-]+', name):
            raise ValueError('Invalid filename')
        if directory is not None:
            p = directory / name
            if p.is_symlink() or not p.is_file():
                raise ValueError('Missing or unsafe release file: ' + name)
            return p.open('rb')
        req = urllib.request.Request(ORIGIN + name, headers={'Accept-Encoding': 'identity', 'User-Agent': 'Z-Passage-release-verifier/1', 'Cache-Control': 'no-cache'})
        return opener.open(req, timeout=30)

    def small(name, limit):
        with open_file(name) as stream:
            data = stream.read(limit + 1)
        if not 0 < len(data) <= limit:
            raise ValueError('Invalid file size: ' + name)
        return data

    manifest = small('stable.json', 256 * 1024)
    signature = small('stable.sig', 1024)
    # Verify the exact bytes before interpreting the untrusted manifest.
    with tempfile.TemporaryDirectory(prefix='zp-verify-') as tmp:
        p = Path(tmp)
        (p/'manifest').write_bytes(manifest)
        (p/'sig').write_bytes(signature)
        (p/'public.pem').write_bytes(raw_key)
        key_info = subprocess.run(['openssl', 'rsa', '-pubin', '-in', str(p/'public.pem'), '-text', '-noout'], check=True, capture_output=True).stdout
        match = re.search(rb'Public-Key: \((\d+) bit\)', key_info)
        if not match or not 2048 <= int(match[1]) <= 8192:
            raise ValueError('RSA key must be 2048–8192 bits')
        subprocess.run(['openssl', 'dgst', '-sha256', '-verify', str(p/'public.pem'), '-sigopt', 'rsa_padding_mode:pss', '-sigopt', 'rsa_pss_saltlen:digest', '-signature', str(p/'sig'), str(p/'manifest')], check=True, capture_output=True)
    if directory is not None and (directory / 'stable.bundle.json').exists():
        bundle = json.loads(small('stable.bundle.json', 384 * 1024), object_pairs_hook=unique_object)
        if (set(bundle) != {'manifest', 'signature'} or
            base64.b64decode(bundle['manifest'], validate=True) != manifest or
            base64.b64decode(bundle['signature'], validate=True) != signature):
            raise ValueError('The release bundle differs from the signed manifest')
    data = json.loads(manifest, object_pairs_hook=unique_object)
    if type(data['schema']) is not int or data['schema'] != 1 or data['product'] != 'Z-Passage' or data['channel'] != 'stable':
        raise ValueError('Unexpected release identity')
    version = data['version']
    if not isinstance(version, str) or not re.fullmatch(r'(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})', version):
        raise ValueError('Invalid stable version')
    if not isinstance(data['notes'], str) or len(data['notes'].encode('utf-16-le')) // 2 > 20000:
        raise ValueError('Invalid release notes')
    assets = data['assets']
    if not isinstance(assets, list) or len(assets) != 2 or {a['architecture'] for a in assets} != {'ARM64', 'x64'}:
        raise ValueError('Expected exactly two distinct architecture assets')
    for asset in assets:
        name = f'Z-Passage-V{(version[:-2] if version.endswith('.0') else version)}-Setup-{asset["architecture"]}.exe'
        size, sha = asset['size'], asset['sha256']
        if asset['filename'] != name or asset['url'] != ORIGIN + name or type(size) is not int or not 0 < size <= MAX_ASSET or not isinstance(sha, str) or not re.fullmatch('[0-9a-fA-F]{64}', sha):
            raise ValueError('Invalid asset metadata')
        count, digest = 0, hashlib.sha256()
        with open_file(name) as stream:
            first = stream.read(2)
            if first != b'MZ':
                raise ValueError('Missing MZ header: ' + name)
            count = len(first)
            digest.update(first)
            while chunk := stream.read(1024 * 1024):
                count += len(chunk)
                if count > size:
                    raise ValueError('Asset exceeds signed size: ' + name)
                digest.update(chunk)
        if count != size or digest.hexdigest() != sha.lower():
            raise ValueError('Asset does not match signed manifest: ' + name)
        print(f'PASS {name}: {count} bytes SHA256={digest.hexdigest()}')
    print(f'PASS Z-Passage {version}: signature and both asset digests verified')
    return version


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--public-key', required=True)
    group = p.add_mutually_exclusive_group(required=True)
    group.add_argument('--directory')
    group.add_argument('--remote', action='store_true')
    args = p.parse_args()
    verify(args.public_key, args.directory)
