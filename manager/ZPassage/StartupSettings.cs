// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace ZPassage;

public sealed record PlcStartup(int DelaySeconds = 10, bool Fullscreen = false, string? Endpoint = null)
{
    // Null is a legacy local startup setting; cloud endpoint changes remove
    // the entry before replacing the profile. New approvals bind the endpoint.
    internal bool Matches(PlcProfile profile)=>Endpoint is null||Endpoint==ProfileStore.CredentialEndpoint(profile);
}
public sealed record StartupSettings
{
    public bool StartManager { get; init; }
    public bool StartInTray { get; init; } = true;
    public Dictionary<string, PlcStartup> Devices { get; init; } = new();
    public static readonly int[] Delays = { 0, 5, 10, 30, 60 };
    public void Validate()
    {
        if (Devices is null || Devices.Count > 10000 || Devices.Any(p => p.Key.Length != 32 || p.Key.Any(c => !"0123456789abcdef".Contains(c)) || p.Value is null || !Delays.Contains(p.Value.DelaySeconds) || p.Value.Endpoint is {Length:>256} || p.Value.Endpoint?.Any(char.IsControl)==true))
            throw new InvalidDataException("Invalid startup settings.");
    }
    public IEnumerable<KeyValuePair<string, PlcStartup>> Plan(Configuration config) =>
        Devices.Where(p => config.Profiles.Any(x => x.Id == p.Key && p.Value.Matches(x))).OrderBy(p => p.Value.DelaySeconds).ThenBy(p => p.Key, StringComparer.Ordinal);
    public bool Needed(Configuration config) => StartManager || Plan(config).Any();
}

// A separate file, deliberately not part of profiles.json: old releases rewrite that file.
public sealed class StartupStore
{
    private readonly string path;
    public StartupStore(ProfileStore profiles) => path = Path.Combine(profiles.Root, "startup-v1.json");
    public StartupSettings Load()
    {
        if (!File.Exists(path)) return new();
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 2 * 1024 * 1024) throw new InvalidDataException("Startup settings too large.");
        var value = JsonSerializer.Deserialize<StartupSettings>(stream, ProfileStore.Json) ?? throw new InvalidDataException("Invalid startup settings.");
        value.Validate(); return value;
    }
    public StartupSettings Update(Func<StartupSettings, StartupSettings> change)
    {
        using var mutex = new Mutex(false, @"Local\ZeleTech.ZPassage.StartupSettings.v1");
        bool held = false;
        try {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(3)); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("Startup settings busy.");
            var result = change(Load()); result.Validate();
            ProfileStore.AtomicWrite(path, JsonSerializer.SerializeToUtf8Bytes(result, ProfileStore.Json));
            return result;
        } finally { if (held) mutex.ReleaseMutex(); }
    }
}

public static class StartupRegistration
{
    // The shortcut survives downgrades, but its version guard makes old versions inert.
    // No execution-policy bypass, credentials, elevated process or scheduled service.
    public static string GuardCommand(string exe)
    {
        string literal = "'" + exe.Replace("'", "''") + "'";
        return "$p=" + literal + "; $d=Join-Path (Split-Path -Parent $p) 'Z-Passage.dll'; " +
            "if ((Test-Path -LiteralPath $p -PathType Leaf) -and (Test-Path -LiteralPath $d -PathType Leaf)) { " +
            "$v=[System.Diagnostics.FileVersionInfo]::GetVersionInfo($d); " +
            "if ([version]::new($v.FileMajorPart,$v.FileMinorPart,$v.FileBuildPart,$v.FilePrivatePart) -ge [version]'0.28.0.0') { " +
            "Start-Process -FilePath $p -ArgumentList '--startup' -WorkingDirectory (Split-Path -Parent $p) } }";
    }
    public static void Sync(ProfileStore store)
    {
        var settings = new StartupStore(store).Load();
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if (string.IsNullOrWhiteSpace(folder)) throw new IOException("Windows Startup folder unavailable.");
        string link = Path.Combine(folder, "Z-Passage - Startup.lnk");
        if (!settings.Needed(store.Load())) { if (File.Exists(link)) File.Delete(link); return; }
        string exe = Environment.ProcessPath ?? throw new IOException("Application path unavailable.");
        string powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(powershell)) throw new FileNotFoundException("Windows PowerShell not found.", powershell);
        Directory.CreateDirectory(folder);
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new NotSupportedException("Windows shortcut service unavailable.");
        dynamic shell = Activator.CreateInstance(type)!; dynamic? shortcut = null;
        try {
            shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = powershell;
            shortcut.Arguments = "-NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + GuardCommand(exe) + "\"";
            shortcut.WorkingDirectory = Environment.SystemDirectory;
            shortcut.IconLocation = Path.Combine(Path.GetDirectoryName(exe)!, "Assets", "Z-Passage.ico") + ",0";
            shortcut.Description = "Z-Passage - user logon startup (version checked)";
            shortcut.WindowStyle = 7;
            shortcut.Save();
        } finally { if (shortcut is not null) Marshal.FinalReleaseComObject((object)shortcut); Marshal.FinalReleaseComObject((object)shell); }
    }
}
