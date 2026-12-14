#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Owner-only rollback. Default is read-only; live actions require typed confirmation."""
import argparse
import base64
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
MARKER = '<!-- z-passage-withdrawn -->'
MINIMUM = (1, 0, 15)  # first public release and website fallback


def load(name):
    spec = importlib.util.spec_from_file_location(name, ROOT/'tools'/f'{name}.py')
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def history():
    return Path(os.environ['LOCALAPPDATA'])/'Zele-Tech/Z-Passage-Publisher/ReleaseHistory'


def validate_bundle(raw, publisher):
    verifier = load('Verify-UpdateRelease')
    if not 0 < len(raw) <= 384*1024:
        raise ValueError('Invalid signed bundle size')
    pair = json.loads(raw, object_pairs_hook=verifier.unique_object)
    if set(pair) != {'manifest', 'signature'}:
        raise ValueError('Invalid bundle fields')
    manifest = base64.b64decode(pair['manifest'], validate=True)
    sig = base64.b64decode(pair['signature'], validate=True)
    if not 0 < len(manifest) <= 256*1024 or not 0 < len(sig) <= 1024:
        raise ValueError('Invalid signed metadata size')
    with tempfile.TemporaryDirectory(prefix='zp-rollback-verify-') as tmp:
        p = Path(tmp)
        (p/'manifest').write_bytes(manifest); (p/'signature').write_bytes(sig)
        publisher.run('openssl','dgst','-sha256','-verify',publisher.PUBLIC_KEY,'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-signature',p/'signature',p/'manifest')
    data = json.loads(manifest, object_pairs_hook=verifier.unique_object)
    version = publisher.current_version(manifest)
    if type(data.get('schema')) is not int or data['schema'] != 1 or version < MINIMUM:
        raise ValueError('Unsupported release identity or version')
    if not isinstance(data['notes'], str) or len(data['notes'].encode('utf-16-le'))//2 > 20000:
        raise ValueError('Invalid notes')
    assets = data['assets']
    if not isinstance(assets,list) or len(assets)!=2 or {a['architecture'] for a in assets}!={'ARM64','x64'}:
        raise ValueError('Expected exactly two architectures')
    import re
    v = data['version']; canonical = v[:-2] if v.endswith('.0') else v
    for a in assets:
        name = f'Z-Passage-V{canonical}-Setup-{a["architecture"]}.exe'
        if a['filename']!=name or a['url']!=publisher.ORIGIN+name or type(a['size']) is not int or not 0<a['size']<=512*1024*1024 or not re.fullmatch('[0-9a-f]{64}',a['sha256']):
            raise ValueError('Invalid signed installer metadata')
    return data


def archive(raw, publisher):
    """Preserve exact signed bytes outside all project/export directories."""
    data = validate_bundle(raw,publisher)
    path = history()/data['version']/'stable.bundle.json'
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.exists():
        if path.read_bytes()!=raw: raise ValueError('Signed history conflict for '+data['version'])
    else:
        # Atomic, exclusive creation via hardlink; never overwrite existing history.
        with tempfile.TemporaryDirectory(dir=path.parent) as tmp:
            p=Path(tmp)/'bundle'; p.write_bytes(raw)
            try: os.link(p,path)
            except FileExistsError:
                if path.read_bytes()!=raw: raise ValueError('Signed history conflict')
    return path


def read_current(args,publisher):
    with tempfile.TemporaryDirectory(prefix='zp-rollback-read-') as tmp:
        p=Path(tmp)/'bundle'
        meta=publisher.read_r2(args,publisher.BUNDLE,p)
        if not meta or not meta.get('ETag'): raise ValueError('Stable bundle or ETag missing')
        raw=p.read_bytes()
    data=validate_bundle(raw,publisher)
    req=urllib.request.Request(publisher.ORIGIN+publisher.BUNDLE,headers={'Cache-Control':'no-cache','User-Agent':'Z-Passage-release-verifier/1'})
    opener=urllib.request.build_opener(load('Verify-UpdateRelease').NoRedirect())
    with opener.open(req,timeout=30) as s:
        if s.read(384*1024+1)!=raw: raise ValueError('Public stable differs from R2')
    return raw,data,meta['ETag']


