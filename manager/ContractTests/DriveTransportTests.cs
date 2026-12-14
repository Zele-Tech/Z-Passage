// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZPassage;

internal static class DriveTransportTests
{
    private sealed class Mock : HttpMessageHandler
    {
        internal readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> Responses = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Scheme != "https" || request.RequestUri.Host != "www.googleapis.com" || request.Headers.Authorization?.Parameter != "mock-token") throw new Exception("Unexpected Drive request");
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Responses.Dequeue()(request));
        }
    }
    private static HttpResponseMessage Reply(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
    private static HttpResponseMessage Reply(string data) => Reply(Encoding.UTF8.GetBytes(data));
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS: " + message); }
    internal static async Task RunAsync()
    {
        var mock = new Mock(); using var http = new HttpClient(mock);
        var drive = new GoogleDriveTransport(http, _ => Task.FromResult("mock-token"));
        mock.Responses.Enqueue(r => { Check(r.RequestUri!.AbsolutePath == "/drive/v3/about" && r.RequestUri.Query.Contains("displayName") && r.RequestUri.Query.Contains("emailAddress") && r.RequestUri.Query.Contains("photoLink"), "Drive identity and presentation fields"); return Reply("{\"user\":{\"me\":true,\"permissionId\":\"account-test\"}}"); });
        Check(await drive.ReadAccountKeyAsync("client-test",default) == GoogleSyncState.AccountKey("client-test","account-test"), "verified account key");
        mock.Responses.Enqueue(r => Reply("{\"user\":{\"me\":true,\"permissionId\":\"account-test\",\"displayName\":\"Test User\",\"emailAddress\":\"test@example.com\",\"photoLink\":\"https://lh3.googleusercontent.com/test\"}}"));
        var accountProfile=await drive.ReadAccountProfileAsync("client-test",default);
        Check(accountProfile.DisplayName=="Test User"&&accountProfile.EmailAddress=="test@example.com"&&accountProfile.PhotoUri?.Host=="lh3.googleusercontent.com","Verified profile presentation");
        mock.Responses.Enqueue(r => Reply("{\"user\":{\"me\":true,\"permissionId\":\"account-test\",\"photoLink\":\"https://example.com/unsafe\"}}"));
        accountProfile=await drive.ReadAccountProfileAsync("client-test",default);
        Check(accountProfile.PhotoUri is null&&accountProfile.DisplayName==""&&accountProfile.EmailAddress=="","Missing optional fields and untrusted image safely ignored");
        mock.Responses.Enqueue(r => Reply("{\"user\":{\"me\":false,\"permissionId\":\"account-test\"}}"));
        try { await drive.ReadAccountKeyAsync("client-test",default); throw new Exception("Unverified account accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject unverified account"); }
        var config = CloudConfiguration.FromLocal(new Configuration()); byte[] bytes = config.Serialize();
        string metadata = JsonSerializer.Serialize(new { id="file-test", name="z-passage-config-v1.json", mimeType="application/json", size=bytes.Length.ToString(), version="1", appProperties=new { sha256=Digest(bytes) } });
        string listing = "{\"files\":["+metadata+"]}";
        mock.Responses.Enqueue(r => { Check(r.RequestUri!.Query.Contains("spaces=appDataFolder"),"Drive search restricted to appDataFolder"); return Reply("{\"files\":[]}"); });
        Check(await drive.ReadConfigurationAsync(default) is null,"missing Drive config");
        try { await drive.WriteConfigurationAsync(config,null,false,default); throw new Exception("Missing consent accepted"); } catch (InvalidOperationException) { Console.WriteLine("PASS: no upload without consent"); }
        mock.Responses.Enqueue(r => Reply("{\"files\":[]}"));
        mock.Responses.Enqueue(r => {
            Check(r.Method == HttpMethod.Post && r.RequestUri!.AbsolutePath == "/upload/drive/v3/files" && r.RequestUri.Query.Contains("uploadType=multipart"),"Drive multipart creation");
            string body=r.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            Check(body.Contains("appDataFolder") && body.Contains(Digest(bytes)) && !body.Contains("protected_password"),"Drive multipart allow-list and private parent");
            return Reply(metadata);
        });
        var written = await drive.WriteConfigurationAsync(config,null,true,default);
        Check(written.Id == "file-test","Drive create returns verified metadata");
        mock.Responses.Enqueue(r => Reply(listing));
        mock.Responses.Enqueue(r => { Check(r.RequestUri!.AbsolutePath == "/drive/v3/files/file-test" && r.RequestUri.Query == "?alt=media","Drive downloads listed ID only"); return Reply(bytes); });
        Check((await drive.ReadConfigurationAsync(default))?.Configuration.Schema == 1,"Drive config round trip");
        mock.Responses.Enqueue(r => Reply(listing));
        try { await drive.WriteConfigurationAsync(config,null,true,default); throw new Exception("Existing cloud file overwritten"); } catch (InvalidOperationException) { Console.WriteLine("PASS: reject unexpected existing file"); }
        mock.Responses.Enqueue(r => Reply("{\"files\":["+metadata+","+metadata+"]}"));
        try { await drive.ReadConfigurationAsync(default); throw new Exception("Duplicate accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: duplicate Drive objects rejected"); }
        mock.Responses.Enqueue(r => Reply(listing)); mock.Responses.Enqueue(r => Reply("tampered"));
        try { await drive.ReadConfigurationAsync(default); throw new Exception("Tampering accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: Drive content integrity checked"); }
        var profile = new PlcProfile { Name="Test", Ip="192.0.2.1" };
        Check(await drive.ReadPreviewAsync(profile,false,default) is null,"no preview request without consent");
        byte[] png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DA8J8BAAf/Af8Bf4mnAAAAAElFTkSuQmCC");
        var preview=new CloudPreview(profile.Id,ProfileStore.CredentialEndpoint(profile),png);
        string previewMeta=JsonSerializer.Serialize(new { id="preview-test", name="z-passage-preview-v1-"+profile.Id+".png", mimeType="image/png", size=png.Length.ToString(), version="1", appProperties=new { sha256=Digest(png), endpoint_sha256=Digest(Encoding.UTF8.GetBytes(ProfileStore.CredentialEndpoint(profile))) } });
        mock.Responses.Enqueue(r => Reply("{\"files\":[]}"));
        mock.Responses.Enqueue(r => { Check(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult().Contains("endpoint_sha256"),"preview endpoint metadata"); return Reply(previewMeta); });
        Check((await drive.WritePreviewAsync(preview,profile,null,true,default)).Id=="preview-test","preview upload contract");
        mock.Responses.Enqueue(r => Reply("{\"files\":["+previewMeta+"]}")); mock.Responses.Enqueue(r => Reply(png));
        Check((await drive.ReadPreviewAsync(profile,true,default))?.Preview.Png.SequenceEqual(png)==true,"preview round trip");
        mock.Responses.Enqueue(r => Reply("{\"files\":["+previewMeta+"]}"));
        Check(await drive.ReadPreviewAsync(profile with { Port=5901 },true,default) is null,"ignore preview for changed endpoint");
        mock.Responses.Enqueue(r => { Check(r.RequestUri!.Query.Contains("space=appDataFolder"),"generated ID scoped to appDataFolder"); return Reply("{\"ids\":[\"commit-test\"]}"); });
        string allocated=await drive.AllocateCommitIdAsync(true,default);
        var commit=new GoogleConfigCommit { Id=allocated, Configuration=config with {Schema=2} };
        byte[] commitBytes=commit.Serialize();
        string commitMeta=JsonSerializer.Serialize(new { id=allocated, name=commit.Name, mimeType="application/json", size=commitBytes.Length.ToString(), version="1", appProperties=new { sha256=Digest(commitBytes) } });
        mock.Responses.Enqueue(r => { Check(r.Method==HttpMethod.Post && r.Content!.ReadAsStringAsync().GetAwaiter().GetResult().Contains(allocated),"immutable POST uses reserved ID"); return Reply(commitMeta); });
        mock.Responses.Enqueue(r => Reply(commitBytes));
        Check((await drive.CreateCommitAsync(commit,true,default)).Id==allocated,"created bytes verified");
        mock.Responses.Enqueue(r => new HttpResponseMessage(HttpStatusCode.Conflict));
        mock.Responses.Enqueue(r => Reply(commitMeta)); mock.Responses.Enqueue(r => Reply(commitBytes));
        Check((await drive.CreateCommitAsync(commit,true,default)).Id==allocated,"recover lost success with same ID and exact bytes");
        mock.Responses.Enqueue(r => new HttpResponseMessage(HttpStatusCode.Conflict));
        mock.Responses.Enqueue(r => Reply(commitMeta.Replace(Digest(commitBytes),new string('0',64))));
        try { await drive.CreateCommitAsync(commit,true,default); throw new Exception("Different remote commit accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: mismatched recovery blocked"); }
        mock.Responses.Enqueue(r => Reply("{\"files\":["+commitMeta+"]}")); mock.Responses.Enqueue(r => Reply(commitBytes));
        Check((await drive.ReadCommitsAsync(default)).Single().Id==allocated,"commit graph read and verified");
        // Every poll still lists metadata, but a previously verified immutable
        // body with identical account/ID/version/hash/size is not downloaded again.
        drive.EnableVerifiedCommitCache(GoogleSyncState.AccountKey("test-client","cache-a"));
        mock.Responses.Enqueue(r=>Reply("{\"files\":["+commitMeta+"]}"));mock.Responses.Enqueue(r=>Reply(commitBytes));
        Check((await drive.ReadCommitsAsync(default)).Length==1,"first cache read verifies content");
        mock.Responses.Enqueue(r=>Reply("{\"files\":["+commitMeta+"]}"));
        Check((await drive.ReadCommitsAsync(default)).Length==1,"unchanged commit cache uses metadata only");
        string version2=commitMeta.Replace("\"version\":\"1\"","\"version\":\"2\"");
        mock.Responses.Enqueue(r=>Reply("{\"files\":["+version2+"]}"));mock.Responses.Enqueue(r=>Reply(commitBytes));
        Check((await drive.ReadCommitsAsync(default)).Length==1,"changed Drive version revalidates body");
        drive.EnableVerifiedCommitCache(GoogleSyncState.AccountKey("test-client","cache-b"));
        mock.Responses.Enqueue(r=>Reply("{\"files\":["+version2+"]}"));mock.Responses.Enqueue(r=>Reply(commitBytes));
        Check((await drive.ReadCommitsAsync(default)).Length==1,"account change cannot reuse cached body");
        GoogleDriveTransport.ClearVerifiedCommitCache();
        var child=commit with {Id="commit-child",Parents=new[]{commit.Id}};
        var checkpoint=GoogleConfigRetention.CreateCheckpoint(new[]{commit,child},"commit-checkpoint");
        var checkpointGraph=new[]{commit,child,checkpoint};
        string CommitMetadata(GoogleConfigCommit c)=>JsonSerializer.Serialize(new{id=c.Id,name=c.Name,mimeType="application/json",size=c.Serialize().Length.ToString(),version="1",appProperties=new{sha256=Digest(c.Serialize())}});
        try{await drive.DeleteCoveredCommitAsync(checkpointGraph,checkpoint.Id,checkpoint,true,default);throw new Exception("Checkpoint deletion allowed");}catch(InvalidOperationException){Console.WriteLine("PASS: surviving checkpoint cannot be deleted");}
        try{await drive.DeleteCoveredCommitAsync(checkpointGraph,checkpoint.Id,commit,false,default);throw new Exception("Unapproved history deletion allowed");}catch(InvalidOperationException){Console.WriteLine("PASS: unapproved history deletion blocked");}
        mock.Responses.Enqueue(r=>{Check(r.RequestUri!.AbsolutePath.EndsWith("/commit-checkpoint"),"retained checkpoint metadata reverified");return Reply(CommitMetadata(checkpoint));});
        mock.Responses.Enqueue(r=>Reply(checkpoint.Serialize()));
        mock.Responses.Enqueue(r=>Reply(CommitMetadata(commit)));
        mock.Responses.Enqueue(r=>Reply(commit.Serialize()));
        mock.Responses.Enqueue(r=>{Check(r.Method==HttpMethod.Delete&&r.RequestUri!.AbsolutePath.EndsWith("/commit-test"),"delete exact covered ancestor only");return new HttpResponseMessage(HttpStatusCode.NoContent);});
        await drive.DeleteCoveredCommitAsync(checkpointGraph,checkpoint.Id,commit,true,default);
        mock.Responses.Enqueue(r=>new HttpResponseMessage(HttpStatusCode.NotFound));
        try{await drive.DeleteCoveredCommitAsync(checkpointGraph,checkpoint.Id,child,true,default);throw new Exception("Missing checkpoint accepted");}catch(HttpRequestException e) when(e.StatusCode==HttpStatusCode.NotFound){Console.WriteLine("PASS: missing checkpoint stops deletion");}
        // New preview v2 protocol: immutable file ID, created time ordering,
        // exact retry, verified latest before permanent deletion of older IDs.
        string endpointHash=ProfileStore.PreviewEndpointHash(profile);
        string V2(string id,string time)=>JsonSerializer.Serialize(new {id,name="z-passage-preview-v2-"+profile.Id+"-"+endpointHash+"-"+id+".png",mimeType="image/png",size=png.Length.ToString(),version="1",createdTime=time,appProperties=new {sha256=Digest(png),endpoint_sha256=endpointHash}});
        string older=V2("older-image","2026-11-01T00:00:00Z"),latest=V2("latest-image","2026-11-02T00:00:00Z");
        string versions="{\"files\":["+older+","+latest+"]}";
        mock.Responses.Enqueue(r=>Reply("{\"files\":[]}"));
        mock.Responses.Enqueue(r=>{Check(r.Method==HttpMethod.Post && r.Content!.ReadAsStringAsync().GetAwaiter().GetResult().Contains("latest-image"),"preview v2 POST reserved ID");return Reply(latest);});
        mock.Responses.Enqueue(r=>Reply(png));
        var writtenPreview=await drive.CreatePreviewVersionAsync(profile,preview,"latest-image",true,default);
        Check(writtenPreview.Version.File.Id=="latest-image","preview v2 exact verified bytes");
        mock.Responses.Enqueue(r=>Reply("{\"files\":[]}")); // eventual listing lag, retry same ID
        mock.Responses.Enqueue(r=>new HttpResponseMessage(HttpStatusCode.Conflict));mock.Responses.Enqueue(r=>Reply(latest));mock.Responses.Enqueue(r=>Reply(png));
        Check((await drive.CreatePreviewVersionAsync(profile,preview,"latest-image",true,default)).Version==writtenPreview.Version,"preview v2 exact retry after conflict");
        mock.Responses.Enqueue(r=>Reply(versions));mock.Responses.Enqueue(r=>Reply(png));
        Check((await drive.CreatePreviewVersionAsync(profile,preview,"latest-image",true,default)).Version==writtenPreview.Version,"listed exact preview retry does not POST again");
        string fullPreviewListing="{\"files\":["+string.Join(",",Enumerable.Range(0,GoogleDriveTransport.MaxPreviewVersionsBeforeCreate).Select(i=>V2("full-"+i,"2026-11-02T00:00:00Z")))+"]}";
        mock.Responses.Enqueue(r=>Reply(fullPreviewListing));
        try {await drive.CreatePreviewVersionAsync(profile,preview,"new-id",true,default);throw new Exception("Preview capacity ignored");}catch(InvalidOperationException){Console.WriteLine("PASS: preview capacity preflight reserves headroom");}
        mock.Responses.Enqueue(r=>{Check(r.RequestUri!.Query.Contains("spaces=appDataFolder"),"preview v2 private listing");return Reply(versions);});
        mock.Responses.Enqueue(r=>{Check(r.RequestUri!.AbsolutePath.EndsWith("/latest-image"),"latest selected by server creation time");return Reply(png);});
        Check((await drive.ReadLatestPreviewAsync(profile,true,default))!.Version==writtenPreview.Version,"latest immutable preview downloaded");
        mock.Responses.Enqueue(r=>Reply(versions));mock.Responses.Enqueue(r=>Reply(png));
        mock.Responses.Enqueue(r=>{Check(r.Method==HttpMethod.Delete && r.RequestUri!.AbsolutePath.EndsWith("/older-image"),"delete only verified older endpoint object");return new HttpResponseMessage(HttpStatusCode.NoContent);});
        Check(await drive.PrunePreviewVersionsAsync(profile,writtenPreview.Version,true,default)==1,"old preview removed, latest retained");
        mock.Responses.Enqueue(r=>Reply("{\"files\":["+latest+","+V2("newer-image","2026-11-03T00:00:00Z")+"]}"));
        try {await drive.PrunePreviewVersionsAsync(profile,writtenPreview.Version,true,default);throw new Exception("Concurrent preview deleted");}catch(InvalidOperationException){Console.WriteLine("PASS: concurrent latest change blocks prune");}
        // Explicit erasure includes legacy and v2 images, not configuration commits.
        mock.Responses.Enqueue(r=>{Check(r.RequestUri!.Query.Contains("spaces=appDataFolder"),"preview erasure inventory restricted to appDataFolder");return Reply("{\"files\":["+latest+","+previewMeta+"]}");});
        var inventory=await drive.ReadPreviewInventoryAsync(true,default);
        Check(inventory.Length==2 && inventory.All(x=>x.ProfileId==profile.Id),"preview erasure inventory contains only validated images");
        try {await drive.EraseReviewedPreviewsAsync(profile.Id,inventory,false,default);throw new Exception("Erase without consent");}catch(InvalidOperationException){Console.WriteLine("PASS: explicit permanent erasure consent required");}
        mock.Responses.Enqueue(r=>Reply("{\"files\":["+latest+","+previewMeta+","+older+"]}"));
        try {await drive.EraseReviewedPreviewsAsync(profile.Id,inventory,true,default);throw new Exception("Stale erase accepted");}catch(InvalidOperationException){Console.WriteLine("PASS: stale erasure review rejected");}
        mock.Responses.Enqueue(r=>Reply("{\"files\":["+latest+","+previewMeta+"]}"));
        mock.Responses.Enqueue(r=>{Check(r.Method==HttpMethod.Delete&&r.RequestUri!.AbsolutePath.EndsWith("/latest-image"),"erase reviewed immutable preview only");return new HttpResponseMessage(HttpStatusCode.NoContent);});
        mock.Responses.Enqueue(r=>{Check(r.Method==HttpMethod.Delete&&r.RequestUri!.AbsolutePath.EndsWith("/preview-test"),"erase reviewed legacy preview only");return new HttpResponseMessage(HttpStatusCode.NoContent);});
        mock.Responses.Enqueue(r=>Reply("{\"files\":[]}"));
        var erased=await drive.EraseReviewedPreviewsAsync(profile.Id,inventory,true,default);
        Check(erased.Removed==2&&erased.Remaining==0,"explicit reviewed cloud previews erased and inventory rechecked");
        Check(mock.Responses.Count==0,"all mock requests consumed; no external network");
    }
}
