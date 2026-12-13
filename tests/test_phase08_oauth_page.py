from pathlib import Path
import re, json, unittest, xml.etree.ElementTree as ET
R=Path(__file__).resolve().parents[1];M=R/'manager/ZPassage'
class Phase08(unittest.TestCase):
    def test_success_after_durable_save(self):
        s=(M/'GoogleOAuth.cs').read_text();start=s.index('internal static async Task SignInAsync');end=s.index('private static async Task TryWritePageAsync',start);s=s[start:end]
        self.assertLess(s.index('if (!result.Matched)'),s.index('await ExchangeAsync'))
        self.assertLess(s.index('await ExchangeAsync'),s.index('GoogleTokenStore.Save'))
        self.assertLess(s.index('GoogleTokenStore.Save'),s.index('TryWritePageAsync(stream, true, true'))
        self.assertIn('TryWritePageAsync(stream, false, true',s)
        self.assertIn('finally { listener.Stop(); }',s)
    def test_page_security(self):
        s=(M/'GoogleOAuthPage.cs').read_text()
        for token in ['success = success && matched','Encoding.UTF8.GetBytes(html)','Content-Length: {body.Length}',"default-src 'none'",'Referrer-Policy: no-referrer','Cache-Control: no-store','WebUtility.HtmlEncode(title)','WebUtility.HtmlEncode(detail)','data:image/png;base64,','prefers-color-scheme:dark']:
            self.assertIn(token,s)
        self.assertNotIn('<script',s);self.assertNotIn('https://',s)
    def test_logo_and_catalog(self):
        for project in [M/'ZPassage.csproj',R/'manager/ContractTests/ContractTests.csproj']:
            resources=ET.parse(project).findall('.//EmbeddedResource');resource=next(x for x in resources if x.get('LogicalName')=='ZPassage.OAuthLogo.png')
            self.assertTrue((project.parent/resource.get('Include')).read_bytes().startswith(b'\x89PNG\r\n\x1a\n'))
        rows=dict(re.findall(r'\["([^"\n]+)"\] = new\[\] \{ (.*?) \},',(M/'UiLanguage.cs').read_text()))
        for key in ['Sign-in to your Google account was successful.','You can close this tab and continue using Z-Passage.','Return to Z-Passage and try again.']:
            self.assertEqual(len(json.loads('['+rows[key]+']')),22)
    def test_focus_only_after_auth(self):
        s=(M/'GoogleSettings.cs').read_text();start=s.index('await GoogleOAuth.SignInAsync');end=s.index('GoogleAccountPresentation.Clear',start);s=s[start:end]
        self.assertIn('config.Language',s);self.assertIn('if(!closed)',s);self.assertIn('editor.Activate()',s);self.assertIn('ManagerWindowActivation',s)
        self.assertNotIn('Close()',s)
