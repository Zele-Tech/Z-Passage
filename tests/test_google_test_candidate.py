# SPDX-License-Identifier: GPL-2.0-or-later
"""Static gates only; native contract tests exercise state transitions on Windows."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'
class GoogleCandidateTests(unittest.TestCase):
    def test_single_build_mode(self):
        build=(R/'tools/Build-All.ps1').read_text(encoding="utf-8")
        publish=(R/'tools/Build-Manager.ps1').read_text(encoding="utf-8")
        compiler=(R/'tools/Compile-Installer.ps1').read_text(encoding="utf-8")
        for text in (build,publish,compiler,(M/'ZPassage.csproj').read_text(encoding='utf-8')):
            for marker in ('GoogleTest','EnableGoogleSyncLab','GOOGLE-TEST-BUILD.txt','PLC_GOOGLE_SYNC_LAB'):
                self.assertNotIn(marker,text)
        self.assertIn("Run-SourceTests.py",build)
        runner=(R/'tools/Run-SourceTests.py').read_text(encoding='utf-8')
        self.assertIn("glob('test_*.py')",runner)
        self.assertNotIn("test_google_",runner)
        self.assertLess(build.index('manager/ContractTests/ContractTests.csproj'),build.index("'Build-Manager.ps1'"))
        self.assertFalse((M/'GoogleSyncLab.cs').exists())
        for f in M.glob('*.cs'):
            self.assertNotIn('GoogleSyncLab',f.read_text(encoding='utf-8'),f.name)
    def test_normal_consent_and_local_disconnect(self):
        ui=(M/'GoogleSettings.cs').read_text(encoding="utf-8")
        self.assertIn('if(startSync&&!closed)',ui)
        self.assertIn('signIn.IsEnabled = (!saved||(reconnect&&configured)) && !googleOperation',ui)
        self.assertLess(ui.index('GoogleDesktopClient.ImportLocal('),ui.index('GoogleOAuth.SignInAsync('))
        self.assertNotIn('reviewHint',ui)
        self.assertIn('GoogleTokenStore.Delete(store)',ui)
        self.assertNotIn('GoogleOAuth.DisconnectAsync',ui)
        consent=(M/'GoogleConsentUi.cs').read_text(encoding="utf-8")
        self.assertLess(consent.index('!GoogleTokenStore.Exists(store)'),consent.index('GoogleSyncCoordinator.OpenAsync'))
        self.assertLess(consent.index('dialog.ShowAsync()'),consent.index('coordinator.SwitchAccount('))
        self.assertIn('if(needsPreview)coordinator.SetPreviewConsent(true)',consent)
        self.assertNotIn('Process.Start',consent)
        self.assertIn('!previewBefore && previewAfter && GoogleTokenStore.Exists(store)',(M/'MainWindow.xaml.cs').read_text(encoding="utf-8"))
        self.assertIn('bool preferRemoteSettings = baseline is null',(M/'GoogleSyncMerge.cs').read_text(encoding="utf-8"))
    def test_account_switch_starts_fresh_and_preserves_authorization_gate(self):
        s=(M/'GoogleSyncState.cs').read_text(encoding="utf-8");section=s.split('internal static GoogleSyncState SwitchBinding',1)[1].split('private static GoogleSyncState Update',1)[0]
        for x in ['!explicitConsent','current.Account!=expectedAccount','current.Generation!=expectedGeneration','current.PendingCommit is not null','GooglePreviewIntent.RequireEmpty(store)','store.ClearSyncRemovalIntents()','new GoogleSyncState { Account = verifiedAccount, Generation = checked(current.Generation + 1) }']:
            self.assertIn(x,section)
        self.assertLess(section.index('GooglePreviewIntent.RequireEmpty(store)'),section.index('Write(store,next)'))
        self.assertNotIn('Baseline =',section)
        self.assertNotIn('PreviewConsent = true',section)
        reset=s.split('internal static void ResetLocalWorkspace',1)[1].split('internal static GoogleSyncState SwitchBinding',1)[0]
        for marker in ('store.ClearSyncRemovalIntents()','GooglePreviewIntent.ForgetLocalRetry(store)','File.Delete(PathFor(store))'):
            self.assertIn(marker,reset)
        c=(M/'GoogleSyncCoordinator.cs').read_text(encoding="utf-8").split('internal GoogleSyncState SwitchAccount',1)[1].split('internal string AccountKey',1)[0]
        self.assertIn('GoogleOperationLease.Acquire(store)',c)
        self.assertLess(c.index('io.EnsureAuthorized'),c.index('GoogleSyncState.SwitchBinding'))
        self.assertIn('returning to an account starts with no old baseline or preview consent',(R/'manager/ContractTests/SyncStateTests.cs').read_text(encoding='utf-8'))
    def test_retention_bounded_and_verified(self):
        s=(M/'GoogleBackground.cs').read_text(encoding="utf-8")
        self.assertIn('!hint.NearCapacity&&hint.Action!=ConfigRetentionAction.PruneCovered',s)
        self.assertIn('await coordinator.PrepareRetentionAsync(ct)',s)
        self.assertIn('await coordinator.PruneReviewedHistoryAsync(retention,true,ct)',s)
        c=(M/'GoogleSyncCoordinator.cs').read_text(encoding="utf-8")
        self.assertIn('VerifyRetentionAsync(review,ConfigRetentionAction.PruneCovered',c)
        self.assertIn('candidates.Take(GoogleConfigRetention.PruneBatchLimit)',c)

    def test_account_presentation_and_truthful_sync_status(self):
        ui=(M/'GoogleSettings.cs').read_text(encoding='utf-8')
        bg=(M/'GoogleBackground.cs').read_text(encoding='utf-8')
        for x in ('PersonPicture','profile.DisplayName','profile?.EmailAddress','profile?.PhotoUri','lastGoogleSync','googleAccountProfile=null','ReadGoogleIdentityAsync'):
            self.assertIn(x,ui)
        for f in ('GoogleBackground.cs','GoogleConsentUi.cs','GoogleSettings.cs'):
            source=(M/f).read_text(encoding='utf-8')
            for marker in ('Notice.IsOpen','ShowGoogleStatus','Notice.Severity','InfoBarSeverity','Sinkronizacija odgođena.'):
                self.assertNotIn(marker,source,f)
        self.assertLess(bg.index('await previews.SyncAllAsync(ct)'),bg.index('lastGoogleSync=DateTimeOffset.Now'))
        self.assertIn('if(!pausedForSettings)GoogleAccountPresentation.Log',bg)
        self.assertIn('GoogleReauthorizationRequiredException',bg)
        self.assertIn('AddMinutes(5)',bg)
        for marker in ('CardBackgroundFillColorDefaultBrush','CardStrokeColorDefaultBrush','ToggleSwitch','ConfirmGoogleSyncConsentAsync((FrameworkElement)editor.Content,enablePasswords:true)'):
            self.assertIn(marker,ui)
    def test_account_cache_and_diagnostics_are_local(self):
        s=(M/'GoogleAccountPresentation.cs').read_text(encoding='utf-8')
        for marker in ('"oauth-tokens","account-display.bin"','DataProtectionScope.CurrentUser','GoogleTokenStore.Fingerprint(store)','"oauth-tokens","sync-diagnostics.log"','256*1024','CryptographicOperations.ZeroMemory'):
            self.assertIn(marker,s)
        self.assertNotIn('error.Message',s)
        self.assertNotIn('HttpClient',s)
        self.assertIn('GoogleAccountPresentation.Clear(store)',(M/'GoogleSettings.cs').read_text(encoding='utf-8'))
        self.assertIn('GoogleAccountPresentation.cs',(R/'manager/ContractTests/ContractTests.csproj').read_text(encoding='utf-8'))
        self.assertIn('changed authorization never displays previous account cache',(R/'manager/ContractTests/Program.cs').read_text(encoding='utf-8'))

    def test_simple_account_page_has_no_review(self):
        ui=(M/'GoogleSettings.cs').read_text(encoding='utf-8')
        bg=(M/'GoogleBackground.cs').read_text(encoding='utf-8')
        for text in ('Napredno održavanje','Upravljanje računom','new Expander','Dovrši sinkronizaciju'):
            self.assertNotIn(text,ui)
        self.assertIn('Prijavi se s Google računom',ui)
        self.assertNotIn('Pregledaj promjene',ui)
        self.assertNotIn('await OpenGoogleReviewAsync()',bg)
        self.assertNotIn('reviewButton.Click',ui)
        self.assertIn('coordinator.ApplyAsync(review,true,true,ct)',bg)
        self.assertIn('ResolveAutomatically',bg)

    def test_distributor_client_fallback_and_brand_asset(self):
        source=(M/'GoogleSyncContract.cs').read_text(encoding='utf-8')
        self.assertLess(source.index('Path.Combine(store.Root, LocalFileName)'),source.index('Path.Combine(AppContext.BaseDirectory, LocalFileName)'))
        build=(R/'tools/Build-Manager.ps1').read_text(encoding='utf-8')
        self.assertIn('credentials/google-oauth.production.json',build)
        self.assertIn('google-oauth.local.json',build)
        self.assertIn('branding/GoogleG.png',build)
        self.assertIn('google-oauth.production.json',(R/'tools/Pack-InstallerSource.py').read_text(encoding='utf-8'))
