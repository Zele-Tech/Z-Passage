// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZPassage;

// Typed transport only; no UI/background caller until consent, preview provenance and
// conflict handling are complete. No arbitrary file/path/URL uploads are exposed.
internal sealed partial class GoogleDriveTransport
{
    private const string Api = "https://www.googleapis.com/drive/v3/";
    private const string Upload = "https://www.googleapis.com/upload/drive/v3/";
    private const string ConfigName = "z-passage-config-v1.json";
    private const int MultipartLimit = 5 * 1024 * 1024;
    private const string Fields = "id,name,mimeType,size,version,appProperties";
    private static readonly HttpClient Network = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly HttpClient http;
    private readonly Func<CancellationToken, Task<string>> accessToken;
    private readonly Action? ensureAuthorization;
    // Verified immutable config bodies are cached in memory only. Every read
    // still lists live metadata; changed version/hash/size/name invalidates
    // the corresponding body. One account/client at a time, bounded by graph limits.
    private static readonly object CommitCacheLock=new();
    private static string? cachedAccount;
    private static Dictionary<RemoteFile,byte[]> cachedCommitBodies=new();
    private string? commitCacheAccount;
    internal void EnableVerifiedCommitCache(string verifiedAccount){
        if(!IsHash(verifiedAccount))throw new InvalidDataException("Invalid cache account.");
        lock(CommitCacheLock){
            if(cachedAccount!=verifiedAccount){cachedCommitBodies=new();cachedAccount=verifiedAccount;}
            commitCacheAccount=verifiedAccount;
        }
    }
    internal static void ClearVerifiedCommitCache(){lock(CommitCacheLock){cachedAccount=null;cachedCommitBodies=new();}}
    private Dictionary<RemoteFile,byte[]> ReadCommitCache(){
        lock(CommitCacheLock)return commitCacheAccount is not null&&cachedAccount==commitCacheAccount?cachedCommitBodies:new();
    }
    private void ReplaceCommitCache(Dictionary<RemoteFile,byte[]> bodies){
        lock(CommitCacheLock){if(commitCacheAccount is not null&&cachedAccount==commitCacheAccount)cachedCommitBodies=bodies;}
    }
    // Injection exclusively for local mock contract tests.
    internal GoogleDriveTransport(HttpClient http, Func<CancellationToken, Task<string>> accessToken,Action? ensureAuthorization=null) { this.http = http; this.accessToken = accessToken; this.ensureAuthorization=ensureAuthorization; }
    internal void EnsureCurrentAuthorization()=>ensureAuthorization?.Invoke();
    // One access token for the complete future sync transaction: do not silently switch
    // accounts if another process changes the locally saved refresh token mid-operation.
    internal static async Task<(string AccountKey, GoogleDriveTransport Transport)> OpenBoundAsync(
        ProfileStore store, GoogleDesktopClient client, CancellationToken ct)
    {
        using var operation=GoogleOperationLease.Acquire(store);
        var configured=GoogleDesktopClient.Load(store);
        if(configured is null||configured.ClientId!=client.ClientId||configured.ClientSecret!=client.ClientSecret)throw new InvalidOperationException("Google client configuration changed.");
        string? initialIdentity = GooglePasswordKey.ReadInitialIdentity(store);
        var token = await GoogleOAuth.RefreshAsync(store, client, ct, initialIdentity).ConfigureAwait(false);
        string authorization=GoogleTokenStore.Fingerprint(store);
        void Ensure(){
            var current=GoogleDesktopClient.Load(store);
            if(current is null||current.ClientId!=client.ClientId||current.ClientSecret!=client.ClientSecret||GoogleTokenStore.Fingerprint(store)!=authorization)
                throw new InvalidOperationException("Google authorization changed; open a new review.");
        }
        var transport = new GoogleDriveTransport(Network, cancellation => {
            cancellation.ThrowIfCancellationRequested();Ensure();return Task.FromResult(token.AccessToken);
        },Ensure) { PasswordIdentity = token.IdToken ?? initialIdentity };
        transport.Profile=await transport.ReadAccountProfileAsync(client.ClientId, ct).ConfigureAwait(false);
        string account=transport.Profile.AccountKey;
        transport.EnableVerifiedCommitCache(account);
        return (account, transport);
    }
    // Optional presentation data only; not stored in the PLC configuration or cloud history.
    internal sealed record AccountProfile(string AccountKey,string DisplayName,string EmailAddress,Uri? PhotoUri);
    internal AccountProfile? Profile { get; private set; }
    internal async Task<string> ReadAccountKeyAsync(string clientId, CancellationToken ct) =>
        (await ReadAccountProfileAsync(clientId,ct).ConfigureAwait(false)).AccountKey;
    internal async Task<AccountProfile> ReadAccountProfileAsync(string clientId,CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Get,
            Api + "about?fields=user%28permissionId%2Cme%2CdisplayName%2CemailAddress%2CphotoLink%29", null, 16384, ct).ConfigureAwait(false));
        var user = doc.RootElement.GetProperty("user");
        if (!user.TryGetProperty("me", out var me) || me.ValueKind != JsonValueKind.True)
            throw new InvalidDataException("Drive account identity not verified.");
        string Optional(string key,int max) => user.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.String && value.GetString() is string text && text.Length<=max ? text.Trim() : "";
        Uri? photo=null;
        if(Uri.TryCreate(Optional("photoLink",4096),UriKind.Absolute,out var uri) && uri.Scheme==Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
            (uri.Host.Equals("googleusercontent.com",StringComparison.OrdinalIgnoreCase)||uri.Host.EndsWith(".googleusercontent.com",StringComparison.OrdinalIgnoreCase))) photo=uri;
        EnsureCurrentAuthorization();
        return new(GoogleSyncState.AccountKey(clientId, GetString(user,"permissionId")),Optional("displayName",512),Optional("emailAddress",512),photo);
    }
    internal sealed record RemoteFile(string Id, string Name, string Mime, long Size, string Version, string Hash, string? EndpointHash);
    internal sealed record RemoteConfiguration(RemoteFile File, CloudConfiguration Configuration);
    internal sealed record RemotePreview(RemoteFile File, CloudPreview Preview);
    private static string PreviewName(PlcProfile profile) { profile.Validate(); return "z-passage-preview-v1-" + profile.Id + ".png"; }
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static string EndpointHash(PlcProfile profile) => ProfileStore.PreviewEndpointHash(profile);
    private static bool IsHash(string? value) => value is not null && Regex.IsMatch(value, "\\A[a-f0-9]{64}\\z");
    private static bool SafeId(string? value) => value is { Length: > 0 and <= 256 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static string GetString(JsonElement value, string key) => value.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new InvalidDataException("Missing Drive metadata.");
    private static RemoteFile ParseFile(JsonElement element, string name, string mime, int max)
    {
        string id = GetString(element,"id"), actualName = GetString(element,"name"), actualMime = GetString(element,"mimeType"), version = GetString(element,"version");
        if (!SafeId(id) || actualName != name || actualMime != mime || !long.TryParse(GetString(element,"size"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long size) || size <= 0 || size > max || !long.TryParse(version, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long ver) || ver <= 0 || !element.TryGetProperty("appProperties",out var props) || props.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Unexpected Drive file metadata.");
        string hash = GetString(props,"sha256");
        string? endpoint = props.TryGetProperty("endpoint_sha256", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        if (!IsHash(hash) || (mime == "image/png" ? !IsHash(endpoint) : endpoint is not null)) throw new InvalidDataException("Invalid Drive integrity metadata.");
        return new RemoteFile(id, name, mime, size, version, hash, endpoint);
    }
    private async Task<byte[]> SendAsync(HttpMethod method, string url, HttpContent? content, int max, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(45)); ct = deadline.Token;
        using var request = new HttpRequestMessage(method, url) { Content = content };
        string token = await accessToken(ct).ConfigureAwait(false);
        if (!GoogleOAuth.ValidToken(token)) throw new InvalidDataException("Invalid Google authorization.");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Google Drive request failed.", null, response.StatusCode);
        if (response.Content.Headers.ContentLength > max) throw new InvalidDataException("Drive response too large.");
        using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var data = new MemoryStream(); byte[] buffer = new byte[8192]; int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) != 0) {
            if (data.Length + count > max) throw new InvalidDataException("Drive response too large.");
            data.Write(buffer,0,count);
        }
        return data.ToArray();
    }
    private async Task<RemoteFile?> FindAsync(string name, string mime, int max, CancellationToken ct)
    {
        string query = Uri.EscapeDataString("trashed = false and name = '" + name + "'"); // names are fixed or validated hex IDs
        string? page = null; RemoteFile? found = null;
        var seen = new HashSet<string>();
        for (int i = 0; i < 20; i++) {
            string url = Api + "files?spaces=appDataFolder&pageSize=100&q=" + query + "&fields=" + Uri.EscapeDataString("nextPageToken,incompleteSearch,files("+Fields+")") + (page is null ? "" : "&pageToken="+Uri.EscapeDataString(page));
            using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Get,url,null,1024*1024,ct).ConfigureAwait(false));
            var root = doc.RootElement;
            if (root.TryGetProperty("incompleteSearch",out var incomplete) && incomplete.ValueKind == JsonValueKind.True) throw new InvalidDataException("Incomplete Drive search.");
            foreach (var f in root.GetProperty("files").EnumerateArray()) {
                if (found is not null) throw new InvalidDataException("Duplicate cloud objects; resolve conflict before writing.");
                found = ParseFile(f,name,mime,max);
            }
            if (!root.TryGetProperty("nextPageToken",out var next)) return found;
            page = next.GetString();
            if (string.IsNullOrEmpty(page) || page.Length > 8192 || !seen.Add(page)) throw new InvalidDataException("Invalid Drive pagination.");
        }
        throw new InvalidDataException("Drive search exceeds limit.");
    }
    private async Task<byte[]> DownloadAsync(RemoteFile file, int max, CancellationToken ct)
    {
        byte[] bytes = await SendAsync(HttpMethod.Get,Api+"files/"+file.Id+"?alt=media",null,max,ct).ConfigureAwait(false);
        if (bytes.LongLength != file.Size || Hash(bytes) != file.Hash) throw new InvalidDataException("Drive content changed or failed integrity check.");
        return bytes;
    }
    internal async Task<RemoteConfiguration?> ReadConfigurationAsync(CancellationToken ct)
    {
        var file = await FindAsync(ConfigName,"application/json",CloudConfiguration.MaxBytes,ct).ConfigureAwait(false);
        if (file is null) return null;
        return new RemoteConfiguration(file,CloudConfiguration.Parse(await DownloadAsync(file,CloudConfiguration.MaxBytes,ct).ConfigureAwait(false)));
    }
    internal async Task<RemotePreview?> ReadPreviewAsync(PlcProfile profile, bool consent, CancellationToken ct)
    {
        if (!consent) return null;
        var file = await FindAsync(PreviewName(profile),"image/png",CloudPreview.MaxBytes,ct).ConfigureAwait(false);
        if (file is null || file.EndpointHash != EndpointHash(profile)) return null;
        var preview = new CloudPreview(profile.Id,ProfileStore.CredentialEndpoint(profile),await DownloadAsync(file,CloudPreview.MaxBytes,ct).ConfigureAwait(false));
        preview.ValidateFor(profile); return new RemotePreview(file,preview);
    }
    // Generate ID before persisting a local intent. Same ID may be retried after
    // a timeout; Google returns 409 if the earlier create succeeded.
    internal async Task<string> AllocateCommitIdAsync(bool consent, CancellationToken ct)
    {
        if (!consent) throw new InvalidOperationException("Profile sync consent required.");
        using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Get, Api+"files/generateIds?count=1&space=appDataFolder",null,16384,ct).ConfigureAwait(false));
        var ids = doc.RootElement.GetProperty("ids");
        if (ids.GetArrayLength()!=1 || !GoogleConfigCommit.ValidId(ids[0].GetString())) throw new InvalidDataException("Invalid generated Drive ID.");
        return ids[0].GetString()!;
    }
    internal async Task<GoogleConfigCommit[]> ReadCommitsAsync(CancellationToken ct)
    {
        var files = new List<RemoteFile>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        string? page = null; long total = 0;
        string query = Uri.EscapeDataString("trashed = false and name contains '"+GoogleConfigCommit.Prefix+"'");
        for (int i=0;i<20;i++) {
            string url = Api+"files?spaces=appDataFolder&pageSize=100&q="+query+"&fields="+Uri.EscapeDataString("nextPageToken,incompleteSearch,files("+Fields+")")+(page is null ? "" : "&pageToken="+Uri.EscapeDataString(page));
            using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Get,url,null,1024*1024,ct).ConfigureAwait(false));
            var root=doc.RootElement;
            if (root.TryGetProperty("incompleteSearch",out var incomplete) && incomplete.ValueKind==JsonValueKind.True) throw new InvalidDataException("Incomplete commit search.");
            foreach (var f in root.GetProperty("files").EnumerateArray()) {
                string id=GetString(f,"id");
                if (!GoogleConfigCommit.ValidId(id) || files.Count>=GoogleConfigCommit.MaxCommits) throw new InvalidDataException("Commit graph limit reached.");
                var file=ParseFile(f,GoogleConfigCommit.Prefix+id+".json","application/json",GoogleConfigCommit.MaxBytes);
                total+=file.Size;
                if (total>GoogleConfigCommit.MaxGraphBytes || files.Any(x=>x.Id==id)) throw new InvalidDataException("Invalid commit listing.");
                files.Add(file);
            }
            if (!root.TryGetProperty("nextPageToken",out var next)) {
                EnsureCurrentAuthorization();
                var commits=new List<GoogleConfigCommit>();
                var previous=ReadCommitCache();var verified=new Dictionary<RemoteFile,byte[]>();
                foreach (var file in files) {
                    ct.ThrowIfCancellationRequested();
                    byte[] bytes=previous.TryGetValue(file,out var known)?known:await DownloadAsync(file,GoogleConfigCommit.MaxBytes,ct).ConfigureAwait(false);
                    var commit=GoogleConfigCommit.Parse(bytes);
                    if (commit.Id!=file.Id||!commit.Serialize().SequenceEqual(bytes)) throw new InvalidDataException("Commit ID or canonical bytes mismatch.");
                    commits.Add(commit);verified.Add(file,bytes);
                }
                _=GoogleConfigCommit.Heads(commits);
                EnsureCurrentAuthorization();ct.ThrowIfCancellationRequested();ReplaceCommitCache(verified);
                return commits.ToArray();
            }
            page=next.GetString();
            if (string.IsNullOrEmpty(page)||page.Length>8192||!seen.Add(page)) throw new InvalidDataException("Invalid commit pagination.");
        }
        throw new InvalidDataException("Commit search exceeds limit.");
    }
    // POST only, no PATCH. Caller must persist exact intent before invoking.
    internal async Task<RemoteFile> CreateCommitAsync(GoogleConfigCommit commit, bool consent, CancellationToken ct)
    {
        if (!consent) throw new InvalidOperationException("Profile sync consent required.");
        byte[] bytes=commit.Serialize(); string hash=Hash(bytes);
        var metadata=new { id=commit.Id, name=commit.Name, mimeType="application/json", parents=new[] { "appDataFolder" }, appProperties=new { sha256=hash } };
        RemoteFile result;
        using var multipart=new MultipartContent("related");
        multipart.Add(new StringContent(JsonSerializer.Serialize(metadata),Encoding.UTF8,"application/json"));
        var media=new ByteArrayContent(bytes); media.Headers.ContentType=new MediaTypeHeaderValue("application/json"); multipart.Add(media);
        try {
            using var doc=JsonDocument.Parse(await SendAsync(HttpMethod.Post,Upload+"files?uploadType=multipart&fields="+Uri.EscapeDataString(Fields),multipart,65536,ct).ConfigureAwait(false));
            result=ParseFile(doc.RootElement,commit.Name,"application/json",GoogleConfigCommit.MaxBytes);
        } catch (HttpRequestException e) when (e.StatusCode==HttpStatusCode.Conflict) {
            using var doc=JsonDocument.Parse(await SendAsync(HttpMethod.Get,Api+"files/"+commit.Id+"?fields="+Uri.EscapeDataString(Fields),null,65536,ct).ConfigureAwait(false));
            result=ParseFile(doc.RootElement,commit.Name,"application/json",GoogleConfigCommit.MaxBytes);
        }
        if (result.Id!=commit.Id || result.Hash!=hash || result.Size!=bytes.LongLength) throw new InvalidDataException("Commit ID already contains different data or was modified.");
        // Verify actual bytes, not just appProperties or a successful HTTP response.
        if (!(await DownloadAsync(result,GoogleConfigCommit.MaxBytes,ct).ConfigureAwait(false)).SequenceEqual(bytes)) throw new InvalidDataException("Commit verification failed.");
        return result;
    }
    // Reviewed checkpoint maintenance only. Verify the exact immutable bytes
    // again before permanent deletion; no PATCH or age-based removal.
    internal async Task DeleteCoveredCommitAsync(GoogleConfigCommit[] graph,string checkpointId,GoogleConfigCommit candidate,bool explicitApproval,CancellationToken ct)
    {
        if(!explicitApproval||!GoogleConfigRetention.Covered(graph,checkpointId).Any(c=>c.Id==candidate.Id&&c.Serialize().SequenceEqual(candidate.Serialize())))
            throw new InvalidOperationException("Commit is not covered by the reviewed checkpoint.");
        // Verify the retained checkpoint is still readable before deleting any
        // ancestor. If another device already pruned this checkpoint, stop.
        var checkpoint=graph.Single(c=>c.Id==checkpointId);
        async Task VerifyExact(GoogleConfigCommit commit){
            using var doc=JsonDocument.Parse(await SendAsync(HttpMethod.Get,Api+"files/"+commit.Id+"?fields="+Uri.EscapeDataString(Fields),null,65536,ct).ConfigureAwait(false));
            var file=ParseFile(doc.RootElement,commit.Name,"application/json",GoogleConfigCommit.MaxBytes);
            var bytes=commit.Serialize();
            if(file.Id!=commit.Id||file.Hash!=Hash(bytes)||file.Size!=bytes.LongLength||!(await DownloadAsync(file,GoogleConfigCommit.MaxBytes,ct).ConfigureAwait(false)).SequenceEqual(bytes))
                throw new InvalidDataException("History object changed; review again.");
        }
        await VerifyExact(checkpoint).ConfigureAwait(false);
        try{await VerifyExact(candidate).ConfigureAwait(false);}
        catch(HttpRequestException e) when(e.StatusCode==HttpStatusCode.NotFound){return;}
        ct.ThrowIfCancellationRequested();
        try{await SendAsync(HttpMethod.Delete,Api+"files/"+candidate.Id,null,1024,ct).ConfigureAwait(false);}
        catch(HttpRequestException e) when(e.StatusCode==HttpStatusCode.NotFound){}
    }
    // Explicit creation/replacement only. Expected version is a preflight guard, NOT an
    // atomic compare-and-swap; the sync coordinator must address simultaneous writers.
    private async Task<RemoteFile> WriteAsync(string name, string mime, byte[] bytes, string? endpoint, RemoteFile? expected, int max, CancellationToken ct)
    {
        if (bytes.Length <= 0 || bytes.Length > max || bytes.Length > MultipartLimit) throw new InvalidDataException("Drive multipart payload too large.");
        var current = await FindAsync(name,mime,max,ct).ConfigureAwait(false);
        if (current != expected) throw new InvalidOperationException("Cloud object changed; reconcile before writing.");
        var props = new Dictionary<string,string> { ["sha256"] = Hash(bytes) };
        if (endpoint is not null) props["endpoint_sha256"] = endpoint;
        var metadata = new Dictionary<string,object> { ["name"] = name, ["mimeType"] = mime, ["appProperties"] = props };
        if (current is null) metadata["parents"] = new[] { "appDataFolder" };
        using var multipart = new MultipartContent("related");
        multipart.Add(new StringContent(JsonSerializer.Serialize(metadata),Encoding.UTF8,"application/json"));
        var media = new ByteArrayContent(bytes); media.Headers.ContentType = new MediaTypeHeaderValue(mime); multipart.Add(media);
        string url = Upload+"files"+(current is null ? "" : "/"+current.Id)+"?uploadType=multipart&fields="+Uri.EscapeDataString(Fields);
        using var doc = JsonDocument.Parse(await SendAsync(current is null ? HttpMethod.Post : HttpMethod.Patch,url,multipart,65536,ct).ConfigureAwait(false));
        var result = ParseFile(doc.RootElement,name,mime,max);
        if (result.Hash != props["sha256"] || result.Size != bytes.LongLength || result.EndpointHash != endpoint || (current is not null && result.Id != current.Id)) throw new InvalidDataException("Unexpected Drive upload result.");
        return result;
    }
    internal Task<RemoteFile> WriteConfigurationAsync(CloudConfiguration config, RemoteFile? expected, bool consent, CancellationToken ct)
    {
        if (!consent) throw new InvalidOperationException("Profile sync consent required.");
        if (expected is not null) throw new InvalidOperationException("Legacy configuration replacement disabled; use immutable commits.");
        return WriteAsync(ConfigName,"application/json",config.Serialize(),null,expected,CloudConfiguration.MaxBytes,ct);
    }
    internal Task<RemoteFile> WritePreviewAsync(CloudPreview preview, PlcProfile profile, RemoteFile? expected, bool consent, CancellationToken ct)
    {
        if (!consent) throw new InvalidOperationException("Preview sync consent required.");
        preview.ValidateFor(profile);
        return WriteAsync(PreviewName(profile),"image/png",preview.Png.ToArray(),EndpointHash(profile),expected,CloudPreview.MaxBytes,ct);
    }
}
