// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZPassage;

internal static class PasswordSyncTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }

    internal static async Task RunAsync(string root)
    {
        using var handler = new TestDrive();
        using var client = new HttpClient(handler);
        var drive = new GoogleDriveTransport(client, _ => Task.FromResult("fake-access-token"));
        var key = RandomNumberGenerator.GetBytes(32);
        var account = GoogleSyncState.AccountKey("test-client", "test-account");
        var source = new ProfileStore(Path.Combine(root, "password-sync-a"));
        var target = new ProfileStore(Path.Combine(root, "password-sync-b"));
        const string testPassword = "PLC-test-secret-čž";
        var profile = new PlcProfile { Name = "Fixture", Ip = "192.0.2.1", ProtectedPassword = ProfileStore.Protect(testPassword) };
        source.Update(c => c with { Profiles = [profile] });
        target.Update(c => c with { Profiles = [profile with { ProtectedPassword = null }] });
        Task<bool> Sync(ProfileStore store, string binding) =>
            GooglePasswordSync.RunAsync(store, drive, binding, default, _ => Task.FromResult(key.ToArray()));
        Check(!await Sync(source, account) && handler.Requests == 0, "password sync needs account consent");
        GooglePasswordSync.Allow(source, account);
        GooglePasswordSync.Allow(target, account);
        Check(!await Sync(source, "different-account") && handler.Requests == 0, "password sync requires the consented account");
        await Sync(source, account);
        Check(handler.Files.Count == 1 && !Encoding.UTF8.GetString(handler.Files.Values.Single().Body).Contains(testPassword),
            "only ciphertext is uploaded to Drive");
        Check(await Sync(target, account), "second installation automatically receives saved PLC password");
        var local = target.ReadForSync().Profiles.Single();
        var restored = ProtectedData.Unprotect(local.ProtectedPassword!, null, DataProtectionScope.CurrentUser);
        try { Check(Encoding.UTF8.GetString(restored) == testPassword, "synced password is useable and reprotected by local DPAPI"); }
        finally { CryptographicOperations.ZeroMemory(restored); }
        Check(!await Sync(target, account) && handler.Files.Count == 1, "unchanged data does not upload a new password version");

        var (metadata, bytes) = handler.Files.Values.Single();
        var id = metadata.GetProperty("id").GetString()!;
        try {
            _ = GooglePasswordSync.Decrypt(key, account, GooglePasswordSync.Slot(profile with { Port = 5901 }), id, bytes);
            throw new Exception("password moved to another endpoint");
        } catch (CryptographicException) { Console.WriteLine("PASS: cloud password cannot move to another endpoint"); }
        var corrupted = bytes.ToArray();
        corrupted[^1] ^= 1;
        try {
            _ = GooglePasswordSync.Decrypt(key, account, GooglePasswordSync.Slot(profile), id, corrupted);
            throw new Exception("modified password accepted");
        } catch (CryptographicException) { Console.WriteLine("PASS: ciphertext tampering rejected"); }
        Check(!source.ApplySyncedPassword(profile with { Port = 5901 }, null),
            "an endpoint changed after review cannot receive a synced password");

        source.Update(c => c with { Profiles = [profile with { ProtectedPassword = null }] });
        await Sync(source, account);
        Check(await Sync(target, account) && target.ReadForSync().Profiles.Single().ProtectedPassword is null &&
            handler.Files.Count == 1, "explicit clear propagates and removes the obsolete encrypted version");
        CryptographicOperations.ZeroMemory(key);
    }

    private sealed class TestDrive : HttpMessageHandler
    {
        internal readonly Dictionary<string, (JsonElement Metadata, byte[] Body)> Files = new();
        internal int Requests { get; private set; }
        private int nextId;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            var uri = request.RequestUri!;
            if (uri.Host != "www.googleapis.com" || request.Headers.Authorization?.Parameter != "fake-access-token")
                throw new InvalidOperationException("Unexpected test Drive request.");
            if (uri.AbsolutePath.EndsWith("/generateIds")) return Json(new { ids = new[] { $"password-fixture-{++nextId}" } });
            if (request.Method == HttpMethod.Post && request.Content is MultipartContent upload) {
                var parts = upload.ToArray();
                using var settings = JsonDocument.Parse(await parts[0].ReadAsByteArrayAsync(ct));
                var entry = settings.RootElement;
                var id = entry.GetProperty("id").GetString()!;
                var bytes = await parts[1].ReadAsByteArrayAsync(ct);
                Check(entry.GetProperty("parents")[0].GetString() == "appDataFolder", "password file uses private Drive app data");
                var metadata = JsonSerializer.SerializeToElement(new {
                    id, name = entry.GetProperty("name"), mimeType = entry.GetProperty("mimeType"),
                    appProperties = entry.GetProperty("appProperties"), version = "1", size = bytes.Length.ToString(),
                    createdTime = DateTimeOffset.UnixEpoch.AddSeconds(nextId).ToString("O")
                });
                Files.Add(id, (metadata, bytes));
                return Json(metadata);
            }
            if (uri.AbsolutePath == "/drive/v3/files") {
                Check(uri.Query.Contains("spaces=appDataFolder") && uri.Query.Contains("z-passage-password-v1-"),
                    "password list restricted to its app data namespace");
                return Json(new { files = Files.Values.Select(file => file.Metadata) });
            }
            var fileId = uri.Segments[^1];
            if (request.Method == HttpMethod.Delete)
                return new(Files.Remove(fileId) ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Files[fileId].Body) };
        }

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK) { Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(value)) };
    }
}
