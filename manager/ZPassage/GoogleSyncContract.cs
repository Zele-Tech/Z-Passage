// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ZPassage;

// Desktop client configuration; OAuth implemented separately in GoogleOAuth.cs.
// Credentials downloaded from Google Cloud Console are local build/test configuration.
internal sealed class GoogleDesktopClient
{
    internal const string Scope = "https://www.googleapis.com/auth/drive.appdata";
    internal const string AuthorizeEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    internal const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    internal const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";
    internal const string DriveEndpoint = "https://www.googleapis.com/drive/v3/";
    internal const string LocalFileName = "google-oauth.local.json";
    internal string ClientId { get; }
    internal string ClientSecret { get; }
    private GoogleDesktopClient(string clientId, string clientSecret) { ClientId = clientId; ClientSecret = clientSecret; }
    internal static GoogleDesktopClient? Load(ProfileStore store)
    {
        string path = Path.Combine(store.Root, LocalFileName);
        // Keep existing test authorizations bound to their original local client.
        // Fresh installations may use a distributor-supplied desktop client.
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, LocalFileName);
        if (!File.Exists(path)) return null; // Local/offline use remains available.
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > 65536) throw new InvalidDataException("Invalid Google desktop client configuration.");
        var bytes = new byte[(int)file.Length]; file.ReadExactly(bytes);
        try { return Parse(bytes); }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }
    // First-time setup: import only a validated Desktop client, never a token or a Web client.
    // Caller serializes account operations using GoogleOperationLease.
    internal static GoogleDesktopClient ImportLocal(ProfileStore store,string source)
    {
        if(GoogleTokenStore.Exists(store)) throw new InvalidOperationException("Disconnect before configuring Google OAuth.");
        using var file=File.OpenRead(source);
        if(file.Length is <= 0 or > 65536) throw new InvalidDataException("Invalid Google desktop client configuration.");
        var bytes=new byte[(int)file.Length];
        try {
            file.ReadExactly(bytes);
            var client=Parse(bytes);
            ProfileStore.AtomicWrite(Path.Combine(store.Root,LocalFileName),bytes);
            return client;
        } finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }
    internal static GoogleDesktopClient Parse(ReadOnlyMemory<byte> json)
    {
        if (json.Length is <= 0 or > 65536) throw new InvalidDataException("Invalid Google desktop client configuration.");
        try {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("web", out _) || !root.TryGetProperty("installed", out var installed) || installed.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Use a Google OAuth Desktop app client, not a Web application or service account.");
            string id = ReadString(installed, "client_id");
            string secret = ReadString(installed, "client_secret");
            if (!Regex.IsMatch(id, @"\A[0-9]+-[A-Za-z0-9_-]+\.apps\.googleusercontent\.com\z") || id.Length > 512 || secret.Length > 512 || secret.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
                throw new InvalidDataException("Invalid Google desktop client credentials.");
            // Never trust endpoint URLs from input; use the fixed Google endpoints above.
            return new GoogleDesktopClient(id, secret);
        } catch (JsonException) { throw new InvalidDataException("Invalid Google desktop client configuration."); }
    }
    private static string ReadString(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
        ? value.GetString()! : throw new InvalidDataException("Missing Google desktop client configuration field.");
}

// Deliberate allow-list. This is not the local Configuration or PlcProfile serialized directly.
// Never add credentials, Google tokens, machine/window state, screenshots, logs or file paths.
// Explicitly opted-in previews use the separate CloudPreview contract.
internal sealed record CloudPlcProfile
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string Name { get; init; } = "";
    [JsonRequired] public string Ip { get; init; } = "";
    [JsonRequired] public int Port { get; init; }
    internal PlcProfile AsLocalWithoutPassword() => new() { Id = Id, Name = Name, Ip = Ip, Port = Port };
}
internal sealed record CloudConfiguration
{
    [JsonRequired] public int Schema { get; init; } = 1;
    [JsonRequired] public string Language { get; init; } = "system";
    [JsonRequired] public string Theme { get; init; } = "system";
    [JsonRequired] public bool AutoReconnect { get; init; }
    [JsonRequired] public int RetrySeconds { get; init; }
    [JsonRequired] public int RetryLimit { get; init; }
    // Retain the historical wire field and exact serialized order for existing commit hashes.
    // Never use it to launch an HMI or populate local settings; new commits leave it null.
    [JsonRequired, JsonPropertyName("default_plc")] public string? LegacyDefaultPlc { get; init; }
    [JsonRequired] public List<CloudPlcProfile> Profiles { get; init; } = new();
    // Schema 1 is accepted for migration only; new merge results use schema 2.
    public List<string> DeletedIds { get; init; } = new();
    internal const int MaxDeletedIds = 50000;
    internal const int MaxBytes = 8 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16
    };
    internal static CloudConfiguration FromLocal(Configuration local)
    {
        local.Validate();
        return new CloudConfiguration {
            Language = local.Language, Theme = local.Theme, AutoReconnect = local.AutoReconnect,
            RetrySeconds = local.RetrySeconds, RetryLimit = local.RetryLimit,
            Profiles = local.Profiles.Select(p => new CloudPlcProfile { Id = p.Id, Name = p.Name, Ip = p.Ip, Port = p.Port }).ToList()
        };
    }
    internal void Validate()
    {
        if (Schema is not (1 or 2) || DeletedIds is null || DeletedIds.Count > MaxDeletedIds ||
            (Schema == 1 && DeletedIds.Count != 0) || DeletedIds.Any(id => id is null || !Regex.IsMatch(id, @"\A[a-f0-9]{32}\z")) ||
            DeletedIds.Distinct(StringComparer.Ordinal).Count() != DeletedIds.Count || Profiles is null || Profiles.Count > 10000 || Profiles.Any(p => p is null)) throw new InvalidDataException("Invalid cloud configuration.");
        if (!string.IsNullOrEmpty(LegacyDefaultPlc) && !Profiles.Any(p => p.Id == LegacyDefaultPlc))
            throw new InvalidDataException("Invalid historical default reference.");
        var deleted = DeletedIds.ToHashSet(StringComparer.Ordinal);
        if (Profiles.Any(p => deleted.Contains(p.Id))) throw new InvalidDataException("Deleted PLC ID also present in cloud profiles.");
        new Configuration { Language = Language, Theme = Theme, AutoReconnect = AutoReconnect, RetrySeconds = RetrySeconds, RetryLimit = RetryLimit,
            Profiles = Profiles.Select(p => p.AsLocalWithoutPassword()).ToList() }.Validate();
    }
    internal byte[] Serialize()
    {
        Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, Json);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Cloud configuration too large.");
        return bytes;
    }
    internal static CloudConfiguration Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid cloud configuration size.");
        try {
            var cloud = JsonSerializer.Deserialize<CloudConfiguration>(bytes, Json) ?? throw new InvalidDataException("Invalid cloud configuration.");
            cloud.Validate();
            // Missing deletion history in schema 2 must not be interpreted as an empty set.
            if (cloud.Schema == 2) {
                using var doc = JsonDocument.Parse(bytes.ToArray());
                if (!doc.RootElement.TryGetProperty("deleted_ids", out _)) throw new InvalidDataException("Missing deletion history.");
            }
            return cloud;
        } catch (JsonException) { throw new InvalidDataException("Invalid cloud configuration schema."); }
    }
}
