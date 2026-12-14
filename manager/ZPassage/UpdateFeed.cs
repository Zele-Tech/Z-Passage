// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace ZPassage;
internal static class UpdateFeed
{
    internal static readonly Uri Origin = new("https://z-passage.zele-tech.com/");
    private static string KeyPath => Path.Combine(AppContext.BaseDirectory, "Assets", "update-public.pem");
    internal static bool Configured => File.Exists(KeyPath);
    internal static async Task<UpdateAsset?> CheckAsync(Version installed, CancellationToken ct)
    {
        if (!Configured) throw new InvalidOperationException("Update trust key unavailable.");
        if (new FileInfo(KeyPath).Length > 16384) throw new InvalidDataException("Invalid update key.");
        using var key = RSA.Create();
        key.ImportFromPem(await File.ReadAllTextAsync(KeyPath, ct));
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        byte[] manifest, signature;
        try
        {
            var content = await ReadAsync(client, new Uri(Origin, "updates/stable.bundle.json"), 384 * 1024, timeout.Token);
            using var bundle = JsonDocument.Parse(content);
            manifest = bundle.RootElement.GetProperty("manifest").GetBytesFromBase64();
            signature = bundle.RootElement.GetProperty("signature").GetBytesFromBase64();
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            manifest = await ReadAsync(client, new Uri(Origin, "updates/stable.json"), 256 * 1024, timeout.Token);
            signature = await ReadAsync(client, new Uri(Origin, "updates/stable.sig"), 1024, timeout.Token);
        }
        return UpdateRelease.Verify(manifest, signature, key, installed, RuntimeInformation.ProcessArchitecture, Origin);
    }
    private static async Task<byte[]> ReadAsync(HttpClient client, Uri uri, int limit, CancellationToken ct)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Update response too large.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[8192];
        for (int n; (n = await stream.ReadAsync(chunk.AsMemory(), ct)) > 0;)
        {
            if (buffer.Length + n > limit) throw new InvalidDataException("Update response too large.");
            buffer.Write(chunk, 0, n);
        }
        return buffer.ToArray();
    }
    internal static bool AutoEnabled(ProfileStore store) => !File.Exists(Path.Combine(store.Root, "updates-disabled"));
    internal static void SaveAuto(ProfileStore store, bool enabled)
    {
        var path = Path.Combine(store.Root, "updates-disabled");
        if (!enabled)
        {
            ProfileStore.AtomicWrite(path, new byte[] { 1 });
            return;
        }

        try { File.Delete(path); }
        catch (DirectoryNotFoundException) { /* The default is already enabled on a fresh profile. */ }
    }
    internal static bool AutoDownloadEnabled(ProfileStore store) => !File.Exists(Path.Combine(store.Root, "update-download-disabled"));
    internal static bool AutoInstallEnabled(ProfileStore store) => File.Exists(Path.Combine(store.Root, "update-auto-install-enabled"));
    internal static void SaveDownloadOptions(ProfileStore store, bool download, bool install)
    {
        SetMarker(store, "update-download-disabled", !download);
        SetMarker(store, "update-auto-install-enabled", download && install);
    }
    private static void SetMarker(ProfileStore store, string name, bool enabled)
    {
        var path = Path.Combine(store.Root, name);
        if (enabled) ProfileStore.AtomicWrite(path, new byte[] { 1 });
        else File.Delete(path);
    }
    private static string CancelMarker(UpdateAsset asset) => "update-cancelled-" + asset.Version.ToString(3) + "-" + asset.Sha256.ToLowerInvariant();
    internal static bool DownloadCancelled(ProfileStore store, UpdateAsset asset) => File.Exists(Path.Combine(store.Root, CancelMarker(asset)));
    internal static void SaveDownloadCancelled(ProfileStore store, UpdateAsset asset, bool cancelled) => SetMarker(store, CancelMarker(asset), cancelled);
    internal static bool AutoInstallAttempted(ProfileStore store, UpdateAsset asset)
        => File.Exists(Path.Combine(store.Root, "update-launch-" + asset.Version.ToString(3) + "-" + asset.Sha256.ToLowerInvariant()));
    internal static void MarkAutoInstallAttempt(ProfileStore store, UpdateAsset asset)
        => ProfileStore.AtomicWrite(Path.Combine(store.Root, "update-launch-" + asset.Version.ToString(3) + "-" + asset.Sha256.ToLowerInvariant()), new byte[] { 1 });
}
