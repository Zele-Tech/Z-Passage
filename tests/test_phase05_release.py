import base64
import hashlib
import importlib.util
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('release_tool', ROOT/'tools/Prepare-UpdateRelease.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)

@unittest.skipUnless(shutil.which('openssl'), 'OpenSSL unavailable')
class ReleasePublication(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.private = self.root/'fixture-private.pem'
        self.public = self.root/'fixture-public.pem'
        subprocess.run(['openssl','genpkey','-algorithm','RSA','-pkeyopt','rsa_keygen_bits:2048','-out',str(self.private)], check=True, capture_output=True)
        subprocess.run(['openssl','pkey','-in',str(self.private),'-pubout','-out',str(self.public)], check=True, capture_output=True)
        self.arm = self.root/'Z-Passage-V0.98-Setup-ARM64.exe'
        self.x64 = self.root/'Z-Passage-V0.98-Setup-x64.exe'
        # Deliberately synthetic: tests signing and hashing, not PE architecture.
        self.arm.write_bytes(b'MZfixture-arm64')
        self.x64.write_bytes(b'MZfixture-x64')
        self.out = self.root/'published'
    def prepare(self, version='0.98.0'):
        return module.prepare(version,self.arm,self.x64,'Test notes',self.private,self.public,self.out)
    def test_signed_release_and_tamper(self):
        self.prepare()
        manifest = self.out/'stable.json'
        signature = self.out/'stable.sig'
        data = json.loads(manifest.read_text())
        self.assertEqual(data['version'],'0.98.0')
        self.assertEqual({x['architecture'] for x in data['assets']},{'ARM64','x64'})
        for asset in data['assets']:
            payload = (self.out/asset['filename']).read_bytes()
            self.assertEqual(asset['sha256'],hashlib.sha256(payload).hexdigest())
            self.assertEqual(asset['size'],len(payload))
            self.assertEqual(asset['url'],module.ORIGIN+asset['filename'])
        self.assertEqual(len(list(self.out.iterdir())),5)
        bundle = json.loads((self.out/'stable.bundle.json').read_text())
        self.assertEqual(base64.b64decode(bundle['manifest']), manifest.read_bytes())
        self.assertEqual(base64.b64decode(bundle['signature']), signature.read_bytes())
        manifest.write_bytes(manifest.read_bytes()+b' ')
        result = subprocess.run(['openssl','dgst','-sha256','-verify',str(self.public),'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-signature',str(signature),str(manifest)],capture_output=True)
        self.assertNotEqual(result.returncode,0)
    def test_patch_release_normalizes_installer_name(self):
        self.arm = self.arm.rename(self.root/'Z-Passage-V1.00.4-Setup-ARM64.exe')
        self.x64 = self.x64.rename(self.root/'Z-Passage-V1.00.4-Setup-x64.exe')
        self.prepare('1.0.4')
        signed = json.loads((self.out/'stable.json').read_text())
        self.assertEqual(signed['version'], '1.0.4')
        self.assertEqual([a['filename'] for a in signed['assets']],
                         ['Z-Passage-V1.0.4-Setup-ARM64.exe', 'Z-Passage-V1.0.4-Setup-x64.exe'])

    def test_no_overwrite(self):
        self.out.mkdir(); marker=self.out/'existing'; marker.write_text('keep')
        with self.assertRaises(FileExistsError): self.prepare()
        self.assertEqual(marker.read_text(),'keep')
    def test_invalid_version_and_payload(self):
        with self.assertRaises(ValueError): self.prepare('0.98-beta')
        self.arm.write_bytes(b'not executable')
        with self.assertRaises(ValueError): self.prepare()
        self.assertFalse(self.out.exists())
    def test_wrong_public_key(self):
        self.public.write_text('not a valid public key')
        with self.assertRaises(subprocess.CalledProcessError): self.prepare()
        self.assertFalse(self.out.exists())
