#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Prepare and verify an existing build, then optionally publish to GitHub and R2."""

import argparse
import base64
import hashlib
import importlib.util
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import urllib.request
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
ORIGIN = 'https://z-passage.zele-tech.com/updates/'
BUNDLE = 'stable.bundle.json'
PUBLIC_KEY = ROOT / 'branding/update-public.pem'


def run(*command):
    subprocess.run([str(arg) for arg in command], check=True)


def captured(*command):
    return subprocess.run([str(arg) for arg in command], capture_output=True, text=True)


def version_tuple(value):
    if not isinstance(value, str) or not re.fullmatch(r'(0|[1-9][0-9]{0,3})(\.(0|[1-9][0-9]{0,3})){2}', value):
        raise ValueError('Invalid stable version')
    return tuple(map(int, value.split('.')))


def current_version(raw):
    data = json.loads(raw)
    if data.get('product') != 'Z-Passage' or data.get('channel') != 'stable':
        raise ValueError('Unexpected release identity')
    return version_tuple(data['version'])


def verify_source(path):
    spec = importlib.util.spec_from_file_location('public_pack', ROOT / 'tools/Pack-InstallerSource.py')
    pack = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(pack)
    expected = {p.relative_to(ROOT).as_posix(): p for p in pack.public_files(ROOT)}
    with ZipFile(path) as source:
        seen = set()
        for entry in source.infolist():
            parts = entry.filename.split('/')
            if len(parts) < 2 or any(p in {'', '.', '..'} or '\\' in p for p in parts):
                raise ValueError('Invalid source archive path')
            rel = '/'.join(parts[1:])
            if rel in seen or rel not in expected:
                raise ValueError('Unexpected or duplicate public source file: ' + rel)
            seen.add(rel)
            with source.open(entry) as archived, expected[rel].open('rb') as local:
                if hashlib.file_digest(archived, 'sha256').digest() != hashlib.file_digest(local, 'sha256').digest():
                    raise ValueError('Staged source differs from current source: ' + rel)
        if seen != expected.keys() or source.testzip() is not None:
            raise ValueError('Incomplete or invalid corresponding source archive')



def git_bytes(*command):
    return subprocess.check_output(['git', '-C', str(ROOT), *command])


def source_blobs(source):
    with ZipFile(source) as archive:
        result = {}
        for entry in archive.infolist():
            data = archive.read(entry)
            result[entry.filename.split('/', 1)[1]] = hashlib.sha1(
                f'blob {len(data)}\0'.encode('ascii') + data).hexdigest()
        return result


def commit_blobs(ref):
    result = {}
    for item in git_bytes('ls-tree', '-r', '-z', ref).split(b'\0'):
        if not item:
            continue
        meta, name = item.split(b'\t', 1)
        mode, kind, digest = meta.decode('ascii').split()
        if kind != 'blob' or mode not in ('100644', '100755'):
            raise ValueError('Unexpected Git tree entry')
        result[name.decode('utf-8')] = digest
    return result


