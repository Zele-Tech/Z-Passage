from pathlib import Path
import hashlib, unittest, re, json, struct
R=Path(__file__).resolve().parents[1]
class Phase12(unittest.TestCase):
    def test_official_resource_provenance(self):
        original=R/'branding/GoogleSignIn-Light-Original.png'
        provenance=(R/'branding/GoogleSignIn-PROVENANCE.txt').read_text()
        self.assertIn(hashlib.sha256(original.read_bytes()).hexdigest(),provenance)
        self.assertEqual(struct.unpack('>II',original.read_bytes()[16:24]),(160,160))
        self.assertIn('Show text=No',provenance)
    def test_protocol_error_routed_before_upstream_text(self):
        s=(R/'engine-source/vncviewer/vncviewer.cxx').read_text()
        block=s.split('void abort_connection_with_unexpected_error',1)[1].split('void disconnect()',1)[0]
        self.assertLess(block.index('plc::failureTextKey(e.what())'),block.index('An unexpected error occurred'))
        h=(R/'engine-source/vncviewer/PlcConnectionText.h').read_text()
        for key in ('SecurityMismatch','ProtocolFailed'):
            row=re.search(r'^    \{(.*?)\}, // '+key+'$',h,re.M)[1]
            values=json.loads('['+row+']');self.assertEqual(len(values),24);self.assertTrue(all(v.strip() for v in values))
    def test_donation_amount_precision(self):
        s=(R/'manager/ZPassage/MainWindow.xaml.cs').read_text().split('CreateTipsWindow()',1)[1].split('private void Settings_Click',1)[0]
        self.assertIn('new[] { 3, 8, 14 }',s)
        self.assertIn('"https://ko-fi.com/zeletech/donate"',s)
        self.assertIn('"https://ko-fi.com/zeletech/donate?amount=8"',s)
        self.assertIn('"https://ko-fi.com/zeletech/donate?amount=14"',s)
        self.assertNotIn('utm_',s)
