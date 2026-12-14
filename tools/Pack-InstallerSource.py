#!/usr/bin/env python3
"""Pack the build's source, never user settings, binaries from work/build, or caches."""
import argparse
import base64
import re
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
ROOT = Path(__file__).resolve().parents[1]
TOP = ('branding', 'docs', 'installer', 'manager', 'patches', 'tests', 'tools', 'upstream', 'engine-source')
FILES = ('BUILD.cmd', 'PUBLISH.cmd', 'ROLLBACK.cmd', 'AZURIRAJ-GITHUB.cmd', 'PRIPREMI-CLOUDFLARE.cmd', 'global.json', 'LICENSE', 'LICENSE-MIT.txt', 'COPYRIGHT.md', 'README.md', 'CHANGELOG.md', 'SECURITY.md', 'CONTRIBUTING.md', '.gitignore', '.gitattributes')
SKIP = {'bin', 'obj', '__pycache__', '.git', '.vs', 'build', 'work', 'installer_output', 'credentials', 'secrets', 'oauth-tokens', 'previews', 'previews-v2', 'previews-cloud-v2', 'diagnostics', 'private-handoff', 'legacy', 'release-staging', '.venv', 'node_modules'}
PUBLIC_DOCS = {'docs/BUILD.md', 'docs/PUBLISH.md', 'docs/GOOGLE_SYNC_SETUP.md', 'docs/RELEASE_CHECKLIST.md', 'docs/site/index.html', 'docs/site/icon.png', 'docs/site/style.css', 'docs/site/robots.txt', 'docs/site/sitemap.xml', 'docs/site/download/index.html', 'docs/site/licenses/index.html', 'docs/site/privacy/index.html', 'docs/site/terms/index.html', 'docs/site-integration/README.md', 'docs/site-integration/updates.mjs'}
PUBLIC_DOCS.update({
    'docs/site-hr-en/_headers',
    'docs/site-hr-en/_redirects',
    'docs/site-hr-en/app.js',
    'docs/site-hr-en/desktop-demo.css',
    'docs/site-hr-en/en/download/index.html',
    'docs/site-hr-en/en/index.html',
    'docs/site-hr-en/en/licenses/index.html',
    'docs/site-hr-en/en/privacy/index.html',
    'docs/site-hr-en/en/screenshots/index.html',
    'docs/site-hr-en/en/terms/index.html',
    'docs/site-hr-en/hr/download/index.html',
    'docs/site-hr-en/hr/index.html',
    'docs/site-hr-en/hr/licenses/index.html',
    'docs/site-hr-en/hr/privacy/index.html',
    'docs/site-hr-en/hr/screenshots/index.html',
    'docs/site-hr-en/hr/terms/index.html',
    'docs/site-hr-en/icon.png',
    'docs/site-hr-en/images/plc-devices-en.jpg',
    'docs/site-hr-en/images/plc-devices-hr.jpg',
    'docs/site-hr-en/images/reconnect-connected-en.jpg',
    'docs/site-hr-en/images/reconnect-connected-hr.jpg',
    'docs/site-hr-en/images/reconnect-lost-en.jpg',
    'docs/site-hr-en/images/reconnect-lost-hr.jpg',
    'docs/site-hr-en/images/reconnect-negotiating-en.jpg',
    'docs/site-hr-en/images/reconnect-negotiating-hr.jpg',
    'docs/site-hr-en/images/reconnect-restored-en.jpg',
    'docs/site-hr-en/images/reconnect-restored-hr.jpg',
    'docs/site-hr-en/index.html',
    'docs/site-hr-en/language.js',
    'docs/site-hr-en/style.css',
    'docs/site-hr-en/theme.js',
})
PUBLIC_DOCS.update(rel.replace('docs/site-hr-en/', 'docs/site-public/') for rel in list(PUBLIC_DOCS) if rel.startswith('docs/site-hr-en/'))
PUBLIC_DOCS.update({'docs/site-public/release.js','docs/site-public/robots.txt','docs/site-public/sitemap.xml'})
PRIVATE_DOCS = {'docs/GOOGLE_DEPLOYMENT_STATUS.md', 'docs/DOBROVOLJNA_PODRSKA_PLAN.md', 'docs/AKTIVNI_ZADACI.md', 'docs/DEVELOPMENT_CHECKPOINT.md'}
PRIVATE_NAMES = {'google-oauth.local.json','google-oauth.production.json','client_secret.json','tokens.json','profiles.json','profiles.json.bak','google-sync-state.local.json','preview-pending.local.json','sync-operation.lock','account-display.bin','sync-diagnostics.log'}
def is_private(path):
    name=path.name.lower()
    return name in PRIVATE_NAMES or name.startswith(('google-sync-state.local.json.','preview-pending.local.json.')) or name.startswith('client_secret_') or name.endswith(('.pfx','.p12','.pem','.key','.zvp')) or name.endswith(('.log','.exe','.dll','.msi','.msix','.pdb','.bak','.tmp','.kdbx','.ppk')) or name in {'.npmrc','.pypirc','.netrc','id_rsa','id_ed25519','.awscredentials'} or name == '.env' or name.startswith(('.env.', '.dev.vars'))
