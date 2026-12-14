// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace ZPassage;

internal static class GooglePasswordKey
{
    private static readonly Uri Service = new("https://z-passage-keys.zele-tech.com/v1/key");
    private static readonly HttpClient Network = new(new HttpClientHandler {
        AllowAutoRedirect = false, UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(12) };

    private static string FileFor(ProfileStore store, string name) => Path.Combine(store.Root, "oauth-tokens", name);
    private static byte[] Entropy(string binding) => Encoding.UTF8.GetBytes("Z-Passage.PasswordSync.v1\n" + binding);

    // Some OpenID providers omit an ID token on refresh. Keep the initial Google
    // assertion only as a short-lived fallback, bound to the refresh credential.
    internal static void SaveInitialIdentity(ProfileStore store, string? token)
    {
        File.Delete(FileFor(store, "password-identity.bin"));
        if (token is null) return;
        byte[] bytes = Encoding.ASCII.GetBytes(token);
        try { Save(store, "password-identity.bin", GoogleTokenStore.Fingerprint(store), bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static string? ReadInitialIdentity(ProfileStore store)
    {
        byte[]? bytes = Read(store, "password-identity.bin", GoogleTokenStore.Fingerprint(store), 16384);
        if (bytes is null) return null;
        try { return Encoding.ASCII.GetString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static async Task<byte[]> ReadOrFetchAsync(ProfileStore store, GoogleDriveTransport drive, string account, CancellationToken ct)
    {
        var cached = Read(store, "password-key.bin", account, 32);
        if (cached is { Length: 32 }) return cached;
        if (!GoogleOAuth.ValidToken(drive.PasswordIdentity)) throw new GooglePasswordIdentityRequiredException();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        using var request = new HttpRequestMessage(HttpMethod.Post, Service);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", drive.PasswordIdentity);
        using var response = await Network.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new GooglePasswordIdentityRequiredException();
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "application/octet-stream")
            throw new InvalidDataException("Password key service unavailable.");
        using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        var key = new byte[32];
        try {
            await stream.ReadExactlyAsync(key, deadline.Token).ConfigureAwait(false);
            if (await stream.ReadAsync(new byte[1], deadline.Token).ConfigureAwait(false) != 0)
                throw new InvalidDataException("Invalid password key response.");
            drive.EnsureCurrentAuthorization();
            Save(store, "password-key.bin", account, key);
            File.Delete(FileFor(store, "password-identity.bin"));
            return key;
        } catch {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
    }

    private static byte[]? Read(ProfileStore store, string name, string binding, int limit)
    {
        try {
            using var file = File.OpenRead(FileFor(store, name));
            if (file.Length is <= 0 or > 65536) return null;
            byte[] protectedBytes = new byte[(int)file.Length];
            file.ReadExactly(protectedBytes);
            byte[] result = ProtectedData.Unprotect(protectedBytes, Entropy(binding), DataProtectionScope.CurrentUser);
            if (result.Length > 0 && result.Length <= limit) return result;
            CryptographicOperations.ZeroMemory(result);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) { }
        return null;
    }

    private static void Save(ProfileStore store, string name, string binding, byte[] bytes) =>
        ProfileStore.AtomicWrite(FileFor(store, name), ProtectedData.Protect(bytes, Entropy(binding), DataProtectionScope.CurrentUser));

    internal static void Clear(ProfileStore store)
    {
        File.Delete(FileFor(store, "password-key.bin"));
        File.Delete(FileFor(store, "password-identity.bin"));
        File.Delete(FileFor(store, "password-sync-v1.json"));
    }
}

internal sealed class GooglePasswordIdentityRequiredException : Exception { }
