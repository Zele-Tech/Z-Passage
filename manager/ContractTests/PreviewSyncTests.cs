// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
using System.Buffers.Binary;
using System.IO.Compression;
internal static class PreviewSyncTests
{
    private sealed class Cloud
    {
        internal GoogleConfigCommit[] Graph=Array.Empty<GoogleConfigCommit>();
        internal List<GoogleDriveTransport.VersionedPreview> Images=new();
        internal int Reads,Allocations,Uploads,Prunes,Listings;
        internal bool LoseResponse,FailBeforePublish;
        private GoogleDriveTransport.VersionedPreview? Latest()=>Images.OrderByDescending(x=>x.Version.Created).ThenByDescending(x=>x.Version.File.Id,StringComparer.Ordinal).FirstOrDefault();
        internal GooglePreviewIo Io=>new(
            ct=>{ct.ThrowIfCancellationRequested();return Task.FromResult(Graph);},
            (p,ct)=>{ct.ThrowIfCancellationRequested();Reads++;return Task.FromResult(Latest());},
            ct=>{ct.ThrowIfCancellationRequested();return Task.FromResult("preview-"+(++Allocations));},
            (p,preview,id,ct)=>{
                ct.ThrowIfCancellationRequested();preview.ValidateFor(p);
                var existing=Images.SingleOrDefault(x=>x.Version.File.Id==id);
                if(existing is not null){if(existing.Preview.Hash!=preview.Hash)throw new InvalidDataException();return Task.FromResult(existing);}
                if(FailBeforePublish){FailBeforePublish=false;throw new IOException("Injected pre-publication failure.");}
                Uploads++;
                var endpoint=ProfileStore.PreviewEndpointHash(p);
                var file=new GoogleDriveTransport.RemoteFile(id,"z-passage-preview-v2-"+p.Id+"-"+endpoint+"-"+id+".png","image/png",preview.Png.Length,"1",preview.Hash,endpoint);
                var version=new GoogleDriveTransport.PreviewVersion(file,DateTimeOffset.UnixEpoch.AddSeconds(Uploads));
                var image=new GoogleDriveTransport.VersionedPreview(version,preview with {Png=preview.Png.ToArray()});Images.Add(image);if(LoseResponse){LoseResponse=false;throw new IOException("Injected lost response.");}return Task.FromResult(image);
            },
            (p,latest,ct)=>{ct.ThrowIfCancellationRequested();Prunes++;if(Latest()?.Version!=latest)throw new InvalidOperationException();int before=Images.Count;Images.RemoveAll(x=>x.Version!=latest);return Task.FromResult(before-Images.Count);},
            (p,id,ct)=>{ct.ThrowIfCancellationRequested();return Task.FromResult(Images.SingleOrDefault(x=>x.Version.File.Id==id));},
            (p,ct)=>{ct.ThrowIfCancellationRequested();Listings++;return Task.FromResult(GoogleDriveTransport.RankPreviewVersions(Images.Select(x=>x.Version)));},
            (p,v,ct)=>{ct.ThrowIfCancellationRequested();Reads++;return Task.FromResult(Images.Single(x=>x.Version==v));});
    }
    private static byte[] PreviewPng(int changed,int value=255)
    {
        using var png=new MemoryStream();png.Write(new byte[]{137,80,78,71,13,10,26,10});
        void Chunk(string type,byte[] data){
            Span<byte> number=stackalloc byte[4];BinaryPrimitives.WriteInt32BigEndian(number,data.Length);png.Write(number);
            byte[] body=System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();png.Write(body);
            uint crc=uint.MaxValue;foreach(byte b in body){crc^=b;for(int i=0;i<8;i++)crc=(crc>>1)^((crc&1)==1?0xedb88320u:0u);}
            BinaryPrimitives.WriteUInt32BigEndian(number,~crc);png.Write(number);
        }
        byte[] ihdr=new byte[13];BinaryPrimitives.WriteInt32BigEndian(ihdr,160);BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4),120);ihdr[8]=8;ihdr[9]=2;Chunk("IHDR",ihdr);
        using var compressed=new MemoryStream();
        using(var z=new ZLibStream(compressed,CompressionLevel.Fastest,true)){
            for(int y=0;y<120;y++){var row=new byte[481];for(int x=0;x<160;x++)if(y*160+x<changed)Array.Fill(row,(byte)value,1+x*3,3);z.Write(row);}
        }
        Chunk("IDAT",compressed.ToArray());Chunk("IEND",Array.Empty<byte>());return png.ToArray();
    }
    internal static async Task RunAsync(string directory)
    {
        void Check(bool ok,string name) {if (!ok) throw new Exception(name);Console.WriteLine("PASS: "+name);}
        async Task Reject(Func<Task> action,string name) {try {await action();} catch(Exception e) when(e is InvalidDataException or InvalidOperationException or IOException) {Console.WriteLine("PASS: "+name);return;} throw new Exception(name);}
        byte[] a=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DA8J8BAAf/Af8Bf4mnAAAAAElFTkSuQmCC");
        byte[] b=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGNg+M/AwPAfAAYBAf9d/01yAAAAAElFTkSuQmCC");
        var account=GoogleSyncState.AccountKey("client","previews");var cloud=new Cloud();
        var profile=new PlcProfile {Name="HMI",Ip="192.0.2.5"};
        var root=new GoogleConfigCommit {Id="preview-profile",Configuration=CloudConfiguration.FromLocal(new Configuration{Profiles=new(){profile}}) with {Schema=2}};
        cloud.Graph=new[]{root};
        ProfileStore NewPc(string name,bool consent) {
            var store=new ProfileStore(Path.Combine(directory,name));
            var local=store.Update(c=>c with {Profiles=new(){profile}});
            var state=GoogleSyncState.Bind(store,account,true);
            state=GoogleSyncState.StageExistingHead(store,account,state.Generation,cloud.Graph,CloudConfiguration.FromLocal(local),false);
            state=GoogleSyncState.CompletePending(store,account,state.Generation,cloud.Graph);
            if(consent) GoogleSyncState.SetPreviewConsent(store,account,state.Generation,true);
            GooglePreviewPreference.Save(store,true);return store;
        }
        var first=NewPc("preview-first",false);var c1=new GooglePreviewSyncCoordinator(first,account,cloud.Io);
        ProfileStore.AtomicWrite(first.PreviewPath(profile),a);
        await Reject(()=>c1.PrepareAsync(profile.Id,default),"local checkbox alone cannot authorize HMI cloud reads");
        Check(cloud.Reads==0,"no image request without account-bound preview consent");
        var state=GoogleSyncState.Load(first,account)!;GoogleSyncState.SetPreviewConsent(first,account,state.Generation,true);
        var reviewed=await c1.PrepareAsync(profile.Id,default);
        await Reject(()=>c1.ApplyAsync(reviewed,PreviewSyncChoice.UseLocal,false,true,default),"no preview upload without reviewed selection");
        var upload=await c1.ApplyAsync(reviewed,PreviewSyncChoice.UseLocal,true,true,default);
        Check(upload.Uploaded && upload.Cached && cloud.Uploads==1,"reviewed endpoint-bound HMI upload and cache");
        var second=NewPc("preview-second",true);var c2=new GooglePreviewSyncCoordinator(second,account,cloud.Io);
        var incoming=await c2.PrepareAsync(profile.Id,default);
        Check(incoming.LocalHash is null && incoming.CloudVersion is not null,"new PC can review existing HMI thumbnail without connecting to PLC");
        var batch=await c2.PrepareDownloadBatchAsync(new[]{profile.Id},default);
        Check(batch.Downloads.Length==1&&batch.Missing==0,"new PC batch offers cloud image");
        await Reject(()=>c2.ApplyDownloadBatchAsync(batch,false,null,default),"batch requires approval");
        await Reject(()=>c2.PrepareDownloadBatchAsync(new[]{profile.Id,profile.Id},default),"batch rejects duplicate profile IDs");
        int beforeBatchUploads=cloud.Uploads,beforeBatchPrunes=cloud.Prunes;
        Check(await c2.ApplyDownloadBatchAsync(batch,true,null,default)==1,"batch download installs exactly one preview");
        Check(cloud.Uploads==beforeBatchUploads&&cloud.Prunes==beforeBatchPrunes,"batch is download only");
        Check(File.Exists(second.CloudPreviewCachePath(profile)),"batch without progress callback actually installs image");
        var progressPc=NewPc("preview-progress",true);var progressCoordinator=new GooglePreviewSyncCoordinator(progressPc,account,cloud.Io);
        var progressBatch=await progressCoordinator.PrepareDownloadBatchAsync(new[]{profile.Id},default);
        var reported=new List<int>();
        Check(await progressCoordinator.ApplyDownloadBatchAsync(progressBatch,true,reported.Add,default)==1
            && reported.SequenceEqual(new[]{1}) && File.Exists(progressPc.CloudPreviewCachePath(profile)),"batch count and progress agree when callback supplied");
        batch=await c2.PrepareDownloadBatchAsync(new[]{profile.Id},default);
        Check(batch.AlreadyCached==1&&batch.Downloads.Length==0,"resume skips identical cached preview");
        var firstBatch=await c1.PrepareDownloadBatchAsync(new[]{profile.Id},default);
        Check(firstBatch.LocalCaptures==1&&firstBatch.Downloads.Length==0,"batch skips genuine local capture");
        incoming=await c2.PrepareAsync(profile.Id,default);
        var download=await c2.ApplyAsync(incoming,PreviewSyncChoice.UseCloud,true,true,default);
        Check(download.Cached && !download.Uploaded && File.Exists(second.DisplayPreviewPath(profile)) && CloudPreview.ReadLocal(second,profile,true) is null,"cloud thumbnail visible on new PC without reuploading it");
        bool authCurrent=true;var guarded=new GooglePreviewSyncCoordinator(second,account,cloud.Io,()=>{if(!authCurrent)throw new InvalidOperationException();});
        var guardedReview=await guarded.PrepareAsync(profile.Id,default);authCurrent=false;
        await Reject(()=>guarded.ApplyAsync(guardedReview,PreviewSyncChoice.UseCloud,true,false,default),"authorization changed after HMI review");
        var oldReview=await c1.PrepareAsync(profile.Id,default);
        ProfileStore.AtomicWrite(first.PreviewPath(profile),b);
        await Reject(()=>c1.ApplyAsync(oldReview,PreviewSyncChoice.UseLocal,true,true,default),"new capture invalidates earlier reviewed image");
        reviewed=await c1.PrepareAsync(profile.Id,default);
        var updated=await c1.ApplyAsync(reviewed,PreviewSyncChoice.UseLocal,true,true,default);
        Check(updated.Uploaded && updated.OlderRemoved==1 && cloud.Images.Count==1,"latest image retained after explicit cleanup");
        var staleRemote=await c2.PrepareAsync(profile.Id,default);
        state=GoogleSyncState.Load(second,account)!;GoogleSyncState.SetPreviewConsent(second,account,state.Generation,false);
        await Reject(()=>c2.ApplyAsync(staleRemote,PreviewSyncChoice.UseCloud,true,true,default),"revoked screenshot consent invalidates review");
        first.Update(c=>c with {Profiles=new(){profile with {Port=5901}}});
        await Reject(()=>c1.PrepareAsync(profile.Id,default),"uncommitted endpoint change blocks preview transfer");
        Check(cloud.Uploads==2,"no extra uploads from stale or opted-out PC");
        // Fresh workspace with a valid baseline; simulate process restart by
        // constructing a new coordinator using the existing local store.
        var third=NewPc("preview-third",true);var c3=new GooglePreviewSyncCoordinator(third,account,cloud.Io);
        ProfileStore.AtomicWrite(third.PreviewPath(profile),a);
        var before=await c3.PrepareAsync(profile.Id,default);
        cloud.LoseResponse=true;
        await Reject(()=>c3.ApplyAsync(before,PreviewSyncChoice.UseLocal,true,false,default),"lost response preserves pending preview ID");
        var pending=GooglePreviewIntent.Read(third)!;int allocated=cloud.Allocations,uploaded=cloud.Uploads;
        Check(pending.Hash==new CloudPreview(profile.Id,ProfileStore.CredentialEndpoint(profile),a).Hash,"journal pins original HMI hash");
        c3=new GooglePreviewSyncCoordinator(third,account,cloud.Io);
        await Reject(()=>c3.PrepareAsync(profile.Id,default),"pending upload prevents allocating another ID");
        ProfileStore.AtomicWrite(third.PreviewPath(profile),b);
        await Reject(()=>c3.RecoverAsync(true,default,pending with {Id="different-id"}),"stale reviewed preview recovery blocked");
        var recovered=await c3.RecoverAsync(true,default,pending);
        Check(!recovered.Uploaded&&recovered.Cached&&GooglePreviewIntent.Read(third) is null&&cloud.Allocations==allocated&&cloud.Uploads==uploaded,"already published image recovered by exact ID despite newer capture");
        before=await c3.PrepareAsync(profile.Id,default);cloud.FailBeforePublish=true;
        await Reject(()=>c3.ApplyAsync(before,PreviewSyncChoice.UseLocal,true,false,default),"failure before publication keeps journal");
        allocated=cloud.Allocations;uploaded=cloud.Uploads;
        ProfileStore.AtomicWrite(third.PreviewPath(profile),a);
        await Reject(()=>c3.RecoverAsync(true,default),"different local capture cannot replace original pending bytes");
        Check(cloud.Uploads==uploaded&&GooglePreviewIntent.Read(third) is not null,"stale capture leaves pending intent intact");
        ProfileStore.AtomicWrite(third.PreviewPath(profile),b);
        recovered=await c3.RecoverAsync(true,default);
        Check(recovered.Uploaded&&GooglePreviewIntent.Read(third) is null&&cloud.Allocations==allocated&&cloud.Uploads==uploaded+1,"absent object retried with original ID and hash");
        before=await c3.PrepareAsync(profile.Id,default);ProfileStore.AtomicWrite(third.PreviewPath(profile),a);
        before=await c3.PrepareAsync(profile.Id,default);cloud.FailBeforePublish=true;
        await Reject(()=>c3.ApplyAsync(before,PreviewSyncChoice.UseLocal,true,false,default),"pending upload for explicit abandonment");
        GooglePreviewPreference.Save(third,false);
        await Reject(()=>c3.RecoverAsync(true,default),"opt-out blocks pending preview retry");
        var lastIntent=GooglePreviewIntent.Read(third)!;
        await Reject(()=>{GooglePreviewIntent.Abandon(third,account,true,lastIntent with {Id="different-id"});return Task.CompletedTask;},"stale abandonment cannot clear another intent");
        await Reject(()=>{GooglePreviewIntent.Abandon(third,account,true,lastIntent,()=>throw new InvalidOperationException());return Task.CompletedTask;},"changed authorization blocks local abandonment");
        GooglePreviewIntent.Abandon(third,account,true,lastIntent);
        Check(GooglePreviewIntent.Read(third) is null,"explicit abandonment removes local retry only");
        // Automatic sharing uses an immutable cloud reference, not the preceding capture.
        byte[] zero=PreviewPng(0),ten=PreviewPng(1920),twenty=PreviewPng(3840),over=PreviewPng(3841);
        var z=CloudPreview.VisualSample(zero);var t=CloudPreview.VisualSample(twenty);
        Check(GooglePreviewObservation.ChangedPixels(z,t)==3840&&!GooglePreviewObservation.ShouldUpload(z,t),"exactly 20 percent never uploads");
        Check(GooglePreviewObservation.ShouldUpload(z,CloudPreview.VisualSample(over)),"one pixel above 20 percent uploads");
        Check(!GooglePreviewObservation.ShouldUpload(z,CloudPreview.VisualSample(PreviewPng(19200,16))),"minor color noise ignored");
        cloud.Images.Clear();var auto=NewPc("automatic-a",true);var ac=new GooglePreviewSyncCoordinator(auto,account,cloud.Io);
        ProfileStore.AtomicWrite(auto.PreviewPath(profile),zero);int n=cloud.Uploads;
        Check((await ac.SyncAllAsync(default)).Uploaded==1&&cloud.Uploads==n+1,"automatic first local upload");
        int reads=cloud.Reads,lists=cloud.Listings;
        Check((await ac.SyncAllAsync(default)).Uploaded==0&&cloud.Reads==reads&&cloud.Listings==lists,"identical local image no network image calls");
        ProfileStore.AtomicWrite(auto.PreviewPath(profile),ten);
        Check((await ac.SyncAllAsync(default)).Uploaded==0&&cloud.Reads==reads,"10 percent no upload or reference download");
        ProfileStore.AtomicWrite(auto.PreviewPath(profile),twenty);
        Check((await ac.SyncAllAsync(default)).Uploaded==0&&cloud.Reads==reads,"20 percent no upload");
        ProfileStore.AtomicWrite(auto.PreviewPath(profile),over);
        Check((await ac.SyncAllAsync(default)).Uploaded==1&&cloud.Uploads==n+2&&cloud.Images.Count==1,"cumulative difference over 20 percent updates and retains latest");
        var fresh=NewPc("automatic-b",true);var fc=new GooglePreviewSyncCoordinator(fresh,account,cloud.Io);
        Check((await fc.SyncAllAsync(default)).Downloaded==1&&CloudPreview.ReadLocal(fresh,profile,true) is null,"new PC downloads seed only");
        reads=cloud.Reads;lists=cloud.Listings;
        Check((await fc.SyncAllAsync(default)).Downloaded==0&&cloud.Reads==reads&&cloud.Listings==lists,"seed not repeatedly downloaded");
        ProfileStore.AtomicWrite(fresh.PreviewPath(profile),over);
        File.SetLastWriteTimeUtc(fresh.CloudPreviewCachePath(profile),DateTime.UtcNow.AddHours(1));
        Check(fresh.DisplayPreviewPath(profile)==fresh.PreviewPath(profile),"local capture wins even against newer cache");
        Check((await fc.SyncAllAsync(default)).Uploaded==0&&cloud.Reads==reads,"seed reference reused for same local capture");
        var optOut=NewPc("automatic-opt-out",false);var oc=new GooglePreviewSyncCoordinator(optOut,account,cloud.Io);
        ProfileStore.AtomicWrite(optOut.PreviewPath(profile),zero);lists=cloud.Listings;
        Check((await oc.SyncAllAsync(default)).Uploaded==0&&cloud.Listings==lists,"automatic sharing needs account consent");

    }
}
