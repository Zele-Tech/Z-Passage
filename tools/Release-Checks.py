#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Technical packaging gates; never a legal or runtime approval."""
import argparse
import hashlib
import json
import os
import re
import shutil
import tempfile
import urllib.request
import xml.etree.ElementTree as ET
from datetime import datetime
from pathlib import Path
from zipfile import BadZipFile, ZipFile, ZIP_STORED

ROOT = Path(__file__).resolve().parents[1]
SYMBOLS = {'.pdb', '.dbg', '.map', '.ilk', '.dwarf'}
PRIVATE_EXT = {'.pfx', '.p12', '.ppk', '.key', '.kdbx', '.zvp', '.log', '.bak', '.tmp'}
PRIVATE_NAMES = {'tokens.json', 'profiles.json', 'client_secret.json', 'google-oauth.production.json',
                 'google-sync-state.local.json', 'account-display.bin', '.env', '.npmrc'}
NOTICE = re.compile(r'^(?:licen[cs]e|third[-_ ]?party[-_ ]?notices?|notice|copying)(?:[._-].*)?$', re.I)

def digest(p):
    with p.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()

def jsonfile(p):
    return json.loads(p.read_text(encoding='utf-8-sig'))

def writejson(p, obj):
    p.write_text(json.dumps(obj, indent=2)+'\n', encoding='utf-8')

def privacy_data(data, local_paths=(), scan_markers=True):
    # Construct markers in parts so this checker does not trigger its own source scan.
    tokens = [b'-----BEGIN '+k+b' PRIVATE KEY-----' for k in (b'RSA', b'EC', b'OPENSSH', b'ENCRYPTED')]
    tokens.append(b'-----BEGIN '+b'PRIVATE KEY-----')
    regex = [rb'gh[pousr]_[a-zA-Z0-9]{30,}', rb'github_pat_[A-Za-z0-9_]{50,}',
             rb'ya29\.[a-zA-Z0-9_-]{25,}', rb'(?i)[a-z]:[\\/]Users[\\/][^\\/\r\n\x00]+[\\/](?:Desktop|Documents|Downloads|AppData)[\\/]',
             rb'(?i)"(?:refresh_token|access_token)"\s*:\s*"[A-Za-z0-9._-]{20,}"']
    if scan_markers:
        tokens.extend((b'chat'+b'gpt', b'open'+b'ai', b'.co'+b'dex\\', b'.co'+b'dex/'))
    low = data.lower()
    for token in tokens:
        if token.lower() in low or token.decode('ascii').encode('utf-16le').lower() in low:
            return 'private material or development marker'
    for pattern in regex:
        if re.search(pattern, data):
            return 'token or local path pattern'
        # UTF-16LE text strings in PE resources
        if re.search(pattern, data.replace(b'\x00', b'')):
            return 'token or local path pattern'
    for path in local_paths:
        if not path:
            continue
        for variant in {str(path), str(path).replace('\\','/'), str(path).replace('/','\\')}:
            for enc in ('utf-8','utf-16le'):
                if variant.encode(enc).lower() in low:
                    return 'actual local build path'
    return None

def validate_oauth():
    oauth = ROOT/'credentials/google-oauth.production.json'
    if not oauth.is_file() or oauth.stat().st_size>65536:
        raise ValueError('Production Desktop OAuth file missing or invalid size')
    client = jsonfile(oauth)
    # Google installed-app OAuth client configuration is distributed intentionally;
    # it is not a user refresh/access token or a confidential Web client.
    allowed={'client_id','project_id','auth_uri','token_uri','auth_provider_x509_cert_url','client_secret','redirect_uris'}
    if set(client) != {'installed'} or not isinstance(client['installed'],dict) or set(client['installed'])-allowed:
        raise ValueError('Unexpected OAuth configuration fields')
    c=client['installed']
    if not re.fullmatch(r'[0-9]+-[A-Za-z0-9_-]+\.apps\.googleusercontent\.com',c.get('client_id','')) or not re.fullmatch(r'[A-Za-z0-9_-]{1,512}',c.get('client_secret','')):
        raise ValueError('Expected Google Desktop OAuth client')
    if c.get('auth_uri') != 'https://accounts.google.com/o/oauth2/auth' or c.get('token_uri') != 'https://oauth2.googleapis.com/token':
        raise ValueError('Unexpected OAuth endpoints')
    return oauth

