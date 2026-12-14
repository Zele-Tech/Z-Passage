// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Text.Json;
namespace ZPassage;

public sealed record ViewerPreferences
{
    public string Cursor { get; init; } = "system";
    public bool ViewOnly { get; init; }
    public bool AcceptClipboard { get; init; } = true;
    public bool SendClipboard { get; init; } = true;
    public bool AutoQuality { get; init; } = true;
    public void Validate()
    {
        if (Cursor is not ("system" or "dot" or "remote")) throw new InvalidDataException("Invalid HMI cursor mode.");
    }
    public IEnumerable<string> Arguments()
    {
        Validate();
        yield return "-AlwaysCursor=" + (Cursor == "remote" ? "0" : "1");
        yield return "-CursorType=" + (Cursor == "dot" ? "Dot" : "System");
        yield return "-ViewOnly=" + (ViewOnly ? "1" : "0");
        yield return "-AcceptClipboard=" + (AcceptClipboard ? "1" : "0");
        yield return "-SendClipboard=" + (SendClipboard ? "1" : "0");
        yield return "-AutoSelect=" + (AutoQuality ? "1" : "0");
    }
    public static ViewerPreferences Load(ProfileStore store)
    {
        var path = Path.Combine(store.Root, "viewer-v1.json");
        if (!File.Exists(path)) return new();
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 65536) throw new InvalidDataException("HMI settings too large.");
        var value = JsonSerializer.Deserialize<ViewerPreferences>(stream, ProfileStore.Json) ?? throw new InvalidDataException("Invalid HMI settings.");
        value.Validate(); return value;
    }
    public void Save(ProfileStore store)
    {
        Validate();
        ProfileStore.AtomicWrite(Path.Combine(store.Root, "viewer-v1.json"), JsonSerializer.SerializeToUtf8Bytes(this, ProfileStore.Json));
    }
}

// Kept separate so V0.30/31 can save their original settings without discarding new ones.
public sealed record AdvancedViewerPreferences
{
    public static readonly string[] Encodings = { "Tight", "JPEG", "ZRLE", "Hextile", "H.264", "Raw" };
    public static readonly string[] SupportedSecurity = { "None", "VncAuth", "Plain", "TLSNone", "TLSVnc", "TLSPlain", "X509None", "X509Vnc", "X509Plain", "RA2", "RA2ne", "RA2_256", "RA2ne_256", "DH", "MSLogonII" };
    public bool FitWindow { get; init; } = true;
    public bool StartMaximized { get; init; }
    public string Encoding { get; init; } = "Tight";
    public int ColorLevel { get; init; } = 3;
    public bool AllowJpeg { get; init; } = true;
    public int JpegQuality { get; init; } = 8;
    public bool CustomCompression { get; init; }
    public int Compression { get; init; } = 2;
    public bool Shared { get; init; }
    public bool EmulateMiddleButton { get; init; }
    public bool FullscreenSystemKeys { get; init; } = true;
    public int PointerInterval { get; init; } = 17;
    public string SecurityTypes { get; init; } = "";
    public string X509CA { get; init; } = "";
    public string X509CRL { get; init; } = "";
    public string ShortcutModifiers { get; init; } = "Ctrl,Alt";
    public static readonly string[] Modifiers = { "Ctrl", "Shift", "Alt", "Super" };
    public void Validate()
    {
        if (!Encodings.Contains(Encoding) || ColorLevel is <0 or >3 || JpegQuality is <0 or >9 || Compression is <0 or >9 || PointerInterval is <0 or >1000)
            throw new InvalidDataException("Invalid advanced HMI settings.");
        if (SecurityTypes is null || X509CA is null || X509CRL is null || ShortcutModifiers is null ||
            (SecurityTypes.Length != 0 && !ValidList(SecurityTypes, SupportedSecurity)) || !ValidList(ShortcutModifiers, Modifiers) ||
            X509CA.Length > 4096 || X509CRL.Length > 4096 || X509CA.Any(char.IsControl) || X509CRL.Any(char.IsControl))
            throw new InvalidDataException("Invalid security or shortcut settings.");
    }
    private static bool ValidList(string value, string[] allowed) {
        var items = value.Split(',');
        return items.Length > 0 && items.Distinct().Count() == items.Length && items.All(x => allowed.Contains(x));
    }
    public IEnumerable<string> Arguments()
    {
        Validate();
        static string B(bool v) => v ? "1" : "0";
        static string N(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        yield return "-PLCFitWindow=" + B(FitWindow);
        yield return "-Maximize=" + B(StartMaximized);
        yield return "-PreferredEncoding=" + Encoding;
        yield return "-FullColor=" + B(ColorLevel == 3);
        yield return "-LowColorLevel=" + N(Math.Min(2, ColorLevel));
        yield return "-NoJPEG=" + B(!AllowJpeg);
        yield return "-QualityLevel=" + N(JpegQuality);
        yield return "-CustomCompressLevel=" + B(CustomCompression);
        yield return "-CompressLevel=" + N(Compression);
        yield return "-Shared=" + B(Shared);
        yield return "-EmulateMiddleButton=" + B(EmulateMiddleButton);
        yield return "-FullscreenSystemKeys=" + B(FullscreenSystemKeys);
        yield return "-PointerEventInterval=" + N(PointerInterval);
        yield return "-ShortcutModifiers=" + ShortcutModifiers;
        if (SecurityTypes.Length > 0) yield return "-SecurityTypes=" + SecurityTypes;
        if (X509CA.Length > 0) yield return "-X509CA=" + X509CA;
        if (X509CRL.Length > 0) yield return "-X509CRL=" + X509CRL;
        // A PLC's native screen resolution must not be modified.
        yield return "-RemoteResize=0";
    }
    public static AdvancedViewerPreferences Load(ProfileStore store)
    {
        var path = Path.Combine(store.Root, "viewer-v2.json");
        if (!File.Exists(path)) return new();
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 65536) throw new InvalidDataException("HMI settings too large.");
        var result = JsonSerializer.Deserialize<AdvancedViewerPreferences>(stream, ProfileStore.Json) ?? throw new InvalidDataException("Invalid advanced HMI settings.");
        result.Validate(); return result;
    }
    public void Save(ProfileStore store)
    {
        Validate();
        ProfileStore.AtomicWrite(Path.Combine(store.Root, "viewer-v2.json"), JsonSerializer.SerializeToUtf8Bytes(this, ProfileStore.Json));
    }
}

