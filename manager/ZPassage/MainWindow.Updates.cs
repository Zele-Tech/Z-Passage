// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Networking.Connectivity;
namespace ZPassage;
public sealed partial class MainWindow
{
    // The timer only checks a local deadline; it does not poll the network every tick.
    private readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly UpdateCheckSchedule updateSchedule = new();
    private bool updateChecksStarted, updateNetworkSubscribed, updateInternetAvailable;
    private readonly DispatcherTimer updateIdleTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly CancellationTokenSource updateLifetime = new();
    private UpdateAsset? availableUpdate, cancelledUpdate;
    private CancellationTokenSource? updateTransferCancellation;
    private string? verifiedUpdatePath;
    private bool checkingUpdate, downloadingUpdate, installingUpdate, updateDialogOpen, updateDownloadFailed;
    private long downloadedUpdateBytes;
    private string updateStatus = "";
    private ContentDialog? activeUpdateDialog;
    private bool updateInstallerStarted;
    private static string DisplayUpdateVersion(Version version) => $"V{version.Major}.{version.Minor:D2}" + (version.Build > 0 ? $".{version.Build}" : "");
    private static readonly Version InstalledUpdateVersion =
        Version.Parse(typeof(MainWindow).Assembly.GetName().Version!.ToString(3));
    private void StartUpdateChecks()
    {
        if (updateChecksStarted) return;
        updateChecksStarted = true;
        updateTimer.Tick += (_, _) =>
        {
            if (!updateNetworkSubscribed) ObserveUpdateNetwork(); // Local fallback if notification registration failed.
            RunDueUpdateCheck();
        };
        maintenance.Resumed += UpdateSystemResumed;
        updateInternetAvailable = ReadUpdateInternetAvailability();
        try
        {
            NetworkInformation.NetworkStatusChanged += UpdateNetworkChanged;
            updateNetworkSubscribed = true;
            // Close the gap between the initial snapshot and event registration.
            ObserveUpdateNetwork();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Update network notifications: " + ex.GetType().Name); }
        updateIdleTimer.Tick += async (_, _) =>
        {
            try { await TryAutomaticInstallAsync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Auto update: " + ex.GetType().Name); }
        };
        updateTimer.Start(); updateIdleTimer.Start();
        RunDueUpdateCheck();
    }
    private void StopUpdateChecks()
    {
        updateChecksStarted = false;
        updateTimer.Stop(); updateIdleTimer.Stop();
        maintenance.Resumed -= UpdateSystemResumed;
        if (updateNetworkSubscribed)
        {
            try { NetworkInformation.NetworkStatusChanged -= UpdateNetworkChanged; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Update network unsubscribe: " + ex.GetType().Name); }
            updateNetworkSubscribed = false;
        }
        updateLifetime.Cancel();
    }
    private static bool ReadUpdateInternetAvailability()
    {
        try { return NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess; }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Update connectivity: " + ex.GetType().Name); return false; }
    }
    private void UpdateNetworkChanged(object sender) => DispatcherQueue.TryEnqueue(ObserveUpdateNetwork);
    private void ObserveUpdateNetwork()
    {
        if (!updateChecksStarted || !ready || exiting) return;
        bool online = ReadUpdateInternetAvailability();
        bool restored = online && !updateInternetAvailable;
        updateInternetAvailable = online;
        if (restored) RequestAutomaticUpdateCheck();
    }
    private void UpdateSystemResumed() => DispatcherQueue.TryEnqueue(RequestAutomaticUpdateCheck);
    private void RequestAutomaticUpdateCheck()
    {
        if (!updateChecksStarted || !ready || exiting || !UpdateFeed.AutoEnabled(store)) return;
        updateSchedule.RequestImmediate(Environment.TickCount64);
        RunDueUpdateCheck();
    }
    private void RunDueUpdateCheck()
    {
        if (!updateChecksStarted || !ready || exiting || checkingUpdate || downloadingUpdate || installingUpdate) return;
        if (updateSchedule.IsDue(Environment.TickCount64) && UpdateFeed.AutoEnabled(store)) _ = CheckUpdatesAsync();
    }
    private void SetUpdateOffer(UpdateAsset? asset)
    {
        if (availableUpdate != asset)
        {
            verifiedUpdatePath = null; downloadedUpdateBytes = 0; updateDownloadFailed = false; updateStatus = "";
        }
        availableUpdate = asset;
        UpdateButton.Visibility = asset is null ? Visibility.Collapsed : Visibility.Visible;
        RefreshUpdateButton();
    }
    private void RefreshUpdateButton()
    {
        bool downloaded = availableUpdate is not null && verifiedUpdatePath is not null;
        if (downloaded && !accessibility.HighContrast)
        {
            UpdateButton.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 210, 64));
            UpdateButton.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 25, 25, 25));
        }
        else
        {
            UpdateButton.ClearValue(Control.BackgroundProperty);
            UpdateButton.ClearValue(Control.ForegroundProperty);
        }
        var label = downloaded ? T("Spremno za instalaciju.", "Ready to install.") : T("Ažuriranja", "Updates");
        ToolTipService.SetToolTip(UpdateButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(UpdateButton, label);
    }
    private bool DownloadCancelled(UpdateAsset asset) => cancelledUpdate == asset || UpdateFeed.DownloadCancelled(store, asset);
    private async Task<string> CheckUpdatesAsync()
    {
        if (!ready || exiting || checkingUpdate || installingUpdate || downloadingUpdate) return T("Provjera je u tijeku.", "Checking for updates.");
        checkingUpdate = true;
        updateSchedule.Begin(Environment.TickCount64);
        bool succeeded = false;
        try
        {
            if (!UpdateFeed.Configured) { SetUpdateOffer(null); return T("Izvor ažuriranja još nije aktiviran.", "Update service is not configured."); }
            var asset = await UpdateFeed.CheckAsync(InstalledUpdateVersion, updateLifetime.Token);
            if (!ready) return "";
            SetUpdateOffer(asset);
            if (asset is not null)
            {
                // Recover verified files after restart, even with automatic downloading disabled.
                verifiedUpdatePath = await UpdateDownload.FindVerifiedAsync(asset, UpdateDownload.DownloadsFolder(), updateLifetime.Token);
                if (!ready) return "";
                downloadedUpdateBytes = verifiedUpdatePath is null ? 0 : asset.Size;
                updateDownloadFailed = false;
            }
            updateStatus = "";
            succeeded = true;
            return asset is null ? T("Nema novih ažuriranja.", "No updates available.") : T("Dostupno je ažuriranje.", "Update available.");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Update check: " + ex.GetType().Name);
            if (ready) SetUpdateOffer(null);
            return T("Provjera ažuriranja nije uspjela.", "Update check failed.");
        }
        finally
        {
            updateSchedule.Complete(Environment.TickCount64, succeeded);
            checkingUpdate = false;
            if (ready) RefreshUpdateButton();
            if (ready && UpdateFeed.AutoEnabled(store) && UpdateFeed.AutoDownloadEnabled(store) && availableUpdate is { } offered && verifiedUpdatePath is null && !updateDownloadFailed && !DownloadCancelled(offered))
                _ = DownloadUpdateAsync();
        }
    }
    private (StackPanel Panel, CheckBox Auto, CheckBox AutoDownload, CheckBox AutoInstall) CreateUpdateSettings()
    {
        var panel = new StackPanel { Spacing = 8 };
        var auto = new CheckBox { Content = T("Automatski provjeri ažuriranja", "Automatically check for updates"), IsChecked = UpdateFeed.AutoEnabled(store) };
        var autoDownload = new CheckBox { Content = T("Automatski preuzmi ažuriranja", "Automatically download updates"), IsChecked = UpdateFeed.AutoDownloadEnabled(store) };
        var autoInstall = new CheckBox { Content = T("Automatski otvori instalaciju kada nema aktivnih HMI prozora", "Automatically open Setup when no HMI windows are active"), IsChecked = UpdateFeed.AutoInstallEnabled(store) };
        void RefreshOptions() { autoDownload.IsEnabled = auto.IsChecked == true; autoInstall.IsEnabled = auto.IsChecked == true && autoDownload.IsChecked == true; }
        auto.Checked += (_, _) => RefreshOptions(); auto.Unchecked += (_, _) => RefreshOptions();
        autoDownload.Checked += (_, _) => RefreshOptions(); autoDownload.Unchecked += (_, _) => RefreshOptions(); RefreshOptions();
        var check = new Button { Content = T("Provjeri sada", "Check now") };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(new TextBlock { Text = "Z-Passage " + DisplayUpdateVersion(InstalledUpdateVersion) });
        panel.Children.Add(auto); panel.Children.Add(autoDownload); panel.Children.Add(autoInstall); panel.Children.Add(check); panel.Children.Add(status);
        check.Click += async (_, _) => { check.IsEnabled = false; try { status.Text = await CheckUpdatesAsync(); } finally { check.IsEnabled = true; } };
        return (panel, auto, autoDownload, autoInstall);
    }
    private async Task DownloadUpdateAsync()
    {
        if (availableUpdate is not { } asset || downloadingUpdate || installingUpdate || checkingUpdate || !ready) return;
        if (checkingUpdate || availableUpdate != asset) return;
        // A manual retry (or the initial permitted automatic transfer) clears a previous cancellation.
        using var transfer = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        updateTransferCancellation = transfer;
        downloadingUpdate = true; updateDownloadFailed = false; downloadedUpdateBytes = 0; updateStatus = "";
        try
        {
            UpdateFeed.SaveDownloadCancelled(store, asset, false);
            cancelledUpdate = null;
            var progress = new Progress<long>(n =>
            {
                if (updateTransferCancellation == transfer && downloadingUpdate && !transfer.IsCancellationRequested)
                    downloadedUpdateBytes = n;
            });
            var path = await UpdateDownload.DownloadAsync(asset, UpdateDownload.DownloadsFolder(), progress, transfer.Token);
            if (!ready || availableUpdate != asset) return;
            verifiedUpdatePath = path; downloadedUpdateBytes = asset.Size;
        }
        catch (OperationCanceledException) when (transfer.IsCancellationRequested)
        {
            if (ready) updateStatus = T("Preuzimanje otkazano.", "Download cancelled.");
            downloadedUpdateBytes = 0;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Update download: " + ex.GetType().Name);
            updateDownloadFailed = true;
            updateStatus = T("Preuzimanje nije uspjelo.", "Download failed.");
            downloadedUpdateBytes = 0;
        }
        finally
        {
            updateTransferCancellation = null;
            downloadingUpdate = false;
            if (ready) RefreshUpdateButton();
        }
    }
    private void CancelUpdateDownload()
    {
        if (!downloadingUpdate || updateTransferCancellation is not { } transfer || availableUpdate is not { } asset) return;
        cancelledUpdate = asset;
        // Keep explicit cancellation across automatic checks and Manager restarts. Never cancel from dialog close.
        try { UpdateFeed.SaveDownloadCancelled(store, asset, true); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Update cancel preference: " + ex.GetType().Name); }
        transfer.Cancel();
    }
    private bool AutomaticInstallAllowed() => UpdateFeed.AutoEnabled(store) && UpdateFeed.AutoDownloadEnabled(store) && UpdateFeed.AutoInstallEnabled(store);
    private bool OtherDialogOpen() => Root.XamlRoot is null || VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Count != 0;
    private async Task TryAutomaticInstallAsync()
    {
        if (!ready || exiting || activeUserOperations != 0 || checkingUpdate || downloadingUpdate || installingUpdate || updateDialogOpen || settingsEditor is not null || tipsWindow is not null || googleOperation || !AutomaticInstallAllowed() || availableUpdate is not { } asset || verifiedUpdatePath is null || DownloadCancelled(asset) || UpdateFeed.AutoInstallAttempted(store, asset) || OtherDialogOpen() || UpdateInstall.HasRunningHmi(store)) return;
        await InstallUpdateAsync(true);
    }
    private async Task InstallUpdateAsync(bool automatic)
    {
        if (!ready || exiting || checkingUpdate || downloadingUpdate || installingUpdate || availableUpdate is not { } asset || verifiedUpdatePath is not { } path) return;
        installingUpdate = true; updateStatus = "";
        bool feedVerified = false, fileVerified = false;
        try
        {
            // Re-read the signed stable feed immediately before installation. A withdrawn release is not actionable.
            var fresh = await UpdateFeed.CheckAsync(InstalledUpdateVersion, updateLifetime.Token);
            if (!ready) return;
            if (fresh != asset) { SetUpdateOffer(fresh); updateStatus = T("Ponovno provjeri ažuriranja.", "Check for updates again."); return; }
            feedVerified = true;
            await using var verified = await UpdateInstall.OpenVerifiedAsync(path, asset, updateLifetime.Token);
            fileVerified = true;
            updateLifetime.Token.ThrowIfCancellationRequested();
            using var gate = InstallationGate.TryEnter();
            if (gate is null || !ready || exiting || activeUserOperations > (automatic ? 0 : updateDialogOpen ? 2 : 1) || googleOperation || settingsEditor is not null || tipsWindow is not null || (automatic && (updateDialogOpen || OtherDialogOpen() || !AutomaticInstallAllowed())))
            { updateStatus = T("Pričekaj završetak radnje.", "Wait for the operation to finish."); return; }
            if (checkingUpdate || availableUpdate != asset) return;
            if (UpdateInstall.HasRunningHmi(store))
            { updateStatus = T("Prvo zatvori HMI prozor.", "Close the HMI window first."); return; }
            // Do not repeatedly reopen Setup after a user cancels it, even after a Manager restart.
            UpdateFeed.MarkAutoInstallAttempt(store, asset);
            UpdateInstall.StartVerified(verified);
            updateInstallerStarted = true; exiting = true; ready = false;
            if (activeUpdateDialog is { } dialog) dialog.Hide();
            else DispatcherQueue.TryEnqueue(() => Close());
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Update install: " + ex.GetType().Name);
            if (!feedVerified) SetUpdateOffer(null);
            else if (!fileVerified) { verifiedUpdatePath = null; downloadedUpdateBytes = 0; }
            updateStatus = T("Pokretanje instalacije nije uspjelo.", "Unable to start installation.");
        }
        finally { installingUpdate = false; if (ready) RefreshUpdateButton(); }
    }
    private void Update_Click(object sender, RoutedEventArgs e) => Run(ShowUpdateAsync);
    private async Task ShowUpdateAsync()
    {
        if (availableUpdate is not { } asset || updateDialogOpen) return;
        updateDialogOpen = true;
        // Small, fixed-purpose dialog. Release notes remain on GitHub, not in this window.
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = DisplayUpdateVersion(InstalledUpdateVersion) + " → " + DisplayUpdateVersion(asset.Version) + " (" + asset.Architecture + ")",
            TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.LeftToRight
        });
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var progress = new ProgressBar { Minimum = 0, Maximum = 100 };
        var percent = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
        panel.Children.Add(status); panel.Children.Add(progress); panel.Children.Add(percent);
        var dialog = Dialog(T("Ažuriranja", "Updates"), panel, T("Preuzmi", "Download"));
        activeUpdateDialog = dialog;
        dialog.DefaultButton = ContentDialogButton.Close;
        dialog.CloseButtonText = T("Zatvori", "Close");
        void Refresh()
        {
            bool current = availableUpdate == asset;
            bool downloaded = current && verifiedUpdatePath is not null;
            bool transferring = current && downloadingUpdate;
            bool cancelling = transferring && updateTransferCancellation?.IsCancellationRequested == true;
            bool showProgress = transferring || downloaded;
            progress.Visibility = percent.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
            progress.Value = downloaded ? 100 : Math.Clamp(100.0 * downloadedUpdateBytes / asset.Size, 0, 100);
            percent.Text = $"{Math.Floor(progress.Value):F0}%";
            // Primary action stays in the native dialog footer, outside any scrolling content.
            string action = transferring ? T("Prekini preuzimanje", "Cancel download") : downloaded ? T("Instaliraj", "Install") : T("Preuzmi", "Download");
            if (dialog.PrimaryButtonText != action) dialog.PrimaryButtonText = action;
            dialog.IsPrimaryButtonEnabled = current && !checkingUpdate && !installingUpdate && !cancelling;
            status.Text = !current ? T("Ponovno provjeri ažuriranja.", "Check for updates again.")
                : installingUpdate ? T("Pričekaj završetak radnje.", "Wait for the operation to finish.")
                : checkingUpdate ? T("Provjera je u tijeku.", "Checking for updates.")
                : cancelling ? T("Pričekaj završetak radnje.", "Wait for the operation to finish.")
                : transferring ? (downloadedUpdateBytes >= asset.Size ? T("Provjera preuzete datoteke…", "Verifying download…") : T("Preuzimanje…", "Downloading…"))
                : !string.IsNullOrEmpty(updateStatus) ? updateStatus
                : downloaded ? T("Spremno za instalaciju.", "Ready to install.")
                : DownloadCancelled(asset) ? T("Preuzimanje otkazano.", "Download cancelled.")
                : T("Dostupno je ažuriranje.", "Update available.");
        }
        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true; // Do not dismiss the view when taking an action.
            if (availableUpdate != asset || checkingUpdate || installingUpdate) return;
            if (downloadingUpdate) CancelUpdateDownload();
            else if (verifiedUpdatePath is not null) Run(() => InstallUpdateAsync(false));
            else Run(DownloadUpdateAsync);
            Refresh();
        };
        // This timer belongs to the view only; closing the view does not cancel the transfer.
        var viewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        viewTimer.Tick += (_, _) => Refresh(); Refresh(); viewTimer.Start();
        try { await dialog.ShowAsync(); }
        finally
        {
            viewTimer.Stop(); activeUpdateDialog = null; updateDialogOpen = false;
            if (updateInstallerStarted) Close();
        }
    }
}
