#!/usr/bin/env python3
"""Prepare an offline, three-way upstream merge in a NEW Git workspace.
Never changes the integrated source or the bundled baseline archive.
"""
import argparse, hashlib, re, shutil, stat, subprocess, tempfile, zipfile
from pathlib import Path, PurePosixPath
ROOT=Path(__file__).resolve().parents[1]
BASE=ROOT/'upstream/tigervnc-1.16.2.zip'
BASE_SHA='f3e59267053065462fc17f86952bfed3b02f79cd7102b46be3de1ad42c484537'

def extract(archive, expected, directory):
    if not re.fullmatch('[0-9a-fA-F]{64}',expected) or hashlib.sha256(archive.read_bytes()).hexdigest()!=expected.lower():
        raise ValueError('Archive SHA256 mismatch')
    with zipfile.ZipFile(archive) as z:
        roots=set()
        for entry in z.infolist():
            p=PurePosixPath(entry.filename)
            if (not p.parts or p.is_absolute() or '..' in p.parts or '\\' in entry.filename or ':' in entry.filename
                or any(x.casefold()=='.git' for x in p.parts) or stat.S_ISLNK(entry.external_attr>>16)):
                raise ValueError(f'Invalid archive path: {entry.filename}')
            roots.add(p.parts[0])
        if len(roots)!=1 or not re.fullmatch(r'tigervnc-[A-Za-z0-9.\-]+',next(iter(roots))):
            raise ValueError('Expected one upstream source root')
        z.extractall(directory)
    path=directory/roots.pop()
    if not (path/'LICENCE.TXT').is_file() or not (path/'vncviewer/CConn.cxx').is_file():
        raise ValueError('Invalid upstream tree')
    return path

def prepare(base, fork, candidate, output):
    if output.exists(): raise FileExistsError(output)
    shutil.copytree(base,output)
    def git(*args,check=True):
        return subprocess.run(['git',*args],cwd=output,check=check).returncode
    def replace(source):
        for item in output.iterdir():
            if item.name=='.git': continue
            if item.is_dir(): shutil.rmtree(item)
            else: item.unlink()
        for item in source.iterdir():
            if item.name=='.git': raise ValueError('Unexpected Git metadata in source')
            if item.is_dir(): shutil.copytree(item,output/item.name)
            else: shutil.copy2(item,output/item.name)
    def commit(message):
        git('add','-A','-f');git('commit','--allow-empty','-m',message)
    git('init','-b','upstream-base')
    for key,value in [('user.name','PLC engine update workspace'),('user.email','engine-update@invalid.example'),('core.autocrlf','false'),('commit.gpgsign','false')]:git('config','--local',key,value)
    commit('Pinned original upstream source')
    git('checkout','-b','plc-fork');replace(fork);commit('Integrated PLC HMI engine')
    git('checkout','-b','upstream-candidate','upstream-base');replace(candidate);commit('Candidate upstream source')
    git('checkout','plc-fork')
    rc=git('merge','--no-ff','--no-commit','upstream-candidate',check=False)
    if rc not in (0,1): raise RuntimeError(f'Git merge failed ({rc})')
    git('status','--short')
    print('Review workspace:',output)
    print('Merge conflicts require review.' if rc else 'Merge staged; review and test before committing.')
    print('Original project untouched. Never promote untested output.')
    return rc

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--archive',required=True,type=Path);p.add_argument('--sha256',required=True);p.add_argument('--output',required=True,type=Path);a=p.parse_args()
    out=a.output.resolve()
    if out==ROOT or ROOT.is_relative_to(out) or out.is_relative_to(ROOT/'engine-source'):
        raise SystemExit('Select a new workspace outside the maintained engine tree')
    with tempfile.TemporaryDirectory() as tmp:
        temp=Path(tmp)
        base=extract(BASE,BASE_SHA,temp/'base');candidate=extract(a.archive,a.sha256,temp/'candidate')
        raise SystemExit(prepare(base,ROOT/'engine-source',candidate,out))
