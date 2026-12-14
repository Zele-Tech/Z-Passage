# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import importlib.util, tempfile, unittest, zipfile, shutil, uuid
R = Path(__file__).resolve().parents[1]
def load(name):
    spec = importlib.util.spec_from_file_location(name, R/'tools'/f'{name}.py')
    mod = importlib.util.module_from_spec(spec); spec.loader.exec_module(mod); return mod
pack = load('Pack-InstallerSource')
class PublicSourceTests(unittest.TestCase):
    def test_excludes_private_development_material(self):
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp)/R.name; shutil.copytree(R, root, ignore=shutil.ignore_patterns('bin','obj','__pycache__','.git','work','build','installer_output','credentials','secrets','Dependency-Sources','Private-Materials'))
            marker=uuid.uuid4().hex
            for name in ['docs/INTERNAL-NOTES.md','NASTAVI_OVDJE.md','START_OVDJE_PRIVATNO.md','legacy/private.txt','private-handoff/notes.txt','credentials/google-oauth.production.json']:
                p=root/name; p.parent.mkdir(parents=True,exist_ok=True); p.write_text(marker)
            out=Path(temp)/'public.zip'; pack.pack(root,out)
            with zipfile.ZipFile(out) as z:
                self.assertFalse(any(marker.encode() in z.read(n) for n in z.namelist()))
                self.assertIn(root.name+'/docs/BUILD.md',z.namelist())
            (root/'manager/secret.pfx').write_text('synthetic')
            with self.assertRaises(ValueError): pack.pack(root,Path(temp)/'bad.zip')
    def test_staging_must_match_clean_source(self):
        publish=load('Publish-Release')
        with tempfile.TemporaryDirectory() as temp:
            out=Path(temp)/'public.zip'; pack.pack(R,out); publish.verify_source(out)
            with zipfile.ZipFile(out,'a') as z: z.writestr(R.name+'/docs/INTERNAL.md','synthetic')
            with self.assertRaises(ValueError): publish.verify_source(out)