def payload_prepare(payload):
    oauth=validate_oauth()
    bundled=payload/'google-oauth.local.json'
    if not bundled.is_file() or digest(oauth)!=digest(bundled):
        raise ValueError('Bundled Desktop OAuth file differs from build input')
    count=0
    for p in sorted(payload.rglob('*')):
        if p.is_symlink(): raise ValueError('Unexpected payload link')
        if not p.is_file(): continue
        if p.suffix.lower() in SYMBOLS:
            p.unlink(); count+=1; continue
        if p == bundled: continue
        if p.suffix.lower() in PRIVATE_EXT or p.name.lower() in PRIVATE_NAMES or p.name.lower().startswith('client_secret_'):
            raise ValueError('Unexpected private file in payload: '+p.relative_to(payload).as_posix())
        if p.suffix.lower()=='.pem' and p.relative_to(payload).as_posix()!='Assets/update-public.pem':
            raise ValueError('Unexpected key in payload')
        # Scan project binaries and project-owned resources, not unrelated vendor code strings.
        if p.name.lower() in {'z-passage.exe','z-passage.dll','z-passage-hmi.exe','z-passage.pri','app.xbf','mainwindow.xbf'}:
            err=privacy_data(p.read_bytes(),(ROOT, os.environ.get('USERPROFILE','')))
            if err: raise ValueError(err+': '+p.relative_to(payload).as_posix())
    print(f'PASS payload preflight: {count} symbol files removed; project binaries and OAuth checked')

def source_manifest():
    rows=jsonfile(ROOT/'tools/Verified-Dependency-Sources.json')['sources']
    expected={}
    for row in rows:
        expected[row['file']]=row['sha256']
        expected[row['file']+'.sig']=row['signature_sha256']
    if len(rows)!=19 or len(expected)!=38:
        raise ValueError('Expected 19 exact sources and 19 signatures')
    return rows, expected

def dependency_cache():
    local = os.environ.get('LOCALAPPDATA')
    if not local:
        raise ValueError('LOCALAPPDATA missing; use a normal Windows user session')
    return Path(local)/'Zele-Tech'/'Z-Passage'/'Dependency-Sources'

def version_names():
    version = ET.parse(ROOT/'manager/ZPassage/ZPassage.csproj').findtext('.//Version')
    if not version or not re.fullmatch(r'\d+\.\d+\.\d+', version):
        raise ValueError('Invalid project version')
    major,minor,patch = map(int,version.split('.'))
    display=f'V{major}.{minor:02d}'+(f'.{patch}' if patch else '')
    return version,display

