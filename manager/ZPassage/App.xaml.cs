// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace ZPassage;
public partial class App : Application
{
    private Window? window;
    private Mutex? managerMutex;
    private EventWaitHandle? managerActivation;
    // The coordinator runs independently of the manager and ends after all delays.
    private static void RunStartup(ProfileStore store)
    {
        using var gate = new Mutex(true, @"Local\ZeleTech.ZPassage.Logon.v1", out bool owner);
        if (!owner) return;
        try {
            var watch = Stopwatch.StartNew();
            var settings = new StartupStore(store);
            var initial = settings.Load();
            if (initial.StartManager) {
                try {
                    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
                    start.ArgumentList.Add("--startup-manager");
                    using var child = Process.Start(start);
                } catch (Exception e) { Log("Startup manager: " + e); }
            }
            foreach (var item in initial.Plan(store.Load())) {
                var delay = TimeSpan.FromSeconds(item.Value.DelaySeconds) - watch.Elapsed;
                if (delay > TimeSpan.Zero) Thread.Sleep(delay);
                try {
                    // A user can disable or remove a pending profile during the delay.
                    if (!settings.Load().Devices.TryGetValue(item.Key, out var current)) continue;
                    var profile = store.Load().Profiles.FirstOrDefault(p => p.Id == item.Key);
                    if (profile is null || SessionSignals.Read(profile.Id) != SessionState.Offline) continue;
                    LaunchContract.Open(store, profile, current.Fullscreen, requireStartupConsent:true);
                } catch (Exception e) { Log("Startup PLC " + item.Key + ": " + e); }
            }
        } finally { gate.ReleaseMutex(); }
    }
    private bool AcquireManager(bool revealExisting)
    {
        managerActivation = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ZeleTech.ZPassage.Manager.Activate.v1");
        managerMutex = new Mutex(true, @"Local\ZeleTech.ZPassage.Manager.v1", out bool owner);
        if (owner) return true;
        if (revealExisting) managerActivation.Set();
        managerActivation.Dispose(); managerActivation = null;
        managerMutex.Dispose(); managerMutex = null;
        return false;
    }
    private void ReleaseManager()
    {
        managerActivation?.Dispose(); managerActivation = null;
        managerMutex?.ReleaseMutex(); managerMutex?.Dispose(); managerMutex = null;
    }
    private readonly bool extendedGui = Environment.GetCommandLineArgs().Skip(1).SequenceEqual(new[] { "--test-manager-ui" });
    private bool Smoke => extendedGui || Environment.GetCommandLineArgs().Skip(1).SequenceEqual(new[] { "--smoke-test-manager" });
    private static string LogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Zele-Tech", "Z-Passage", "diagnostics", $"startup-{Environment.ProcessId}.log");
    private static void Log(string text)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!); File.AppendAllText(LogPath, $"{DateTime.UtcNow:O} {text}\n"); }
        catch { /* Diagnostics must never hide the original exception. */ }
    }
    public App()
    {
        try { InitializeComponent(); }
        catch (Exception e) { Log("App.xaml: " + e); throw; }
        if (Smoke)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("CLR unhandled: " + e.ExceptionObject);
            DebugSettings.XamlResourceReferenceFailed += (_, e) => Log("XAML resource: " + e.Message);
            DebugSettings.IsXamlResourceReferenceTracingEnabled = true;
            UnhandledException += (_, e) => { Log("Unhandled startup: " + e.Exception); Environment.Exit(1); };
        }
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        string stage = "Load settings";
        string startupLanguage = "system";
        try
        {
            if (Smoke)
            {
                stage = "Smoke test MainWindow";
                // Empty isolated store: never connect to a PLC or modify real profiles.
                var test = new MainWindow(new ProfileStore(Path.Combine(Path.GetTempPath(), "ZeleTech-smoke-" + Guid.NewGuid().ToString("N"))), true);
                window = test;
                test.VerifyLoaded(extendedGui, Log,
                    () => { Log(extendedGui ? "PASS: Extended manager GUI diagnostics" : "PASS: MainWindow visual tree loaded"); Environment.Exit(0); },
                    e => { Log("GUI diagnostic failed: " + e); Environment.Exit(1); });
                Log("GUI diagnostic: activating manager");
                test.Activate();
                return;
            }
            var store = new ProfileStore();
            var argv = Environment.GetCommandLineArgs().Skip(1).ToArray();
            if (argv.Length > 0 && argv[0] == "--save-hmi-password") {
                // Noninteractive credential commit. The engine checks the exit code.
                try {
                    if (argv.Length == 4) store.CommitAuthenticatedPassword(argv[1], argv[2], argv[3]);
                    else if (argv.Length == 5 && argv[4]=="--replace-existing") store.CommitAuthenticatedPassword(argv[1], argv[2], argv[3],replaceExisting:true);
                    else throw new InvalidDataException("Invalid credential command.");
                    Environment.Exit(0);
                } catch { Environment.Exit(1); } // Never log a credential or show a hidden helper window.
                return;
            }
            if (argv.Length > 0 && argv[0] == "--set-view-only") {
                try {
                    if (argv.Length != 3 || argv[2] is not ("0" or "1")) throw new InvalidDataException("Invalid HMI setting command.");
                    DeviceViewerSettings.SetViewOnly(store,argv[1],argv[2]=="1");
                    Environment.Exit(0);
                } catch { Environment.Exit(1); }
                return;
            }
            var config = store.Load();
            startupLanguage = config.Language;
            stage = "Resolve launch";
            if (argv.SequenceEqual(new[] { "--startup" })) {
                RunStartup(store); Exit(); return;
            }
            // Do not enter a manager/HMI launch while setup owns its launch gate.
            using var installationGate = InstallationGate.TryEnter();
            if (installationGate is null) { Log("Launch deferred: installation gate unavailable."); Exit(); return; }
            string? settingsId = LaunchContract.ResolveHmiSettings(argv, config);
            if (settingsId is not null) {
                stage = "Open HMI settings";
                var editor = HmiSettingsWindow.Create(store, config, config.Profiles.Single(p => p.Id == settingsId));
                if (editor is null) { Exit(); return; }
                window = editor;
                editor.Closed += (_, _) => Exit();
                editor.Reveal();
                return; // No manager or new HMI session.
            }
            bool startupManager = argv.SequenceEqual(new[] { "--startup-manager" });
            string? id = startupManager ? null : LaunchContract.Resolve(argv, config);
            if (id is not null)
            {
                LaunchContract.Open(store, config.Profiles.Single(p => p.Id == id));
                Exit(); // No manager window is created for a direct launch.
                return;
            }
            stage = "Create MainWindow";
            if (!AcquireManager(!startupManager)) { Exit(); return; }
            var manager = new MainWindow(store);
            window = manager;
            manager.WatchActivation(managerActivation!);
            manager.Closed += (_, _) => ReleaseManager();
            stage = "Activate MainWindow";
            bool hidden = startupManager && new StartupStore(store).Load().StartInTray;
            manager.ActivateForStartup(hidden);
        }
        catch (Exception e)
        {
            Log(stage + ": " + e);
            if (managerMutex is not null) ReleaseManager();
            if (Smoke) { Environment.Exit(1); return; }
            var error = new Window { Title = "Z-Passage" };
            window = error;
            var panel = new StackPanel { Padding = new Thickness(24), Spacing = 12, FlowDirection = UiLanguage.IsRightToLeft(startupLanguage) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
            panel.Children.Add(new TextBlock { Text = "Z-Passage", FontSize = 24 });
            panel.Children.Add(new TextBlock { Text = UiLanguage.Translate(startupLanguage, "Pokretanje Z-Passagea nije uspjelo.", "Z-Passage could not start.") + $" (0x{e.HResult:X8})", TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            var close = new Button { Content = UiLanguage.Translate(startupLanguage, "Zatvori", "Close") }; close.Click += (_, _) => error.Close();
            panel.Children.Add(close); error.Content = panel; error.Activate();
        }
    }
}