def verify_git(source, tag, sync=False):
    expected = source_blobs(source)
    # Use a fully qualified ref and brace-free arguments: MSYS Git can
    # expand revision braces when launched by a native Windows process.
    tag_ref = 'refs/tags/' + tag
    origin = git_bytes('remote', 'get-url', 'origin').decode().strip()
    if origin != 'https://github.com/Zele-Tech/Z-Passage.git':
        raise ValueError('Unexpected Git remote; publication refused')
    if git_bytes('rev-parse', '--abbrev-ref', 'HEAD').decode().strip() != 'main':
        raise ValueError('Use the main branch of the public source checkout')
    if sync:
        # Only stage validated source paths. Never run git add . or push force.
        tracked = {p.decode('utf-8') for p in git_bytes('ls-files', '-z').split(b'\0') if p}
        if tracked - expected.keys():
            raise ValueError('Unexpected tracked files; review manually before publication')
        if git_bytes('diff', '--cached', '--name-only', '-z'):
            raise ValueError('Review or unstage existing staged changes first')
        # Refuse a pre-existing tag with a different source before changing main.
        old = captured('git', '-C', ROOT, 'rev-parse', '--verify', tag_ref)
        if old.returncode == 0 and commit_blobs(tag_ref) != expected:
            raise ValueError('Existing local tag has different source')
        paths = sorted(expected)
        for start in range(0, len(paths), 40):
            run('git', '-C', ROOT, 'add', '-f', '--', *paths[start:start+40])
        index = {}
        for row in git_bytes('ls-files', '--stage', '-z').split(b'\0'):
            if row:
                meta, path = row.split(b'\t', 1)
                mode, digest, stage = meta.decode('ascii').split()
                if stage != '0' or mode not in ('100644', '100755'):
                    raise ValueError('Unexpected index entry')
                index[path.decode('utf-8')] = digest
        if index != expected:
            raise ValueError('Git index differs from the reviewed source archive; nothing pushed')
        if git_bytes('diff', '--cached', '--name-only', '-z'):
            run('git', '-C', ROOT, 'commit', '-m', 'Z-Passage ' + tag)
        if commit_blobs('HEAD') != expected:
            raise ValueError('Commit does not match source archive')
        if old.returncode != 0:
            run('git', '-C', ROOT, 'tag', tag)
        if git_bytes('rev-list', '-1', tag_ref) != git_bytes('rev-parse', 'HEAD'):
            raise ValueError('Tag does not identify HEAD')
        # Atomic Git push; a conflicting tag or non-fast-forward main aborts both.
        run('git', '-C', ROOT, 'push', '--atomic', 'origin', 'HEAD:refs/heads/main', tag_ref)
    if commit_blobs(tag_ref) != expected:
        raise ValueError('Tagged source does not match the reviewed archive')
    local = git_bytes('rev-list', '-1', tag_ref).decode().strip()
    remote = git_bytes('ls-remote', '--tags', 'origin').decode().splitlines()
    refs = {line.split()[1]: line.split()[0] for line in remote if line.split()}
    if refs.get(tag_ref + '^{}', refs.get(tag_ref)) != local:
        raise ValueError('Remote Git tag does not match the reviewed source commit')


def verify_build_notices(args, source, target):
    # A build-generated notice archive must match current source after README/script edits.
    # Sidecars attest local copy integrity, not independent inspection of compressed EXE payload.
    for rid, installer in [('win-arm64', args.arm64), ('win-x64', args.x64)]:
        notices = ROOT / 'build' / ('installer-notices-' + rid)
        archives = list(notices.glob('Z-Passage-V*-Source.zip'))
        if len(archives) != 1:
            raise ValueError('Missing unambiguous build source archive: ' + rid)
        verify_source(archives[0])
        for audit in ('Verified-Source-Hashes.json','Runtime-Notice-Hashes.json','Microsoft-Runtime-Terms.txt','Supplemental-Notices.json','PAYLOAD-INVENTORY.json'):
            if not (notices/audit).is_file():
                raise ValueError('Missing technical distribution audit: '+rid+'/'+audit)
        sidecar = installer.with_name(installer.name + '.sha256')
        if not sidecar.is_file():
            raise ValueError('Missing original installer SHA256 sidecar: ' + installer.name)
        with installer.open('rb') as stream:
            digest = hashlib.file_digest(stream, 'sha256').hexdigest()
        if sidecar.read_text(encoding='ascii').split()[0].lower() != digest:
            raise ValueError('Installer differs from build sidecar: ' + installer.name)


def verify_dependency_archive(path, target):
    if path is None or path.name != f'Z-Passage-V{target}-Dependency-Source.zip':
        raise ValueError('Provide reviewed, version-matched dependency source archive')
    if path.is_symlink() or (path.resolve().is_relative_to(ROOT) and path.resolve().parent != ROOT/'installer_output'):
        raise ValueError('Keep dependency source archive outside checkout or in excluded installer_output')
    with ZipFile(path) as archive:
        if not archive.namelist() or archive.testzip() is not None:
            raise ValueError('Invalid dependency source archive')
        for name in archive.namelist():
            if '\\' in name or name.startswith('/') or '..' in name.split('/') or ':' in name:
                raise ValueError('Unsafe dependency source archive path')
        manifest = json.loads((ROOT/'tools/Verified-Dependency-Sources.json').read_text())['sources']
        expected = {k:h for row in manifest for k,h in ((row['file'],row['sha256']), (row['file']+'.sig',row['signature_sha256']))}
        if len(expected)!=38 or set(archive.namelist())!=set(expected)|{'SHA256SUMS.txt'} or len(archive.namelist())!=39:
            raise ValueError('Missing, duplicate or unexpected dependency archive entries')
        for name,h in expected.items():
            with archive.open(name) as stream:
                if hashlib.file_digest(stream,'sha256').hexdigest()!=h:
                    raise ValueError('Dependency source hash mismatch: '+name)
    # Redistribution rights and static-link source completeness still require review.