def import_sources(target, expected):
    # Reuse the persistent cache first, then migrate verified local copies or fetch missing files.
    if all((target/n).is_file() and digest(target/n)==h for n,h in expected.items()):
        return
    version,_=version_names() if (ROOT/'manager/ZPassage/ZPassage.csproj').is_file() else ('1.0.12','')
    filename=f'Z-Passage-V{version}-Dependency-Source.zip'
    combined='Z-Passage-V1.00.12-SVE-U-JEDNOM.zip'
    home=Path(os.environ.get('USERPROFILE',str(Path.home())))
    dirs=(ROOT,ROOT.parent,home/'Desktop',home/'Downloads')
    # Reuse a previous complete build locally when a standalone archive is
    # too large to transfer. Never read credentials, keys or compiled outputs.
    dirs=tuple(dict.fromkeys((*dirs,ROOT.parent.parent)))
    source_dirs=[]
    for directory in dirs:
        source_dirs.extend((directory/'Dependency-Sources',
                            directory/'Z-Passage-V1.00.12-FINAL-BUILD'/'Z-Passage-V1.00.12'/'Dependency-Sources',
                            directory/'Z-Passage-V1.00.12-FINAL-R2-COMPLETE-PROJECT'/'Z-Passage-V1.00.12'/'Dependency-Sources',
                            directory/'Z-Passage-V1.00.12'/'Dependency-Sources'))
    # Migrate old local projects only when the persistent cache lacks entries.
    # No old archive is required; each exact verified file can be reused.
    for directory in (home/'Desktop',home/'Downloads'):
        if directory.is_dir():
            for folder in directory.glob('Z-Passage*'):
                if folder.is_dir():
                    source_dirs.extend((folder/'Dependency-Sources',folder/f'Z-Passage-{version_names()[1]}'/'Dependency-Sources' if (ROOT/'manager/ZPassage/ZPassage.csproj').is_file() else folder/'Z-Passage-V1.00.12'/'Dependency-Sources'))
    configured=os.environ.get('ZPASSAGE_DEPENDENCY_SOURCES')
    if configured:
        source_dirs.insert(0,Path(configured))
    candidates=[d/n for d in dirs for n in (filename,combined,'Z-Passage-V1.00.12-FINAL-BUILD.zip')]
    for d in (home/'Desktop',home/'Downloads'):
        if d.is_dir():
            candidates.extend(sorted(d.glob('ZA-GITHUB-Z-Passage-*/Z-Passage-V*-Dependency-Source.zip')))
            candidates.extend(sorted(d.glob('Z-Passage-*-OBJAVA-*/ZA-GITHUB/Z-Passage-V*-Dependency-Source.zip')))
            candidates.extend(sorted(d.glob('Z-Passage-V*-Dependency-Source.zip')))
    if os.environ.get('ZPASSAGE_DEPENDENCY_ARCHIVE'):
        candidates.insert(0,Path(os.environ['ZPASSAGE_DEPENDENCY_ARCHIVE']))
    target.mkdir(parents=True,exist_ok=True)
    def install_stream(a,name,h):
        dst=target/name
        tmp=None
        try:
            with tempfile.NamedTemporaryFile(dir=target,delete=False) as t:
                tmp=Path(t.name)
                shutil.copyfileobj(a,t)
            if digest(tmp)!=h: raise ValueError('Dependency source hash mismatch: '+name)
            tmp.replace(dst)
        finally:
            if tmp is not None: tmp.unlink(missing_ok=True)
    def extract(z,prefix=''):
        if len(z.namelist()) != len(set(z.namelist())):
            raise ValueError('Duplicate source archive members')
        for name,h in expected.items():
            dst=target/name
            if dst.is_file() and digest(dst)==h: continue
            with z.open(prefix+name) as a: install_stream(a,name,h)
    for directory in dict.fromkeys(source_dirs):
        if directory.resolve()==target.resolve() or not directory.is_dir(): continue
        for name,h in expected.items():
            dst=target/name
            if dst.is_file() and digest(dst)==h: continue
            src=directory/name
            if src.is_file() and digest(src)==h:
                with src.open('rb') as a: install_stream(a,name,h)
        if all((target/n).is_file() and digest(target/n)==h for n,h in expected.items()):
            print('PASS: local verified dependency sources restored')
            return
    for archive in dict.fromkeys(candidates):
        if not archive.is_file(): continue
        try:
            with ZipFile(archive) as z:
                names=set(z.namelist())
                nested_names=sorted(n for n in names if re.fullmatch(r'Z-Passage-V[0-9.]+-Dependency-Source\.zip',n))
                if len(nested_names)==1:
                    with tempfile.TemporaryDirectory() as td:
                        nested=Path(td)/nested_names[0]
                        with z.open(nested_names[0]) as a,nested.open('wb') as b: shutil.copyfileobj(a,b)
                        with ZipFile(nested) as inner: extract(inner)
                elif all(n in names for n in expected):
                    extract(z)
                elif all('Z-Passage-V1.00.12/Dependency-Sources/'+n in names for n in expected):
                    extract(z,'Z-Passage-V1.00.12/Dependency-Sources/')
                else:
                    continue
            print('PASS: local verified dependency archive restored')
            return
        except (OSError,ValueError,KeyError,BadZipFile) as exc:
            print('Ignoring unusable dependency archive: '+type(exc).__name__)
    # A single downloadable project can be smaller than the full offline sources.
    # Fetch only the exact pinned MSYS2 source filenames, never execute downloads.
    missing=[(n,h) for n,h in expected.items() if not (target/n).is_file() or digest(target/n)!=h]
    if not all(re.fullmatch(r'mingw-w64-[A-Za-z0-9+._-]+\.src\.tar\.zst(?:\.sig)?',n) for n,h in missing):
        raise ValueError('Missing verified dependency sources.')
    for name,h in missing:
        url='https://repo.msys2.org/mingw/sources/'+name
        print('Restoring pinned source: '+name, flush=True)
        try:
            with urllib.request.urlopen(url,timeout=90) as stream:
                install_stream(stream,name,h)
        except (OSError,ValueError) as exc:
            raise ValueError('Cannot restore exact verified source: '+name+'; use the previous R2 source directory or verified source archive.') from exc
    print('PASS: exact missing dependency sources restored')

