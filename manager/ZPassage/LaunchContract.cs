// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace ZPassage;
public static class LaunchContract
{
    public static string? ResolveHmiSettings(string[] args, Configuration config)
    {
        if (args.Length == 0 || args[0] != "--hmi-settings") return null;
        if (args.Length != 2 || !config.Profiles.Any(p => p.Id == args[1]))
            throw new InvalidDataException("PLC profile not found / PLC profil nije pronađen.");
        return args[1];
    }
    public static string? Resolve(string[] args, Configuration config)
    {
        if (args.Length == 0 || args.SequenceEqual(new[] { "--manager" })) return null;
        string? id = args.Length == 2 && args[0] == "--plc" ? args[1] : throw new ArgumentException("Use --manager or --plc <id>.");
        if (string.IsNullOrEmpty(id)) return null;
        if (!config.Profiles.Any(p => p.Id == id)) throw new InvalidDataException("PLC profile not found / PLC profil nije pronađen.");
        return id;
    }
    public static void Open(ProfileStore store, PlcProfile profile, bool startupFullscreen = false, bool requireStartupConsent=false)
    {
        using var gate = InstallationGate.TryEnter();
        if (gate is null) throw new UserFacingError(UiLanguage.Translate(store.Load().Language, "Pričekaj završetak radnje.", "Wait for the operation to finish."));
        store.GuardHmiLaunch(profile,current=>{
            if(requireStartupConsent&&(!new StartupStore(store).Load().Devices.TryGetValue(current.Id,out var approved)||!approved.Matches(current)))
                throw new InvalidOperationException("Automatic launch no longer approved for this PLC endpoint.");
            OpenGuarded(store,current,startupFullscreen);
        });
    }
    private static void OpenGuarded(ProfileStore store, PlcProfile profile, bool startupFullscreen)
    {
        profile.Validate();
        string exe = Path.Combine(AppContext.BaseDirectory, "engine", "Z-Passage-HMI.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException("Z-Passage HMI nije instaliran / Z-Passage HMI is not installed.", exe);
        string preview = store.PreviewPath(profile);
        Directory.CreateDirectory(Path.GetDirectoryName(preview)!);
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        start.Environment.Remove("VNC_PASSWORD"); start.Environment.Remove("VNC_USERNAME");
        start.ArgumentList.Add("-PLCPersistentWindow=1");
        if (startupFullscreen) start.ArgumentList.Add("-PLCStartupFullscreen=1");
        var effective = DeviceViewerSettings.Resolve(store, profile.Id);
        if (SessionSignals.Read(profile.Id) == SessionState.Offline) DeviceViewerSettings.PublishLive(store,profile.Id,effective);
        start.ArgumentList.Add("-PLCLiveSettingsPath=" + DeviceViewerSettings.LivePath(store,profile.Id));
        foreach (var argument in effective.Viewer.Arguments()) start.ArgumentList.Add(argument);
        foreach (var argument in effective.Advanced.Arguments()) start.ArgumentList.Add(argument);
        var settings = store.Load();
        start.ArgumentList.Add("-PLCWindowTheme=" + settings.Theme);
        start.ArgumentList.Add("-PLCLanguage=" + UiLanguage.EngineLanguage(settings.Language));
        start.ArgumentList.Add("-PLCAutoReconnect=" + (effective.AutoReconnect ? "1" : "0"));
        start.ArgumentList.Add("-PLCRetrySeconds=" + effective.RetrySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add("-PLCRetryLimit=" + effective.RetryLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add("-PLCPreviewPath=" + preview);
        start.ArgumentList.Add("-PLCProfileName=" + profile.Name);
        start.ArgumentList.Add("-PLCProfileId=" + profile.Id);
        // Diagnostic storage is optional; a permission error must not block VNC.
        try {
            string log = store.DiagnosticsPath(profile.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            start.ArgumentList.Add("-PLCDiagnosticsPath=" + log);
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
        string secret = store.SecretPath(profile.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(secret)!);
        if (SessionSignals.Read(profile.Id) == SessionState.Offline) {
            if (profile.ProtectedPassword is { Length: > 0 }) ProfileStore.AtomicWrite(secret, profile.ProtectedPassword);
            else if (File.Exists(secret)) File.Delete(secret);
        }
        start.ArgumentList.Add("-PLCProtectedPasswordPath=" + secret);
        string endpoint = ProfileStore.CredentialEndpoint(profile);
        start.ArgumentList.Add("-PLCCredentialTarget=" + endpoint);
        start.ArgumentList.Add(endpoint);
        using var child = Process.Start(start) ?? throw new IOException("Cannot start HMI / HMI se ne može pokrenuti.");
    }
    public static void Shortcut(PlcProfile profile, string folder)
    {
        profile.Validate();
        var name = string.Concat(profile.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).TrimEnd('.', ' ');
        if (name.Length == 0) name = "PLC";
        var file = Path.Combine(folder, name + " - Z-Passage.lnk");
        if (File.Exists(file)) throw new IOException("Shortcut already exists / Prečac već postoji.");
        Type type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new NotSupportedException("Windows shortcut service unavailable.");
        dynamic shell = Activator.CreateInstance(type)!; dynamic? shortcut = null;
        try
        {
            shortcut = shell.CreateShortcut(file);
            shortcut.TargetPath = Environment.ProcessPath!;
            shortcut.Arguments = "--plc " + profile.Id;
            shortcut.WorkingDirectory = AppContext.BaseDirectory;
            shortcut.Description = "Z-Passage - " + profile.Name;
            shortcut.IconLocation = Path.Combine(AppContext.BaseDirectory, "Assets", "Z-Passage.ico") + ",0";
            shortcut.Save();
        }
        finally { if (shortcut is not null) Marshal.FinalReleaseComObject((object)shortcut); Marshal.FinalReleaseComObject((object)shell); }
    }
}