def is_public_update_key(root, path):
    # Only the one exact, bounded, public SPKI PEM resource may bypass the private-file ban.
    if path.relative_to(root).as_posix() != 'branding/update-public.pem' or path.is_symlink() or not path.is_file():
        return False
    if path.stat().st_size > 16384:
        return False
    match = re.fullmatch(rb'-----BEGIN PUBLIC KEY-----\s+([A-Za-z0-9+/=\r\n]+)\s*-----END PUBLIC KEY-----\s*', path.read_bytes())
    if not match:
        return False
    try:
        der = base64.b64decode(re.sub(rb'\s+', b'', match.group(1)), validate=True)
    except ValueError:
        return False
    # Validate the exact RSA SubjectPublicKeyInfo structure, not just the PEM label.
    # A mislabeled PKCS#8 private key must never pass this check.
    def tlv(data, offset, tag):
        if offset + 2 > len(data) or data[offset] != tag:
            raise ValueError('DER tag')
        length = data[offset + 1]
        start = offset + 2
        if length & 0x80:
            n = length & 0x7f
            if not 1 <= n <= 3 or start+n > len(data) or data[start] == 0:
                raise ValueError('DER length')
            length = int.from_bytes(data[start:start+n], 'big')
            if length < 128:
                raise ValueError('Noncanonical DER length')
            start += n
        end = start + length
        if end > len(data):
            raise ValueError('Truncated DER')
        return data[start:end], end
    try:
        spki, end = tlv(der, 0, 0x30)
        if end != len(der): return False
        alg, pos = tlv(spki, 0, 0x30)
        if alg not in (bytes.fromhex('06092a864886f70d0101010500'), bytes.fromhex('06092a864886f70d010101')): return False
        bits, end = tlv(spki, pos, 0x03)
        if end != len(spki) or not bits or bits[0] != 0: return False
        key, end = tlv(bits, 1, 0x30)
        if end != len(bits): return False
        modulus, pos = tlv(key, 0, 0x02)
        exponent, end = tlv(key, pos, 0x02)
        if end != len(key) or not modulus or not exponent or modulus[0] & 0x80 or exponent[0] & 0x80: return False
        m, e = int.from_bytes(modulus, 'big'), int.from_bytes(exponent, 'big')
        return 2048 <= m.bit_length() <= 8192 and m % 2 == 1 and 3 <= e <= 0xffffffff and e % 2 == 1
    except ValueError:
        return False

# Only explicitly approved public documentation is included, even in a development tree.
def private_document(root, path):
    rel = path.relative_to(root).as_posix()
    return rel.startswith('docs/') and rel not in PUBLIC_DOCS

def public_files(root):
    files = [root / f for f in FILES]
    for directory in TOP:
        for p in (root / directory).rglob('*'):
            if SKIP.intersection(part.lower() for part in p.relative_to(root).parts):
                continue
            if p.is_symlink():
                raise ValueError(f'Symlink in public source: {p.relative_to(root)}')
            if p.is_file() and not private_document(root, p):
                files.append(p)
    for required in ('upstream/tigervnc-1.16.2.zip', 'patches/0010-configurable-reconnect.patch', 'engine-source/LICENCE.TXT', 'engine-source/vncviewer/PlcNativeDialog.h'):
        if not (root / required).is_file():
            raise ValueError('Missing corresponding source: ' + required)
    for file in files:
        rel = file.relative_to(root).as_posix()
        if file.is_symlink() or not file.is_file():
            raise ValueError(f'Unexpected or missing source file: {rel}')
        if any(parent.is_symlink() for parent in file.parents if parent != root and root in parent.parents):
            raise ValueError(f'Symlink parent: {rel}')
        if is_private(file) and not is_public_update_key(root, file):
            raise ValueError(f'Private file in source tree: {rel}')
        if file.suffix.lower() in {'.zip', '.7z', '.rar', '.tar', '.gz'} and rel != 'upstream/tigervnc-1.16.2.zip':
            raise ValueError(f'Unexpected archive: {rel}')
    return sorted(files)

def pack(root, output, include_handoff=False):
    if include_handoff:
        raise ValueError('Private development archives must be backed up separately; this tool only creates public source.')
    if output.exists():
        raise FileExistsError(output)
    files = public_files(root)
    with ZipFile(output, 'x', ZIP_DEFLATED) as z:
        for file in files:
            z.write(file, (Path(root.name) / file.relative_to(root)).as_posix())
    with ZipFile(output) as z:
        if z.testzip() is not None:
            raise ValueError('Source ZIP integrity failed')
    print(f'Source bundle verified: {output}')
if __name__ == '__main__':
    p=argparse.ArgumentParser()
    action=p.add_mutually_exclusive_group(required=True)
    action.add_argument('--output', type=Path)
    action.add_argument('--verify-update-key', action='store_true')
    p.add_argument('--include-handoff', action='store_true'); a=p.parse_args()
    if a.verify_update_key:
        if not is_public_update_key(ROOT, ROOT/'branding/update-public.pem'):
            p.exit(1, 'Invalid RSA public update key; refusing publication.\n')
        print('RSA public update key structure verified.')
    else:
        pack(ROOT, a.output, a.include_handoff)
