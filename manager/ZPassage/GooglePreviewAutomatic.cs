// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

internal sealed record GooglePreviewSweepResult(int Uploaded,int Downloaded,int Skipped,int OlderRemoved);
internal sealed partial class GooglePreviewSyncCoordinator
{
    // Ordinary preview sharing: one consent per account, no per-image UI.
    // Only new local captures are compared; a downloaded seed is never uploaded.
    // Metadata is checked before fetching a missing comparison reference.
    internal async Task<GooglePreviewSweepResult> SyncAllAsync(CancellationToken ct)
    {
        ensureAuthorized?.Invoke();
        var initial=GoogleSyncState.Load(store,account);
        if(initial is null||!initial.PreviewConsent||!GooglePreviewPreference.Load(store))return new(0,0,0,0);
        // Resolve exact pending uploads first. Never silently retry a changed PNG.
        var pending=GooglePreviewIntent.Read(store);
        if(pending is not null)await RecoverAsync(true,ct,pending,automatic:true).ConfigureAwait(false);
        using var lease=GoogleOperationLease.Acquire(store);
        GooglePreviewIntent.RequireEmpty(store);
        var currentState=GoogleSyncState.Load(store,account)!;
        if(currentState.PendingCommit is not null||currentState.Baseline is null)return new(0,0,0,0);
        var committed=currentState.Baseline.Profiles.ToDictionary(p=>p.Id,StringComparer.Ordinal);
        var profiles=CloudConfiguration.FromLocal(store.ReadForSync()).Profiles.Where(p=>committed.TryGetValue(p.Id,out var b)&&p.Ip==b.Ip&&p.Port==b.Port).ToArray();
        int uploaded=0,downloaded=0,skipped=0,removed=0;
        string? verifiedStamp=null;long? generation=null;
        foreach(var profile in profiles){
            ct.ThrowIfCancellationRequested();
            var (state,current)=Context(profile.Id);
            var p=current.AsLocalWithoutPassword();
            var local=CloudPreview.ReadLocal(store,p,true);
            var cached=CloudPreview.ReadCached(store,p);
            var observed=GooglePreviewObservation.Load(store,account,p);
            // Local capture (or already seeded display cache) needs no download.
            // Identical previously evaluated captures require no image request.
            if((local is null&&cached is not null) || (local is not null&&observed?.LocalHash==local.Hash)){skipped++;continue;}
            if(verifiedStamp is null){verifiedStamp=await VerifyHead(state,ct).ConfigureAwait(false);generation=state.Generation;}
            if(state.Generation!=generation)throw new InvalidOperationException("Preview workspace changed.");
            var review=new GooglePreviewReview(account,state.Generation,state.BaselineCommitId!,verifiedStamp,current,local?.Hash,null,cached?.Hash);
            GoogleDriveTransport.VersionedPreview? fetched=null;
            GoogleDriveTransport.PreviewVersion? latest;
            if(io.List is not null) latest=(await io.List(p,ct).ConfigureAwait(false)).FirstOrDefault();
            else {fetched=await io.ReadLatest(p,ct).ConfigureAwait(false);latest=fetched?.Version;}
            async Task<CloudPreview> ReferenceAsync(){
                if(latest is null)throw new InvalidOperationException("Missing preview reference.");
                if(cached is not null&&cached.Hash==latest.File.Hash)return cached;
                var result=fetched??(io.ReadVersion is not null?await io.ReadVersion(p,latest,ct).ConfigureAwait(false):await io.ReadLatest(p,ct).ConfigureAwait(false));
                if(result is null||result.Version!=latest||result.Preview.Hash!=latest.File.Hash)throw new InvalidDataException("Cloud preview changed during reference read.");
                result.Preview.ValidateFor(p);return result.Preview;
            }
            async Task VerifyCurrent(){
                Recheck(review);
                if(await VerifyHead(state,ct).ConfigureAwait(false)!=review.GraphStamp)throw new InvalidOperationException("Cloud profiles changed during preview sync.");
                Recheck(review);ct.ThrowIfCancellationRequested();
            }
            if(local is null){
                if(latest is null){skipped++;continue;}
                var seed=await ReferenceAsync().ConfigureAwait(false);
                await VerifyCurrent().ConfigureAwait(false);
                // A capture may have arrived while downloading; never replace it.
                if(CloudPreview.ReadLocal(store,p,true) is null&&CloudPreview.ReadCached(store,p) is null){store.InstallCloudPreview(p,seed);downloaded++;}
                else skipped++;
                continue;
            }
            var localHash=local.Hash;
            byte[] sample=CloudPreview.VisualSample(local.Png);
            byte[]? reference=null;
            if(latest is not null){
                reference=latest.File.Hash==localHash?sample:
                    observed is not null&&observed.CloudHash==latest.File.Hash?observed.Reference:
                    CloudPreview.VisualSample((await ReferenceAsync().ConfigureAwait(false)).Png);
                if(!GooglePreviewObservation.ShouldUpload(sample,reference)){
                    Recheck(review);ct.ThrowIfCancellationRequested();
                    new GooglePreviewObservation(localHash,latest.File.Hash,reference).Save(store,account,p);
                    skipped++;continue;
                }
            }
            // First upload or strictly more than 20% changed sampled pixels.
            await VerifyCurrent().ConfigureAwait(false);
            var id=await io.Allocate(ct).ConfigureAwait(false);
            Recheck(review);ct.ThrowIfCancellationRequested();
            if(CloudPreview.ReadLocal(store,p,true)?.Hash!=localHash){skipped++;continue;}
            var intent=new GooglePreviewIntent{Account=account,Generation=state.Generation,BaselineId=state.BaselineCommitId!,Profile=current,Id=id,Hash=localHash};
            GooglePreviewIntent.Stage(store,intent);
            var created=await io.Publish(p,local,id,ct).ConfigureAwait(false);
            if(created.Version.File.Id!=id||created.Preview.Hash!=localHash||created.Version.File.Hash!=localHash)throw new InvalidDataException("Preview upload verification failed.");
            await VerifyCurrent().ConfigureAwait(false);
            new GooglePreviewObservation(localHash,localHash,sample).Save(store,account,p);
            GooglePreviewIntent.Complete(store,intent);uploaded++;
            // Retain one verified latest immutable object; concurrent updates
            // abort cleanup instead of deleting the newer image. No display cache write.
            try{removed+=await io.Prune(p,created.Version,ct).ConfigureAwait(false);}
            catch(InvalidOperationException){/* a concurrent newer image survives */}
        }
        return new(uploaded,downloaded,skipped,removed);
    }
}
