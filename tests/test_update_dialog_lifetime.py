"""Source contract checks, not compiled WinUI integration tests."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]/'manager/ZPassage'
U=(R/'MainWindow.Updates.cs').read_text()
F=(R/'UpdateFeed.cs').read_text()
D=(R/'UpdateDownload.cs').read_text()
class UpdateLifetimeTests(unittest.TestCase):
    def test_dialog_does_not_own_transfer(self):
        dialog=U.split('private async Task ShowUpdateAsync()',1)[1]
        self.assertNotIn('CancellationTokenSource',dialog)
        self.assertNotIn('.Cancel()',dialog)
        self.assertNotIn('await pending',dialog)
        self.assertIn('viewTimer.Stop()',dialog)
        self.assertIn('updateLifetime.Token',U.split('private async Task DownloadUpdateAsync()',1)[1].split('private bool AutomaticInstallAllowed',1)[0])
    def test_reopened_view_shows_shared_state(self):
        dialog=U.split('private async Task ShowUpdateAsync()',1)[1]
        self.assertIn('verifiedUpdatePath is not null',dialog)
        self.assertIn('downloaded ? T("Instaliraj", "Install")',dialog)
        self.assertIn('transferring || downloaded',dialog)
        self.assertIn('downloadedUpdateBytes / asset.Size',dialog)
    def test_verified_reuse_after_restart(self):
        check=U.split('private async Task<string> CheckUpdatesAsync()',1)[1].split('private (StackPanel',1)[0]
        self.assertIn('UpdateDownload.FindVerifiedAsync',check)
        self.assertIn('UpdateRelease.MatchesAsync(path, asset, ct)',D)
        self.assertIn('if (await FindVerifiedAsync(asset, directory, ct) is { } reusable) return reusable;',D)
    def test_auto_download_default_and_install_opt_in(self):
        self.assertIn('AutoDownloadEnabled(ProfileStore store) => !File.Exists',F)
        self.assertIn('AutoInstallEnabled(ProfileStore store) => File.Exists',F)
        self.assertIn('download && install',F)
        self.assertIn('SaveDownloadOptions(store, updateSettings.AutoDownload', (R/'MainWindow.xaml.cs').read_text())
    def test_auto_install_does_not_interrupt_other_operations(self):
        auto=U.split('private async Task TryAutomaticInstallAsync()',1)[1].split('private async Task InstallUpdateAsync',1)[0]
        for gate in ('activeUserOperations != 0','updateDialogOpen','settingsEditor is not null','googleOperation','OtherDialogOpen()','UpdateInstall.HasRunningHmi','AutoInstallAttempted'):
            self.assertIn(gate,auto)
        self.assertIn('activeUserOperations > (automatic ? 0',U)
    def test_notes_and_no_duplicate_download(self):
        dialog=U.split('private async Task ShowUpdateAsync()',1)[1]
        self.assertNotIn('asset.Notes',dialog)
        self.assertNotIn('ScrollViewer',dialog)
        self.assertIn('dialog.PrimaryButtonClick',dialog)
        self.assertIn('dialog.IsPrimaryButtonEnabled',dialog)
        self.assertIn('downloadingUpdate || installingUpdate || checkingUpdate',U)
    def test_explicit_cancel_is_separate_from_dialog_close(self):
        cancel=U.split('private void CancelUpdateDownload()',1)[1].split('private bool AutomaticInstallAllowed',1)[0]
        self.assertIn('transfer.Cancel()',cancel)
        self.assertIn('SaveDownloadCancelled(store, asset, true)',cancel)
        self.assertIn('CreateLinkedTokenSource(updateLifetime.Token)',U)
        self.assertIn('!DownloadCancelled(offered)',U)
        self.assertIn('DownloadCancelled(asset) || UpdateFeed.AutoInstallAttempted',U)
        self.assertIn('SaveDownloadCancelled(store, asset, false)',U)
        self.assertIn('File.Delete(partial)',D)
        self.assertIn('asset.Sha256.ToLowerInvariant()',F)
    def test_compact_progress_and_ready_indicator(self):
        dialog=U.split('private async Task ShowUpdateAsync()',1)[1]
        self.assertIn('percent.Text = $"{Math.Floor(progress.Value):F0}%"',dialog)
        self.assertIn('Verifying download…',dialog)
        self.assertIn('Ready to install.',dialog)
        self.assertIn('args.Cancel = true',dialog)
        self.assertIn('ContentDialogButton.Close',dialog)
        self.assertIn('CancelUpdateDownload()',dialog)
        marker=U.split('private void RefreshUpdateButton()',1)[1].split('private bool DownloadCancelled',1)[0]
        self.assertIn('verifiedUpdatePath is not null',marker)
        self.assertIn('FromArgb(255, 255, 210, 64)',marker)
        self.assertIn('!accessibility.HighContrast',marker)
        self.assertIn('ClearValue(Control.BackgroundProperty)',marker)
