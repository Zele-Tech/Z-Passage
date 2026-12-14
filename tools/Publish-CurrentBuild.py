#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Owner-operated publication of one verified build. No credentials in the project."""
import argparse
import base64
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from types import SimpleNamespace
import urllib.request
import importlib.util

ROOT = Path(__file__).resolve().parents[1]
REPO = 'Zele-Tech/Z-Passage'
REMOTE = 'https://github.com/' + REPO + '.git'


def load(name):
    spec = importlib.util.spec_from_file_location(name, ROOT/'tools'/f'{name}.py')
    m = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(m)
    return m


def settings():
    local = Path(os.environ['LOCALAPPDATA'])/'Zele-Tech'
    endpoint = (local/'Z-Passage-Publisher/endpoint.txt').read_text(encoding='utf-8-sig').strip()
    if not re.fullmatch(r'https://[0-9a-f]{32}\.r2\.cloudflarestorage\.com', endpoint):
        raise ValueError('Invalid saved Cloudflare account endpoint')
    # Avoid accidentally publishing with a different profile or process override.
    for name in ('AWS_ACCESS_KEY_ID','AWS_SECRET_ACCESS_KEY','AWS_SESSION_TOKEN','AWS_SECURITY_TOKEN','AWS_CONFIG_FILE','AWS_SHARED_CREDENTIALS_FILE','AWS_ENDPOINT_URL','AWS_ENDPOINT_URL_S3'):
        if os.environ.get(name): raise ValueError('Remove AWS process override: '+name)
    return SimpleNamespace(r2_endpoint=endpoint, aws_profile='z-passage', bucket='z-passage-releases', repo=REPO,
                           private_key=local/'Z-Passage-ReleaseKeys/zp-update-private.pem')


def preflight(args,publisher):
    for tool in ('git','gh','aws','openssl'):
        if not shutil.which(tool): raise ValueError('Required tool not on PATH: '+tool)
    info = json.loads(subprocess.check_output(['gh','repo','view',REPO,'--json','nameWithOwner,isPrivate'],text=True))
    if info['nameWithOwner'].lower()!=REPO.lower() or info['isPrivate']:
        raise ValueError('Expected existing public official repository; no visibility changes')
    with tempfile.TemporaryDirectory(prefix='zp-read-') as d:
        p=Path(d)
        if publisher.read_r2(args,publisher.BUNDLE,p/'bundle') is None:
            raise ValueError('Existing stable bundle missing; investigate before publishing')
        raw=(p/'bundle').read_bytes()
        if not 0<len(raw)<=384*1024: raise ValueError('Invalid existing bundle size')
        pair=json.loads(raw)
        manifest=base64.b64decode(pair['manifest'],validate=True)
        sig=base64.b64decode(pair['signature'],validate=True)
        if not 0<len(manifest)<=256*1024 or not 0<len(sig)<=1024: raise ValueError('Invalid manifest or signature size')
        (p/'manifest').write_bytes(manifest); (p/'signature').write_bytes(sig)
        publisher.run('openssl','dgst','-sha256','-verify',publisher.PUBLIC_KEY,'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-signature',p/'signature',p/'manifest')
        version=publisher.current_version(manifest)
        request=urllib.request.Request(publisher.ORIGIN+publisher.BUNDLE,headers={'Cache-Control':'no-cache','User-Agent':'Z-Passage-release-verifier/1'})
        with urllib.request.urlopen(request,timeout=30) as stream:
            if stream.geturl()!=request.full_url or stream.read(384*1024+1)!=raw:
                raise ValueError('Public stable bundle differs from R2')
    print('PASS: public GitHub, protected R2 access and current signed stable '+'.'.join(map(str,version)))
    return version


def release_notes(version, display):
    changelog=(ROOT/'CHANGELOG.md').read_text(encoding='utf-8')
    section=re.search(r'^## '+re.escape(version)+r'(?:\s|$)[^\n]*\n(.*?)(?=^## |\Z)',changelog,re.M|re.S)
    if not section or not section.group(1).strip():
        raise ValueError('Add version-specific release notes to CHANGELOG.md before BUILD')
    return ('# Z-Passage '+display+'\n\nFree and open-source VNC client designed for PLC programmers and industrial automation.\n\n'
            '## Changes\n\n'+section.group(1).strip()+'\n\n## Downloads\n\n'
            '- Windows ARM64 and x64 installers; corresponding project and dependency source archives.\n\n'
            '## Licenses\n\nOriginal Manager: MIT OR GPL-2.0-or-later. TigerVNC-derived engine and third-party components retain their applicable terms.\n\n'
            'Zele-Tech — Solutions by Ivan Zelenika\n\nhttps://z-passage.zele-tech.com/\n')


