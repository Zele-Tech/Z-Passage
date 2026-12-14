import importlib.util
import io
import hashlib
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
ROOT=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('checks_cache',ROOT/'tools/Release-Checks.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

class CacheDistributionTests(unittest.TestCase):
    def test_cache_persists_between_projects(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d)
            name='mingw-w64-fixture-1.0-1.src.tar.zst'
            data=b'fixture'; expected={name:hashlib.sha256(data).hexdigest()}
            with patch.dict(m.os.environ,{'LOCALAPPDATA':str(root/'appdata'),'USERPROFILE':d},clear=True):
                cache=m.dependency_cache()
                for i in range(2):
                    p=root/f'project-{i}';p.mkdir()
                    with patch.object(m,'ROOT',p), patch.object(m.urllib.request,'urlopen',return_value=io.BytesIO(data)) as fetch:
                        m.import_sources(cache,expected)
                        self.assertEqual(fetch.call_count,1 if i==0 else 0)
                        self.assertFalse((p/'Dependency-Sources').exists())
                self.assertEqual((cache/name).read_bytes(),data)
                (cache/name).write_bytes(b'corrupt')
                with patch.object(m.urllib.request,'urlopen',return_value=io.BytesIO(data)) as fetch:
                    m.import_sources(cache,expected)
                    self.assertEqual(fetch.call_count,1)
                self.assertEqual((cache/name).read_bytes(),data)
    def test_desktop_export_exact_allowlist(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d); out=root/'installer_output'; out.mkdir()
            desktop=root/'Desktop';desktop.mkdir()
            with patch.object(m,'ROOT',root), patch.object(m,'version_names',return_value=('1.2.3','V1.02.3')):
                for n in m.asset_names(): (out/n).write_bytes(n.encode())
                (out/'private.txt').write_bytes(b'fixture')
                folder=m.export_github(desktop)
                self.assertEqual(set(p.name for p in folder.iterdir()),set(m.asset_names())|{'SHA256SUMS.txt','OBJAVA.txt'})
                self.assertEqual(m.jsonfile(out/'github-export.json')['version'],'1.2.3')
                folder2=m.export_github(desktop)
                self.assertNotEqual(folder,folder2)
                (out/m.asset_names()[0]).unlink()
                with self.assertRaises(ValueError):m.export_github(desktop)