def find_bundle(version,explicit,publisher):
    if explicit is not None:
        paths=[explicit]
    else:
        paths=[history()/version/'stable.bundle.json']
        # Recover first public release from its existing desktop export, no signing needed.
        display=f'{int(version.split(".")[0])}.{int(version.split(".")[1]):02d}.{int(version.split(".")[2])}'
        desktop=Path.home()/'Desktop'
        for p in desktop.glob('Z-Passage-V'+display+'-OBJAVA-*'):
            for folder in ('POTPISANI-KANDIDAT-NE-OBJAVLJIVATI','POTPISANI-AUTOMATSKI'):
                paths.append(p/'ZA-CLOUDFLARE'/folder/'stable.bundle.json')
    candidates=[]
    for p in paths:
        if p.is_file():
            raw=p.read_bytes()
            if validate_bundle(raw,publisher)['version']!=version: raise ValueError('Backup version mismatch: '+str(p))
            candidates.append((raw,p))
    if not candidates: raise ValueError('Signed backup not found. Use --bundle "<existing stable.bundle.json>" (or download it from private staging).')
    if any(raw!=candidates[0][0] for raw,p in candidates): raise ValueError('Conflicting signed backups; select the reviewed original with --bundle')
    return candidates[0]


def github_release(args,version):
    info=json.loads(subprocess.check_output(['gh','api',f'repos/{args.repo}/releases/tags/v{version}'],text=True))
    if info['tag_name']!='v'+version or info['draft']: raise ValueError('Expected existing published GitHub release: '+version)
    return info


def github_names(data):
    major,minor,patch=map(int,data['version'].split('.'))
    display=f'{major}.{minor:02d}'+(f'.{patch}' if patch else '')
    return {f'Z-Passage-V{display}-Setup-{a["architecture"]}.exe':a for a in data['assets']}


def verify_target(args,publisher,data,release):
    if release['prerelease'] or MARKER in (release.get('body') or ''):
        raise ValueError('Target is not an approved stable GitHub release')
    assets={a['name']:a for a in release['assets']}
    for suffix in ('Source.zip','Dependency-Source.zip'):
        if f'Z-Passage-V{data["version"]}-{suffix}' not in assets: raise ValueError('Missing corresponding source asset')
    with tempfile.TemporaryDirectory(prefix='zp-rollback-github-') as tmp:
        for name,a in github_names(data).items():
            if name not in assets or assets[name]['size']!=a['size']: raise ValueError('GitHub installer missing or wrong size: '+name)
            # Verify exact publicly served bytes from R2 and GitHub before restoring.
            publisher.verify_public_asset(a)
            p=Path(tmp)/name
            publisher.run('gh','release','download','v'+data['version'],'--repo',args.repo,'--pattern',name,'--output',p)
            with p.open('rb') as f:
                if hashlib.file_digest(f,'sha256').hexdigest()!=a['sha256']: raise ValueError('GitHub installer digest mismatch: '+name)
    print('PASS: target installers on GitHub and R2 match signed SHA-256; corresponding source assets listed')


def ensure_current(args,publisher,expected):
    raw,_,etag=read_current(args,publisher)
    if raw!=expected: raise ValueError('Stable changed; stop and inspect')
    return etag


