// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ZPassage;

// No web server, no embedded browser and no credentials on a command line.
internal sealed class GoogleReauthorizationRequiredException : Exception { }

internal static class GoogleOAuth
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
    internal static string RandomValue() => Base64Url(RandomNumberGenerator.GetBytes(32));
    internal static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    internal static Uri AuthorizationUri(GoogleDesktopClient client, string redirect, string state, string verifier)
    {
        var fields = new Dictionary<string, string> { ["client_id"] = client.ClientId, ["redirect_uri"] = redirect, ["response_type"] = "code", ["scope"] = GoogleDesktopClient.Scope + " openid", ["state"] = state, ["code_challenge"] = Challenge(verifier), ["code_challenge_method"] = "S256", ["access_type"] = "offline", ["prompt"] = "consent select_account" };
        return new Uri(GoogleDesktopClient.AuthorizeEndpoint + "?" + string.Join("&", fields.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value))));
    }
    // Strict path, single occurrence per query field, matching state. No reflected content.
    internal static (bool Matched, string? Code) ParseCallback(string target, string state)
    {
        int q = target.IndexOf('?');
        if (q < 0 || target[..q] != "/oauth2callback" || target.Length > 8192) return (false, null);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in target[(q+1)..].Split('&')) {
            int eq = part.IndexOf('='); if (eq < 1) return (false, null);
            string key = WebUtility.UrlDecode(part[..eq]), value = WebUtility.UrlDecode(part[(eq+1)..]);
            if (!fields.TryAdd(key, value)) return (false, null);
        }
        if (!fields.TryGetValue("state", out string? returned) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(returned), Encoding.UTF8.GetBytes(state))) return (false, null);
        if (fields.ContainsKey("error")) return (true, null);
        return fields.TryGetValue("code", out var code) && code.Length is > 0 and <= 4096 && !code.Any(char.IsControl) ? (true, code) : (true, null);
    }
    internal static async Task SignInAsync(ProfileStore store, GoogleDesktopClient client, CancellationToken cancellation, string? language = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        var ct = deadline.Token;
        string state = RandomValue(), verifier = RandomValue();
        // Bind first: OS chooses the port, with no port reservation race or wildcard listener.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Server.ExclusiveAddressUse = true;
        listener.Start();
        string redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/oauth2callback";
        try {
            Process.Start(new ProcessStartInfo(AuthorizationUri(client, redirect, state, verifier).AbsoluteUri) { UseShellExecute = true });
            while (true) {
                using var socket = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                using var shortDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct); shortDeadline.CancelAfter(TimeSpan.FromSeconds(5));
                using var stream = socket.GetStream();
                (bool Matched, string? Code) result;
                try {
                    string header = await ReadHeadersAsync(stream, shortDeadline.Token).ConfigureAwait(false);
                    var line = header.Split("\r\n", StringSplitOptions.None)[0].Split(' ');
                    result = line.Length == 3 && line[0] == "GET" ? ParseCallback(line[1], state) : (false, null);
                } catch (IOException) { continue; }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && shortDeadline.IsCancellationRequested) { continue; }
                if (!result.Matched) {
                    await TryWritePageAsync(stream, false, false, language).ConfigureAwait(false);
                    continue;
                }
                // A matching authorization code alone is not a successful sign-in.
                // Keep the callback open until exchange and durable DPAPI save complete.
                try {
                    string code = result.Code ?? throw new OperationCanceledException("Google authorization declined.");
                    ct.ThrowIfCancellationRequested();
                    var token = await ExchangeAsync(client, new Dictionary<string,string> { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirect, ["code_verifier"] = verifier }, ct).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(token.RefreshToken)) throw new InvalidDataException("Google did not return a refresh token.");
                    ct.ThrowIfCancellationRequested();
                    GoogleTokenStore.Save(store, client, token.RefreshToken);
                    TryRememberIdentity(store, token.IdToken);
                } catch {
                    await TryWritePageAsync(stream, false, true, language).ConfigureAwait(false);
                    throw;
                }
                // Browser closure/network write failure must not undo a saved authorization.
                await TryWritePageAsync(stream, true, true, language).ConfigureAwait(false);
                return;
            }
        } finally { listener.Stop(); }
    }
    private static async Task TryWritePageAsync(NetworkStream stream, bool success, bool matched, string? language)
    {
        try {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            byte[] response = GoogleOAuthPage.Response(success, matched, language);
            await stream.WriteAsync(response, deadline.Token).ConfigureAwait(false);
        } catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }
    private static async Task<string> ReadHeadersAsync(NetworkStream stream, CancellationToken ct)
    {
        var bytes = new byte[16384]; int pos = 0;
        while (pos < bytes.Length) {
            if (await stream.ReadAsync(bytes.AsMemory(pos, 1), ct).ConfigureAwait(false) == 0) throw new IOException();
            pos++;
            if (pos >= 4 && bytes[pos-4] == 13 && bytes[pos-3] == 10 && bytes[pos-2] == 13 && bytes[pos-1] == 10) return Encoding.ASCII.GetString(bytes, 0, pos);
        }
        throw new IOException("OAuth callback headers too large.");
    }
    internal sealed record Token(string AccessToken, string? RefreshToken, string? IdToken);
    internal static Token ParseToken(ReadOnlyMemory<byte> body)
    {
        using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 8 });
        var root = doc.RootElement;
        string? Read(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        string? access = Read("access_token"), refresh = Read("refresh_token"), scope = Read("scope");
        var scopes = scope?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string? idToken = Read("id_token");
        if (!string.Equals(Read("token_type"), "Bearer", StringComparison.OrdinalIgnoreCase) || !ValidToken(access) ||
            (refresh is not null && !ValidToken(refresh)) || (idToken is not null && !ValidToken(idToken)) ||
            (scopes is not null && (!scopes.Contains(GoogleDesktopClient.Scope) || scopes.Distinct().Count() != scopes.Length ||
                scopes.Any(s => s != GoogleDesktopClient.Scope && s != "openid"))))
            throw new InvalidDataException("Unexpected Google token response.");
        return new Token(access!, refresh, idToken);
    }
    internal static bool ValidToken(string? token) => token is { Length: > 0 and <= 16384 } && token.All(c => c > 32 && c < 127);
    private static async Task<Token> ExchangeAsync(GoogleDesktopClient client, Dictionary<string,string> fields, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(30)); ct = deadline.Token;
        fields["client_id"] = client.ClientId; fields["client_secret"] = client.ClientSecret;
        using var request = new HttpRequestMessage(HttpMethod.Post, GoogleDesktopClient.TokenEndpoint) { Content = new FormUrlEncodedContent(fields) };
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var data = new MemoryStream(); byte[] buffer = new byte[4096]; int n;
        while ((n = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) != 0) {
            if (data.Length + n > 65536) throw new InvalidDataException("Google token response too large."); data.Write(buffer, 0, n);
        }
        try {
            var body=data.GetBuffer().AsMemory(0,(int)data.Length);
            if(!response.IsSuccessStatusCode){
                if(fields["grant_type"]=="refresh_token"&&response.StatusCode==HttpStatusCode.BadRequest&&IsInvalidGrant(body))throw new GoogleReauthorizationRequiredException();
                throw new HttpRequestException("Google token request failed.",null,response.StatusCode);
            }
            return ParseToken(body);
        } finally { CryptographicOperations.ZeroMemory(buffer); CryptographicOperations.ZeroMemory(data.GetBuffer()); }
    }
    internal static bool IsInvalidGrant(ReadOnlyMemory<byte> body)
    {
        try { using var doc=JsonDocument.Parse(body);return doc.RootElement.ValueKind==JsonValueKind.Object&&doc.RootElement.TryGetProperty("error",out var error)&&error.ValueKind==JsonValueKind.String&&error.GetString()=="invalid_grant"; }
        catch(JsonException){return false;}
    }
    // Refresh helper for the next Drive implementation. Never persist the access token.
    internal static async Task<Token> RefreshAsync(ProfileStore store, GoogleDesktopClient client, CancellationToken ct, string? initialIdentity)
    {
        string refresh = GoogleTokenStore.Load(store, client) ?? throw new InvalidOperationException("Google is not connected.");
        var token = await ExchangeAsync(client, new Dictionary<string,string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, ct).ConfigureAwait(false);
        if (token.RefreshToken is not null) {
            GoogleTokenStore.Save(store, client, token.RefreshToken);
            TryRememberIdentity(store, token.IdToken ?? initialIdentity);
        }
        return token;
    }
    private static void TryRememberIdentity(ProfileStore store, string? identity)
    {
        try { GooglePasswordKey.SaveInitialIdentity(store, identity); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) {
            GoogleAccountPresentation.Log(store, "password authorization", error);
        }
    }
    // Always remove the local token; return false if remote revocation cannot be confirmed.
    internal static async Task<bool> DisconnectAsync(ProfileStore store, GoogleDesktopClient client, CancellationToken ct)
    {
        bool revoked = false;
        try {
            var refresh = GoogleTokenStore.Load(store, client);
            if (refresh is null) return false;
            using var content = new FormUrlEncodedContent(new Dictionary<string,string> { ["token"] = refresh });
            using var request = new HttpRequestMessage(HttpMethod.Post, GoogleDesktopClient.RevokeEndpoint) { Content = content };
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            revoked = response.IsSuccessStatusCode;
        } catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or CryptographicException) { }
        finally { GoogleTokenStore.Delete(store); }
        return revoked;
    }
}

