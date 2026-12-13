"""Release fixture tests. No live publishing or Windows executable testing."""
import base64
import importlib.util
from pathlib import Path
import json
import shutil
import subprocess
import tempfile
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'

def load(name):
    spec=importlib.util.spec_from_file_location(name,R/'tools'/f'{name}.py')
    mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod);return mod
prepare=load('Prepare-UpdateRelease')
verify=load('Verify-UpdateRelease')

@unittest.skipUnless(shutil.which('openssl'),'OpenSSL unavailable')
class ReleaseVerify(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup)
        self.root=Path(tmp.name);self.key=self.root/'key.pem';self.pub=self.root/'pub.pem';self.release=self.root/'release'
        subprocess.run(['openssl','genpkey','-algorithm','RSA','-pkeyopt','rsa_keygen_bits:2048','-out',str(self.key)],check=True,capture_output=True)
        subprocess.run(['openssl','pkey','-in',str(self.key),'-pubout','-out',str(self.pub)],check=True,capture_output=True)
        self.a=self.root/'Z-Passage-V0.98-Setup-ARM64.exe';self.x=self.root/'Z-Passage-V0.98-Setup-x64.exe'
        self.a.write_bytes(b'MZarm fixture');self.x.write_bytes(b'MZx64 fixture')
        prepare.prepare('0.98.0',self.a,self.x,'Notes',self.key,self.pub,self.release)
    def resign(self,data):
        manifest=self.release/'stable.json';manifest.write_text(json.dumps(data))
        subprocess.run(['openssl','dgst','-sha256','-sign',str(self.key),'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-out',str(self.release/'stable.sig'),str(manifest)],check=True,capture_output=True)
        (self.release/'stable.bundle.json').write_text(json.dumps({
            'manifest': base64.b64encode(manifest.read_bytes()).decode('ascii'),
            'signature': base64.b64encode((self.release/'stable.sig').read_bytes()).decode('ascii')
        }))
    def test_valid(self): self.assertEqual(verify.verify(self.pub,self.release),'0.98.0')
    def test_tampered_asset(self):
        (self.release/self.x.name).write_bytes(b'MZx64 fixturE')
        with self.assertRaises(ValueError): verify.verify(self.pub,self.release)
    def test_tampered_manifest(self):
        with (self.release/'stable.json').open('ab') as f:f.write(b' ')
        with self.assertRaises(subprocess.CalledProcessError): verify.verify(self.pub,self.release)
    def test_signed_bad_url(self):
        data=json.loads((self.release/'stable.json').read_text());data['assets'][0]['url']+='?tracking=1';self.resign(data)
        with self.assertRaises(ValueError):verify.verify(self.pub,self.release)
    def test_private_key_refused(self):
        with self.assertRaises(ValueError):verify.verify(self.key,self.release)
    def test_duplicate_architecture(self):
        data=json.loads((self.release/'stable.json').read_text());data['assets'][1]=data['assets'][0];self.resign(data)
        with self.assertRaises(ValueError):verify.verify(self.pub,self.release)

class RuntimeUiContracts(unittest.TestCase):
    def test_raw_exception_not_rendered(self):
        for f in ('MainWindow.xaml.cs','SettingsEditorWindow.cs','App.xaml.cs'):
            s=(M/f).read_text();self.assertNotIn('Notice.Message = e.Message',s);self.assertNotIn('error.Text = e.Message',s);self.assertNotIn('Text = $"{stage}: {e.Message}',s)
        s=(M/'UserFacingError.cs').read_text();self.assertIn('error is UserFacingError known',s);self.assertIn('The operation failed.',s)
    def test_fixed_asset_path(self):
        s=(M/'UpdateRelease.cs').read_text();self.assertIn('url.Query.Length != 0',s);self.assertIn('url.AbsolutePath != "/updates/" + name',s)

    def test_contract_project_contains_new_dependencies(self):
        s=(R/'manager/ContractTests/ContractTests.csproj').read_text()
        for name in ('InstallationGate.cs','UserFacingError.cs'):
            self.assertIn('../ZPassage/'+name,s)
