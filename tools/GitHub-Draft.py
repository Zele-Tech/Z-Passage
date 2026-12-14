#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Prepare a version-specific draft. Never publish or change repository visibility."""
import hashlib
import importlib.util
import json
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path
from types import SimpleNamespace
from zipfile import ZipFile

ROOT=Path(__file__).resolve().parents[1]
REPO='Zele-Tech/Z-Passage'
REMOTE='https://github.com/'+REPO+'.git'

def load(name):
    spec=importlib.util.spec_from_file_location(name, ROOT/'tools'/(name+'.py'))
    m=importlib.util.module_from_spec(spec)
    spec.loader.exec_module(m)
    return m

def run(*args, capture=False):
    return subprocess.run([str(a) for a in args], check=True, capture_output=capture)
def git(repo,*args):
    return run('git','-C',repo,*args,capture=True).stdout
def gh(*args):
    if args[:2]==('repo','view'):
        return run('gh','repo','view',REPO,*args[2:],capture=True).stdout
    return run('gh',*args,'--repo',REPO,capture=True).stdout
def tree(repo,ref):
    out={}
    for row in git(repo,'ls-tree','-r','-z',ref).split(b'\0'):
        if not row: continue
        meta,name=row.split(b'\t',1)
        mode,kind,digest=meta.decode().split()
        if kind!='blob' or mode not in ('100644','100755'):
            raise ValueError('Unexpected Git tree entry')
        out[name.decode('utf-8')]=digest
    return out

def verify_export(checks,publisher):
    version,display=checks.version_names()
    out=ROOT/'installer_output'
    marker=checks.jsonfile(out/'github-export.json')
    names=checks.asset_names()
    folder=Path(marker['folder'])
    if marker['version']!=version or set(marker['sha256'])!=set(names):
        raise ValueError('No matching successful build export')
    files=[folder/n for n in names]
    for path in files:
        if path.is_symlink() or checks.digest(path)!=marker['sha256'][path.name] or checks.digest(out/path.name)!=marker['sha256'][path.name]:
            raise ValueError('Release asset differs: '+path.name)
    source=files[2]
    checks.public_source_scan(source)
    publisher.verify_source(source)
    # Verify build sidecars in original output, not arbitrary desktop files.
    publisher.verify_build_notices(SimpleNamespace(arm64=out/names[0],x64=out/names[1]),source,version)
    publisher.verify_dependency_archive(files[3],version)
    return version,display,files

def stage_git(repo,source,version,publisher):
    expected=publisher.source_blobs(source)
    current=tree(repo,'HEAD')
    if current==expected: return git(repo,'rev-parse','HEAD').decode().strip()
    if set(current)-set(expected):
        raise ValueError('Unexpected tracked files: no automatic deletions')
    with ZipFile(source) as z:
        for entry in z.infolist():
            # verify_source has checked names against the approved source file list.
            rel=entry.filename.split('/',1)[1]
            dest=repo.joinpath(*rel.split('/'))
            if dest.is_symlink() or any(p.is_symlink() for p in dest.parents if p!=repo and repo in p.parents):
                raise ValueError('Unexpected checkout link')
            dest.parent.mkdir(parents=True,exist_ok=True)
            dest.write_bytes(z.read(entry))
    names=sorted(expected)
    git(repo,'config','user.name','Ivan Zelenika')
    git(repo,'config','user.email','info@zele-tech.com')
    for i in range(0,len(names),40):
        git(repo,'add','-f','--',*names[i:i+40])
    index=git(repo,'write-tree').decode().strip()
    if tree(repo,index)!=expected: raise ValueError('Git index differs from public source')
    print(git(repo,'diff','--cached','--stat').decode(errors='replace'))
    git(repo,'commit','-m','Z-Passage v'+version+' - matching installer source')
    if tree(repo,'HEAD')!=expected: raise ValueError('Commit differs from source')
    return git(repo,'rev-parse','HEAD').decode().strip()

def draft_info(tag):
    p=subprocess.run(['gh','release','view',tag,'--repo',REPO,'--json','isDraft,tagName,assets'],capture_output=True,text=True)
    if p.returncode:
        if 'release not found' in p.stderr.lower(): return None
        raise RuntimeError(p.stderr.strip())
    data=json.loads(p.stdout)
    if not data['isDraft'] or data['tagName']!=tag:
        raise ValueError('Existing release is published or unexpected. Use a new version.')
    return data