def r2_command(args, op, key):
    return ('aws', 's3api', op, '--endpoint-url', args.r2_endpoint, '--region', 'auto',
            '--no-cli-pager', '--profile', args.aws_profile, '--bucket', args.bucket, '--key', key)


def read_r2(args, key, destination):
    read = captured(*r2_command(args, 'get-object', key), str(destination))
    if read.returncode:
        if re.search(r'\((?:NoSuchKey|404|NotFound)\)', read.stderr):
            return None
        raise RuntimeError('R2 could not read ' + key + ': ' + read.stderr.strip())
    return json.loads(read.stdout)


def verify_public_asset(asset):
    class NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, req, fp, code, message, headers, newurl):
            return None

    request = urllib.request.Request(ORIGIN + asset['filename'], headers={'Accept-Encoding': 'identity', 'User-Agent': 'Z-Passage-release-verifier/1'})
    count, digest = 0, hashlib.sha256()
    with urllib.request.build_opener(NoRedirect()).open(request, timeout=30) as content:
        while chunk := content.read(1024 * 1024):
            count += len(chunk)
            if count > asset['size']:
                raise ValueError('Public installer exceeds signed size')
            digest.update(chunk)
    if count != asset['size'] or digest.hexdigest() != asset['sha256']:
        raise ValueError('Public installer differs from signed manifest: ' + asset['filename'])