def verify_source_files():
    rows,expected=source_manifest()
    target=dependency_cache()
    import_sources(target,expected)
    print('Verified dependency cache: '+str(target))
    for name,h in expected.items():
        if not (target/name).is_file() or digest(target/name)!=h:
            raise ValueError('Dependency source hash mismatch: '+name)
    return rows,expected

def dependencies(notices):
    rows,expected=verify_source_files()
    inv=jsonfile(notices/'PAYLOAD-INVENTORY.json')
    if any('review_required' in x for x in inv['files']):
        raise ValueError('Unresolved native DLL owner')
    owners={x['msys2_package'] for x in inv['files'] if 'msys2_package' in x}
    for owner in owners:
        name, version=owner.split()
        match=[r for r in rows if name in r['packages'] and r['file'].endswith('-'+version+'.src.tar.zst')]
        if len(match)!=1: raise ValueError('Unreviewed native dependency version: '+owner)
    # Existing signature verification is pinned through the archived .sig SHA256.
    # This is not a new GPG verification and not a static-link dependency audit.
    writejson(notices/'Verified-Source-Hashes.json',{'source_files':len(expected),'native_packages':sorted(owners),'sha256':expected})
    print('PASS 38/38 source/signature hashes and exact dynamic package versions')

def active_runtime_target(deps, rid):
    target_name = deps.get('runtimeTarget', {}).get('name')
    if not isinstance(target_name, str) or not target_name.endswith('/'+rid):
        raise ValueError('Unexpected active dependency target for '+rid)
    target = deps.get('targets', {}).get(target_name)
    if not isinstance(target, dict) or not target:
        raise ValueError('Missing active dependency target: '+target_name)
    return target

def has_runtime_assets(entry):
    for kind in ('runtime', 'native', 'resources', 'runtimeTargets'):
        assets = entry.get(kind, {})
        if not isinstance(assets, dict):
            raise ValueError('Invalid dependency asset group: '+kind)
        if any(Path(name).name != '_._' for name in assets):
            return True
    return False

def package_payload_matches(package, payload):
    # Custom MSBuild targets can copy files that are not listed in deps.json.
    # Check for byte-identical files of the same name, including non-DLL assets.
    shipped = {}
    for q in payload.rglob('*'):
        if q.is_file():
            shipped.setdefault((q.name.lower(), q.stat().st_size), []).append(q)
    matches = []
    for q in package.rglob('*'):
        if not q.is_file():
            continue
        candidates = shipped.get((q.name.lower(), q.stat().st_size), ())
        if candidates:
            h = digest(q)
            if any(digest(p) == h for p in candidates):
                matches.append(q.relative_to(package).as_posix())
    return sorted(matches)

BUILD_ONLY_SDK = {'microsoft.windows.sdk.buildtools', 'microsoft.windows.sdk.buildtools.msix'}

def nonruntime_package(key, target, package, payload):
    if key not in target:
        raise ValueError('Package missing from active dependency target: '+key)
    return not has_runtime_assets(target[key]) and not package_payload_matches(package, payload)

