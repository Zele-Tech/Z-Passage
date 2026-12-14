// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
namespace ZPassage;
public sealed record PlcProfile
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = "";
    public string Ip { get; init; } = "";
    public int Port { get; init; } = 5900;
    public byte[]? ProtectedPassword { get; init; }
    // A saved password belongs to the stable profile ID, not its IP/port.
    // An explicitly entered password wins; an explicitly unchecked keep option clears it.
    internal PlcProfile WithLocalPassword(PlcProfile? prior, bool keepSaved = true) => this with {
        ProtectedPassword = ProtectedPassword?.ToArray() ??
            (keepSaved && prior is not null && prior.Id == Id ? prior.ProtectedPassword?.ToArray() : null)
    };
    // Preserve the old Go schema's placement data until the C++ owner is wired in.
    public JsonElement? Window { get; init; }
    // IPAddress.TryParse also accepts shortened, hexadecimal and octal IPv4 notation.
    // Accept only four decimal octets in the editor; retain existing IPv6 support.
    internal static bool TryNormalizeAddress(string input, out string normalized)
    {
        normalized = "";
        string text = input.Trim();
        if (text.Contains(':')) {
            if (!IPAddress.TryParse(text, out var v6) || v6.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return false;
            normalized = v6.ToString(); return true;
        }
        var parts = text.Split('.');
        if (parts.Length != 4) return false;
        var octets = new byte[4];
        for (int i = 0; i < parts.Length; i++) {
            if (parts[i].Length is < 1 or > 3 || parts[i].Any(c => c < '0' || c > '9') ||
                !byte.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out octets[i])) return false;
        }
        normalized = new IPAddress(octets).ToString(); return true;
    }
    public void Validate()
    {
        if (Id is null || Name is null || Ip is null || !Regex.IsMatch(Id, @"\A[a-f0-9]{32}\z") || string.IsNullOrWhiteSpace(Name) || Name.Length > 256 || Name.Any(char.IsControl) ||
            !IPAddress.TryParse(Ip, out var ip) || ip.ToString() != Ip || Port is < 1 or > 65535 || ProtectedPassword?.Length > 65536)
            throw new InvalidDataException("Invalid PLC profile / Neispravan PLC profil.");
    }
}
public sealed record Configuration
{
    public int Schema { get; init; } = 1;
    public string Language { get; init; } = "system";
    public string Theme { get; init; } = "system";
    public bool Tray { get; init; } = true;
    public bool AutoReconnect { get; init; } = true;
    public int RetrySeconds { get; init; } = 2;
    public int RetryLimit { get; init; } = 0; // unlimited
    public List<PlcProfile> Profiles { get; init; } = new();
    // Local evidence of an explicit removal. Missing profiles alone cannot authorize a cloud deletion.
    public List<string> LocallyRemovedPlcIds { get; init; } = new();
    public void Validate()
    {
        if (RetrySeconds is not (2 or 5 or 10) || RetryLimit is not (0 or 5 or 10 or 20) || Schema != 1 || !UiLanguage.IsValid(Language) || Theme is not ("system" or "light" or "dark") || Profiles is null || Profiles.Count > 10000)
            throw new InvalidDataException("Invalid settings / Neispravne postavke.");
        foreach (var p in Profiles) { if (p is null) throw new InvalidDataException("Invalid PLC profile."); p.Validate(); }
        if (Profiles.Select(p => p.Id).Distinct().Count() != Profiles.Count ||
            LocallyRemovedPlcIds is null || LocallyRemovedPlcIds.Count > CloudConfiguration.MaxDeletedIds ||
            LocallyRemovedPlcIds.Any(id => id is null || !Regex.IsMatch(id, @"\A[a-f0-9]{32}\z")) ||
            LocallyRemovedPlcIds.Distinct(StringComparer.Ordinal).Count() != LocallyRemovedPlcIds.Count)
            throw new InvalidDataException("Invalid PLC identifiers / Neispravni identifikatori PLC-ova.");
    }
}
public sealed class ProfileStore
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true, WriteIndented = true };
    public string Root { get; }
    private string ConfigFile => Path.Combine(Root, "profiles.json");
    public ProfileStore(string? root = null) => Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zele-Tech", "Z-Passage");
    private readonly Func<bool> engineRunning = HasRunningEngine;
