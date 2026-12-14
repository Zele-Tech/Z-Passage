// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;
namespace ZPassage;
public sealed partial class MainWindow : Window
{
    private readonly ProfileStore store;
    private readonly bool smokeTest;
    private readonly Action<ElementTheme> refreshWindowText;
    private Configuration config;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, (Image Image, SymbolIcon Placeholder, long Stamp, string? Path)> previews = new();
    private bool refreshing;
    private bool ready;
    private bool searchOpen;
    private readonly TaskCompletionSource<bool> headerIconLoaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, TextBlock> statuses = new();
    private TrayIcon? tray;
    private readonly ManagerWindowActivation activation;
    private RegisteredWaitHandle? activationWait;
    private bool exiting;
    private readonly MaintenanceShutdown maintenance;
    private SettingsEditorWindow? settingsEditor;
    private TipsWindow? tipsWindow;
    private string material = "mica-alt";
    private string? appliedMaterial;
    private Windows.UI.ViewManagement.AccessibilitySettings accessibility = new();
    public MainWindow(ProfileStore store, bool smokeTest = false)
    {
        this.store = store;
        this.smokeTest = smokeTest;
        config = store.Load();
        if(!smokeTest&&GoogleAccountPresentation.Load(store) is { } cached){googleAccountProfile=cached.Profile;lastGoogleSync=cached.LastSync;}
        if (smokeTest) config = config with { Tray = false, Profiles = new() { new PlcProfile { Name = "Smoke PLC", Ip = "127.0.0.1" } } };
        AccentPalette.Apply(AccentPalette.Load(store));
        try { InitializeComponent(); }
        catch (Exception e) { throw new InvalidOperationException("MainWindow.xaml: InitializeComponent failed", e); }
        VersionLabel.Text = DisplayUpdateVersion(InstalledUpdateVersion);
        refreshWindowText = WindowText.Attach(ChromeRoot);
        material = AppearancePreferences.Load(store);
        ChromeRoot.ActualThemeChanged += (_, _) =>
        {
            ApplySolidBackground();
            if (SystemBackdrop is PersistentMaterialBackdrop materialBackdrop)
                materialBackdrop.ApplyTheme(ChromeRoot.ActualTheme);
        };
        ApplyMaterial(material);
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Z-Passage.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        AppWindow.Resize(new SizeInt32(720, 760));
        activation = new ManagerWindowActivation(WindowNative.GetWindowHandle(this), store.Root);
        if (activation.TraceEnabled) {
            Activated += (_, e) => activation.Trace("Activated: " + e.WindowActivationState);
            AppWindow.Changed += (_, _) => activation.Trace("AppWindow.Changed");
            activation.Trace("Created");
        }
        ready = true;
        ApplyLanguage(); RefreshList();
        timer.Tick += async (_, _) => { RefreshStatuses(); await RefreshPreviewsAsync(); await GoogleBackgroundTickAsync(); }; if (!smokeTest) timer.Start();
        maintenance = new MaintenanceShutdown(WindowNative.GetWindowHandle(this), RequestMaintenanceExit);
        AppWindow.Closing += (_, e) => { if (!exiting && tray?.IsAvailable == true) { e.Cancel = true; tray.Hide(); } };
        Closed += (_, _) => { ready = false; StopUpdateChecks(); googleBackgroundCancellation?.Cancel(); settingsEditor?.Close(); tipsWindow?.Close(); activationWait?.Unregister(null); activationWait = null; timer.Stop(); tray?.Dispose(); maintenance.Dispose(); };
        ConfigureTray();
        if (!smokeTest) StartUpdateChecks();
        _ = LoadHeaderIconAsync();
    }
    private async Task LoadHeaderIconAsync()
    {
        try
        {
            // This file is deployed beside the app, not indexed by MakePRI.
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", "HeaderIcon.png");
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            if (bitmap.PixelWidth != 128 || bitmap.PixelHeight != 128)
                throw new InvalidDataException("Invalid header icon dimensions.");
            HeaderIcon.Source = bitmap;
            headerIconLoaded.TrySetResult(true);
        }
        catch (Exception e)
        {
            headerIconLoaded.TrySetResult(false);
            if (ready) Error(e);
        }
    }
    internal void VerifyLoaded(bool extended, Action<string> log, Action success, Action<Exception> failure)
    {
        bool checkStarted = false;
        async Task Check()
        {
            log("GUI diagnostic: visual tree and header icon");
            if (Root.XamlRoot is null || !ready || Content is not Grid || Devices.Items.Count != 1)
                throw new InvalidOperationException("Manager visual tree did not load.");
            if (!await headerIconLoaded.Task.WaitAsync(TimeSpan.FromSeconds(10)))
                throw new InvalidOperationException("Header icon could not be decoded.");
            if (!extended) { success(); return; }
            log("GUI diagnostic: search");
            // Exercise the same search paths as the user, without touching persisted profiles.
            if (Search.Visibility != Visibility.Collapsed) throw new InvalidOperationException("Search must start collapsed.");
            await VerifySearchGeometryAsync();
            SetSearchOpen(true, false);
            Search.Text = "__no_matching_plc__";
            RefreshList(); // TextChanged can be deferred by the XAML dispatcher.
            if (Search.Visibility != Visibility.Visible || Devices.Items.Count != 0)
                throw new InvalidOperationException("Search did not filter the test profile.");
            SetSearchOpen(false, false);
            if (Search.Text.Length != 0 || Devices.Items.Count != 1 || Search.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Closing search did not restore the list.");
            await VerifySettingsAppearanceAsync(log);
            await VerifySettingsApplyAsync(log);
            await VerifySettingsLanguageAsync(log);
            await VerifyHmiLayoutAsync(log);
            foreach (var mode in AppearancePreferences.Modes) {
                log("GUI diagnostic: material " + mode);
                ApplyMaterial(mode);
                if (PersistentMaterialBackdrop.Supports(mode) != (SystemBackdrop is PersistentMaterialBackdrop))
                    throw new InvalidOperationException("Backdrop switch failed: " + mode);
                if (SystemBackdrop is PersistentMaterialBackdrop backdrop && !backdrop.HasPersistentVisualConfiguration)
                    throw new InvalidOperationException("Persistent visual backdrop configuration missing: " + mode);
            }
            ApplyMaterial(material);
            if (ExtendsContentIntoTitleBar)
                throw new InvalidOperationException("Manager must use the system title bar.");
            // Manual taskbar / Snap / maximize checks are independent of these optional diagnostics.
            // Never manufacture a minimize/restore cycle or override the user's window geometry.
            success();
        }
        Root.Loaded += (_, _) => {
            if (checkStarted) return;
            checkStarted = true;
            if (!Root.DispatcherQueue.TryEnqueue(async () => { try { await Check(); } catch (Exception e) { failure(e); } }))
                throw new InvalidOperationException("Manager dispatcher unavailable.");
        };
    }
    internal void WatchActivation(EventWaitHandle signal)
    {
        // Secondary launch is an event, not a periodic refresh task. Dispatch immediately.
        var dispatcher = DispatcherQueue;
        activationWait = ThreadPool.RegisterWaitForSingleObject(signal, (_, timedOut) => {
            if (!timedOut) dispatcher.TryEnqueue(() => {
                if (ready && !exiting) { activation.Trace("Secondary manager launch requested"); activation.Show(); }
            });
        }, null, Timeout.Infinite, false);
    }
    internal void ActivateForStartup(bool hidden)
    {
        Activate();
        if (hidden && tray?.IsAvailable == true) tray.Hide();
    }
    private void RequestMaintenanceExit()
    {
        // This is not the user clicking X. Do not hide in the notification area.
        if (exiting) return;
        exiting = true;
        ready = false;
        DispatcherQueue.TryEnqueue(() => Close());
    }
    private void ConfigureTray()
    {
        if (!config.Tray) { tray?.Dispose(); tray = null; return; }
        if (tray is not null) return;
        try {
            tray = new TrayIcon(WindowNative.GetWindowHandle(this), () => store.Load(),
                p => Run(() => Open(p)), () => { exiting = true; Close(); }, activation);
        } catch (Exception e) { Error(e); }
    }
    private void RefreshStatuses()
    {
        foreach (var pair in statuses)
            pair.Value.Text = SessionSignals.Read(pair.Key) switch {
                SessionState.Connected => T("Povezano", "Connected"),
                SessionState.Stopped => T("Povezivanje zaustavljeno", "Reconnection stopped"),
                SessionState.Paused => T("Povezivanje pauzirano", "Reconnect paused"),
                SessionState.Retrying => T("Ponovno povezivanje…", "Reconnecting…"),
                SessionState.Failed => T("Greška veze", "Connection error"),
                SessionState.Connecting => T("Povezivanje…", "Connecting…"),
                _ => T("Nema otvorene sesije", "No open session")
            };
    }
    private string T(string hr, string en) => UiLanguage.Translate(config.Language, hr, en);
    private Windows.UI.Color SurfaceColor() => accessibility.HighContrast
        ? new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Background)
        : ChromeRoot.ActualTheme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 249, 249, 249);
    private void ApplySolidBackground() => ChromeRoot.Background = SystemBackdrop is null ? new SolidColorBrush(SurfaceColor()) : null;
    private void ApplyMaterial(string mode)
    {
        if (appliedMaterial != mode)
        {
            SystemBackdrop = PersistentMaterialBackdrop.Supports(mode) ? new PersistentMaterialBackdrop(mode) : null;
            appliedMaterial = mode;
        }
        ApplySolidBackground();
    }
    private void ApplyTheme(string theme)
    {
        ChromeRoot.RequestedTheme = theme switch { "dark" => ElementTheme.Dark, "light" => ElementTheme.Light, _ => ElementTheme.Default };
        refreshWindowText(ChromeRoot.RequestedTheme == ElementTheme.Default ? ChromeRoot.ActualTheme : ChromeRoot.RequestedTheme);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && AppWindowTitleBar.IsCustomizationSupported())
            AppWindow.TitleBar.PreferredTheme = theme switch { "dark" => TitleBarTheme.Dark, "light" => TitleBarTheme.Light, _ => TitleBarTheme.UseDefaultAppMode };
        ApplySolidBackground();
    }
    private void ApplyLanguage()
    {
        ApplyTheme(config.Theme);
        Root.FlowDirection = UiLanguage.IsRightToLeft(config.Language) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Heading.Text = T("PLC uređaji", "PLC devices");
        Subheading.Text = T("Spremljeni uređaji", "Saved devices");
        var addName = T("Dodaj PLC", "Add PLC");
        ToolTipService.SetToolTip(AddButton, addName);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(AddButton, addName);
        Search.PlaceholderText = T("Pretraži PLC-ove", "Search PLCs");
        UpdateSearchLabel();
        var settingsName = T("Postavke", "Settings");
        var supportName = T("Napojnice", "Tips");
        ToolTipService.SetToolTip(UpdateButton, T("Ažuriranja", "Updates"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(UpdateButton, T("Ažuriranja", "Updates"));
        ToolTipService.SetToolTip(SettingsButton, settingsName);
        ToolTipService.SetToolTip(SupportButton, supportName);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SettingsButton, settingsName);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SupportButton, supportName);
        EmptyLabel.Text = T("Nema PLC-ova za prikaz", "No PLCs to display");
    }
    private void Error(Exception e) { Notice.Severity = InfoBarSeverity.Error; Notice.Message = UserFacingError.Describe(e, config.Language); Notice.IsOpen = true; }
    private void Message(string text) { Notice.Severity = InfoBarSeverity.Success; Notice.Message = text; Notice.IsOpen = true; }
    private async void Run(Func<Task> act) { try { await act(); } catch (Exception e) { Error(e); } }
    private void RefreshList()
    {
        if (!ready) return;
        string? selected = Selected()?.Id;
        previews.Clear(); statuses.Clear(); Devices.Items.Clear();
        var query = Search.Text.Trim();
        foreach (var p in config.Profiles.Where(p => p.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || p.Ip.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            var row = new Grid { ColumnSpacing = 14, Padding = new Thickness(8), MinHeight = 108 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var img = new Image { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
            var icon = new SymbolIcon(Symbol.Pictures) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var box = new Grid { Height = 80, CornerRadius = new CornerRadius(4) };
            box.Children.Add(icon); box.Children.Add(img); row.Children.Add(box);
            previews[p.Id] = (img, icon, -1, null);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
            info.Children.Add(new TextBlock { Text = p.Name, FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            const double actionHeight = 34;
            var addressRow = new Grid { ColumnSpacing = 8 };
            addressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            addressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            addressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var addressLabel = new TextBlock { FlowDirection = FlowDirection.LeftToRight, Text = p.Port == 5900 ? p.Ip : (p.Ip.Contains(':') ? "[" + p.Ip + "]" : p.Ip) + ":" + p.Port, Opacity = 0.72, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            ToolTipService.SetToolTip(addressLabel, addressLabel.Text);
            addressRow.Children.Add(addressLabel);
            var connect = new Button { Content = T("Poveži se", "Connect"), Height = actionHeight, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0) };
            connect.Click += (_, _) => Run(() => Open(p));
            Grid.SetColumn(connect, 1); addressRow.Children.Add(connect); info.Children.Add(addressRow);
            var status = new TextBlock { FontSize = 12, Opacity = 0.82 };
            statuses[p.Id] = status; info.Children.Add(status);
            Grid.SetColumn(info, 1); row.Children.Add(info);
            var more = new Button { Content = new SymbolIcon(Symbol.More), Height = actionHeight, Width = 44, MinWidth = 44, Padding = new Thickness(0), Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            var menu = new MenuFlyout();
            void Item(string label, Func<Task> action) { var item = new MenuFlyoutItem { Text = label }; item.Click += (_, _) => Run(action); menu.Items.Add(item); }
            Item(T("Poveži se", "Connect"), () => Open(p));
            Item(T("Uredi", "Edit"), () => Edit(p));
            Item(T("Prečac na radnoj površini", "Desktop shortcut"), () => { LaunchContract.Shortcut(p, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); Message(T("Prečac stvoren.", "Shortcut created.")); return Task.CompletedTask; });
            Item(T("Prečac u mapi…", "Shortcut in folder…"), () => ShortcutFolder(p));
            Item(T("Osvježi pregled", "Refresh preview"), () => {
                if (!SessionSignals.Refresh(p.Id)) throw new UserFacingError(T("PLC mora biti povezan.", "PLC must be connected."));
                return Task.CompletedTask;
            });
            Item(T("Obriši pregled", "Clear preview"), () => { store.ClearPreviews(p.Id); RefreshList(); return Task.CompletedTask; });
            Item(T("Dijagnostika veze", "Connection diagnostics"), () => ShowDiagnostics(p));
            menu.Items.Add(new MenuFlyoutSeparator());
            Item(T("Ukloni PLC", "Remove PLC"), () => Remove(p));
            more.Flyout = menu; Grid.SetColumn(more, 2); addressRow.Children.Add(more);
            var container = new ListViewItem { Content = row, Tag = p, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Devices.Items.Add(container); if (p.Id == selected) Devices.SelectedItem = container;
        }
        Empty.Visibility = Devices.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshStatuses(); _ = RefreshPreviewsAsync();
    }
    private PlcProfile? Selected() => (Devices.SelectedItem as ListViewItem)?.Tag as PlcProfile;
    private async Task RefreshPreviewsAsync()
    {
        if (!ready || refreshing) return;
        refreshing = true;
        try
        {
            foreach (var entry in previews.ToArray())
            {
                try
                {
                    var profile = config.Profiles.SingleOrDefault(p=>p.Id==entry.Key);
                    if (profile is null) continue;
                    string path = store.DisplayPreviewPath(profile);
                    long stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
                    if (stamp == entry.Value.Stamp && path == entry.Value.Path) continue;
                    BitmapImage? bitmap = null;
                    if (stamp != 0)
                    {
                        byte[] bytes;
                        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            if (file.Length > 4 * 1024 * 1024) continue;
                            bytes = new byte[(int)file.Length]; await file.ReadExactlyAsync(bytes);
                        }
                        using var stream = new InMemoryRandomAccessStream();
                        using (var writer = new DataWriter(stream)) { writer.WriteBytes(bytes); await writer.StoreAsync(); writer.DetachStream(); }
                        stream.Seek(0); bitmap = new BitmapImage(); await bitmap.SetSourceAsync(stream);
                    }
                    if (!ready || !previews.TryGetValue(entry.Key, out var current) || !ReferenceEquals(current.Image, entry.Value.Image)) continue;
                    current.Image.Source = bitmap;
                    current.Image.Visibility = bitmap is null ? Visibility.Collapsed : Visibility.Visible;
                    current.Placeholder.Visibility = bitmap is null ? Visibility.Visible : Visibility.Collapsed;
                    previews[entry.Key] = (current.Image, current.Placeholder, stamp, path);
                }
                catch (Exception) { /* A replacing/invalid thumbnail never clears an existing valid view. Retry next tick. */ }
            }
        }
        finally { refreshing = false; }
    }
    private void UpdateSearchLabel()
    {
        string label = searchOpen ? T("Zatvori", "Close") : T("Pretraži PLC-ove", "Search PLCs");
        ToolTipService.SetToolTip(SearchButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SearchButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Search, Search.PlaceholderText);
    }
    private void LayoutSearch()
    {
        if (!ready) return;
        // Keep search immediately to the left of the two header buttons. On a narrow
        // window temporarily use the heading's flexible space, rather than overflow.
        bool compact = searchOpen && HeaderGrid.ActualWidth < 620;
        // Retain the heading's measured height while the textbox uses the same column.
        HeaderText.Opacity = compact ? 0 : 1;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(HeaderText,
            compact ? Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw : Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Content);
        Grid.SetColumn(Search, compact ? 0 : 1);
        Search.Width = compact ? double.NaN : 220;
    }
    private void SetSearchOpen(bool open, bool moveFocus = true)
    {
        searchOpen = open;
        if (!open) { Search.Text = ""; RefreshList(); }
        Search.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SearchIcon.Symbol = open ? Symbol.Cancel : Symbol.Find;
        LayoutSearch(); UpdateSearchLabel();
        if (moveFocus) { if (open) Search.Focus(FocusState.Programmatic); else SearchButton.Focus(FocusState.Programmatic); }
    }
    private void Header_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutSearch();
    private void Search_Click(object sender, RoutedEventArgs e) => SetSearchOpen(!searchOpen);
    private void Search_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (searchOpen && e.Key == Windows.System.VirtualKey.Escape) { SetSearchOpen(false); e.Handled = true; }
    }
    private void Search_Changed(object sender, TextChangedEventArgs e) => RefreshList();
    private void Add_Click(object sender, RoutedEventArgs e) => Run(() => Edit(null));
    private void Devices_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // Do not treat the overflow button as an HMI activation.
        for (var x = e.OriginalSource as DependencyObject; x is not null; x = VisualTreeHelper.GetParent(x))
        {
            if (x is Button) return;
            if (x is ListViewItem item && item.Tag is PlcProfile p) { Run(() => Open(p)); e.Handled = true; return; }
        }
    }
    private Task Open(PlcProfile p) { if (ready && !exiting) LaunchContract.Open(store, p); return Task.CompletedTask; }
    private ContentDialog Dialog(string title, object content, string primary)
    {
        var dialog = new ContentDialog { FlowDirection = Root.FlowDirection, XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = title, Content = content, PrimaryButtonText = primary, CloseButtonText = T("Odustani", "Cancel"), DefaultButton = ContentDialogButton.Primary };
        ApplyDialogMaterial(dialog, material);
        return dialog;
    }
    private void ApplyDialogMaterial(ContentDialog dialog, string mode)
    {
        // In-app acrylic, not transparency of text or controls. Solid mode / high contrast uses native dialog resources.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || mode == "solid" || accessibility.HighContrast) { dialog.ClearValue(Control.BackgroundProperty); return; }
        var tint = SurfaceColor();
        dialog.Background = new AcrylicBrush { TintColor = tint, FallbackColor = tint, TintOpacity = 0.85, TintLuminosityOpacity = 0.85 };
    }
    private bool RevealSettingsEditor()
    {
        if (settingsEditor is null) return false;
        settingsEditor.Reveal(); return true;
    }
    private SettingsEditorWindow CreateSettingsEditor(string title, bool compactProfile = false, string? applyLabel = null)
    {
        if (compactProfile) googleBackgroundCancellation?.Cancel();
        var editor = new SettingsEditorWindow(this, Root.XamlRoot.RasterizationScale, title, T("Spremi", "Save"), T("Odustani", "Cancel"), config.Theme, material, compactProfile, UiLanguage.IsRightToLeft(config.Language), config.Language, applyLabel: applyLabel);
        settingsEditor = editor;
        editor.Closed += (_, _) => { if (ReferenceEquals(settingsEditor, editor)) settingsEditor = null; };
        return editor;
    }
    private async Task Edit(PlcProfile? existing)
    {
        if (RevealSettingsEditor()) return;
        if (existing is not null) existing = store.Load().Profiles.Single(p => p.Id == existing.Id);
        using var profileEditor = existing is null ? null : ProfileEditorSession.TryOpen(existing.Id);
        if (existing is not null && profileEditor is null) return;
        var name = new TextBox { Header = T("Ime PLC-a", "PLC name"), Text = existing?.Name ?? "", MaxLength = 256 };
        var ip = new TextBox { FlowDirection = FlowDirection.LeftToRight, Header = T("IP adresa", "IP address"), PlaceholderText = "192.168.1.100", FontFamily = new FontFamily("Consolas"), MaxLength = 64, Text = existing?.Ip ?? "" };
        var port = new TextBox { FlowDirection = FlowDirection.LeftToRight, Header = T("VNC port", "VNC port"), MaxLength = 5, Text = (existing?.Port ?? 5900).ToString(System.Globalization.CultureInfo.InvariantCulture) };
        var connectionDetails = new StackPanel { Spacing = 6 };
        connectionDetails.Children.Add(port);
        connectionDetails.Children.Add(new TextBlock { Text = T("Zadani VNC port je 5900. Promijeni samo ako PLC koristi drugi port.", "The default VNC port is 5900. Change only if the PLC uses another port."), TextWrapping = TextWrapping.Wrap, Opacity = 0.75 });
        var connectionAdvanced = new Expander { Header = T("Dodatne postavke veze", "Additional connection settings"), Content = connectionDetails, HorizontalAlignment = HorizontalAlignment.Stretch };
        var pass = new PasswordBox { FlowDirection = FlowDirection.LeftToRight, Header = T("VNC lozinka", "VNC password"), MaxLength = 1024, PasswordRevealMode = PasswordRevealMode.Peek };
        // Never populate this field with a stored password; Peek reveals only newly typed characters.
        var keep = new CheckBox { Content = T("Zadrži spremljenu lozinku", "Keep saved password"), IsChecked = true, Visibility = existing?.ProtectedPassword is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed };
        var initialStartup = new StartupStore(store).Load();
        PlcStartup? currentStartup = existing is not null && initialStartup.Devices.TryGetValue(existing.Id, out var savedStartup) && savedStartup.Matches(existing) ? savedStartup : null;
        var autoStart = new CheckBox { Content = T("Automatski poveži nakon prijave u Windows", "Connect automatically at Windows sign-in"), IsChecked = currentStartup is not null };
        var startupDelay = new ComboBox { Header = T("Odgoda pokretanja (s)", "Startup delay (s)"), ItemsSource = StartupSettings.Delays, SelectedIndex = Array.IndexOf(StartupSettings.Delays, currentStartup?.DelaySeconds ?? 10), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = currentStartup is not null };
        var startupFull = new CheckBox { Content = T("Pokreni preko cijelog zaslona", "Start in fullscreen"), IsChecked = currentStartup?.Fullscreen ?? false, IsEnabled = currentStartup is not null };
        void UpdateStartupControls() { startupDelay.IsEnabled = startupFull.IsEnabled = autoStart.IsChecked == true; }
        autoStart.Checked += (_, _) => UpdateStartupControls(); autoStart.Unchecked += (_, _) => UpdateStartupControls();
        var panel = new StackPanel { Spacing = 12 }; panel.Children.Add(name); panel.Children.Add(ip); panel.Children.Add(pass); panel.Children.Add(keep); panel.Children.Add(connectionAdvanced);
        var startupPanel = new StackPanel { Spacing = 12 }; startupPanel.Children.Add(autoStart); startupPanel.Children.Add(startupDelay); startupPanel.Children.Add(startupFull);
        var overrideEditor = HmiSettingsControls.BuildOverride(store, existing is null ? null : DeviceViewerSettings.LoadOverride(store, existing.Id), T);
        DeviceViewerSettings? pendingViewer = null;
        string? savedId = null;
        string? savedEndpoint = null;
        var editor = CreateSettingsEditor(existing is null ? T("Dodaj PLC", "Add PLC") : T("Uredi PLC", "Edit PLC") + " — " + existing.Name, compactProfile: true);
        profileEditor?.Attach(editor);
        editor.AddSection(T("Veza", "Connection"), panel, Symbol.Link);
        editor.AddSection(T("HMI postavke", "HMI settings"), overrideEditor.Panel, Symbol.View);
        editor.AddSection(T("Pokretanje", "Startup"), startupPanel, Symbol.Play);
        editor.SaveAction = () =>
        {
            if (!PlcProfile.TryNormalizeAddress(ip.Text, out var address)) { editor.SelectSection(0); ip.Focus(FocusState.Programmatic); throw new UserFacingError(T("Unesi valjanu IP adresu, npr. 192.168.1.100 (svaki broj od 0 do 255).", "Enter a valid IP address, e.g. 192.168.1.100 (each number from 0 to 255).")); }
            if (!int.TryParse(port.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number) || number is < 1 or > 65535) { editor.SelectSection(0); connectionAdvanced.IsExpanded = true; port.Focus(FocusState.Programmatic); throw new UserFacingError(T("VNC port mora biti od 1 do 65535.", "VNC port must be between 1 and 65535.")); }
            var p = (existing ?? new PlcProfile()) with { Name = name.Text.Trim(), Ip = address, Port = number, ProtectedPassword = pass.Password.Length > 0 ? ProfileStore.Protect(pass.Password) : null };
            p.Validate();
            pendingViewer = overrideEditor.Read();
            config = store.Update(c =>
            {
                if (existing is not null && !c.Profiles.Any(x => x.Id == p.Id)) throw new UserFacingError(T("PLC je uklonjen.", "PLC was removed."));
                var prior = c.Profiles.SingleOrDefault(x=>x.Id==p.Id);
                bool sameEndpoint = prior is not null && ProfileStore.CredentialEndpoint(prior) == ProfileStore.CredentialEndpoint(p);
                if (prior is not null && !sameEndpoint && SessionSignals.Read(p.Id) != SessionState.Offline)
                    throw new UserFacingError(T("Prvo zatvori HMI prozor.", "Close the HMI window first."));
                return c with { Profiles = existing is null ? c.Profiles.Append(p).ToList() : c.Profiles.Select(x => x.Id == p.Id ? p.WithLocalPassword(x, keep.IsChecked == true) : x).ToList() };
            });
            savedId = p.Id; savedEndpoint = ProfileStore.CredentialEndpoint(p);
            ScheduleGoogleSync();
        };
        try {
            if (await editor.ShowAsync() && savedId is not null) {
                DeviceViewerSettings.SaveOverride(store, savedId, pendingViewer);
                new StartupStore(store).Update(c => {
                    if (autoStart.IsChecked == true) c.Devices[savedId] = new PlcStartup(StartupSettings.Delays[Math.Max(0, startupDelay.SelectedIndex)], startupFull.IsChecked == true, savedEndpoint);
                    else c.Devices.Remove(savedId);
                    return c;
                });
                RefreshList();
                StartupRegistration.Sync(store);
            }
        } finally { pass.Password = ""; }
    }
    private async Task ShowDiagnostics(PlcProfile p)
    {
        string path = store.DiagnosticsPath(p.Id);
        string content = T("Nema zabilježenih događaja.", "No recorded events.");
        if (File.Exists(path)) {
            // Writer opens and closes per event. Share read/write and bound even a corrupt log.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > 256 * 1024) file.Seek(-256 * 1024, SeekOrigin.End);
            byte[] bytes = new byte[256 * 1024];
            int used = 0, count;
            while (used < bytes.Length && (count = await file.ReadAsync(bytes.AsMemory(used))) > 0) used += count;
            content = System.Text.Encoding.UTF8.GetString(bytes, 0, used);
        }
        var text = new TextBox { Text = content, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 240, MaxHeight = 420 };
        var dialog = new ContentDialog { FlowDirection = Root.FlowDirection, XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = T("Dijagnostika veze", "Connection diagnostics"), Content = text, CloseButtonText = T("Zatvori", "Close") };
        await dialog.ShowAsync();
    }
    private async Task Remove(PlcProfile p)
    {
        if (SessionSignals.Read(p.Id) != SessionState.Offline)
            throw new UserFacingError(T("Prvo zatvori HMI prozor.", "Close the HMI window first."));
        if (await Dialog(T("Ukloni PLC?", "Remove PLC?"), p.Name, T("Ukloni", "Remove")).ShowAsync() != ContentDialogResult.Primary) return;
        if (SessionSignals.Read(p.Id) != SessionState.Offline)
            throw new UserFacingError(T("Prvo zatvori HMI prozor.", "Close the HMI window first."));
        config = store.RemoveProfile(p.Id, trackForSync: GoogleTokenStore.Exists(store));
        ScheduleGoogleSync();
        if (File.Exists(store.SecretPath(p.Id))) File.Delete(store.SecretPath(p.Id)); store.ClearPreviews(p.Id);
        if (File.Exists(store.DiagnosticsPath(p.Id))) File.Delete(store.DiagnosticsPath(p.Id));
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Zele-Tech\Z-Passage\Placement", true)) key?.DeleteValue(p.Id, false);
        DeviceViewerSettings.SaveOverride(store, p.Id, null);
        new StartupStore(store).Update(c => { c.Devices.Remove(p.Id); return c; });
        RefreshList();
        StartupRegistration.Sync(store);
    }
    private async Task ShortcutFolder(PlcProfile p)
    {
        var picker = new FolderPicker(); picker.FileTypeFilter.Add("*"); InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        if (await picker.PickSingleFolderAsync() is { } folder) { LaunchContract.Shortcut(p, folder.Path); Message(T("Prečac stvoren.", "Shortcut created.")); }
    }
    private (StackPanel Panel, Func<DeviceViewerSettings> Read, Action<Configuration, Configuration> RefreshRetry) BuildViewerEditor(DeviceViewerSettings initial)
        => HmiSettingsControls.BuildViewerEditor(initial, T);
    private (TipsWindow Window, DonationCards Cards) CreateTipsWindow()
    {
        var panel = new StackPanel { Spacing = 12, MaxWidth = 386, RequestedTheme = ChromeRoot.ActualTheme, FlowDirection = Root.FlowDirection };
        WindowText.Attach(panel);
        panel.Children.Add(new TextBlock { Text = T("Iza Z-Passagea stoje brojni sati razvoja, testiranja i usavršavanja.", "Many hours of development, testing and refinement have gone into Z-Passage."), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = T("Ako ti aplikacija olakšava svakodnevni posao, možeš me počastiti kavom, sendvičem ili pizzom i tako podržati njezin daljnji razvoj.", "If the app makes your everyday work easier, you can treat me to a coffee, a sandwich or a pizza and help support its continued development."), TextWrapping = TextWrapping.Wrap });
        var amounts = new[] { 3, 8, 14 };
        var labels = new[] { T("Kava", "Coffee"), T("Sendvič", "Sandwich"), T("Pizza", "Pizza") };
        var cards = new DonationCards(labels, amounts, ChromeRoot.ActualTheme == ElementTheme.Dark, accessibility.HighContrast);
        panel.Children.Add(cards.Panel);
        panel.Children.Add(new TextBlock { Text = T("Hvala ti što koristiš Z-Passage!", "Thank you for using Z-Passage!") + " ❤️", TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = "Ivan Zelenika", TextAlignment = TextAlignment.Center, Opacity = 0.8, FontSize = 13 });
        panel.Children.Add(new TextBlock { Text = T("Podrška je dobrovoljna. Plaćanje se otvara u pregledniku.", "Support is voluntary. Payment opens in your browser.") + " " + T("Z-Passage ne prikuplja podatke o plaćanju.", "Z-Passage does not collect payment data."), TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 });
        var window = new TipsWindow(this, panel, T("Napojnice", "Tips"), T("Nastavi na Ko-fi", "Continue to Ko-fi"),
            T("Odustani", "Cancel"), ChromeRoot.ActualTheme, material);
        return (window, cards);
    }

    private void Support_Click(object sender, RoutedEventArgs e) => Run(async () =>
    {
        if (tipsWindow is not null) { tipsWindow.Activate(); return; }
        var (window, cards) = CreateTipsWindow();
        tipsWindow = window;
        window.Closed += (_, _) => { if (ReferenceEquals(tipsWindow, window)) tipsWindow = null; };
        var links = new[] { "https://ko-fi.com/zeletech/donate", "https://ko-fi.com/zeletech/donate?amount=8", "https://ko-fi.com/zeletech/donate?amount=14" };
        if (await window.ShowAsync())
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(links[cards.SelectedIndex])))
                throw new UserFacingError(T("Nije moguće otvoriti preglednik.", "Unable to open the browser."));
        }
    });
    private void Settings_Click(object sender, RoutedEventArgs e) => Run(Settings);
    private async Task Settings()
    {
        if (RevealSettingsEditor()) return;
        var settings = CreateSettingsEditor(T("Postavke", "Settings"), applyLabel: T("Primijeni", "Apply"));
        string? transfer = null;
        Action? disposeGoogle = null;
        void CloseFor(string destination)
        {
            transfer = destination;
            settings.Close();
        }
        void RefreshSections()
        {
            disposeGoogle?.Invoke();
            settings.ApplyLanguage(config.Language);
            settings.ReplaceSections(() => disposeGoogle = PopulateSettings(settings, CloseFor, RefreshSections));
        }
        settings.Closed += (_, _) => disposeGoogle?.Invoke();
        RefreshSections();
        await settings.ShowAsync();
        if (!ready) return;
        if (transfer == "export") await Export();
        else if (transfer == "encrypted") await ExportSecure();
        else if (transfer == "import") await Import();
    }

    private Action PopulateSettings(SettingsEditorWindow settings, Action<string> closeFor, Action refreshSections)
    {
        string displayedLanguage = UiLanguage.Resolve(config.Language);
        var languageOrder=Enumerable.Range(0,UiLanguage.Codes.Length).OrderBy(i=>UiLanguage.Codes[i]=="en"?0:UiLanguage.Codes[i]=="system"?1:2).ThenBy(i=>UiLanguage.Names[i].Contains('(')?UiLanguage.Names[i].Split('(')[1]:UiLanguage.Names[i],StringComparer.Ordinal).ToArray();
        var language = new ComboBox { FlowDirection = FlowDirection.LeftToRight, Header = "🌐 "+T("Jezik", "Language")+(T("Jezik", "Language")=="Language"?"":" / Language"), ItemsSource = languageOrder.Select(i => i == 0 ? T("Jezik sustava", "System language")+(T("Jezik sustava", "System language")=="System language"?"":" (System language)") : UiLanguage.Names[i]).ToArray(), SelectedIndex = Math.Max(0, Array.IndexOf(languageOrder,Array.IndexOf(UiLanguage.Codes, config.Language))), HorizontalAlignment = HorizontalAlignment.Stretch };
        var theme = new ComboBox { Header = T("Tema", "Theme"), ItemsSource = new[] { T("Sustav", "System"), T("Svijetla", "Light"), T("Tamna", "Dark") }, SelectedIndex = config.Theme == "light" ? 1 : config.Theme == "dark" ? 2 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var backdrop = new ComboBox { Header = T("Materijal pozadine", "Background material"), ItemsSource = new[] { "Mica Alt", "Mica", "Acrylic", T("Neprozirno", "Solid") }, SelectedIndex = Array.IndexOf(AppearancePreferences.Modes, material), HorizontalAlignment = HorizontalAlignment.Stretch };
        var trayOption = new CheckBox { Content = T("Zadrži u području obavijesti pri zatvaranju", "Keep in notification area when closed"), IsChecked = config.Tray };
        var accent = new AccentPalette(store, T);
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(SettingsLayout.Row(language)); panel.Children.Add(SettingsLayout.Row(theme)); panel.Children.Add(SettingsLayout.Row(backdrop)); panel.Children.Add(accent.Panel);
        var viewerEditor = BuildViewerEditor(DeviceViewerSettings.Global(store));
        var startup = new StartupStore(store).Load();
        var startManager = new CheckBox { Content = T("Pokreni Z-Passage s Windowsom", "Start Z-Passage with Windows"), IsChecked = startup.StartManager };
        var startInTray = new CheckBox { Content = T("Pokreni minimizirano u System Tray", "Start minimized in notification area"), IsChecked = startup.StartInTray, IsEnabled = startup.StartManager && config.Tray };
        void UpdateStartupOptions() { startInTray.IsEnabled = startManager.IsChecked == true && trayOption.IsChecked == true; }
        startManager.Checked += (_, _) => UpdateStartupOptions(); startManager.Unchecked += (_, _) => UpdateStartupOptions();
        trayOption.Checked += (_, _) => UpdateStartupOptions(); trayOption.Unchecked += (_, _) => UpdateStartupOptions();
        var startupPanel = new StackPanel { Spacing = 4 };
        startupPanel.Children.Add(startManager); startupPanel.Children.Add(trayOption); startupPanel.Children.Add(startInTray);
        var export = new Button { Content = T("Izvezi profile (bez lozinki)", "Export profiles (without passwords)") };
        var import = new Button { Content = T("Uvezi profile", "Import profiles") };
        string PreviewMaterial() => AppearancePreferences.Modes[Math.Max(0, backdrop.SelectedIndex)];
        string PreviewTheme() => new[] { "system", "light", "dark" }[Math.Max(0, theme.SelectedIndex)];
        int LanguageIndex(string code) => Math.Max(0, Array.IndexOf(languageOrder, Array.IndexOf(UiLanguage.Codes, code)));
        var applied = config;
        settings.RefreshSyncedSettings = fresh =>
        {
            if (language.SelectedIndex == LanguageIndex(applied.Language)) language.SelectedIndex = LanguageIndex(fresh.Language);
            if (PreviewTheme() == applied.Theme) theme.SelectedIndex = fresh.Theme == "light" ? 1 : fresh.Theme == "dark" ? 2 : 0;
            viewerEditor.RefreshRetry(applied, fresh);
            applied = fresh;
            settings.ApplyAppearance(fresh.Theme, material);
        };

        var encrypted = new Button { Content = T("Šifrirani izvoz s lozinkama", "Encrypted export with passwords") };
        export.Click += (_, _) => closeFor("export");
        import.Click += (_, _) => closeFor("import");
        encrypted.Click += (_, _) => closeFor("encrypted");
        var transferPanel = new StackPanel { Spacing = 12 }; transferPanel.Children.Add(export); transferPanel.Children.Add(encrypted); transferPanel.Children.Add(import);
        var google = CreateGoogleSection(settings);
        var updateSettings = CreateUpdateSettings();
        var general = new StackPanel { Spacing = 16 };
        AddGroup(general, T("Izgled", "Appearance"), panel);
        AddGroup(general, T("Pokretanje", "Startup"), startupPanel);
        AddGroup(general, T("Ažuriranja", "Updates"), updateSettings.Panel);
        var profiles = new StackPanel { Spacing = 16 };
        AddGroup(profiles, T("Profili", "Profiles"), transferPanel);
        AddGroup(profiles, T("Google sinkronizacija", "Google sync"), google.Panel);
        settings.AddSection(T("Općenito", "General"), general, Symbol.Setting);
        settings.AddSection(T("HMI postavke", "HMI settings"), viewerEditor.Panel, Symbol.View);
        settings.AddSection(T("Profili i sinkronizacija", "Profiles and sync"), profiles, Symbol.Sync);
        var about = new StackPanel { Spacing = 12 };
        about.Children.Add(new TextBlock { Text = $"Z-Passage {DisplayUpdateVersion(InstalledUpdateVersion)} — Zele-Tech", FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        about.Children.Add(new TextBlock { Text = T("Projekt otvorenog koda (MIT OR GPL-2.0-or-later). HMI se temelji na TigerVNC 1.16.2. Licence drugih komponenti ostaju na snazi. Ovo je razvojna verzija.", "Open-source project (MIT OR GPL-2.0-or-later). HMI based on TigerVNC 1.16.2. Third-party licences remain applicable. This is a development version."), TextWrapping = TextWrapping.Wrap });
        var licenses = new Button { Content = T("Licence i izvorni kod", "Licences and source code") };
        licenses.Click += async (_, _) => {
            try {
                var path = Path.Combine(AppContext.BaseDirectory, "licenses");
                var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(path);
                if (!await Windows.System.Launcher.LaunchFolderAsync(folder)) throw new IOException();
            } catch { Message(T("Mapa licenci nije dostupna. Pokreni instalacijsku verziju.", "Licences folder unavailable. Use the installed edition.")); Notice.Severity = InfoBarSeverity.Warning; }
        };
        about.Children.Add(licenses);
        settings.AddSection(T("O programu", "About"), about, Symbol.Help);

        settings.SaveAction = () => {
            if(googleOperation)throw new UserFacingError(T("Pričekaj završetak radnje.", "Wait for the operation to finish."));
            var selected = viewerEditor.Read();
            var before = config;
            config = store.Update(c => c with { Language = UiLanguage.Codes[languageOrder[Math.Max(0, language.SelectedIndex)]], Theme = PreviewTheme(), Tray = trayOption.IsChecked == true, AutoReconnect = selected.AutoReconnect, RetrySeconds = selected.RetrySeconds, RetryLimit = selected.RetryLimit });
            applied = config;
            new StartupStore(store).Update(c => c with { StartManager = startManager.IsChecked == true, StartInTray = startInTray.IsChecked == true });
            selected.Viewer.Save(store); selected.Advanced.Save(store); DeviceViewerSettings.PublishAll(store);
            UpdateFeed.SaveAuto(store, updateSettings.Auto.IsChecked == true);
            bool previewBefore=GooglePreviewPreference.Load(store), previewAfter=google.Preview.IsOn;
            if(previewBefore!=previewAfter)GooglePreviewPreference.Save(store,previewAfter);
            AppearancePreferences.Save(store, PreviewMaterial());
            material = PreviewMaterial();
            accent.Save(store);
            ProfileStore.AtomicWrite(Path.Combine(store.Root, "theme-v1.txt"), System.Text.Encoding.UTF8.GetBytes(config.Theme));
            bool syncChanged = before.Language != config.Language || before.Theme != config.Theme ||
                before.AutoReconnect != config.AutoReconnect || before.RetrySeconds != config.RetrySeconds ||
                before.RetryLimit != config.RetryLimit;
            if (syncChanged) ScheduleGoogleSync();
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Run(async () =>
            {
                if (!ready) return;
                ApplyLanguage();
                ApplyMaterial(material);
                bool stillOpen = ReferenceEquals(settingsEditor, settings);
                if (stillOpen)
                {
                    if (displayedLanguage != UiLanguage.Resolve(config.Language)) refreshSections();
                    settings.ApplyAppearance(config.Theme, material);
                }
                ConfigureTray();
                RefreshList();
                if (!smokeTest) StartupRegistration.Sync(store);
                if (!previewBefore && previewAfter && GoogleTokenStore.Exists(store))
                    await RunGoogleSyncNowAsync(stillOpen ? (FrameworkElement)settings.Content : null);
            }));
        };
        return google.Dispose;
    }
    private static void AddGroup(StackPanel destination, string title, UIElement content)
    {
        var group = new StackPanel { Spacing = 6 };
        group.Children.Add(SettingsLayout.Heading(title));
        destination.Children.Add(group);
        group.Children.Add(content);
    }
    private async Task<string?> TransferPassword(bool confirm)
    {
        var pass = new PasswordBox { FlowDirection = FlowDirection.LeftToRight, Header = T("Lozinka datoteke (najmanje 12 znakova)", "File password (at least 12 characters)"), MaxLength = 1024 };
        var repeat = new PasswordBox { FlowDirection = FlowDirection.LeftToRight, Header = T("Ponovi lozinku", "Repeat password"), MaxLength = 1024 };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 12 }; panel.Children.Add(pass); if (confirm) panel.Children.Add(repeat); panel.Children.Add(error);
        var dialog = Dialog(T("Šifrirana datoteka", "Encrypted file"), panel, T("Nastavi", "Continue"));
        dialog.PrimaryButtonClick += (_, a) => { if (pass.Password.Length < 12 || (confirm && pass.Password != repeat.Password)) { a.Cancel = true; error.Text = T("Provjeri duljinu i podudaranje lozinke.", "Check password length and confirmation."); } };
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary ? pass.Password : null; }
        finally { pass.Password = ""; repeat.Password = ""; }
    }
    private async Task ExportSecure()
    {
        var picker = new FileSavePicker { SuggestedFileName = "Z-Passage-backup" }; picker.FileTypeChoices.Add("Z-Passage", new List<string> { ".zvp" }); InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        if (await picker.PickSaveFileAsync() is not { } file) return;
        var pass = await TransferPassword(true); if (pass is null) return;
        await Task.Run(() => store.ExportEncrypted(file.Path, pass)); Message(T("Šifrirani profili izvezeni.", "Encrypted profiles exported."));
    }
    private async Task Export()
    {
        var picker = new FileSavePicker { SuggestedFileName = "Z-Passage-profiles" }; picker.FileTypeChoices.Add("JSON", new List<string> { ".json" }); InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        if (await picker.PickSaveFileAsync() is { } file) { store.Export(file.Path); Message(T("Profili izvezeni bez lozinki.", "Profiles exported without passwords.")); }
    }
    private async Task Import()
    {
        var picker = new FileOpenPicker(); picker.FileTypeFilter.Add(".json"); picker.FileTypeFilter.Add(".zvp"); InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        if (await picker.PickSingleFileAsync() is { } file) { if (Path.GetExtension(file.Path).Equals(".zvp", StringComparison.OrdinalIgnoreCase)) { var pass = await TransferPassword(false); if (pass is null) return; config = await Task.Run(() => store.ImportEncrypted(file.Path, pass)); } else config = store.Import(file.Path); ScheduleGoogleSync(); RefreshList(); Message(T("Profili uvezeni kao novi uređaji.", "Profiles imported as new devices.")); }
    }
}