def runtime_notices(notices,payload,rid):
    source=ROOT/'installer/vendor-notices/NuGet'
    manifest=jsonfile(source.parent/'manifest.json')
    assets=jsonfile(ROOT/'manager/ZPassage/obj/project.assets.json')
    libs={k.lower() for k in assets['libraries']}
    package_folders=[Path(x) for x in assets.get('packageFolders',{})]
    if not package_folders: raise ValueError('Missing NuGet package folders in restored assets')
    dest=notices/'Microsoft-and-dotNET'
    deps=jsonfile(payload/'Z-Passage.deps.json')
    target=active_runtime_target(deps,rid)
    excluded=[]
    grouped={}
    for rel,h in manifest.items():
        name,version,*parts=rel.split('/')
        if digest(source/rel)!=h: raise ValueError('Captured vendor notice altered: '+rel)
        grouped.setdefault((name,version),[]).append((rel,h))
    for (name,version),files in grouped.items():
        key=(name+'/'+version).lower()
        # Build-only SDK tools are not shipped; do not pretend their notices cover runtime code.
        versions={x for x in libs if x.startswith(name.lower()+'/')}
        if versions and key not in versions: raise ValueError('Vendor package version changed: '+name)
        # Some implicit runtime packages are not in the top-level assets library list.
        actual=next((p/name.lower()/version for p in package_folders if (p/name.lower()/version).is_dir()),None)
        if actual is None: raise ValueError('Vendor NuGet cache missing: '+name+'/'+version)
        if name.lower() in BUILD_ONLY_SDK:
            target_key=next((k for k in target if k.lower()==key),None)
            # A captured build-tools package outside the active target is not
            # shipped unless its actual package files match the payload.
            if ((target_key is None or not has_runtime_assets(target[target_key]))
                and not package_payload_matches(actual,payload)):
                excluded.append(name+'/'+version)
                print('PASS non-runtime package: '+name+'/'+version)
                continue
            raise ValueError('SDK build tools unexpectedly present in runtime payload: '+name+'/'+version)
        for rel,h in files:
            q=actual/Path(*rel.split('/')[2:])
            if not q.is_file() or digest(q)!=h: raise ValueError('Restored vendor notice differs: '+rel)
            out=dest/rel
            out.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(q,out)
    # Read actual .NET runtime pack versions from the freshly published dependency manifest.
    runtime=[]
    for key in target:
        name,version=key.split('/',1)
        name=name.lower().removeprefix('runtimepack.')
        if name.startswith(('microsoft.netcore.app.runtime.','microsoft.windowsdesktop.app.runtime.','microsoft.aspnetcore.app.runtime.')):
            runtime.append((name,version))
    if not any(n=='microsoft.netcore.app.runtime.'+rid for n,v in runtime):
        raise ValueError('Cannot identify exact self-contained .NET runtime pack')
    for name,version in runtime:
        actual=next((p/name/version for p in package_folders if (p/name/version).is_dir()),None)
        if actual is None: raise ValueError('Missing exact .NET runtime NuGet pack '+name+'/'+version)
        files=[q for q in actual.iterdir() if q.is_file() and NOTICE.fullmatch(q.name)]
        if not any(q.name.lower().startswith('license') for q in files) or not any('notice' in q.name.lower() for q in files):
            raise ValueError('Missing exact .NET runtime license/third-party notices: '+name+'/'+version)
        for q in files:
            out=dest/name/version/q.name
            out.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(q,out)
    # Also collect notices of additional runtime NuGet packages, if any, from their exact versions.
    approved={n.lower()+'/'+v for n,v in grouped}
    for key in sorted(target):
        name,version=key.lower().split('/',1)
        if name.startswith('runtimepack.') or name+'/'+version in approved or name=='z-passage': continue
        if deps['libraries'][key].get('type')!='package': continue
        actual=next((p/name/version for p in package_folders if (p/name/version).is_dir()),None)
        if actual is None: raise ValueError('Additional package not found: '+key)
        if name in BUILD_ONLY_SDK:
            if not nonruntime_package(key,target,actual,payload):
                raise ValueError('SDK build tools unexpectedly present in runtime payload: '+key)
            excluded.append(key)
            print('PASS non-runtime package: '+key)
            continue
        files=[q for q in actual.iterdir() if q.is_file() and NOTICE.fullmatch(q.name)]
        if not files:
            if nonruntime_package(key,target,actual,payload):
                excluded.append(key)
                print('PASS non-runtime package: '+key)
                continue
            raise ValueError('Additional runtime package lacks notices: '+key)
        for q in files:
            out=dest/name/version/q.name
            out.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(q,out)
    header=('Z-Passage: Microsoft redistributable component terms\r\n\r\n'
            'Acceptance below applies to Microsoft components only. It does not change or restrict '
            'the MIT or GPL rights for Z-Passage, the GPL rights for TigerVNC, or rights granted by other open-source licences. '
            'No Microsoft endorsement is claimed. All component notices are installed in the licenses folder.\r\n\r\n')
    # Present the complete unmodified license texts (deduplicated by bytes) for acceptance.
    terms=[]
    for q in sorted(dest.rglob('*')):
        if q.is_file() and q.name.lower().startswith('license'):
            data=q.read_text(encoding='utf-8-sig',errors='strict')
            if 'MICROSOFT SOFTWARE LICENSE TERMS' in data.upper() and data not in terms:
                terms.append(data)
    if not terms: raise ValueError('Microsoft runtime terms unavailable')
    (notices/'Microsoft-Runtime-Terms.txt').write_text(header+'\n\n--------------------\n\n'.join(terms),encoding='utf-8-sig')
    writejson(notices/'Runtime-Notice-Hashes.json', {q.relative_to(dest).as_posix():digest(q) for q in sorted(dest.rglob('*')) if q.is_file()})
    writejson(notices/'Non-Runtime-Package-Review.json', {
        'excluded': sorted(excluded),
        'method': 'No active runtime assets and no same-name byte-identical payload file; not a complete custom build-target or legal audit.'
    })
    print('PASS exact captured Windows App SDK notices and local .NET runtime notices')

