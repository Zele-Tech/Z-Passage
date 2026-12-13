# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
M=ROOT/'manager/ZPassage'
class GoogleOAuthPreparationTests(unittest.TestCase):
    def test_oauth_contract(self):
        s=(M/'GoogleOAuth.cs').read_text(encoding="utf-8")
        for x in ['RandomNumberGenerator.GetBytes(32)','SHA256.HashData','FixedTimeEquals','IPAddress.Loopback, 0','ExclusiveAddressUse = true','code_challenge_method','S256','AllowAutoRedirect = false','DataProtectionScope.CurrentUser','GoogleDesktopClient.TokenEndpoint','GoogleDesktopClient.RevokeEndpoint','UseShellExecute = true','deadline.CancelAfter']:
            self.assertIn(x,s)
        self.assertNotIn('DriveEndpoint',s)
        self.assertNotIn('http://0.0.0.0',s)
    def test_preview_contract(self):
        s=(M/'GooglePreviewContract.cs').read_text(encoding="utf-8")
        for x in ['if (!optedIn) return null','MaxBytes = 1024 * 1024','w is 0 or > 640','h is 0 or > 480','Crc32','ZLibStream','ProfileId != profile.Id','Endpoint != ProfileStore.CredentialEndpoint(profile)']:
            self.assertIn(x,s)
        self.assertNotIn('HttpClient',s)
        self.assertNotIn('ProtectedPassword',s)
    def test_ui_contract(self):
        ui=(M/'GoogleSettings.cs').read_text(encoding="utf-8")
        self.assertIn('One-time account consent is required',ui)
        self.assertIn('GooglePreviewPreference.Load(store)',ui)
        self.assertIn('GoogleOAuth.SignInAsync',ui)
        self.assertIn('GoogleTokenStore.Delete(store)',ui)
        self.assertNotIn('GoogleOAuth.DisconnectAsync',ui)
        self.assertIn('operation?.Cancel()',ui)
        self.assertIn('CreateGoogleSection(settings)',(M/'MainWindow.xaml.cs').read_text(encoding="utf-8"))
    def test_new_contracts_linked(self):
        c=(ROOT/'manager/ContractTests/ContractTests.csproj').read_text(encoding="utf-8")
        self.assertIn('GoogleOAuth.cs',c)
        self.assertIn('GooglePreviewContract.cs',c)
