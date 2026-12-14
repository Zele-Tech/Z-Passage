# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
from zipfile import ZipFile
import importlib.util
import tempfile
import unittest
from unittest.mock import patch
from types import SimpleNamespace
import hashlib
ROOT=Path(__file__).resolve().parents[1]
def load(name):
    spec=importlib.util.spec_from_file_location(name,ROOT/'tools'/f'{name}.py')
    mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod);return mod
verify=load('Verify-SourceLicenses');pack=load('Pack-InstallerSource');inventory=load('Inventory-Payload')
class ReleasePreparationTests(unittest.TestCase):
    def test_license_notices(self):
        self.assertEqual(verify.verify(ROOT),(31,26))
    def test_source_delivery(self):
        with tempfile.TemporaryDirectory() as temp:
            out=Path(temp)/'source.zip';pack.pack(ROOT,out)
            with ZipFile(out) as z:
                for name in ['LICENSE','LICENSE-MIT.txt','COPYRIGHT.md','README.md','.gitignore','engine-source/FORK_CHANGES.md','patches/0025-licence-notices.patch','manager/ZPassage/GoogleSyncContract.cs']:
                    self.assertIn(ROOT.name+'/'+name,z.namelist())
                self.assertIsNone(z.testzip())
                self.assertFalse(any("/private-handoff/" in n for n in z.namelist()))
                self.assertTrue(all(ROOT.name+"/"+n not in z.namelist() for n in pack.PRIVATE_DOCS))
    def test_private_names(self):
        for name in ['google-oauth.local.json','google-oauth.production.json','CLIENT_SECRET_123.json','profiles.json','profiles.json.bak','google-sync-state.local.json','google-sync-state.local.json.123.tmp','tokens.json','test.PFX','backup.zvp','private.key']:
            self.assertTrue(pack.is_private(Path(name)))
        self.assertFalse(pack.is_private(Path('global.json')))
    def test_inventory(self):
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp);payload=root/'publish';engine=payload/'engine';engine.mkdir(parents=True)
            prefix=root/'ucrt64';(prefix/'bin').mkdir(parents=True)
            data=b'example native DLL';(engine/'libexample.dll').write_bytes(data);(prefix/'bin/libexample.dll').write_bytes(data)
            (engine/'other.dll').write_bytes(b'unknown owner');(payload/'example.exe').write_bytes(b'example executable')
            with patch.object(inventory.subprocess,'run',side_effect=[SimpleNamespace(returncode=0,stdout='mingw-w64-ucrt-x86_64-example\n'),SimpleNamespace(returncode=0,stdout='mingw-w64-ucrt-x86_64-example 1.0-1\n')]):
                report=inventory.inventory(payload,prefix,root/'pacman.exe','x64')
            files={f['path']:f for f in report['files']}
            self.assertEqual(files['engine/libexample.dll']['sha256'],hashlib.sha256(data).hexdigest())
            self.assertEqual(files['engine/libexample.dll']['msys2_package'],'mingw-w64-ucrt-x86_64-example 1.0-1')
            self.assertIn('review_required',files['engine/other.dll'])
            self.assertIn('development-only',report['status'])
    def test_cloud_contract_static(self):
        source=(ROOT/'manager/ZPassage/GoogleSyncContract.cs').read_text(encoding="utf-8")
        self.assertIn('https://www.googleapis.com/auth/drive.appdata',source)
        self.assertIn('JsonUnmappedMemberHandling.Disallow',source)
        self.assertNotIn('HttpClient',source)
        self.assertNotIn('ProtectedPassword',source)
        self.assertNotIn('public JsonElement? Window',source)
        self.assertIn('Id = p.Id, Name = p.Name, Ip = p.Ip, Port = p.Port',source)
        self.assertIn('GoogleSyncContract.cs',(ROOT/'manager/ContractTests/ContractTests.csproj').read_text(encoding="utf-8"))
if __name__=='__main__':unittest.main()
