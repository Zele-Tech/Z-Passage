# SPDX-License-Identifier: GPL-2.0-or-later
import base64
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import Mock, patch
from types import SimpleNamespace
ROOT=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('rollback',ROOT/'tools/Rollback-Release.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

class RollbackTests(unittest.TestCase):
    def test_signed_bundle_and_tamper(self):
        with tempfile.TemporaryDirectory() as tmp:
            p=Path(tmp); private=p/'fixture-private.pem'; public=p/'fixture-public.pem'
            subprocess.run(['openssl','genpkey','-algorithm','RSA','-pkeyopt','rsa_keygen_bits:2048','-out',str(private)],check=True,capture_output=True)
            subprocess.run(['openssl','pkey','-in',str(private),'-pubout','-out',str(public)],check=True,capture_output=True)
            files=[]
            for arch in ('ARM64','x64'):
                f=p/f'Z-Passage-V1.0.15-Setup-{arch}.exe';f.write_bytes(b'MZfixture'+arch.encode());files.append(f)
            candidate=m.load('Prepare-UpdateRelease').prepare('1.0.15',*files,'fixture',private,public,p/'candidate')
            pub=m.load('Publish-Release'); pub.PUBLIC_KEY=public
            raw=(candidate/'stable.bundle.json').read_bytes()
            self.assertEqual(m.validate_bundle(raw,pub)['version'],'1.0.15')
            # Isolate both backup sources: real Desktop exports use the production
            # signing key, not this test's ephemeral RSA fixture key.
            with patch.dict(os.environ,{'LOCALAPPDATA':tmp}), patch.object(m.Path,'home',return_value=p/'isolated-home'):
                self.assertEqual(m.archive(raw,pub).read_bytes(),raw)
                self.assertEqual(m.archive(raw,pub).read_bytes(),raw)
                self.assertEqual(m.find_bundle('1.0.15',None,pub)[0],raw)
            pair=json.loads(raw);pair['manifest']=base64.b64encode(b'{}').decode()
            with self.assertRaises(subprocess.CalledProcessError):m.validate_bundle(json.dumps(pair).encode(),pub)
    def test_dry_run_never_executes(self):
        owner=Mock();pub=m.load('Publish-Release'); owner.load.return_value=pub
        cur={'version':'1.0.16'};target={'version':'1.0.15'}
        with patch('sys.argv',['rollback','1.0.15']),patch.object(m,'load',return_value=owner),patch.object(m,'read_current',return_value=(b'current',cur,'etag')),patch.object(m,'find_bundle',return_value=(b'target',Path('backup'))),patch.object(m,'validate_bundle',return_value=target),patch.object(m,'github_release'),patch.object(m,'verify_target'),patch.object(m,'execute') as execute:
            m.main();execute.assert_not_called()
    def test_wrong_confirmation_never_executes(self):
        owner=Mock();pub=m.load('Publish-Release');owner.load.return_value=pub
        with patch('sys.argv',['rollback','1.0.15','--apply']),patch.object(m,'load',return_value=owner),patch.object(m,'read_current',return_value=(b'current',{'version':'1.0.16'},'etag')),patch.object(m,'find_bundle',return_value=(b'target',Path('backup'))),patch.object(m,'validate_bundle',return_value={'version':'1.0.15'}),patch.object(m,'github_release',return_value={}),patch.object(m,'verify_target'),patch('builtins.input',return_value='wrong'),patch.object(m,'execute') as execute:
            m.main();execute.assert_not_called()
    def test_etag_change_blocks_write(self):
        pub=Mock();args=SimpleNamespace(repo='Zele-Tech/Z-Passage')
        with patch.object(m,'archive'),patch.object(m,'ensure_current',return_value='changed'):
            with self.assertRaises(ValueError):m.execute(args,pub,b'old',{},b'new',{},'etag',{},False)
            pub.run.assert_not_called()
    def test_restore_before_github_and_no_delete_by_default(self):
        pub=Mock();pub.BUNDLE='stable.bundle.json';pub.r2_command.return_value=('aws','put-object')
        args=SimpleNamespace(repo='Zele-Tech/Z-Passage')
        with patch.object(m,'archive',return_value=Path('backup')),patch.object(m,'ensure_current',return_value='etag'),patch.object(m.subprocess,'check_output',return_value=json.dumps({'tag_name':'v1.0.15'})):
            m.execute(args,pub,b'old',{'version':'1.0.16'},b'new',{'version':'1.0.15'},'etag',{'body':'notes'},False)
        calls=[c.args for c in pub.run.call_args_list]
        self.assertEqual(calls[0][:2],('aws','put-object'));self.assertIn('--if-match',calls[0]);self.assertTrue(any('--latest' in c for c in calls));self.assertFalse(any('delete-object' in c or 'delete-asset' in c for c in calls))
    def test_withdraw_removes_only_two_executables_after_restore(self):
        pub=Mock();pub.BUNDLE='stable.bundle.json';pub.r2_command.side_effect=lambda args,op,key:('aws',op,key)
        args=SimpleNamespace(repo='Zele-Tech/Z-Passage')
        current={'version':'1.0.16','assets':[{'architecture':a,'filename':f'Z-Passage-V1.0.16-Setup-{a}.exe'} for a in ('ARM64','x64')]}
        names=m.github_names(current)
        with patch.object(m,'archive',return_value=Path('backup')),patch.object(m,'ensure_current',return_value='etag'),patch.object(m,'github_release',return_value={'assets':[{'name':n} for n in names]}),patch.object(m.subprocess,'check_output',return_value=json.dumps({'tag_name':'v1.0.15'})):
            m.execute(args,pub,b'old',current,b'new',{'version':'1.0.15'},'etag',{},True)
        calls=[c.args for c in pub.run.call_args_list]
        self.assertEqual(calls[0][:2],('aws','put-object'))
        self.assertEqual({c[4] for c in calls if c[:3]==('gh','release','delete-asset')},set(names))
        self.assertEqual({c[2] for c in calls if c[:2]==('aws','delete-object')},{a['filename'] for a in current['assets']})