def push_source(draft,publisher,source,version):
    tag='v'+version
    ref='refs/tags/'+tag
    with tempfile.TemporaryDirectory(prefix='zp-publish-source-') as tmp:
        repo=Path(tmp)/'checkout'
        draft.run('git','-c','core.autocrlf=false','clone','--no-tags','--single-branch','--branch','main',REMOTE,repo)
        local=draft.stage_git(repo,source,version,publisher)
        refs={line.split()[1]:line.split()[0] for line in draft.git(repo,'ls-remote','--tags','origin').decode().splitlines() if line.split()}
        if ref in refs and refs.get(ref+'^{}',refs[ref])!=local:
            raise ValueError('Existing remote tag refers to another commit; no rewrite')
        if ref in refs:
            # A previous attempt may have already pushed this exact source.
            draft.git(repo,'push','origin','HEAD:refs/heads/main')
        else:
            draft.git(repo,'tag',tag)
            draft.git(repo,'push','--atomic','origin','HEAD:refs/heads/main',ref)
        remote={line.split()[1]:line.split()[0] for line in draft.git(repo,'ls-remote','origin').decode().splitlines() if line.split()}
        if remote.get('refs/heads/main')!=local or remote.get(ref+'^{}',remote.get(ref))!=local:
            raise ValueError('Remote source or tag did not match the reviewed archive')
    print('PASS: matching GitHub main and version tag')


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check-access',action='store_true',help='Read-only infrastructure test; no build needed')
    opts=parser.parse_args()
    args=settings(); publisher=load('Publish-Release')
    current=preflight(args,publisher)
    if opts.check_access: return
    checks=load('Release-Checks');draft=load('GitHub-Draft')
    version,display,files=draft.verify_export(checks,publisher)
    if publisher.version_tuple(version)<=current:
        raise ValueError('Build version must be newer than the current stable channel; no publication performed')
    # A withdrawn version must never be published again after rollback.
    existing = publisher.captured('gh','release','view','v'+version,'--repo',REPO,'--json','body,isPrerelease')
    if existing.returncode == 0:
        status=json.loads(existing.stdout)
        if status['isPrerelease'] or '<!-- z-passage-withdrawn -->' in (status.get('body') or ''):
            raise ValueError('Withdrawn or prerelease version cannot be reused; increment version')
    elif 'release not found' not in existing.stderr.lower():
        raise RuntimeError(existing.stderr.strip())
    if not args.private_key.is_file(): raise ValueError('Existing signing key not found. Do not generate a replacement.')
    notes=release_notes(version,display)
    marker=checks.jsonfile(ROOT/'installer_output/github-export.json')
    cf=Path(marker['cloudflare']); expected=files[0].parent.parent/'ZA-CLOUDFLARE'
    if cf.is_symlink() or not cf.is_dir() or not cf.samefile(expected): raise ValueError('Invalid build export folder')
    candidate=cf/'POTPISANI-AUTOMATSKI'
    args.arm64,args.x64,source,args.dependency_source=files
    print('Public release:',display,'| Official GitHub and R2 only')
    print(notes)
    print('Confirm both architectures were tested and distribution/licence review is complete. This is not an automated legal certification.')
    if input('Type PUBLISH '+version+' to confirm: ').strip()!='PUBLISH '+version:
        print('Cancelled. No remote changes.');return
    if not candidate.exists():
        load('Prepare-UpdateRelease').prepare(version,args.arm64,args.x64,notes,args.private_key,publisher.PUBLIC_KEY,candidate)
    publisher.run(sys.executable,ROOT/'tools/Verify-UpdateRelease.py','--public-key',publisher.PUBLIC_KEY,'--directory',candidate)
    manifest=json.loads((candidate/'stable.json').read_bytes())
    if manifest['version']!=version or manifest['notes']!=notes: raise ValueError('Signed candidate differs from the reviewed release')
    for asset,arch in [(a,a['architecture']) for a in manifest['assets']]:
        f=args.arm64 if arch=='ARM64' else args.x64
        if checks.digest(f)!=asset['sha256']: raise ValueError('Signed installer differs from verified build')
    # Recheck version before changing GitHub. The underlying publisher also uses an R2 ETag guard.
    if preflight(args,publisher)!=current: raise ValueError('Stable changed during preparation; review and restart')
    rollback=load('Rollback-Release')
    previous_raw,previous_data,_=rollback.read_current(args,publisher)
    if publisher.version_tuple(previous_data['version'])!=current:
        raise ValueError('Stable changed before backup')
    rollback.archive(previous_raw,publisher)
    rollback.archive((candidate/publisher.BUNDLE).read_bytes(),publisher)
    with tempfile.TemporaryDirectory(prefix='zp-notes-') as tmp:
        args.notes_file=Path(tmp)/'notes.txt';args.notes_file.write_text(notes,encoding='utf-8')
        push_source(draft,publisher,source,version)
        publisher.publish(args,candidate,version,source,manifest)
    print('PASS: published and verified Z-Passage '+display)
    print('Website reads stable automatically after one-time deployment of docs/site-public.')


if __name__=='__main__':
    try: main()
    except Exception as exc:
        print('ERROR: '+str(exc),file=sys.stderr)
        print('Publication may be partially completed. Inspect GitHub and R2 before retrying; never overwrite a published version.',file=sys.stderr)
        sys.exit(1)
