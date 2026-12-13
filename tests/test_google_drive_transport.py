# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
M=ROOT/'manager/ZPassage'
class DriveTransportTests(unittest.TestCase):
    def test_restricted_transport(self):
        s=(M/'GoogleDriveTransport.cs').read_text(encoding="utf-8")
        for marker in ['spaces=appDataFolder','new[] { "appDataFolder" }','AllowAutoRedirect = false','UseCookies = false','GoogleOAuth.RefreshAsync','AuthenticationHeaderValue("Bearer", token)','TimeSpan.FromSeconds(45)','response.Content.Headers.ContentLength > max','data.Length + count > max','CloudConfiguration.Parse','config.Serialize()','preview.ValidateFor(profile)','file.EndpointHash != EndpointHash(profile)','Hash(bytes) != file.Hash','if (!consent)','current != expected','Duplicate cloud objects','uploadType=multipart']:
            self.assertIn(marker,s)
        for marker in ['ProtectedPassword','File.ReadAllBytes','ProfileStore.AtomicWrite','profiles.json']:
            self.assertNotIn(marker,s)
    def test_no_production_caller_before_consent_and_merge(self):
        for f in M.glob('*.cs'):
            if f.name!='GoogleDriveTransport.cs':
                self.assertNotIn('new GoogleDriveTransport',f.read_text(encoding="utf-8"),f.name)
        self.assertIn('One-time account consent is required',(M/'GoogleSettings.cs').read_text(encoding="utf-8"))
    def test_mock_contract_registered(self):
        self.assertIn('GoogleDriveTransport.cs',(ROOT/'manager/ContractTests/ContractTests.csproj').read_text(encoding="utf-8"))
        self.assertIn('await DriveTransportTests.RunAsync()', (ROOT/'manager/ContractTests/Program.cs').read_text(encoding="utf-8"))
        self.assertIn('HttpMessageHandler',(ROOT/'manager/ContractTests/DriveTransportTests.cs').read_text(encoding="utf-8"))
    def test_public_setup_documentation(self):
        s=(ROOT/'docs/GOOGLE_SYNC_SETUP.md').read_text(encoding="utf-8")
        for marker in ['Desktop OAuth client','drive.appdata','credentials/google-oauth.production.json','Never publish refresh tokens','Do not change the root key','synthetic PLC profiles']:
            self.assertIn(marker,s)