// Per-device snapshot, stored independently of the old profile schema. No file means
// live inheritance of global defaults, including subsequent global edits.
public sealed record DeviceViewerSettings
{
    public ViewerPreferences Viewer { get; init; } = new();
    public AdvancedViewerPreferences Advanced { get; init; } = new();
    public bool AutoReconnect { get; init; } = true;
    public int RetrySeconds { get; init; } = 2;
    public int RetryLimit { get; init; }
    public void Validate()
    {
        if (Viewer is null || Advanced is null || RetrySeconds is not (2 or 5 or 10) || RetryLimit is not (0 or 5 or 10 or 20))
            throw new InvalidDataException("Invalid PLC HMI settings.");
        Viewer.Validate(); Advanced.Validate();
    }
    public static DeviceViewerSettings Global(ProfileStore store)
    {
        var config = store.Load();
        return new() { Viewer = ViewerPreferences.Load(store), Advanced = AdvancedViewerPreferences.Load(store),
            AutoReconnect = config.AutoReconnect, RetrySeconds = config.RetrySeconds, RetryLimit = config.RetryLimit };
    }
    public static DeviceViewerSettings? LoadOverride(ProfileStore store, string id)
    {
        var path = store.ViewerOverridePath(id);
        if (!File.Exists(path)) return null;
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 65536) throw new InvalidDataException("PLC HMI settings too large.");
        var result = JsonSerializer.Deserialize<DeviceViewerSettings>(stream, ProfileStore.Json) ?? throw new InvalidDataException("Invalid PLC HMI settings.");
        result.Validate(); return result;
    }
    public static DeviceViewerSettings Resolve(ProfileStore store, string id) => LoadOverride(store, id) ?? Global(store);
    public static string LivePath(ProfileStore store, string id) => store.ViewerOverridePath(id) + ".live";
    // The engine accepts only these non-secret, session-safe options. File replacement is atomic.
    internal static void PublishLive(ProfileStore store, string id, DeviceViewerSettings value)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "AlwaysCursor", "CursorType", "ViewOnly", "AcceptClipboard", "SendClipboard", "AutoSelect", "PLCFitWindow", "PreferredEncoding", "FullColor", "LowColorLevel", "NoJPEG", "QualityLevel", "CustomCompressLevel", "CompressLevel", "EmulateMiddleButton", "FullscreenSystemKeys", "PointerEventInterval", "ShortcutModifiers", "PLCAutoReconnect", "PLCRetrySeconds", "PLCRetryLimit" };
        var lines = value.Viewer.Arguments().Concat(value.Advanced.Arguments())
            .Select(x => x[1..]).Where(x => allowed.Contains(x.Split('=')[0])).ToList();
        lines.Add("PLCAutoReconnect=" + (value.AutoReconnect ? "1" : "0"));
        lines.Add("PLCRetrySeconds=" + value.RetrySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        lines.Add("PLCRetryLimit=" + value.RetryLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        ProfileStore.AtomicWrite(LivePath(store,id), System.Text.Encoding.ASCII.GetBytes(string.Join("\n",lines) + "\n"));
    }
    internal static void PublishAll(ProfileStore store) => ProfileStore.WithProfileLock(() => {
        foreach (var p in store.Load().Profiles) PublishLive(store,p.Id,Resolve(store,p.Id));
        return true;
    });
    internal static void SetViewOnly(ProfileStore store,string id,bool enabled) => ProfileStore.WithProfileLock(() => {
        if (!store.Load().Profiles.Any(p=>p.Id==id)) throw new InvalidDataException("PLC profile not found.");
        var current=Resolve(store,id);
        SaveOverrideCore(store,id,current with { Viewer=current.Viewer with { ViewOnly=enabled } });
        return true;
    });
    public static void SaveOverride(ProfileStore store,string id,DeviceViewerSettings? value) => ProfileStore.WithProfileLock(() => {
        SaveOverrideCore(store,id,value); return true;
    });
    private static void SaveOverrideCore(ProfileStore store, string id, DeviceViewerSettings? value)
    {
        var path = store.ViewerOverridePath(id);
        if (value is null) {
            if (File.Exists(path)) File.Delete(path);
            if (store.Load().Profiles.Any(p=>p.Id==id)) PublishLive(store,id,Global(store));
            else if (File.Exists(LivePath(store,id))) File.Delete(LivePath(store,id));
            return;
        }
        value.Validate();
        var data = JsonSerializer.SerializeToUtf8Bytes(value, ProfileStore.Json);
        if (data.Length > 65536) throw new InvalidDataException("PLC HMI settings too large.");
        ProfileStore.AtomicWrite(path, data);
        PublishLive(store,id,value);
    }
}
