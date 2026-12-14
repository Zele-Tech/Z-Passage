// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Security.Cryptography;
using System.Text.Json;

namespace ZPassage;

// Local display cache only. Never an authorization source or a cloud field.
internal static class GoogleAccountPresentation
{
    internal sealed record Snapshot(string Authorization, GoogleDriveTransport.AccountProfile Profile, DateTimeOffset? LastSync);
    private static string PathFor(ProfileStore store) => Path.Combine(store.Root,"oauth-tokens","account-display.bin");
    internal static Snapshot? Load(ProfileStore store)
    {
        try {
            if(!GoogleTokenStore.Exists(store))return null;
            var path=PathFor(store);
            if(!File.Exists(path)||new FileInfo(path).Length>65536)return null;
            var plain=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
            try {
                var value=JsonSerializer.Deserialize<Snapshot>(plain);
                return value?.Authorization==GoogleTokenStore.Fingerprint(store)?value:null;
            } finally { CryptographicOperations.ZeroMemory(plain); }
        } catch { return null; }
    }
    internal static void Save(ProfileStore store,GoogleDriveTransport.AccountProfile profile,DateTimeOffset? lastSync)
    {
        try {
            var snapshot=new Snapshot(GoogleTokenStore.Fingerprint(store),profile,lastSync);
            if(Load(store)==snapshot)return;
            var plain=JsonSerializer.SerializeToUtf8Bytes(snapshot);
            try { ProfileStore.AtomicWrite(PathFor(store),ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser)); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        } catch { /* Display cache cannot interrupt synchronization. */ }
    }
    internal static void Clear(ProfileStore store) { try { File.Delete(PathFor(store)); } catch { } }
    internal static void Log(ProfileStore store,string stage,Exception? error=null)
    {
        try {
            var path=Path.Combine(store.Root,"oauth-tokens","sync-diagnostics.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if(File.Exists(path)&&new FileInfo(path).Length>256*1024)File.Delete(path);
            // No exception body, URL, token, profile name, or account identity in logs.
            string result=error is HttpRequestException http? $"HTTP {(int?)http.StatusCode}: {error.GetType().Name}":error?.GetType().Name??"deferred";
            File.AppendAllText(path,$"{DateTimeOffset.UtcNow:O} {stage}: {result}{Environment.NewLine}");
        } catch { }
    }
}