def public_source_scan(archive):
    with ZipFile(archive) as z:
        if z.testzip() is not None: raise ValueError('Invalid public source archive')
        for info in z.infolist():
            path=Path(info.filename)
            if path.name.lower() in PRIVATE_NAMES or path.suffix.lower() in PRIVATE_EXT|SYMBOLS:
                raise ValueError('Private source archive member: '+info.filename)
            # Scan project-owned code and docs; upstream retains original authors and text.
            if any(x in path.parts for x in ('engine-source','upstream','vendor-notices')): continue
            if path.suffix.lower() in {'.cs','.py','.ps1','.cmd','.json','.md','.txt','.xml','.xaml','.iss','.html','.csproj','.mjs','.svg','.js','.css','.toml'} or path.name in {'.gitignore','.gitattributes','_headers','_redirects'}:
                issue=privacy_data(z.read(info),(ROOT,os.environ.get('USERPROFILE','')))
                if issue: raise ValueError(issue+': '+info.filename)

def release_assets():
    version,display=version_names()
    out=ROOT/'installer_output'
    for rid,arch in [('win-arm64','ARM64'),('win-x64','x64')]:
        n=ROOT/'build'/('installer-notices-'+rid)
        for file in ['Verified-Source-Hashes.json','Runtime-Notice-Hashes.json','Non-Runtime-Package-Review.json','Microsoft-Runtime-Terms.txt','Supplemental-Notices.json','PAYLOAD-INVENTORY.json']:
            if not (n/file).is_file(): raise ValueError('Missing build audit: '+rid+'/'+file)
        exe=out/f'Z-Passage-{display}-Setup-{arch}.exe'
        if digest(exe)!=exe.with_name(exe.name+'.sha256').read_text().split()[0].lower():
            raise ValueError('Installer hash mismatch')
    source_name=f'Z-Passage-V{version}-Source.zip'
    a=ROOT/'build/installer-notices-win-arm64'/source_name
    b=ROOT/'build/installer-notices-win-x64'/source_name
    public_source_scan(a);public_source_scan(b)
    with ZipFile(a) as za,ZipFile(b) as zb:
        if {x.filename:x.CRC for x in za.infolist()}!={x.filename:x.CRC for x in zb.infolist()}:
            raise ValueError('Both architectures must contain identical source files')
        for x in za.namelist():
            if za.read(x)!=zb.read(x): raise ValueError('Different corresponding source: '+x)
    shutil.copyfile(a,out/a.name)
    _,expected=source_manifest()
    target=dependency_cache()
    archive=out/f'Z-Passage-V{version}-Dependency-Source.zip'
    tmp=archive.with_suffix('.partial')
    with ZipFile(tmp,'w',ZIP_STORED) as z:
        for name,h in sorted(expected.items()):
            q=target/name
            if digest(q)!=h: raise ValueError('Dependency source changed')
            z.write(q,name)
        z.writestr('SHA256SUMS.txt',''.join(f'{h}  {n}\n' for n,h in sorted(expected.items())))
    with ZipFile(tmp) as z:
        for name,h in expected.items():
            with z.open(name) as f:
                if hashlib.file_digest(f,'sha256').hexdigest()!=h: raise ValueError('Dependency ZIP verification failed')
    tmp.replace(archive)
    (out/'TECHNICAL-CHECKS.txt').write_text('PASS: build gates and archive checks.\nNOT legal approval, extracted installer inspection or Windows GUI/runtime testing.\n',encoding='utf-8')
    print('PASS both installers and matching public source assets in installer_output; release review still required')

