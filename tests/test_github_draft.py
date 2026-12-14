import importlib.util
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
from types import SimpleNamespace
from zipfile import ZipFile
ROOT=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('draft',ROOT/'tools/GitHub-Draft.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)
class DraftTests(unittest.TestCase):
    def test_stage_exact_source_no_private(self):
        publisher=m.load('Publish-Release')
        with tempfile.TemporaryDirectory() as d:
            base=Path(d); repo=base/'checkout';repo.mkdir()
            m.git(repo,'init','-b','main')
            m.git(repo,'config','user.name','Fixture')
            m.git(repo,'config','user.email','fixture@example.invalid')
            (repo/'README.md').write_bytes(b'old')
            m.git(repo,'add','README.md')
            m.git(repo,'commit','-m','old')
            (repo/'private.txt').write_bytes(b'fixture')
            archive=base/'source.zip'
            with ZipFile(archive,'w') as z:
                z.writestr('source/README.md',b'new')
                z.writestr('source/tools/new.py',b'new source')
            commit=m.stage_git(repo,archive,'1.0.12',publisher)
            self.assertEqual(m.tree(repo,commit),publisher.source_blobs(archive))
            self.assertEqual(m.stage_git(repo,archive,'1.0.12',publisher),commit)
    def test_refuse_published(self):
        response=SimpleNamespace(returncode=0,stdout='{"isDraft":false,"tagName":"v1.0.12","assets":[]}',stderr='')
        with patch.object(m.subprocess,'run',return_value=response):
            with self.assertRaises(ValueError):m.draft_info('v1.0.12')