def publish(args, directory, target, source, manifest):
    if not re.fullmatch(r'https://[0-9a-f]{32}\.r2\.cloudflarestorage\.com', args.r2_endpoint or ''):
        raise ValueError('Specify the HTTPS S3 endpoint for your Cloudflare R2 account')
    if not re.fullmatch(r'[a-z0-9][a-z0-9-]{1,61}[a-z0-9]', args.bucket or ''):
        raise ValueError('Specify the bound R2 bucket name')
    if not re.fullmatch(r'[\w.-]+/[\w.-]+', args.repo):
        raise ValueError('Expected GitHub OWNER/REPO')
    version = version_tuple(target)
    metadata = subprocess.check_output(['gh', 'repo', 'view', args.repo, '--json', 'isPrivate'], text=True)
    if json.loads(metadata)['isPrivate']:
        raise ValueError('The GitHub download and corresponding source repository must be public')
    tag = 'v' + target
    # GitHub uses the original build display names; R2 uses the canonical manifest names.
    # Main has verified the original installer bytes against the signed manifest.
    files = [args.arm64, args.x64, source, args.dependency_source]
    with tempfile.TemporaryDirectory(prefix='zp-publish-') as temp:
        staging = Path(temp)
        before = staging / 'previous'
        existing = read_r2(args, BUNDLE, before)
        if existing is not None:
            bundle = json.loads(before.read_bytes())
            published = current_version(base64.b64decode(bundle['manifest'], validate=True))
        else:
            old = read_r2(args, 'stable.json', before)
            published = current_version(before.read_bytes()) if old else None
        if published is not None and published >= version:
            if published == version and existing and before.read_bytes() == (directory / BUNDLE).read_bytes():
                run(sys.executable, ROOT / 'tools/Verify-UpdateRelease.py', '--public-key', PUBLIC_KEY, '--remote')
                return
            raise ValueError('Refusing to replace the stable channel with a same or older version')

        check = captured('gh', 'release', 'view', tag, '--repo', args.repo, '--json', 'isDraft,assets')
        if check.returncode:
            if 'release not found' not in check.stderr.lower():
                raise RuntimeError(check.stderr.strip())
            run('gh', 'release', 'create', tag, *files, '--repo', args.repo, '--draft',
                '--verify-tag', '--title', f'Z-Passage V{version[0]}.{version[1]:02d}' + (f'.{version[2]}' if version[2] else ''), '--notes-file', args.notes_file)
            is_draft = True
        else:
            release = json.loads(check.stdout)
            is_draft = release['isDraft']
            names = {asset['name'] for asset in release['assets']}
            missing = [file for file in files if file.name not in names]
            if missing and not is_draft:
                raise ValueError('Published GitHub release lacks expected assets')
            if missing:
                run('gh', 'release', 'upload', tag, *missing, '--repo', args.repo)

        gh_assets = staging / 'github'
        gh_assets.mkdir()
        for file in files:
            run('gh', 'release', 'download', tag, '--repo', args.repo, '--pattern', file.name, '--dir', gh_assets)
            with (gh_assets / file.name).open('rb') as remote, file.open('rb') as local:
                if hashlib.file_digest(remote, 'sha256').digest() != hashlib.file_digest(local, 'sha256').digest():
                    raise ValueError('GitHub asset differs: ' + file.name)
        for asset in manifest['assets']:
            name = asset['filename']
            put = captured(*r2_command(args, 'put-object', name), '--body', str(directory / name),
                           '--content-type', 'application/octet-stream', '--if-none-match', '*')
            if put.returncode and 'PreconditionFailed' not in put.stderr:
                raise RuntimeError('R2 could not upload ' + name + ': ' + put.stderr.strip())
            verify_public_asset(asset)
        if is_draft:
            run('gh', 'release', 'edit', tag, '--repo', args.repo, '--draft=false')
        guards = ('--if-match', existing['ETag']) if existing else ('--if-none-match', '*')
        run(*r2_command(args, 'put-object', BUNDLE), '--body', directory / BUNDLE,
            '--content-type', 'application/json', *guards)
    run(sys.executable, ROOT / 'tools/Verify-UpdateRelease.py', '--public-key', PUBLIC_KEY, '--remote')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ('arm64', 'x64', 'notes-file', 'private-key', 'output'):
        parser.add_argument('--' + key, type=Path, required=True)
    parser.add_argument('--upload', action='store_true')
    parser.add_argument('--repo', default='Zele-Tech/Z-Passage')
    parser.add_argument('--r2-endpoint')
    parser.add_argument('--bucket', default='z-passage-releases')
    parser.add_argument('--aws-profile', default='z-passage')
    parser.add_argument('--sync-git', action='store_true', help='Stage only validated public source, commit and push the version tag atomically')
    parser.add_argument('--dependency-source', type=Path, help='Reviewed matching external dependency source archive, outside checkout')
    parser.add_argument('--release-checks-complete', action='store_true', help='Owner confirms actual runtime and distribution/licence review is complete; not an automated legal check')
    args = parser.parse_args()
    target = ET.parse(ROOT / 'manager/ZPassage/ZPassage.csproj').findtext('.//Version')
    version_tuple(target)
    directory = args.output.resolve()
    if not directory.exists():
        run(sys.executable, ROOT / 'tools/Prepare-UpdateRelease.py', '--version', target,
            '--arm64', args.arm64, '--x64', args.x64, '--notes-file', args.notes_file,
            '--private-key', args.private_key, '--public-key', PUBLIC_KEY, '--output', directory)
    run(sys.executable, ROOT / 'tools/Verify-UpdateRelease.py', '--public-key', PUBLIC_KEY, '--directory', directory)
    manifest = json.loads((directory / 'stable.json').read_bytes())
    if manifest['version'] != target or not (directory / BUNDLE).is_file():
        raise ValueError('Staging does not match the source version or has no signed bundle')
    for item in manifest['assets']:
        original = args.arm64 if item['architecture'] == 'ARM64' else args.x64
        with original.open('rb') as f:
            if hashlib.file_digest(f, 'sha256').hexdigest() != item['sha256']:
                raise ValueError('The supplied installer differs from the signed staging directory: ' + original.name)
    source = directory / f'Z-Passage-V{target}-Source.zip'
    if not source.exists():
        run(sys.executable, ROOT / 'tools/Pack-InstallerSource.py', '--output', source)
    verify_source(source)
    if args.upload:
        if not args.release_checks_complete:
            raise ValueError('Complete the actual installer, runtime and redistribution checks first')
        verify_build_notices(args, source, target)
        verify_dependency_archive(args.dependency_source, target)
        if args.repo != 'Zele-Tech/Z-Passage':
            raise ValueError('Official publication is restricted to Zele-Tech/Z-Passage')
        if not re.fullmatch(r'https://[0-9a-f]{32}\.r2\.cloudflarestorage\.com', args.r2_endpoint or ''):
            raise ValueError('Invalid R2 endpoint')
        if json.loads(subprocess.check_output(['gh', 'repo', 'view', args.repo, '--json', 'isPrivate'], text=True))['isPrivate']:
            raise ValueError('Repository must be explicitly made public by owner after review')
        verify_git(source, 'v' + target, args.sync_git)
        publish(args, directory, target, source, manifest)
    else:
        print('Verified release prepared locally:', directory)


if __name__ == '__main__':
    main()