def asset_names():
    version,display=version_names()
    return [f'Z-Passage-{display}-Setup-{arch}.exe' for arch in ('ARM64','x64')]+[
        f'Z-Passage-V{version}-Source.zip', f'Z-Passage-V{version}-Dependency-Source.zip']

def copy_github(stage):
    out=ROOT/'installer_output'
    stage.mkdir()
    hashes={}
    for name in asset_names():
        source=out/name
        if not source.is_file() or source.is_symlink():
            raise ValueError('Missing release asset: '+name)
        shutil.copyfile(source,stage/name)
        hashes[name]=digest(stage/name)
        if hashes[name]!=digest(source): raise ValueError('Desktop copy differs: '+name)
    (stage/'SHA256SUMS.txt').write_text(''.join(f'{h}  {n}\n' for n,h in hashes.items()),encoding='ascii')
    (stage/'OBJAVA.txt').write_text(
        'Technical packaging complete. Upload only the two EXE and two ZIP files to a private GitHub draft.\n'
        'Keep the draft until installation, synchronization and licence review pass.\n',encoding='utf-8')
    return hashes


def export_github(desktop):
    # Standalone exporter retained for callers that need only GitHub assets.
    version,display=version_names()
    if not desktop.is_dir(): raise ValueError('Windows Desktop directory not found')
    stamp=datetime.now().strftime('%Y%m%d-%H%M%S-%f')
    dest=desktop/f'ZA-GITHUB-Z-Passage-{display}-{stamp}'
    with tempfile.TemporaryDirectory(dir=desktop,prefix='.zp-export-') as temp:
        stage=Path(temp)/'release'
        hashes=copy_github(stage)
        stage.rename(dest)
    writejson(ROOT/'installer_output/github-export.json',{'version':version,'folder':str(dest),'sha256':hashes})
    return dest