def main():
    checks=load('Release-Checks'); publisher=load('Publish-Release')
    version,display,files=verify_export(checks,publisher)
    for tool in ('git','gh'):
        if not shutil.which(tool):
            raise ValueError('Install '+tool+' first; GitHub CLI: winget install --id GitHub.cli -e')
    run('gh','auth','status','--hostname','github.com')
    info=json.loads(gh('repo','view', '--json','nameWithOwner,isPrivate'))
    if info['nameWithOwner'].lower()!=REPO.lower() or info.get('isPrivate') is not True:
        raise ValueError('Expected the existing private Zele-Tech/Z-Passage repository')
    tag='v'+version
    existing=draft_info(tag)
    if existing and {a['name'] for a in existing['assets']}- {p.name for p in files}:
        raise ValueError('Unexpected existing draft assets; no automatic deletion')
    with tempfile.TemporaryDirectory(prefix='zp-github-') as temp:
        repo=Path(temp)/'checkout'
        run('git','-c','core.autocrlf=false','clone','--no-tags','--single-branch','--branch','main',REMOTE,repo)
        old=git(repo,'rev-parse','HEAD').decode().strip()
        local=stage_git(repo,files[2],version,publisher)
        tag_refs=[line for line in git(repo,'ls-remote','--tags','origin').decode().splitlines() if line.split()[1] in ('refs/tags/'+tag,'refs/tags/'+tag+'^{}')]
        if tag_refs:
            refs={line.split()[1]:line.split()[0] for line in tag_refs}
            if refs.get('refs/tags/'+tag+'^{}',refs.get('refs/tags/'+tag))!=local:
                raise ValueError('Existing remote tag identifies another commit. No tag rewrite.')
        print('Repository: '+REPO+' | Draft: '+tag)
        print('Main: '+old+' -> '+local)
        print('Only these four assets will be uploaded:')
        for f in files: print('  '+f.name)
        print('Existing same-name draft assets may be replaced; local copies remain.')
        if input('Type DRAFT to confirm: ').strip()!='DRAFT':
            print('Cancelled. No remote changes.'); return
        # Recheck repository visibility and release immediately before remote changes.
        if json.loads(gh('repo','view','--json','isPrivate')).get('isPrivate') is not True:
            raise ValueError('Repository is no longer private')
        # Recheck the release just before changes; never operate on a published release.
        existing=draft_info(tag)
        if existing and {a['name'] for a in existing['assets']}-{p.name for p in files}:
            raise ValueError('Unexpected draft assets')
        if local!=old: git(repo,'push','origin','HEAD:refs/heads/main')
        remote=git(repo,'ls-remote','origin','refs/heads/main').decode().split()
        if not remote or remote[0]!=local: raise ValueError('Remote main differs')
        if existing is None:
            gh('release','create',tag,'--draft','--target',local,'--title','Z-Passage '+display,
               '--notes','Free and open-source VNC client designed for PLC programmers and industrial automation.\n\nNative Windows ARM64 and x64, WinUI 3, PLC/HMI profiles, automatic reconnection and optional Google Drive synchronization.\n\nBased on TigerVNC 1.16.2. Original Manager: MIT OR GPL-2.0-or-later; TigerVNC-derived HMI: GPL and original upstream terms. Third-party components retain their own terms. See COPYRIGHT.md and both license files.\n\nZele-Tech — Solutions by Ivan Zelenika.\nhttps://z-passage.zele-tech.com/')
        else:
            gh('release','edit',tag,'--draft','--target',local)
        existing=draft_info(tag)
        if existing is None: raise ValueError('Draft unavailable')
        for path in files:
            current=draft_info(tag)
            if current is None: raise ValueError('Draft disappeared')
            if {a['name'] for a in current['assets']}-{p.name for p in files}:
                raise ValueError('Unexpected draft assets')
            # Same-name replacement is explicit; never replace published assets.
            gh('release','upload',tag,path,'--clobber')
        final=draft_info(tag)
        if final is None or {a['name'] for a in final['assets']}!={p.name for p in files}:
            raise ValueError('Draft asset list differs')
        remote_dir=Path(temp)/'assets'; remote_dir.mkdir()
        for path in files:
            gh('release','download',tag,'--pattern',path.name,'--dir',remote_dir)
            if checks.digest(remote_dir/path.name)!=checks.digest(path):
                raise ValueError('Remote asset hash differs: '+path.name)
        print('PASS: main and all four draft assets verified. No public release or visibility change.')

if __name__=='__main__':
    try: main()
    except Exception as exc:
        print('ERROR: '+str(exc),file=sys.stderr); sys.exit(1)
