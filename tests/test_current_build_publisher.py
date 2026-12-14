# SPDX-License-Identifier: GPL-2.0-or-later
import importlib.util
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch, Mock
from types import SimpleNamespace
ROOT=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('current',ROOT/'tools/Publish-CurrentBuild.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

class CurrentPublisherTests(unittest.TestCase):
    def test_config_uses_local_endpoint_and_fixed_bucket(self):
        with tempfile.TemporaryDirectory() as temp:
            d=Path(temp)/'Zele-Tech/Z-Passage-Publisher';d.mkdir(parents=True)
            (d/'endpoint.txt').write_text('https://'+'1'*32+'.r2.cloudflarestorage.com')
            with patch.dict(os.environ,{'LOCALAPPDATA':temp},clear=True):
                settings=m.settings()
                self.assertEqual(settings.aws_profile,'z-passage')
                self.assertEqual(settings.bucket,'z-passage-releases')
                os.environ['AWS_ACCESS_KEY_ID']='fixture'
                with self.assertRaises(ValueError):m.settings()
    def test_check_access_does_not_prepare_build(self):
        with patch.object(m,'settings'),patch.object(m,'preflight',return_value=(1,0,15)),patch.object(m,'load') as load,patch('sys.argv',['publisher','--check-access']):
            m.main();load.assert_called_once_with('Publish-Release')
    def test_same_version_refused_before_sign_or_push(self):
        pub=m.load('Publish-Release'); draft=Mock();draft.verify_export.return_value=('1.0.15','V1.00.15',[])
        with patch.object(m,'settings'),patch.object(m,'preflight',return_value=(1,0,15)),patch.object(m,'load',side_effect=[pub,Mock(),draft]),patch('sys.argv',['publisher']),patch.object(m,'push_source') as push:
            with self.assertRaises(ValueError):m.main()
            push.assert_not_called()
    def test_release_notes_are_version_specific(self):
        version=m.load('Release-Checks').version_names()[0]
        notes=m.release_notes(version,'V'+version)
        self.assertIn('## Changes',notes)
        self.assertNotIn('## 1.0.12',notes)
