from pathlib import Path
import unittest
import xml.etree.ElementTree as ET
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'
def read(p):return p.read_text(encoding='utf-8-sig')
class BrandingTests(unittest.TestCase):
    def test_visible_brand_and_metadata(self):
        self.assertIn('Title="Z-Passage"',read(M/'MainWindow.xaml'))
        self.assertIn('Tip = "Z-Passage"',read(M/'TrayIcon.cs'))
        self.assertIn('Z-Passage {DisplayUpdateVersion(InstalledUpdateVersion)}',read(M/'MainWindow.xaml.cs'))
        self.assertIn('typeof(MainWindow).Assembly.GetName().Version!',read(M/'MainWindow.Updates.cs'))
        self.assertIn('Solutions by Ivan Zelenika',read(M/'MainWindow.xaml'))
        self.assertIn('<Product>Z-Passage</Product>',read(M/'ZPassage.csproj'))
        self.assertIn('Z-Passage-V$displayVersion-Setup-$Architecture',read(R/'tools/Compile-Installer.ps1'))
        self.assertIn('UninstallDisplayName=Z-Passage',read(R/'installer/Z-Passage.iss'))
    def test_independent_identity(self):
        self.assertIn('"Zele-Tech", "Z-Passage"',read(M/'ProfileStore.cs'))
        self.assertIn('Z-Passage.GoogleOAuth.v1:',read(M/'GoogleOAuth.cs'))
        self.assertIn('z-passage-commit-v1-',read(M/'GoogleConfigCommit.cs'))
        self.assertIn('z-passage-config-v1.json',read(M/'GoogleDriveTransport.cs'))
        self.assertIn('Z-Passage - Startup.lnk',read(M/'StartupSettings.cs'))
        self.assertIn('<AssemblyName>Z-Passage</AssemblyName>',read(M/'ZPassage.csproj'))
        i=read(R/'installer/Z-Passage.iss');self.assertIn('AppId={{B6D43F9C-1D6E-4D52-9E07-32BFBD37F85E}',i)
        self.assertIn('UsePreviousAppDir=yes',i)
        for folder in ('commonprograms','autodesktop'):
            self.assertIn('Name: "{'+folder+'}\\Z-Passage"',i)
            self.assertNotIn('Name: "{'+folder+'}\\Z-Passage.lnk"; Check: OwnInstalledPayload',i)
    def test_no_previous_product_identity(self):
        import re, io, zipfile
        from importlib.util import spec_from_file_location, module_from_spec
        spec=spec_from_file_location('source_pack',R/'tools/Pack-InstallerSource.py')
        pack=module_from_spec(spec);spec.loader.exec_module(pack)
        previous=re.compile(rb"(?:plc[\s_-]*)?z[\s_-]*" + rb"viewer|9be25289" + rb"-0c5b-4bd9-a4e8-209310ba1e51", re.I)
        def inspect(name, data):
            self.assertIsNone(previous.search(name.encode()), name)
            self.assertIsNone(previous.search(data), name)
            self.assertIsNone(previous.search(data.replace(b'\x00',b'')), name)
            if zipfile.is_zipfile(io.BytesIO(data)):
                with zipfile.ZipFile(io.BytesIO(data)) as z:
                    for member in z.infolist():
                        if not member.is_dir(): inspect(name+'/'+member.filename,z.read(member))
        files=[R/f for f in pack.FILES]
        for folder in pack.TOP:
            files.extend(f for f in (R/folder).rglob('*') if f.is_file() and not pack.SKIP.intersection(f.relative_to(R).parts))
        for f in files:
            if not pack.private_document(R,f):
                inspect(f.relative_to(R).as_posix(), f.read_bytes())
        self.assertIn('ZeleTech.ZPassage.HMI.',read(M/'SessionSignals.cs'))
        self.assertIn('ZeleTech.ZPassage.HMI.',read(R/'engine-source/vncviewer/vncviewer.cxx'))
        self.assertIn('DefaultDirName={autopf}\\Zele-Tech\\Z-Passage',read(R/'installer/Z-Passage.iss'))
    def test_assets(self):
        ET.parse(R/'branding/Z-Passage.svg')
        self.assertEqual((M/'Assets/Z-Passage.ico').read_bytes(),(R/'engine-source/media/icons/z-passage.ico').read_bytes())
        self.assertEqual((M/'Assets/Z-Passage.png').read_bytes(),(R/'docs/site/icon.png').read_bytes())
        for path in (R/'docs/site').rglob('*.html'):
            self.assertIn('Z-Passage',read(path))
if __name__=='__main__': unittest.main()
