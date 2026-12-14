// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace ZPassage;
public sealed partial class MainWindow
{
    private readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromHours(24) };
    private readonly CancellationTokenSource updateLifetime = new();
    private UpdateAsset? availableUpdate;
    private bool checkingUpdate, updateDialogOpen;
    private static string DisplayUpdateVersion(Version version) => $"V{version.Major}.{version.Minor:D2}" + (version.Build > 0 ? $".{version.Build}" : "");
    private static readonly Version InstalledUpdateVersion =
        Version.Parse(typeof(MainWindow).Assembly.GetName().Version!.ToString(3));
    private void StartUpdateChecks()
    {
        updateTimer.Tick += (_, _) => { if (UpdateFeed.AutoEnabled(store)) _ = CheckUpdatesAsync(); };
        updateTimer.Start();
        if (UpdateFeed.AutoEnabled(store)) _ = CheckUpdatesAsync();
    }
    private void StopUpdateChecks() { updateTimer.Stop(); updateLifetime.Cancel(); }
    private async Task<string> CheckUpdatesAsync()
    {
        if (checkingUpdate) return T("Provjera je u tijeku.", "Checking for updates.");
        if (!UpdateFeed.Configured) { availableUpdate = null; UpdateButton.Visibility = Visibility.Collapsed; return T("Izvor ažuriranja još nije aktiviran.", "Update service is not configured."); }
        checkingUpdate = true;
        try
        {
            var asset = await UpdateFeed.CheckAsync(InstalledUpdateVersion, updateLifetime.Token);
            if (!ready) return "";
            availableUpdate = asset;
            UpdateButton.Visibility = asset is null ? Visibility.Collapsed : Visibility.Visible;
            return asset is null ? T("Nema novih ažuriranja.", "No updates available.") : T("Dostupno je ažuriranje.", "Update available.");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Update check: " + ex.GetType().Name);
            if (ready) { availableUpdate = null; UpdateButton.Visibility = Visibility.Collapsed; }
            return T("Provjera ažuriranja nije uspjela.", "Update check failed.");
        }
        finally { checkingUpdate = false; }
    }
    private (StackPanel Panel, CheckBox Auto) CreateUpdateSettings()
    {
        var panel = new StackPanel { Spacing = 8 };
        var auto = new CheckBox { Content = T("Automatski provjeri ažuriranja", "Automatically check for updates"), IsChecked = UpdateFeed.AutoEnabled(store) };
        var check = new Button { Content = T("Provjeri sada", "Check now") };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(new TextBlock { Text = "Z-Passage " + DisplayUpdateVersion(InstalledUpdateVersion) });
        panel.Children.Add(auto); panel.Children.Add(check); panel.Children.Add(status);
        check.Click += async (_, _) => { check.IsEnabled = false; try { status.Text = await CheckUpdatesAsync(); } finally { check.IsEnabled = true; } };
        return (panel, auto);
    }
    private void Update_Click(object sender, RoutedEventArgs e) => Run(ShowUpdateAsync);
    private async Task ShowUpdateAsync()
    {
        if (availableUpdate is not { } asset || updateDialogOpen) return;
        updateDialogOpen = true;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = DisplayUpdateVersion(InstalledUpdateVersion) + " → " + DisplayUpdateVersion(asset.Version) + " (" + asset.Architecture + ")" });
        panel.Children.Add(new ScrollViewer { MaxHeight = 200, Content = new TextBlock { Text = asset.Notes, TextWrapping = TextWrapping.Wrap } });
        var download = new Button { Content = T("Preuzmi", "Download") };
        var install = new Button { Content = T("Instaliraj", "Install"), IsEnabled = false, Visibility = Visibility.Collapsed };
        var progress = new ProgressBar { Minimum = 0, Maximum = asset.Size, Visibility = Visibility.Collapsed };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(download); panel.Children.Add(progress); panel.Children.Add(status); panel.Children.Add(install);
        var dialog = Dialog(T("Ažuriranja", "Updates"), panel, "");
        dialog.PrimaryButtonText = "";
        dialog.DefaultButton = ContentDialogButton.Close;
        dialog.CloseButtonText = T("Zatvori", "Close");
        Task? pending = null;
        string? verifiedPath = null;
        bool startedInstaller = false;
        async Task Download()
        {
            download.IsEnabled = false; install.IsEnabled = false; verifiedPath = null; progress.Visibility = Visibility.Visible;
            // A previously displayed release must not remain actionable after a failed check.
            if (checkingUpdate || availableUpdate != asset)
            {
                progress.Visibility = Visibility.Collapsed;
                status.Text = T("Ponovno provjeri ažuriranja.", "Check for updates again.");
                download.IsEnabled = true;
                return;
            }
            try
            {
                var path = await UpdateDownload.DownloadAsync(asset, UpdateDownload.DownloadsFolder(), new Progress<long>(n => progress.Value = n), cancel.Token);
                progress.Value = asset.Size;
                verifiedPath = path;
                status.Text = T("Provjereni installer spremljen je u Downloads.", "Verified installer saved in Downloads.") + "\n" + path + "\n\n" + T("Instaliraj otvara instalaciju i zatvara samo upravitelj. Prvo zatvori sve HMI prozore.", "Install opens Setup and closes only the manager. Close all HMI windows first.");
                install.Visibility = Visibility.Visible;
                install.IsEnabled = !cancel.IsCancellationRequested;
            }
            catch (OperationCanceledException) { status.Text = T("Preuzimanje otkazano.", "Download cancelled."); }
            catch (Exception) { status.Text = T("Preuzimanje nije uspjelo.", "Download failed."); }
            finally { download.IsEnabled = !cancel.IsCancellationRequested; }
        }
        async Task Install()
        {
            if (verifiedPath is not { } path || checkingUpdate || availableUpdate != asset)
            {
                status.Text = T("Ponovno provjeri ažuriranja.", "Check for updates again.");
                return;
            }
            download.IsEnabled = false; install.IsEnabled = false;
            try
            {
                // Hashing is asynchronous. The launch gate must be acquired only
                // afterwards and must not be held across an await.
                await using var verified = await UpdateInstall.OpenVerifiedAsync(path, asset, cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                using var gate = InstallationGate.TryEnter();
                if (gate is null || !ready || googleOperation || settingsEditor is not null)
                {
                    status.Text = T("Pričekaj završetak radnje.", "Wait for the operation to finish.");
                    return;
                }
                if (checkingUpdate || availableUpdate != asset)
                {
                    status.Text = T("Ponovno provjeri ažuriranja.", "Check for updates again.");
                    return;
                }
                if (UpdateInstall.HasRunningHmi(store))
                {
                    status.Text = T("Prvo zatvori HMI prozor.", "Close the HMI window first.");
                    return;
                }
                // Separate install consent was the click on Install. Setup also
                // checks processes under its own gate immediately before writing.
                UpdateInstall.StartVerified(verified);
                startedInstaller = true;
                exiting = true;
                ready = false;
                dialog.Hide();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Update install: " + ex.GetType().Name);
                status.Text = T("Pokretanje instalacije nije uspjelo.", "Unable to start installation.");
            }
            finally
            {
                if (!startedInstaller && !cancel.IsCancellationRequested) { download.IsEnabled = true; install.IsEnabled = true; }
            }
        }
        download.Click += (_, _) => { if (pending is null || pending.IsCompleted) pending = Download(); };
        install.Click += (_, _) => { if (pending is null || pending.IsCompleted) pending = Install(); };
        try { await dialog.ShowAsync(); }
        finally
        {
            cancel.Cancel();
            if (pending is not null) await pending;
            updateDialogOpen = false;
            if (startedInstaller) Close();
        }
    }
}