internal static class GoogleTokenStore
{
    private static string PathFor(ProfileStore store) => Path.Combine(store.Root, "oauth-tokens", "refresh.bin");
    private static byte[] Entropy(GoogleDesktopClient client) => SHA256.HashData(Encoding.UTF8.GetBytes("Z-Passage.GoogleOAuth.v1:" + client.ClientId));
    // Only in-memory fingerprint of encrypted authorization bytes. A bound
    // Drive session must stop after disconnect, reauthorization or token rotation.
    internal static string Fingerprint(ProfileStore store)
    {
        using var file=File.OpenRead(PathFor(store));
        if(file.Length is <=0 or >65536)throw new InvalidDataException("Invalid saved Google authorization.");
        return Convert.ToHexString(SHA256.HashData(file));
    }
    internal static bool Exists(ProfileStore store) => File.Exists(PathFor(store));
    internal static void Save(ProfileStore store, GoogleDesktopClient client, string refresh)
    {
        if (!GoogleOAuth.ValidToken(refresh)) throw new InvalidDataException("Invalid Google refresh token.");
        byte[] plain = Encoding.UTF8.GetBytes(refresh);
        try { ProfileStore.AtomicWrite(PathFor(store), ProtectedData.Protect(plain, Entropy(client), DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    internal static string? Load(ProfileStore store, GoogleDesktopClient client)
    {
        if (!Exists(store)) return null;
        using var file = File.OpenRead(PathFor(store));
        if (file.Length is <= 0 or > 65536) throw new InvalidDataException("Invalid saved Google authorization.");
        byte[] bytes = new byte[(int)file.Length]; file.ReadExactly(bytes);
        byte[] plain = ProtectedData.Unprotect(bytes, Entropy(client), DataProtectionScope.CurrentUser);
        try { string token = Encoding.UTF8.GetString(plain); return GoogleOAuth.ValidToken(token) ? token : throw new InvalidDataException("Invalid saved Google authorization."); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    internal static void Delete(ProfileStore store)
    {
        if (Exists(store)) File.Delete(PathFor(store));
        GooglePasswordKey.Clear(store);
        GoogleDriveTransport.ClearVerifiedCommitCache();
    }
}
