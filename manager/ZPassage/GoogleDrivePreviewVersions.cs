// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZPassage;

// Immutable preview objects. Never rely on PATCH version preflight as a CAS.
// Latest means last server-created upload, not a cross-device capture clock.
// Pruning deletes only lower-ranked objects of the exact same profile+endpoint
// after verifying a surviving latest PNG. Temporary duplicates can exist after
// concurrent uploads or interruption. No automatic deletion of config commits.
internal sealed partial class GoogleDriveTransport
{
    internal const int MaxPreviewVersions=64;
    // Headroom for overlapping uploads. A full endpoint can still download or
    // prune its latest image, or use the separately bounded erasure inventory.
    internal const int MaxPreviewVersionsBeforeCreate=48;
    private const string PreviewVersionFields=Fields+",createdTime";
    internal sealed record PreviewVersion(RemoteFile File,DateTimeOffset Created);
    internal sealed record VersionedPreview(PreviewVersion Version,CloudPreview Preview);
    private static string PreviewVersionPrefix(PlcProfile profile)
    {
        profile.Validate();
        return "z-passage-preview-v2-"+profile.Id+"-"+EndpointHash(profile)+"-";
    }
    private static string PreviewVersionName(PlcProfile profile,string id)
    {
        if (!GoogleConfigCommit.ValidId(id)) throw new InvalidDataException("Invalid preview ID.");
        return PreviewVersionPrefix(profile)+id+".png";
    }
    private static PreviewVersion ParsePreviewVersion(JsonElement element,PlcProfile profile)
    {
        string id=GetString(element,"id");
        var file=ParseFile(element,PreviewVersionName(profile,id),"image/png",CloudPreview.MaxBytes);
        if (file.EndpointHash!=EndpointHash(profile)) throw new InvalidDataException("Preview endpoint mismatch.");
        string created=GetString(element,"createdTime");
        if (!created.EndsWith('Z') || !DateTimeOffset.TryParse(created,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var time))
            throw new InvalidDataException("Invalid preview creation time.");
        return new(file,time);
    }
    internal static PreviewVersion[] RankPreviewVersions(IEnumerable<PreviewVersion> values) => values
        .OrderByDescending(v=>v.Created).ThenByDescending(v=>v.File.Id,StringComparer.Ordinal).ToArray();
    internal async Task<PreviewVersion[]> ReadPreviewVersionsAsync(PlcProfile profile,bool consent,CancellationToken ct)
    {
        if (!consent) throw new InvalidOperationException("Preview sync consent required.");
        string query=Uri.EscapeDataString("trashed = false and name contains '"+PreviewVersionPrefix(profile)+"'");
        var list=new List<PreviewVersion>();var ids=new HashSet<string>(StringComparer.Ordinal);var pages=new HashSet<string>(StringComparer.Ordinal);
        string? page=null;
        for (int i=0;i<20;i++) {
            string url=Api+"files?spaces=appDataFolder&pageSize=100&q="+query+"&fields="+Uri.EscapeDataString("nextPageToken,incompleteSearch,files("+PreviewVersionFields+")")+(page is null?"":"&pageToken="+Uri.EscapeDataString(page));
            using var doc=JsonDocument.Parse(await SendAsync(HttpMethod.Get,url,null,1024*1024,ct).ConfigureAwait(false));
            var root=doc.RootElement;
            if (root.TryGetProperty("incompleteSearch",out var incomplete)&&incomplete.ValueKind==JsonValueKind.True) throw new InvalidDataException("Incomplete preview listing.");
            foreach (var item in root.GetProperty("files").EnumerateArray()) {
                var v=ParsePreviewVersion(item,profile);
                if (list.Count>=MaxPreviewVersions || !ids.Add(v.File.Id)) throw new InvalidDataException("Invalid or oversized preview listing.");
                list.Add(v);
            }
            if (!root.TryGetProperty("nextPageToken",out var next)) return RankPreviewVersions(list);
            page=next.GetString();if (string.IsNullOrEmpty(page)||page.Length>8192||!pages.Add(page)) throw new InvalidDataException("Invalid preview pagination.");
        }
        throw new InvalidDataException("Preview listing exceeds limit.");
    }
    internal async Task<VersionedPreview> ReadPreviewVersionAsync(PlcProfile profile,PreviewVersion version,CancellationToken ct)
    {
        if (version.File.Name!=PreviewVersionName(profile,version.File.Id)||version.File.EndpointHash!=EndpointHash(profile)) throw new InvalidDataException("Unexpected preview version.");
        var bytes=await DownloadAsync(version.File,CloudPreview.MaxBytes,ct).ConfigureAwait(false);
        var preview=new CloudPreview(profile.Id,ProfileStore.CredentialEndpoint(profile),bytes);
        preview.ValidateFor(profile);return new(version,preview);
    }
    internal async Task<VersionedPreview?> ReadLatestPreviewAsync(PlcProfile profile,bool consent,CancellationToken ct)
    {
        var versions=await ReadPreviewVersionsAsync(profile,consent,ct).ConfigureAwait(false);
        return versions.Length==0?null:await ReadPreviewVersionAsync(profile,versions[0],ct).ConfigureAwait(false);
    }
    // Caller may retry this exact ID and PNG after lost response (409 recovery).
    // A pending ID may no longer be the latest image. Verify the precise
    // immutable object rather than confusing a concurrent upload with ours.
    internal async Task<VersionedPreview?> FindPreviewVersionAsync(PlcProfile profile,string id,bool consent,CancellationToken ct)
    {
        if (!consent || !GoogleConfigCommit.ValidId(id)) throw new InvalidOperationException("Invalid preview recovery request.");
        var listed=await ReadPreviewVersionsAsync(profile,consent,ct).ConfigureAwait(false);
        var version=listed.SingleOrDefault(v=>v.File.Id==id);
        return version is null?null:await ReadPreviewVersionAsync(profile,version,ct).ConfigureAwait(false);
    }
    internal async Task<VersionedPreview> CreatePreviewVersionAsync(PlcProfile profile,CloudPreview preview,string id,bool consent,CancellationToken ct)
    {
        if (!consent) throw new InvalidOperationException("Preview sync consent required.");
        preview.ValidateFor(profile);byte[] bytes=preview.Png.ToArray();
        // Validate the cloned bytes, not a mutable array owned by the caller.
        CloudPreview.ValidatePng(bytes);
        string hash=Hash(bytes),name=PreviewVersionName(profile,id);
        var existing=await ReadPreviewVersionsAsync(profile,consent,ct).ConfigureAwait(false);
        var sameId=existing.SingleOrDefault(v=>v.File.Id==id);
        if (sameId is not null) {
            if (sameId.File.Hash!=hash || sameId.File.Size!=bytes.LongLength) throw new InvalidDataException("Preview ID already contains different data.");
            var previous=await ReadPreviewVersionAsync(profile,sameId,ct).ConfigureAwait(false);
            if (!previous.Preview.Png.SequenceEqual(bytes)) throw new InvalidDataException("Preview verification failed.");
            return previous;
        }
        if (existing.Length>=MaxPreviewVersionsBeforeCreate) throw new InvalidOperationException("Preview capacity reached; retain latest and remove older images before uploading.");
        var metadata=new {id,name,mimeType="image/png",parents=new[]{"appDataFolder"},appProperties=new {sha256=hash,endpoint_sha256=EndpointHash(profile)}};
        using var multipart=new MultipartContent("related");
        multipart.Add(new StringContent(JsonSerializer.Serialize(metadata),Encoding.UTF8,"application/json"));
        var media=new ByteArrayContent(bytes);media.Headers.ContentType=new MediaTypeHeaderValue("image/png");multipart.Add(media);
        PreviewVersion result;
        try {
            using var doc=JsonDocument.Parse(await SendAsync(HttpMethod.Post,Upload+"files?uploadType=multipart&fields="+Uri.EscapeDataString(PreviewVersionFields),multipart,65536,ct).ConfigureAwait(false));
            result=ParsePreviewVersion(doc.RootElement,profile);
        } catch (HttpRequestException e) when(e.StatusCode==HttpStatusCode.Conflict) {
            using var doc=JsonDocument.Parse(await SendAsync(HttpMethod.Get,Api+"files/"+id+"?fields="+Uri.EscapeDataString(PreviewVersionFields),null,65536,ct).ConfigureAwait(false));
            result=ParsePreviewVersion(doc.RootElement,profile);
        }
        if (result.File.Id!=id || result.File.Hash!=hash || result.File.Size!=bytes.LongLength) throw new InvalidDataException("Preview ID already contains different data.");
        var verified=await ReadPreviewVersionAsync(profile,result,ct).ConfigureAwait(false);
        if (!verified.Preview.Png.SequenceEqual(bytes)) throw new InvalidDataException("Preview verification failed.");
        return verified;
    }
    // Do not remove the last known valid picture. A concurrent newer upload
    // causes a replan, and deletion is restricted to lower-ranked immutable
    // IDs from the same validated endpoint listing. 404 is an idempotent retry.
    internal async Task<int> PrunePreviewVersionsAsync(PlcProfile profile,PreviewVersion reviewedLatest,bool consent,CancellationToken ct)
    {
        if (!consent) throw new InvalidOperationException("Preview retention consent required.");
        var listed=await ReadPreviewVersionsAsync(profile,consent,ct).ConfigureAwait(false);
        if (listed.Length==0 || listed[0]!=reviewedLatest) throw new InvalidOperationException("Latest preview changed; review again.");
        if(listed.Length==1)return 0; // nothing to prune or re-download
        _=await ReadPreviewVersionAsync(profile,listed[0],ct).ConfigureAwait(false);
        int removed=0;
        foreach (var old in listed.Skip(1)) {
            ct.ThrowIfCancellationRequested();
            try { await SendAsync(HttpMethod.Delete,Api+"files/"+old.File.Id,null,1024,ct).ConfigureAwait(false); }
            catch (HttpRequestException e) when(e.StatusCode==HttpStatusCode.NotFound) { }
            removed++;
        }
        return removed;
    }
    // Explicit privacy erasure, including old endpoint versions and experimental
    // v1 names. Inventory uses metadata only, never opens HMI image content.
    internal sealed record PreviewInventoryItem(string ProfileId,RemoteFile File);
    private static readonly Regex InventoryName=new(@"\Az-passage-preview-v(?:(?<v1>1)-(?<profile>[a-f0-9]{32})|2-(?<profile>[a-f0-9]{32})-(?<endpoint>[a-f0-9]{64})-(?<id>[A-Za-z0-9_-]{1,256}))\.png\z",RegexOptions.CultureInvariant);
    internal async Task<PreviewInventoryItem[]> ReadPreviewInventoryAsync(bool explicitRequest,CancellationToken ct)
    {
        if (!explicitRequest) throw new InvalidOperationException("Explicit preview inventory request required.");
        string query=Uri.EscapeDataString("trashed = false and (name contains 'z-passage-preview-v1-' or name contains 'z-passage-preview-v2-')");
        var list=new List<PreviewInventoryItem>();var ids=new HashSet<string>(StringComparer.Ordinal);var pages=new HashSet<string>(StringComparer.Ordinal);
        string? page=null;
        for(int i=0;i<100;i++) {
            string url=Api+"files?spaces=appDataFolder&pageSize=100&q="+query+"&fields="+Uri.EscapeDataString("nextPageToken,incompleteSearch,files("+Fields+")")+(page is null?"":"&pageToken="+Uri.EscapeDataString(page));
            using var doc=JsonDocument.Parse(await SendAsync(HttpMethod.Get,url,null,1024*1024,ct).ConfigureAwait(false));
            var root=doc.RootElement;
            if(root.TryGetProperty("incompleteSearch",out var incomplete)&&incomplete.ValueKind==JsonValueKind.True)throw new InvalidDataException("Incomplete preview inventory.");
            foreach(var item in root.GetProperty("files").EnumerateArray()) {
                string name=GetString(item,"name");var match=InventoryName.Match(name);
                if(!match.Success)throw new InvalidDataException("Unrecognized preview file; no automatic deletion.");
                var file=ParseFile(item,name,"image/png",CloudPreview.MaxBytes);
                if(!match.Groups["v1"].Success && (match.Groups["id"].Value!=file.Id || match.Groups["endpoint"].Value!=file.EndpointHash))
                    throw new InvalidDataException("Invalid preview identity; no automatic deletion.");
                if(list.Count>=10000||!ids.Add(file.Id))throw new InvalidDataException("Invalid preview inventory.");
                list.Add(new(match.Groups["profile"].Value,file));
            }
            if(!root.TryGetProperty("nextPageToken",out var next))return list.OrderBy(x=>x.File.Id,StringComparer.Ordinal).ToArray();
            page=next.GetString();if(string.IsNullOrEmpty(page)||page.Length>8192||!pages.Add(page))throw new InvalidDataException("Invalid inventory pagination.");
        }
        throw new InvalidDataException("Preview inventory exceeds limit.");
    }
    // Scope is all app previews or an exact profile ID, not arbitrary Drive
    // objects. Re-read the reviewed set before DELETE. A concurrent upload
    // after the listing may remain; a fresh inventory reports remaining files.
    internal async Task<(int Removed,int Remaining)> EraseReviewedPreviewsAsync(string? profileId,
        PreviewInventoryItem[] reviewed,bool explicitApproval,CancellationToken ct)
    {
        if(!explicitApproval)throw new InvalidOperationException("Permanent preview deletion requires approval.");
        if(profileId is not null&&!Regex.IsMatch(profileId,@"\A[a-f0-9]{32}\z"))throw new InvalidDataException("Invalid PLC ID.");
        PreviewInventoryItem[] Scope(IEnumerable<PreviewInventoryItem> items)=>items.Where(x=>profileId is null||x.ProfileId==profileId).OrderBy(x=>x.File.Id,StringComparer.Ordinal).ToArray();
        var current=Scope(await ReadPreviewInventoryAsync(true,ct).ConfigureAwait(false));
        if(!current.SequenceEqual(reviewed.OrderBy(x=>x.File.Id,StringComparer.Ordinal)))throw new InvalidOperationException("Preview inventory changed; review again.");
        int removed=0;
        foreach(var item in current) {
            ct.ThrowIfCancellationRequested();
            try {await SendAsync(HttpMethod.Delete,Api+"files/"+item.File.Id,null,1024,ct).ConfigureAwait(false);}
            catch(HttpRequestException e) when(e.StatusCode==HttpStatusCode.NotFound){}
            removed++;
        }
        int remaining=Scope(await ReadPreviewInventoryAsync(true,ct).ConfigureAwait(false)).Length;
        return(removed,remaining);
    }
}