#if PLC_CONTRACT_TESTS
    // Available only in the contract-test assembly. Production always checks real processes.
    internal ProfileStore(string root, Func<bool> engineRunning) : this(root)
    {
        this.engineRunning = engineRunning ?? throw new ArgumentNullException(nameof(engineRunning));
    }
#endif
    public Configuration Load()
    {
        if (!File.Exists(ConfigFile) && !File.Exists(ConfigFile + ".bak")) return new();
        try { return ReadConfiguration(ConfigFile); }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException)
        {
            if (!File.Exists(ConfigFile + ".bak")) throw;
            return ReadConfiguration(ConfigFile + ".bak");
        }
    }
    private static Configuration ReadConfiguration(string path)
    {
        using var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (f.Length > 8 * 1024 * 1024) throw new InvalidDataException("Settings too large.");
        var c = JsonSerializer.Deserialize<Configuration>(f, Json) ?? throw new InvalidDataException("Invalid settings.");
        c.Validate(); return c;
    }
    // Serialise read-modify-write across manager and shortcut processes.
    internal static T WithProfileLock<T>(Func<T> work)
    {
        using var mutex = new Mutex(false, "Local\\ZeleTech.ZPassage.Profiles.v1");
        bool held = false;
        try {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(3)); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("Settings busy / Postavke zauzete.");
            return work();
        } finally { if (held) mutex.ReleaseMutex(); }
    }
    private Configuration WriteConfiguration(Configuration next)
    {
        next.Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(next, Json);
        if (bytes.Length > 8 * 1024 * 1024) throw new InvalidDataException("Settings too large.");
        // Never replace the last good backup with a corrupt primary.
        if (File.Exists(ConfigFile)) {
            Configuration? previous = null;
            try { previous = ReadConfiguration(ConfigFile); }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { }
            if (previous is not null) AtomicWrite(ConfigFile + ".bak", JsonSerializer.SerializeToUtf8Bytes(previous, Json));
        }
        AtomicWrite(ConfigFile, bytes);
        return next;
    }
    public Configuration Update(Func<Configuration, Configuration> change) =>
        WithProfileLock(() => WriteConfiguration(change(Load())));

    internal Configuration RemoveProfile(string id, bool trackForSync) => Update(current =>
        current.Profiles.All(p => p.Id != id) ? current : current with
        {
            Profiles = current.Profiles.Where(p => p.Id != id).ToList(),
            LocallyRemovedPlcIds = trackForSync
                ? current.LocallyRemovedPlcIds.Append(id).Distinct(StringComparer.Ordinal).ToList()
                : current.LocallyRemovedPlcIds
        });

    internal void ClearSyncRemovalIntents() => WithProfileLock(() =>
    {
        var current = Load();
        if (current.LocallyRemovedPlcIds.Count > 0)
            WriteConfiguration(current with { LocallyRemovedPlcIds = new() });
        return true;
    });

    // Sync never interprets a corrupt/missing primary with a backup as a fresh workspace.
    // Lock order: sync-state mutex, then profile mutex. No network calls inside either.
    internal T GuardSyncSnapshot<T>(CloudConfiguration expected, CloudConfiguration? target, Func<T> complete) => WithProfileLock(() => {
        Configuration current;
        try { current = ReadConfiguration(ConfigFile); }
        catch (FileNotFoundException) { if (File.Exists(ConfigFile + ".bak")) throw; current = new(); }
        catch (DirectoryNotFoundException) { if (File.Exists(ConfigFile + ".bak")) throw; current = new(); }
        var actual = CloudConfiguration.FromLocal(current);
        // Recovery after the profile write but before the state write: do not rewrite
        // credentials or local-only preferences. Any third state requires replanning.
        if (target is not null && GoogleSyncFinalization.SameProjection(actual, target)) {
            var removed = GoogleSyncFinalization.UnconfirmedRemovals(current, target);
            if (removed.Count != current.LocallyRemovedPlcIds.Count)
                WriteConfiguration(current with { LocallyRemovedPlcIds = removed });
            return complete();
        }
        if (!GoogleSyncFinalization.SameProjection(actual, expected))
            throw new InvalidOperationException("Local PLC profiles changed; pending sync requires review.");
        if (target is not null) {
            // Same cross-process mutex used by LaunchContract.Open. Check the
            // actual installed engine process, not just its asynchronously set
            // Alive event. This deliberately blocks all destructive cloud edits
            // while any HMI engine is running or initializing on this PC.
            var endpoints=target.Profiles.ToDictionary(p=>p.Id,StringComparer.Ordinal);
            var affected=actual.Profiles.Where(p=>!endpoints.TryGetValue(p.Id,out var next)||p.Ip!=next.Ip||p.Port!=next.Port).Select(p=>p.Id).ToArray();
            if (affected.Length!=0) {
                RequireNoRunningEngine();
                // Disable local automatic launch BEFORE changing an endpoint.
                // Crash before profile write leaves old profiles intact and
                // startup safely disabled. Remove stale engine mirrors and pending auth only;
                // the canonical DPAPI password in the same profile ID is preserved.
                var startup=new StartupStore(this);
                if(startup.Load().Devices.Keys.Any(affected.Contains))
                    startup.Update(c=>{foreach(var id in affected)c.Devices.Remove(id);return c;});
                foreach(var id in affected){
                    if(File.Exists(SecretPath(id)))File.Delete(SecretPath(id));
                    var dir=Path.GetDirectoryName(SecretPath(id))!;
                    if(Directory.Exists(dir))foreach(var pending in Directory.EnumerateFiles(dir,id+".*.pending"))File.Delete(pending);
                    ClearPreviews(id);
                }
            }
            WriteConfiguration(GoogleSyncFinalization.Apply(current, target));
        }
        return complete();
    });
    private void RequireNoRunningEngine()
    {
        if (engineRunning()) throw new InvalidOperationException("Close all HMI windows before destructive cloud changes.");
    }
    private static bool HasRunningEngine()
    {
        var processes=System.Diagnostics.Process.GetProcessesByName("Z-Passage-HMI");
        try { return processes.Length!=0; }
        finally { foreach(var process in processes) process.Dispose(); }
    }
    // Read the primary configuration under the same lock as local edits. A
    // missing primary with a backup, or a corrupt primary, is not first sync.
    internal Configuration ReadForSync() => WithProfileLock(() => {
        try { return ReadConfiguration(ConfigFile); }
        catch (FileNotFoundException) { if (File.Exists(ConfigFile+".bak")) throw; return new Configuration(); }
        catch (DirectoryNotFoundException) { if (File.Exists(ConfigFile+".bak")) throw; return new Configuration(); }
    });
    private static bool SameSyncedPassword(PlcProfile current, PlcProfile expected) =>
        current.Id == expected.Id && CredentialEndpoint(current) == CredentialEndpoint(expected) &&
        (current.ProtectedPassword ?? []).AsSpan().SequenceEqual(expected.ProtectedPassword ?? []);

    internal bool MatchesSyncedPassword(PlcProfile expected) =>
        ReadForSync().Profiles.Any(p => SameSyncedPassword(p, expected));

    internal bool ApplySyncedPassword(PlcProfile expected, byte[]? password) => WithProfileLock(() => {
        var current = ReadConfiguration(ConfigFile);
        if (!current.Profiles.Any(p => SameSyncedPassword(p, expected))) return false;
        WriteConfiguration(current with {
            Profiles = current.Profiles.Select(p => p.Id == expected.Id ? p with { ProtectedPassword = password } : p).ToList()
        });
        return true;
    });
    public string ViewerOverridePath(string id) => ProfilePath(id, "viewer-overrides-v1", ".json");
    // Serialize supported Manager/shortcut/startup launches with the actual
    // cloud profile write. If the endpoint changed since selection, require a
    // new selection rather than silently connecting to another machine.
    internal void GuardHmiLaunch(PlcProfile selected,Action<PlcProfile> launch) => WithProfileLock(() => {
        selected.Validate();
        var current=Load().Profiles.SingleOrDefault(p=>p.Id==selected.Id);
        if(current is null||CredentialEndpoint(current)!=CredentialEndpoint(selected))
            throw new InvalidOperationException("PLC profile changed; select it again.");
        launch(current);return true;
    });
    // Old ID-only thumbnails are not evidence of the capture endpoint. Never
    // upload them. A launched engine writes to a path fixed to its endpoint.
    public string PreviewPath(string id) => ProfilePath(id, "previews", ".png");
    internal static string PreviewEndpointHash(PlcProfile profile)
    {
        profile.Validate();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CredentialEndpoint(profile)))).ToLowerInvariant();
    }
    public string PreviewPath(PlcProfile profile) => ProfilePath(profile.Id,"previews-v2","."+PreviewEndpointHash(profile)+".png");
    internal string CloudPreviewCachePath(PlcProfile profile) => ProfilePath(profile.Id,"previews-cloud-v2","."+PreviewEndpointHash(profile)+".png");
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,(long Stamp,long Length,bool Valid)> previewValidity=new();
    public string DisplayPreviewPath(PlcProfile profile)
    {
        string capture=PreviewPath(profile), cache=CloudPreviewCachePath(profile);
        // A genuine local capture always wins, irrespective of cloud timestamps.
        var info=new FileInfo(capture);
        if(info.Exists){
            long stamp=info.LastWriteTimeUtc.Ticks,length=info.Length;
            if(!previewValidity.TryGetValue(capture,out var known)||known.Stamp!=stamp||known.Length!=length){
                known=(stamp,length,CloudPreview.ReadLocal(this,profile,true) is not null);
                previewValidity[capture]=known;
            }
            if(known.Valid)return capture;
        }
        return cache;
    }
    public void ClearPreviews(string id)
    {
        var legacy = PreviewPath(id); // validates ID before globbing
        if (File.Exists(legacy)) File.Delete(legacy);
        foreach (string name in new[]{"previews-v2","previews-cloud-v2"}) {
            var dir=Path.Combine(Root,name);
            if (Directory.Exists(dir)) foreach (var path in Directory.EnumerateFiles(dir,id+".*.png",SearchOption.TopDirectoryOnly)) File.Delete(path);
        }
    }
    // Downloaded images are never considered local engine captures. Replacing
    // the cache is safe for a currently capturing HMI: it uses another path.
    internal void InstallCloudPreview(PlcProfile profile, CloudPreview preview) => WithProfileLock(() => {
        preview.ValidateFor(profile);
        var current = ReadConfiguration(ConfigFile).Profiles.SingleOrDefault(p => p.Id == profile.Id);
        if (current is null || CredentialEndpoint(current) != CredentialEndpoint(profile))
            throw new InvalidOperationException("PLC endpoint changed before preview install.");
        AtomicWrite(CloudPreviewCachePath(current),preview.Png);
        return true;
    });
    public string SecretPath(string id) => ProfilePath(id, "credentials", ".bin");
    public static string CredentialEndpoint(PlcProfile p) => (p.Ip.Contains(':') ? "[" + p.Ip + "]" : p.Ip) + "::" + p.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string PendingSecretPath(string id, string token)
    {
        if (!Regex.IsMatch(token, @"\A[0-9]{1,10}-[0-9]{1,20}\z")) throw new InvalidDataException("Invalid credential transaction.");
        return ProfilePath(id, "credentials", "." + token + ".pending");
    }
    // The engine calls this only after RFB authentication has succeeded. It sends ciphertext,
    // never the password on the command line. Do not overwrite a concurrent profile edit.
    public void CommitAuthenticatedPassword(string id, string token, string endpoint, bool replaceExisting=false)
    {
        string path = PendingSecretPath(id, token);
        try {
            byte[] cipher;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) {
                if (file.Length is <= 0 or > 65536) throw new InvalidDataException("Invalid credential.");
                cipher = new byte[(int)file.Length]; file.ReadExactly(cipher);
            }
            var plain = ProtectedData.Unprotect(cipher, null, DataProtectionScope.CurrentUser);
            try { if (plain.Length is <= 0 or > 4096) throw new InvalidDataException("Invalid credential length."); }
            finally { CryptographicOperations.ZeroMemory(plain); }
            WithProfileLock(() => {
                var c=Load();
                var profile = c.Profiles.SingleOrDefault(p => p.Id == id);
                if (profile is null || CredentialEndpoint(profile) != endpoint)
                    throw new InvalidDataException("PLC profile or credential changed.");
                string snapshot=SecretPath(id);
                if (profile.ProtectedPassword is { Length: > 0 } previous) {
                    if(!replaceExisting || !File.Exists(snapshot)) throw new InvalidDataException("PLC credential changed.");
                    using var existing=File.Open(snapshot,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    if(existing.Length!=previous.Length || previous.Length>65536) throw new InvalidDataException("PLC credential changed.");
                    var expected=new byte[previous.Length]; existing.ReadExactly(expected);
                    if(!CryptographicOperations.FixedTimeEquals(previous,expected)) throw new InvalidDataException("PLC credential changed.");
                } else if (replaceExisting && File.Exists(snapshot)) throw new InvalidDataException("PLC credential changed.");
                WriteConfiguration(c with { Profiles = c.Profiles.Select(p => p.Id == id ? p with { ProtectedPassword = cipher } : p).ToList() });
                // Keep the session snapshot current for another explicit edit. Never store plaintext.
                AtomicWrite(snapshot,cipher);
                return true;
            });
        } finally { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
    public string DiagnosticsPath(string id) => ProfilePath(id, "diagnostics", ".log");
    private string ProfilePath(string id, string dir, string suffix)
    {
        if (!Regex.IsMatch(id, @"\A[a-f0-9]{32}\z")) throw new InvalidDataException("Invalid PLC ID.");
        return Path.Combine(Root, dir, id + suffix);
    }
    public static void AtomicWrite(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { f.Write(data); f.Flush(true); } File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static byte[]? Protect(string value)
    {
        if (value.Length == 0) return null;
        var bytes = Encoding.UTF8.GetBytes(value);
        try { return ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public void Export(string path) // Plain JSON deliberately excludes credentials.
    {
        var c = Load();
        var export = c with { Profiles = c.Profiles.Select(p => p with { ProtectedPassword = null }).ToList() };
        AtomicWrite(path, JsonSerializer.SerializeToUtf8Bytes(export, Json));
    }
    public void ExportEncrypted(string path, string passphrase)
    {
        var c = Load();
        var portable = c with { Profiles = new List<PlcProfile>() };
        byte[]? plain = null;
        try { foreach (var p in c.Profiles) portable.Profiles.Add(p with { ProtectedPassword = p.ProtectedPassword is { Length: > 0 } b ? ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser) : null }); plain = JsonSerializer.SerializeToUtf8Bytes(portable, Json); AtomicWrite(path, EncryptedTransfer.Encrypt(plain, passphrase)); }
        finally { if (plain is not null) CryptographicOperations.ZeroMemory(plain); foreach (var p in portable.Profiles) if (p.ProtectedPassword is { } b) CryptographicOperations.ZeroMemory(b); }
    }
    public Configuration ImportEncrypted(string path, string passphrase)
    {
        using var f = File.OpenRead(path);
        if (f.Length > EncryptedTransfer.MaxFileSize) throw new InvalidDataException("Import too large.");
        var data = new byte[(int)f.Length]; f.ReadExactly(data);
        var plain = EncryptedTransfer.Decrypt(data, passphrase);
        Configuration? other = null;
        try
        {
            other = JsonSerializer.Deserialize<Configuration>(plain, Json) ?? throw new InvalidDataException("Invalid import."); other.Validate();
            var imported = other.Profiles.Select(p => p with { Id = Guid.NewGuid().ToString("N"), ProtectedPassword = p.ProtectedPassword is { Length: > 0 } b ? ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser) : null }).ToList();
            return Update(c => c with { Profiles = c.Profiles.Concat(imported).ToList() });
        }
        finally { CryptographicOperations.ZeroMemory(plain); if (other?.Profiles is not null) foreach (var p in other.Profiles) if (p?.ProtectedPassword is { } b) CryptographicOperations.ZeroMemory(b); }
    }
    public Configuration Import(string path)
    {
        using var f = File.OpenRead(path);
        if (f.Length > 8 * 1024 * 1024) throw new InvalidDataException("Import too large.");
        var other = JsonSerializer.Deserialize<Configuration>(f, Json) ?? throw new InvalidDataException("Invalid import."); other.Validate();
        return Update(c => c with { Profiles = c.Profiles.Concat(other.Profiles.Select(p => p with { Id = Guid.NewGuid().ToString("N"), ProtectedPassword = null })).ToList() });
    }
}
