// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ZPassage;

internal sealed partial class GoogleDriveTransport
{
    internal string? PasswordIdentity { get; private init; }
    private const string PasswordPrefix = "z-passage-password-v1-";
    private const string PasswordMime = "application/octet-stream";
    private const string PasswordFields = Fields + ",createdTime";
    internal sealed record PasswordVersion(string Slot, RemoteFile File, DateTimeOffset Created);

    private static string PasswordName(string slot, string id) => PasswordPrefix + slot + "-" + id;
    private static PasswordVersion ParsePasswordVersion(JsonElement element)
    {
        string name = GetString(element, "name"), id = GetString(element, "id");
        if (name.Length < PasswordPrefix.Length + 65 || !name.StartsWith(PasswordPrefix, StringComparison.Ordinal))
            throw new InvalidDataException("Invalid encrypted password filename.");
        string slot = name.Substring(PasswordPrefix.Length, 64);
        if (!IsHash(slot) || !DateTimeOffset.TryParse(GetString(element, "createdTime"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var created))
            throw new InvalidDataException("Invalid encrypted password metadata.");
        return new(slot, ParseFile(element, PasswordName(slot, id), PasswordMime, GooglePasswordSync.MaxRecordBytes), created);
    }

    internal async Task<Dictionary<string, List<PasswordVersion>>> ReadPasswordVersionsAsync(CancellationToken ct)
    {
        var groups = new Dictionary<string, List<PasswordVersion>>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pages = new HashSet<string>(StringComparer.Ordinal);
        var query = Uri.EscapeDataString($"trashed = false and name contains '{PasswordPrefix}'");
        string? page = null;
        for (int i = 0; i < 128; i++) {
            string list = Api + "files?spaces=appDataFolder&pageSize=250&q=" + query + "&fields=" +
                Uri.EscapeDataString("nextPageToken,incompleteSearch,files(" + PasswordFields + ")") +
                (page is null ? "" : "&pageToken=" + Uri.EscapeDataString(page));
            using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Get, list, null, 1024 * 1024, ct).ConfigureAwait(false));
            var root = doc.RootElement;
            if (root.TryGetProperty("incompleteSearch", out var incomplete) && incomplete.ValueKind == JsonValueKind.True)
                throw new InvalidDataException("Incomplete encrypted password listing.");
            foreach (var item in root.GetProperty("files").EnumerateArray()) {
                var version = ParsePasswordVersion(item);
                if (!seen.Add(version.File.Id) || seen.Count > 30000) throw new InvalidDataException("Invalid encrypted password listing.");
                if (!groups.TryGetValue(version.Slot, out var versions)) groups.Add(version.Slot, versions = new());
                versions.Add(version);
            }
            if (!root.TryGetProperty("nextPageToken", out var next)) {
                foreach (var versions in groups.Values) versions.Sort((a, b) => {
                    int time = b.Created.CompareTo(a.Created);
                    return time != 0 ? time : string.CompareOrdinal(b.File.Id, a.File.Id);
                });
                return groups;
            }
            page = next.GetString();
            if (string.IsNullOrEmpty(page) || page.Length > 8192 || !pages.Add(page)) throw new InvalidDataException("Invalid password pagination.");
        }
        throw new InvalidDataException("Encrypted password listing exceeds limit.");
    }

    internal Task<byte[]> DownloadPasswordAsync(PasswordVersion version, CancellationToken ct) =>
        DownloadAsync(version.File, GooglePasswordSync.MaxRecordBytes, ct);

    internal async Task<PasswordVersion> CreatePasswordAsync(string slot, string id, byte[] bytes, CancellationToken ct)
    {
        if (!IsHash(slot) || !GoogleConfigCommit.ValidId(id) || bytes.Length > GooglePasswordSync.MaxRecordBytes)
            throw new InvalidDataException("Invalid encrypted password upload.");
        string hash = Hash(bytes), name = PasswordName(slot, id);
        var metadata = new { id, name, mimeType = PasswordMime, parents = new[] { "appDataFolder" }, appProperties = new { sha256 = hash } };
        using var multipart = new MultipartContent("related");
        multipart.Add(new StringContent(JsonSerializer.Serialize(metadata), Encoding.UTF8, "application/json"));
        var body = new ByteArrayContent(bytes);
        body.Headers.ContentType = new MediaTypeHeaderValue(PasswordMime);
        multipart.Add(body);
        using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Post, Upload + "files?uploadType=multipart&fields=" +
            Uri.EscapeDataString(PasswordFields), multipart, 65536, ct).ConfigureAwait(false));
        var created = ParsePasswordVersion(doc.RootElement);
        if (created.Slot != slot || created.File.Id != id || created.File.Hash != hash || created.File.Size != bytes.Length ||
            !(await DownloadPasswordAsync(created, ct).ConfigureAwait(false)).SequenceEqual(bytes))
            throw new InvalidDataException("Encrypted password upload could not be verified.");
        return created;
    }

    internal async Task DeleteOldPasswordsAsync(PasswordVersion latest, IEnumerable<PasswordVersion> older, CancellationToken ct)
    {
        foreach (var version in older) {
            // Only delete immutable lower-ranked objects with the same identity.
            if (version.Slot != latest.Slot || version.Created > latest.Created ||
                (version.Created == latest.Created && string.CompareOrdinal(version.File.Id, latest.File.Id) >= 0))
                throw new InvalidDataException("Invalid encrypted password retention order.");
            try { await SendAsync(HttpMethod.Delete, Api + "files/" + version.File.Id, null, 1024, ct).ConfigureAwait(false); }
            catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound) { }
        }
    }
}