def execute(args,publisher,current_raw,current,target_raw,target,etag,old_release,withdraw):
    archive(current_raw,publisher); target_path=archive(target_raw,publisher)
    if ensure_current(args,publisher,current_raw)!=etag: raise ValueError('Stable ETag changed; stop')
    # Single atomic stable pointer replacement. No new signatures, no new binaries.
    publisher.run(*publisher.r2_command(args,'put-object',publisher.BUNDLE),'--body',target_path,'--content-type','application/json','--if-match',etag)
    ensure_current(args,publisher,target_raw)
    publisher.run(sys.executable,ROOT/'tools/Verify-UpdateRelease.py','--public-key',publisher.PUBLIC_KEY,'--remote')
    print('PASS: stable restored to '+target['version'])
    body=old_release.get('body') or ''
    if MARKER not in body:
        body=f'{MARKER}\n> **WITHDRAWN FROM STABLE** — Do not install this release. Use v{target["version"]} for new installations. Users already on this version need a newer corrective release.\n\n'+body
    with tempfile.TemporaryDirectory(prefix='zp-rollback-notes-') as tmp:
        notes=Path(tmp)/'notes.md'; notes.write_text(body,encoding='utf-8')
        publisher.run('gh','release','edit','v'+current['version'],'--repo',args.repo,'--prerelease','--latest=false','--notes-file',notes)
    publisher.run('gh','release','edit','v'+target['version'],'--repo',args.repo,'--latest')
    latest=json.loads(subprocess.check_output(['gh','api',f'repos/{args.repo}/releases/latest'],text=True))
    if latest['tag_name']!='v'+target['version']: raise ValueError('GitHub latest did not change; investigate')
    if withdraw:
        ensure_current(args,publisher,target_raw)
        # Only the two known versioned executable keys; never source, tag, main or bucket.
        for name in github_names(current):
            ensure_current(args,publisher,target_raw)
            if name in {a['name'] for a in github_release(args,current['version'])['assets']}:
                publisher.run('gh','release','delete-asset','v'+current['version'],name,'--repo',args.repo,'--yes')
        for asset in current['assets']:
            ensure_current(args,publisher,target_raw)
            publisher.run(*publisher.r2_command(args,'delete-object',asset['filename']))
        print('Installer objects removed from R2 and GitHub. Purge exact Cloudflare URLs manually; browser caches and downloaded copies cannot be revoked.')
    else:
        print('Old installer assets preserved; direct links may still work. Use withdrawal option for a serious defect.')
    print('PASS: rollback stable and GitHub latest verified. Source archives and tags retained.')


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('target',help='Previous published stable version, e.g. 1.0.15')
    p.add_argument('--bundle',type=Path,help='Explicit existing signed stable.bundle.json backup')
    p.add_argument('--apply',action='store_true',help='Change live stable channel and GitHub latest')
    p.add_argument('--withdraw-installers',action='store_true',help='With --apply, remove withdrawn version installers from GitHub and R2 after rollback')
    opts=p.parse_args()
    owner=load('Publish-CurrentBuild'); publisher=owner.load('Publish-Release'); args=owner.settings()
    owner.preflight(args,publisher)
    current_raw,current,etag=read_current(args,publisher)
    if not MINIMUM<=publisher.version_tuple(opts.target)<publisher.version_tuple(current['version']):
        raise ValueError('Target must be an earlier supported release; current='+current['version'])
    target_raw,path=find_bundle(opts.target,opts.bundle,publisher); target=validate_bundle(target_raw,publisher)
    old=github_release(args,current['version']); previous=github_release(args,opts.target)
    verify_target(args,publisher,target,previous)
    print('Current stable:',current['version'],'| Rollback target:',opts.target,'| Backup:',path)
    print('Plan: restore signed stable, mark old GitHub release withdrawn, set target latest; keep all sources and tags.')
    if opts.withdraw_installers: print('Also remove both withdrawn EXE assets from GitHub and R2. Cache purge is separate.')
    if not opts.apply:
        print('PASS: rollback dry-run; NO remote changes.'); return
    if old.get('immutable'): raise ValueError('Current release is immutable; manual GitHub handling required before live rollback')
    confirm='ROLLBACK '+current['version']+' TO '+opts.target+(' WITHDRAW' if opts.withdraw_installers else '')
    if input('Type '+confirm+' to confirm: ').strip()!=confirm:
        print('Cancelled. No remote changes.'); return
    execute(args,publisher,current_raw,current,target_raw,target,etag,old,opts.withdraw_installers)


if __name__=='__main__':
    try: main()
    except Exception as exc:
        print('ERROR: '+str(exc),file=sys.stderr)
        print('If --apply was used, inspect current stable and GitHub before retrying. No automatic downgrade of installed applications.',file=sys.stderr)
        sys.exit(1)
