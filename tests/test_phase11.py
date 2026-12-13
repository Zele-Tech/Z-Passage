"""Phase 11 source/resource tests; not Windows GUI tests."""
import base64, importlib.util, pathlib, struct, subprocess, tempfile, unittest
R=pathlib.Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('source_pack',R/'tools/Pack-InstallerSource.py'); pack=importlib.util.module_from_spec(spec);spec.loader.exec_module(pack)
class Phase11(unittest.TestCase):
    def test_google_resource(self):
        p=R/'branding/GoogleG.png'; b=p.read_bytes()
        self.assertEqual(b[:8],b'\x89PNG\r\n\x1a\n'); self.assertEqual(struct.unpack('>II',b[16:24]),(128,128));self.assertEqual(b[25],6)
        self.assertIn('GoogleG.png',(R/'tools/Build-Installer.ps1').read_text());self.assertIn('Google mark publication integrity check failed',(R/'tools/Build-Manager.ps1').read_text())
    def test_device_shortcut_icon(self):
        self.assertIn('shortcut.IconLocation = Path.Combine(AppContext.BaseDirectory, "Assets", "Z-Passage.ico")',(R/'manager/ZPassage/LaunchContract.cs').read_text())
    def test_public_key_only(self):
        with tempfile.TemporaryDirectory() as d:
            root=pathlib.Path(d); (root/'branding').mkdir(); private=root/'private.pem'; public=root/'branding/update-public.pem'
            subprocess.run(['openssl','genpkey','-algorithm','RSA','-pkeyopt','rsa_keygen_bits:2048','-out',str(private)],check=True,capture_output=True)
            subprocess.run(['openssl','pkey','-in',str(private),'-pubout','-out',str(public)],check=True,capture_output=True)
            self.assertTrue(pack.is_public_update_key(root,public));self.assertFalse(pack.is_public_update_key(root,private))
            original=public.read_bytes();public.write_bytes(original+private.read_bytes());self.assertFalse(pack.is_public_update_key(root,public))
            public.write_bytes(private.read_bytes().replace(b'PRIVATE KEY',b'PUBLIC KEY'));self.assertFalse(pack.is_public_update_key(root,public))
            public.write_bytes(original);other=root/'other.pem';other.write_bytes(original);self.assertFalse(pack.is_public_update_key(root,other))
    def test_private_checkpoint_exclusion(self):
        for p in ['docs/V0.98_PHASE11.md','docs/V0.98_PHASE10_TEST_RESULTS.txt','docs/CHECKPOINT_02_IZVJESTAJ.md']:
            self.assertTrue(pack.private_document(R,R/p))

class Phase11Additional(unittest.TestCase):
    def test_all_manager_direct_translation_literals_have_translations(self):
        import re,json
        m=R/'manager/ZPassage'
        entries=re.findall(r'\["([^"\n]+)"\] = new\[\] \{ (.*?) \},',(m/'UiLanguage.cs').read_text(encoding='utf-8'))
        self.assertEqual(len(entries),len(set(k for k,_ in entries)))
        rows={k:json.loads('['+v+']') for k,v in entries}
        literals=set(re.findall(r'T\("(?:[^"\\]|\\.)*"\s*,\s*"((?:[^"\\]|\\.)*)"\)','\n'.join(p.read_text(encoding='utf-8') for p in m.glob('*.cs'))))
        self.assertGreater(len(literals),60)
        self.assertFalse(literals-rows.keys(),literals-rows.keys())
        for key in literals:
            self.assertEqual(len(rows[key]),22)
            self.assertTrue(all(v.strip() for v in rows[key]))
    def test_key_validation_before_publication(self):
        b=(R/'tools/Build-Manager.ps1').read_text(encoding='utf-8')
        self.assertLess(b.index('--verify-update-key'),b.index('Copy-Item -LiteralPath $updateKey'))
        self.assertIn('Update key publication integrity check failed',b)
        i=(R/'tools/Build-Installer.ps1').read_text(encoding='utf-8')
        self.assertLess(i.index('--verify-update-key'),i.index('Compile-Installer.ps1'))
        self.assertIn('Unexpected update trust key in installer payload',i)
        self.assertIn('Installer asset integrity check failed',i)
    def test_absent_key_cli_fails_closed(self):
        # The actual project has no production key; verify the CLI in an isolated copy.
        import shutil,sys
        with tempfile.TemporaryDirectory() as d:
            root=pathlib.Path(d);(root/'tools').mkdir();(root/'branding').mkdir()
            script=root/'tools/Pack-InstallerSource.py';shutil.copyfile(R/'tools/Pack-InstallerSource.py',script)
            result=subprocess.run([sys.executable,str(script),'--verify-update-key'],capture_output=True)
            self.assertEqual(result.returncode,1)
            self.assertIn(b'Invalid RSA public update key',result.stderr)
            private=root/'private.pem';public=root/'branding/update-public.pem'
            subprocess.run(['openssl','genpkey','-algorithm','RSA','-pkeyopt','rsa_keygen_bits:2048','-out',str(private)],check=True,capture_output=True)
            subprocess.run(['openssl','pkey','-in',str(private),'-pubout','-out',str(public)],check=True,capture_output=True)
            result=subprocess.run([sys.executable,str(script),'--verify-update-key'],capture_output=True)
            self.assertEqual(result.returncode,0)

if __name__=='__main__': unittest.main()