def export_publication(desktop):
    # Publish both local folders atomically; a failed export leaves no ready marker.
    version,display=version_names()
    if not desktop.is_dir(): raise ValueError('Windows Desktop directory not found')
    stamp=datetime.now().strftime('%Y%m%d-%H%M%S-%f')
    dest=desktop/f'Z-Passage-{display}-OBJAVA-{stamp}'
    marker=ROOT/'installer_output/github-export.json'
    marker.unlink(missing_ok=True)
    with tempfile.TemporaryDirectory(dir=desktop,prefix='.zp-export-') as temp:
        stage=Path(temp)/'release'; stage.mkdir()
        gh=stage/'ZA-GITHUB'; hashes=copy_github(gh)
        cf=stage/'ZA-CLOUDFLARE'; cf.mkdir()
        r2=cf/'R2-PRIVATE'; r2.mkdir()
        r2hash={}
        for arch,src in zip(('ARM64','x64'),asset_names()[:2]):
            # Stable feed format uses the canonical SemVer filename, not the padded display name.
            name=f'Z-Passage-V{version}-Setup-{arch}.exe'
            shutil.copyfile(gh/src,r2/name)
            r2hash[name]=digest(r2/name)
            if r2hash[name]!=hashes[src]: raise ValueError('Cloudflare installer copy differs')
        (r2/'SHA256SUMS.txt').write_text(''.join(f'{h}  {n}\n' for n,h in r2hash.items()),encoding='ascii')
        # These are separate services. Never overwrite the website with either Worker.
        workers=cf/'WORKERS'; keys=workers/'z-passage-password-keys'; updates=workers/'z-passage-updates'
        keys.mkdir(parents=True);updates.mkdir()
        for name in ('worker.mjs','wrangler.toml','README.md'):
            shutil.copyfile(ROOT/'tools/password-key-service'/name,keys/name)
        for name in ('updates.mjs','README.md'):
            shutil.copyfile(ROOT/'docs/site-integration'/name,updates/name)
        # Only explicitly approved static website files are copied. No nested archives, secrets or binaries.
        import importlib.util
        spec=importlib.util.spec_from_file_location('site_public_pack',ROOT/'tools/Pack-InstallerSource.py')
        pack=importlib.util.module_from_spec(spec);spec.loader.exec_module(pack)
        website=cf/'WEB-PREVIEW'; website.mkdir()
        for rel in sorted(pack.PUBLIC_DOCS):
            if not rel.startswith('docs/site-hr-en/'): continue
            source=ROOT/rel
            if not source.is_file() or source.is_symlink(): raise ValueError('Missing website asset: '+rel)
            target=website/rel.removeprefix('docs/site-hr-en/')
            if target.suffix.lower() in {'.html','.css','.js'} or target.name in {'_headers','_redirects'}:
                if privacy_data(source.read_bytes(),(ROOT,os.environ.get('USERPROFILE',''))): raise ValueError('Private website text: '+rel)
            target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source,target)
        if not (website/'index.html').is_file(): raise ValueError('Missing website index')
        (cf/'OBJAVA.txt').write_text(
            f'Z-Passage {display} | private staging only.\n'
            'R2-PRIVATE: use an access-restricted bucket without a public domain or r2.dev access, and a versioned private prefix.\n'
            'Do not place installers in a public Worker route or publish a stable manifest.\n'
            'WEB-PREVIEW: local HR/EN website with downloads disabled. Deploy only to an authenticated preview, not the public website.\n'
            'WORKERS: reference copies for the two distinct existing services. The password-key Worker already has the manual redirect fix.\n'
            'Do not replace the website Worker or change production secrets.\n'
            'PRIPREMI-CLOUDFLARE.cmd in the project optionally prepares a signed bundle locally; it does not upload.\n'
            'Actual installation, password sync and redistribution review remain required for public release.\n',encoding='utf-8')
        (stage/'START-OVDJE.txt').write_text(f'{display}: technical staging only.\nZA-GITHUB: four release assets.\nZA-CLOUDFLARE: private installers, website preview and separate Worker sources.\n',encoding='utf-8')
        stage.rename(dest)
    writejson(marker,{'version':version,'folder':str(dest/'ZA-GITHUB'),'cloudflare':str(dest/'ZA-CLOUDFLARE'),'sha256':hashes,'cloudflare_sha256':r2hash})
    print('GITHUB ASSETS: '+str(dest/'ZA-GITHUB'))
    print('CLOUDFLARE ASSETS: '+str(dest/'ZA-CLOUDFLARE'))
    return dest


def main():
    p=argparse.ArgumentParser()
    g=p.add_mutually_exclusive_group(required=True)
    g.add_argument('--preflight',action='store_true')
    g.add_argument('--prepare-payload',type=Path)
    g.add_argument('--dependencies',type=Path)
    g.add_argument('--runtime-notices',type=Path)
    g.add_argument('--source-scan',type=Path)
    g.add_argument('--release-assets',action='store_true')
    p.add_argument('--payload',type=Path)
    p.add_argument('--rid')
    p.add_argument('--desktop',type=Path)
    a=p.parse_args()
    if a.preflight:
        validate_oauth(); verify_source_files()
        print('PASS production OAuth configuration and all 38 dependency source/signature hashes')
    elif a.prepare_payload: payload_prepare(a.prepare_payload)
    elif a.dependencies: dependencies(a.dependencies)
    elif a.runtime_notices: runtime_notices(a.runtime_notices,a.payload,a.rid)
    elif a.source_scan: public_source_scan(a.source_scan)
    elif a.release_assets:
        release_assets()
        if a.desktop is not None: export_publication(a.desktop)

if __name__=='__main__': main()
