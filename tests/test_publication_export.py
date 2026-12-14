import importlib.util
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import shutil
ROOT=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('release_checks',ROOT/'tools/Release-Checks.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

class PublicationExportTests(unittest.TestCase):
    def fixture(self,root):
        (root/'installer_output').mkdir()
        (root/'Desktop').mkdir()
        (root/'tools').mkdir()
        shutil.copyfile(ROOT/'tools/Pack-InstallerSource.py',root/'tools/Pack-InstallerSource.py')
        shutil.copytree(ROOT/'tools/password-key-service',root/'tools/password-key-service',ignore=shutil.ignore_patterns('__pycache__'))
        for name in ('site-hr-en','site-integration'):
            shutil.copytree(ROOT/'docs'/name,root/'docs'/name)
        for n in m.asset_names(): (root/'installer_output'/n).write_bytes(n.encode())
        (root/'installer_output'/'private.txt').write_bytes(b'not a release asset')
    def test_separated_atomic_export(self):
        with tempfile.TemporaryDirectory() as d:
            r=Path(d)
            with patch.object(m,'version_names',return_value=('1.0.15','V1.00.15')):
                self.fixture(r)
                with patch.object(m,'ROOT',r):
                    folder=m.export_publication(r/'Desktop')
                    gh=folder/'ZA-GITHUB'; cf=folder/'ZA-CLOUDFLARE'
                    self.assertEqual(set(p.name for p in gh.iterdir()),set(m.asset_names())|{'SHA256SUMS.txt','OBJAVA.txt'})
                    self.assertEqual(set(p.name for p in cf.iterdir()),{'R2-PRIVATE','WEB-PREVIEW','WORKERS','OBJAVA.txt'})
                    self.assertEqual(set(p.name for p in (cf/'R2-PRIVATE').iterdir()),{'Z-Passage-V1.0.15-Setup-ARM64.exe','Z-Passage-V1.0.15-Setup-x64.exe','SHA256SUMS.txt'})
                    self.assertEqual(m.digest(gh/m.asset_names()[0]),m.digest(cf/'R2-PRIVATE/Z-Passage-V1.0.15-Setup-ARM64.exe'))
                    self.assertIn('redirect: "manual"',(cf/'WORKERS/z-passage-password-keys/worker.mjs').read_text())
                    self.assertFalse(list((cf/'WEB-PREVIEW').rglob('*.zip')))
                    self.assertFalse(list(cf.rglob('stable*')))
                    self.assertTrue((cf/'WEB-PREVIEW/hr/download/index.html').is_file())
                    self.assertTrue(Path(m.jsonfile(r/'installer_output/github-export.json')['folder']).samefile(gh))
                    (r/'docs/site-hr-en/index.html').unlink()
                    with self.assertRaises(ValueError): m.export_publication(r/'Desktop')
                    self.assertFalse((r/'installer_output/github-export.json').exists())
                    # Native Windows/MSYS Python can preserve mixed separators in Path objects.
                    # Check the actual filesystem identity, not the spelling of the paths.
                    remaining = list((r/'Desktop').iterdir())
                    self.assertEqual(len(remaining), 1)
                    self.assertTrue(remaining[0].samefile(folder))
