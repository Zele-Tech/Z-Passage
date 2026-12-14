from pathlib import Path
import importlib.util
import unittest
import tempfile
import json
from zipfile import ZipFile
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('release_checks',ROOT/'tools/Release-Checks.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

class DistributionChecksTests(unittest.TestCase):
    def test_privacy_detection(self):
        self.assertIsNone(m.privacy_data(b'ordinary public source'))
        self.assertIsNotNone(m.privacy_data(('C:/Us'+'ers/Example/Desktop/x').encode()))
        self.assertIsNotNone(m.privacy_data(('C:/Us'+'ers/Example/Desktop/x').encode('utf-16le')))
        self.assertIsNotNone(m.privacy_data(b'-----BEGIN '+b'PRIVATE KEY-----'))
        self.assertIsNotNone(m.privacy_data(b'chat'+b'gpt'))
    def test_exact_manifest(self):
        rows, expected=m.source_manifest()
        self.assertEqual(len(rows),19); self.assertEqual(len(expected),38)
    def test_symbol_and_oauth(self):
        with tempfile.TemporaryDirectory() as d:
            r=Path(d); payload=r/'payload';payload.mkdir()
            cred=r/'credentials';cred.mkdir()
            obj={'installed':{'client_id':'123-fake.apps.googleusercontent.com','client_secret':'synthetic',
                               'auth_uri':'https://accounts.google.com/o/oauth2/auth','token_uri':'https://oauth2.googleapis.com/token'}}
            data=json.dumps(obj)
            (cred/'google-oauth.production.json').write_text(data)
            (payload/'google-oauth.local.json').write_text(data)
            (payload/'Z-Passage.pdb').write_bytes(b'debug')
            (payload/'Z-Passage.exe').write_bytes(b'ordinary')
            with patch.object(m,'ROOT',r):
                m.payload_prepare(payload)
                self.assertFalse((payload/'Z-Passage.pdb').exists())
                (payload/'tokens.json').write_text('fixture')
                with self.assertRaises(ValueError): m.payload_prepare(payload)
    def test_setup_gate_order(self):
        build=(ROOT/'tools/Build-Installer.ps1').read_text()
        iss=(ROOT/'installer/Z-Passage.iss').read_text()
        self.assertLess(build.index('--prepare-payload'),build.index("'Inventory-Payload.py'"))
        self.assertLess(build.index('--runtime-notices'),build.index("'Compile-Installer.ps1'"))
        self.assertIn('LicenseFile={#Notices}',iss)
        self.assertIn('Excludes: "*.pdb',iss)
        self.assertIn('ACCEPTMICROSOFTTERMS',iss)

    def test_runtime_target_and_build_only_package(self):
        key='Microsoft.Windows.SDK.BuildTools/10.0.26100.4654'
        target_name='.NETCoreApp,Version=v8.0/win-arm64'
        deps={'runtimeTarget':{'name':target_name},
              'targets':{target_name:{key:{'dependencies':{},'runtime':{'_._':{}}}}}}
        active=m.active_runtime_target(deps,'win-arm64')
        with self.assertRaises(ValueError):
            m.active_runtime_target(deps,'win-x64')
        with tempfile.TemporaryDirectory() as d:
            root=Path(d); package=root/'pkg'; payload=root/'payload'
            package.mkdir(); payload.mkdir()
            (package/'tool.exe').write_bytes(b'tool')
            self.assertTrue(m.nonruntime_package(key,active,package,payload))
            for kind in ('runtime','native','resources','runtimeTargets'):
                active[key]={kind:{'lib/file.dll':{}}}
                self.assertFalse(m.nonruntime_package(key,active,package,payload))
            active[key]={'dependencies':{}}
            (payload/'tool.exe').write_bytes(b'tool')
            self.assertFalse(m.nonruntime_package(key,active,package,payload))
            (payload/'tool.exe').write_bytes(b'else')
            self.assertTrue(m.nonruntime_package(key,active,package,payload))

    def test_runtime_notice_integration(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d); payload=root/'payload'; payload.mkdir()
            notices=root/'notices'; notices.mkdir()
            cache=root/'packages'; cache.mkdir()
            vendor=root/'installer/vendor-notices/NuGet'; vendor.mkdir(parents=True)
            obj=root/'manager/ZPassage/obj'; obj.mkdir(parents=True)
            ms='Microsoft.WindowsAppSDK.Runtime/1.0'
            build='Microsoft.Windows.SDK.BuildTools/10.0.26100.4654'
            extra='Other.Package/1.0'
            runtime='runtimepack.Microsoft.NETCore.App.Runtime.win-arm64/8.0.0'
            files={'license.txt':'MICROSOFT SOFTWARE LICENSE TERMS\\nfixture'}
            manifest={}
            for k, texts in [(ms,files), (build,{}), (extra,{}),
                    ('Microsoft.NETCore.App.Runtime.win-arm64/8.0.0',
                     {'LICENSE.TXT':'fixture','THIRD-PARTY-NOTICES.TXT':'fixture'})]:
                n,v=k.lower().split('/')
                pkg=cache/n/v; pkg.mkdir(parents=True)
                for f,text in texts.items():
                    (pkg/f).write_text(text,encoding='utf-8')
                if k==ms:
                    for f in texts:
                        q=vendor/k/f; q.parent.mkdir(parents=True,exist_ok=True)
                        q.write_bytes((pkg/f).read_bytes()); manifest[k+'/'+f]=m.digest(q)
            m.writejson(vendor.parent/'manifest.json',manifest)
            m.writejson(obj/'project.assets.json',{'libraries':{ms:{},build:{},extra:{}},
                                                  'packageFolders':{str(cache):{}}})
            name='.NETCoreApp,Version=v8.0/win-arm64'
            target={ms:{},build:{'dependencies':{}},extra:{'runtime':{'lib/extra.dll':{}}},runtime:{}}
            deps={'runtimeTarget':{'name':name},'targets':{name:target},
                  'libraries':{k:{'type':'package'} for k in target}}
            m.writejson(payload/'Z-Passage.deps.json',deps)
            with patch.object(m,'ROOT',root):
                with self.assertRaisesRegex(ValueError,'Other.Package'):
                    m.runtime_notices(notices,payload,'win-arm64')
                (cache/'other.package/1.0/LICENSE.txt').write_text('fixture')
                m.runtime_notices(notices,payload,'win-arm64')
                report=m.jsonfile(notices/'Non-Runtime-Package-Review.json')
                self.assertEqual(report['excluded'],[build])
                self.assertTrue((notices/'Microsoft-Runtime-Terms.txt').is_file())
                tool=cache/'microsoft.windows.sdk.buildtools/10.0.26100.4654/tool.exe'
                tool.write_bytes(b'build tool')
                (payload/'tool.exe').write_bytes(b'build tool')
                with self.assertRaisesRegex(ValueError,'SDK build tools unexpectedly present'):
                    m.runtime_notices(notices,payload,'win-arm64')
                (payload/'tool.exe').unlink()
                # Exercise the x64 target independently using exact x64 runtime notices.
                x64_runtime=runtime.replace('win-arm64','win-x64')
                x64_cache=cache/'microsoft.netcore.app.runtime.win-x64/8.0.0'
                x64_cache.mkdir(parents=True)
                for q in (cache/'microsoft.netcore.app.runtime.win-arm64/8.0.0').iterdir():
                    (x64_cache/q.name).write_bytes(q.read_bytes())
                x64_target={k.replace('win-arm64','win-x64'):v for k,v in target.items()}
                x64_name=name.replace('win-arm64','win-x64')
                m.writejson(payload/'Z-Passage.deps.json',{
                    'runtimeTarget':{'name':x64_name},
                    'targets':{x64_name:x64_target},
                    'libraries':{k:{'type':'package'} for k in x64_target}})
                m.runtime_notices(notices,payload,'win-x64')
                self.assertTrue((notices/'Microsoft-and-dotNET/microsoft.netcore.app.runtime.win-x64/8.0.0/LICENSE.TXT').is_file())

    def test_reuse_prior_complete_build_sources(self):
        with tempfile.TemporaryDirectory() as d:
            home=Path(d); desktop=home/'Desktop'
            root=desktop/'R2'/'Z-Passage-V1.00.12'; root.mkdir(parents=True)
            old=desktop/'Z-Passage-V1.00.12-FINAL-BUILD'/'Z-Passage-V1.00.12'/'Dependency-Sources'
            old.mkdir(parents=True)
            name='fixture.src.tar.zst'
            (old/name).write_bytes(b'correct data')
            expected={name:m.digest(old/name)}
            target=root/'Dependency-Sources'
            with patch.object(m,'ROOT',root), patch.dict(m.os.environ,{'USERPROFILE':str(home)},clear=True):
                m.import_sources(target,expected)
                self.assertEqual(m.digest(target/name),expected[name])
                (target/name).unlink()
                (old/name).write_bytes(b'incorrect data')
                with self.assertRaisesRegex(ValueError,'Missing verified dependency sources'):
                    m.import_sources(target,expected)

    def test_pinned_source_download_fallback(self):
        import io
        with tempfile.TemporaryDirectory() as d:
            root=Path(d)/'project'; root.mkdir()
            target=root/'Dependency-Sources'
            name='mingw-w64-fixture-1.0-1.src.tar.zst'
            data=b'exact verified source'
            expected={name:m.hashlib.sha256(data).hexdigest()}
            with patch.object(m,'ROOT',root), patch.dict(m.os.environ,{'USERPROFILE':d},clear=True):
                with patch.object(m.urllib.request,'urlopen',return_value=io.BytesIO(data)) as fetch:
                    m.import_sources(target,expected)
                    fetch.assert_called_once_with('https://repo.msys2.org/mingw/sources/'+name,timeout=90)
                self.assertEqual((target/name).read_bytes(),data)
                (target/name).unlink()
                with patch.object(m.urllib.request,'urlopen',return_value=io.BytesIO(b'wrong')):
                    with self.assertRaisesRegex(ValueError,'Cannot restore exact verified source'):
                        m.import_sources(target,expected)
                self.assertFalse((target/name).exists())
