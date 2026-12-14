// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

internal enum PreviewSyncChoice { UseLocal, UseCloud, Skip }
internal sealed record GooglePreviewIo(
    Func<CancellationToken,Task<GoogleConfigCommit[]>> ReadGraph,
    Func<PlcProfile,CancellationToken,Task<GoogleDriveTransport.VersionedPreview?>> ReadLatest,
    Func<CancellationToken,Task<string>> Allocate,
    Func<PlcProfile,CloudPreview,string,CancellationToken,Task<GoogleDriveTransport.VersionedPreview>> Publish,
    Func<PlcProfile,GoogleDriveTransport.PreviewVersion,CancellationToken,Task<int>> Prune,
    Func<PlcProfile,string,CancellationToken,Task<GoogleDriveTransport.VersionedPreview?>> Find,
    Func<PlcProfile,CancellationToken,Task<GoogleDriveTransport.PreviewVersion[]>>? List=null,
    Func<PlcProfile,GoogleDriveTransport.PreviewVersion,CancellationToken,Task<GoogleDriveTransport.VersionedPreview>>? ReadVersion=null);
internal sealed record GooglePreviewReview(string Account,long Generation,string BaselineId,string GraphStamp,
    CloudPlcProfile Profile,string? LocalHash,GoogleDriveTransport.PreviewVersion? CloudVersion,string? CachedHash=null);
internal sealed record GooglePreviewResult(bool Uploaded,bool Cached,bool ConcurrentUpdate,int OlderRemoved);
internal sealed record GooglePreviewBatchReview(GooglePreviewReview[] Downloads,int Missing,int LocalCaptures,int AlreadyCached);

// Shared preview coordination, separate from profile configuration. Requires
// account-bound screenshot consent AND a verified current cloud profile head.
// Legacy reviewed APIs remain available for tests/recovery; ordinary preview
// sharing uses SyncAllAsync. Default installers remain disabled pending validation.
internal sealed partial class GooglePreviewSyncCoordinator
{
    private readonly ProfileStore store;
    private readonly string account;
    private readonly GooglePreviewIo io;
    private readonly Action? ensureAuthorized;
    internal GooglePreviewSyncCoordinator(ProfileStore store,string verifiedAccount,GooglePreviewIo io,Action? ensureAuthorized=null)
    {this.store=store;account=verifiedAccount;this.io=io;this.ensureAuthorized=ensureAuthorized;}
    internal static async Task<GooglePreviewSyncCoordinator> OpenAsync(ProfileStore store,GoogleDesktopClient client,CancellationToken ct)
    {
        var session=await GoogleDriveTransport.OpenBoundAsync(store,client,ct).ConfigureAwait(false);
        return FromSession(store,session.AccountKey,session.Transport);
    }
    internal static GooglePreviewSyncCoordinator FromSession(ProfileStore store,string verifiedAccount,GoogleDriveTransport drive)
    {
        return new(store,verifiedAccount,new GooglePreviewIo(async t=>{
            if (await drive.ReadConfigurationAsync(t).ConfigureAwait(false) is not null)
                throw new InvalidOperationException("Legacy cloud configuration requires explicit migration.");
            return await drive.ReadCommitsAsync(t).ConfigureAwait(false);
        },
            (p,t)=>drive.ReadLatestPreviewAsync(p,true,t),t=>drive.AllocateCommitIdAsync(true,t),
            (p,image,id,t)=>drive.CreatePreviewVersionAsync(p,image,id,true,t),
            (p,latest,t)=>drive.PrunePreviewVersionsAsync(p,latest,true,t),
            (p,id,t)=>drive.FindPreviewVersionAsync(p,id,true,t),
            (p,t)=>drive.ReadPreviewVersionsAsync(p,true,t),
            (p,v,t)=>drive.ReadPreviewVersionAsync(p,v,t)),drive.EnsureCurrentAuthorization);
    }
    private (GoogleSyncState State,CloudPlcProfile Profile) Context(string profileId)
    {
        ensureAuthorized?.Invoke();
        var state=GoogleSyncState.Load(store,account) ?? throw new InvalidOperationException("Google profile sync consent required.");
        // Global UI preference alone is not account-bound consent.
        if (!state.PreviewConsent || !GooglePreviewPreference.Load(store)) throw new InvalidOperationException("Preview sync consent required.");
        if (state.PendingCommit is not null || state.Baseline is null || state.BaselineCommitId is null)
            throw new InvalidOperationException("Complete profile sync before preview sync.");
        var current=CloudConfiguration.FromLocal(store.ReadForSync()).Profiles.SingleOrDefault(p=>p.Id==profileId)
            ?? throw new InvalidOperationException("PLC profile missing.");
        var baseline=state.Baseline.Profiles.SingleOrDefault(p=>p.Id==profileId);
        if (baseline is null || current.Ip!=baseline.Ip || current.Port!=baseline.Port)
            throw new InvalidOperationException("PLC endpoint is not committed to this Google workspace.");
        return (state,current);
    }
    private async Task<string> VerifyHead(GoogleSyncState state,CancellationToken ct)
    {
        var graph=await io.ReadGraph(ct).ConfigureAwait(false);
        var heads=GoogleConfigCommit.Heads(graph);
        GoogleSyncFinalization.VerifyGraphAnchor(state,graph);
        if (heads.Length!=1 || heads[0]!=state.BaselineCommitId) throw new InvalidOperationException("Cloud profiles changed; complete profile sync first.");
        return GoogleSyncCoordinator.Stamp(graph);
    }
    private void Recheck(GooglePreviewReview review)
    {
        var (state,p)=Context(review.Profile.Id);
        if (state.Generation!=review.Generation || state.BaselineCommitId!=review.BaselineId || p!=review.Profile)
            throw new InvalidOperationException("Preview consent, profile or workspace changed; review again.");
    }
    internal async Task<GooglePreviewReview> PrepareAsync(string profileId,CancellationToken ct)
    {
        GooglePreviewIntent.RequireEmpty(store);
        var (state,profile)=Context(profileId); // before reading a single image
        string stamp=await VerifyHead(state,ct).ConfigureAwait(false);
        var p=profile.AsLocalWithoutPassword();
        var local=CloudPreview.ReadLocal(store,p,true);
        var remote=await io.ReadLatest(p,ct).ConfigureAwait(false);
        var review=new GooglePreviewReview(account,state.Generation,state.BaselineCommitId!,stamp,profile,local?.Hash,remote?.Version,CloudPreview.ReadCached(store,p)?.Hash);
        Recheck(review);return review;
    }
    internal const int MaxDownloadBatch=16;
    internal async Task<GooglePreviewBatchReview> PrepareDownloadBatchAsync(string[] profileIds,CancellationToken ct)
    {
        if(profileIds.Length is <1 or >MaxDownloadBatch||profileIds.Distinct(StringComparer.Ordinal).Count()!=profileIds.Length)
            throw new InvalidOperationException("Select a bounded group of distinct PLC profiles.");
        var downloads=new List<GooglePreviewReview>();int missing=0,local=0,cached=0;
        GooglePreviewReview? first=null;
        foreach(var id in profileIds){
            ct.ThrowIfCancellationRequested();var r=await PrepareAsync(id,ct).ConfigureAwait(false);
            if(first is not null&&(r.Account!=first.Account||r.Generation!=first.Generation||r.BaselineId!=first.BaselineId||r.GraphStamp!=first.GraphStamp))
                throw new InvalidOperationException("Workspace changed during batch review.");
            first??=r;
            // Initial setup only: don't replace a valid local capture or an
            // identical cached image. Manual per-PLC review can override.
            if(r.LocalHash is not null){local++;continue;}
            if(r.CloudVersion is null){missing++;continue;}
            if(r.CachedHash==r.CloudVersion.File.Hash){cached++;continue;}
            downloads.Add(r);
        }
        return new(downloads.ToArray(),missing,local,cached);
    }
    internal async Task<int> ApplyDownloadBatchAsync(GooglePreviewBatchReview batch,bool explicitApproval,Action<int>? progress,CancellationToken ct)
    {
        var items=batch.Downloads;
        if(!explicitApproval||items.Length>MaxDownloadBatch||items.Select(x=>x.Profile.Id).Distinct(StringComparer.Ordinal).Count()!=items.Length||items.Any(x=>x.Account!=account||x.LocalHash is not null||x.CloudVersion is null||x.CachedHash==x.CloudVersion.File.Hash))
            throw new InvalidOperationException("Explicit download-only batch review required.");
        if(items.Length>0&&items.Any(x=>x.Generation!=items[0].Generation||x.BaselineId!=items[0].BaselineId||x.GraphStamp!=items[0].GraphStamp))
            throw new InvalidOperationException("Batch workspace changed.");
        int completed=0;
        foreach(var item in items){
            ct.ThrowIfCancellationRequested();
            // Every operation rechecks graph, endpoint, local capture and
            // cloud version. Stop on first error; already cached images are
            // valid and a new review can resume without duplicating them.
            var result=await ApplyAsync(item,PreviewSyncChoice.UseCloud,true,false,ct).ConfigureAwait(false);
            if(!result.Cached||result.Uploaded||result.OlderRemoved!=0)throw new InvalidDataException("Unexpected download result.");
            // Count a completed download even when no progress observer is attached.
            completed++;
            progress?.Invoke(completed);
        }
        return completed;
    }
    internal async Task<GooglePreviewResult> ApplyAsync(GooglePreviewReview review,PreviewSyncChoice choice,
        bool explicitReview,bool retentionApproved,CancellationToken ct)
    {
        if (choice==PreviewSyncChoice.Skip) return new(false,false,false,0);
        if (!explicitReview || review.Account!=account || choice is not (PreviewSyncChoice.UseLocal or PreviewSyncChoice.UseCloud))
            throw new InvalidOperationException("Explicit preview review required.");
        using var operation=GoogleOperationLease.Acquire(store);
        GooglePreviewIntent.RequireEmpty(store);
        Recheck(review);
        var state=GoogleSyncState.Load(store,account)!;
        if (await VerifyHead(state,ct).ConfigureAwait(false)!=review.GraphStamp) throw new InvalidOperationException("Cloud profiles changed; review again.");
        var p=review.Profile.AsLocalWithoutPassword();
        var local=CloudPreview.ReadLocal(store,p,true);
        if (CloudPreview.ReadCached(store,p)?.Hash!=review.CachedHash) throw new InvalidOperationException("Cached preview changed; review again.");
        if (local?.Hash!=review.LocalHash) throw new InvalidOperationException("Local preview changed; review again.");
        var remote=await io.ReadLatest(p,ct).ConfigureAwait(false);
        if (remote?.Version!=review.CloudVersion) throw new InvalidOperationException("Cloud preview changed; review again.");
        bool uploaded=false,cached=false,concurrent=false;int removed=0;
        GooglePreviewIntent? pending=null;
        if (choice==PreviewSyncChoice.UseLocal) {
            if (local is null) throw new InvalidOperationException("No valid endpoint-bound local capture.");
            if (remote?.Preview.Hash!=local.Hash) {
                var id=await io.Allocate(ct).ConfigureAwait(false);
                Recheck(review);ct.ThrowIfCancellationRequested();
                pending=new GooglePreviewIntent {Account=account,Generation=review.Generation,BaselineId=review.BaselineId,Profile=review.Profile,Id=id,Hash=local.Hash};
                GooglePreviewIntent.Stage(store,pending);
                var created=await io.Publish(p,local,id,ct).ConfigureAwait(false);
                if(created.Version.File.Id!=id||created.Preview.Hash!=pending.Hash)throw new InvalidDataException("Pending HMI upload verification failed.");
                uploaded=true;
                // Another PC may have published while we were uploading. Do
                // not claim our image is the latest until a fresh listing.
                Recheck(review);
                remote=await io.ReadLatest(p,ct).ConfigureAwait(false);
                if (remote is null) throw new InvalidOperationException("Preview publication not yet visible; review again.");
                concurrent=remote.Version!=created.Version;
            }
        } else if (remote is null) throw new InvalidOperationException("No cloud preview to download.");
        if (remote is not null) {
            Recheck(review);
            if (await VerifyHead(state,ct).ConfigureAwait(false)!=review.GraphStamp) throw new InvalidOperationException("Cloud profiles changed during preview sync.");
            Recheck(review);ct.ThrowIfCancellationRequested();
            // Network requests can take time while the engine captures independently.
            // Reject a newly captured or newly cached image rather than replace
            // its display state under an older reviewed snapshot.
            if(CloudPreview.ReadLocal(store,p,true)?.Hash!=review.LocalHash || CloudPreview.ReadCached(store,p)?.Hash!=review.CachedHash)
                throw new InvalidOperationException("Preview changed during transfer; review again.");
            // Separate cache: never overwrites or promotes a local capture.
            store.InstallCloudPreview(p,remote.Preview);cached=true;
            if (retentionApproved && !concurrent) {
                Recheck(review);
                removed=await io.Prune(p,remote.Version,ct).ConfigureAwait(false);
            }
        }
        if(pending is not null) GooglePreviewIntent.Complete(store,pending);
        return new(uploaded,cached,concurrent,removed);
    }
    // Explicit recovery. No automatic new ID, no retry of a different capture,
    // no upload after account/consent/baseline or endpoint changes. No pruning
    // in recovery: deletion needs a separate fresh review.
    internal async Task<GooglePreviewResult> RecoverAsync(bool explicitApproval,CancellationToken ct,GooglePreviewIntent? expectedIntent=null,bool automatic=false)
    {
        if(!explicitApproval)throw new InvalidOperationException("Explicit HMI recovery required.");
        using var operation=GoogleOperationLease.Acquire(store);
        var intent=GooglePreviewIntent.Read(store)??throw new InvalidOperationException("No pending HMI upload.");
        if(expectedIntent is not null && intent!=expectedIntent)throw new InvalidOperationException("Pending HMI upload changed; review again.");
        if(intent.Account!=account)throw new InvalidOperationException("Pending HMI upload belongs to another account.");
        var (state,profile)=Context(intent.Profile.Id);
        if(state.Generation!=intent.Generation||state.BaselineCommitId!=intent.BaselineId||profile!=intent.Profile)
            throw new InvalidOperationException("Pending HMI review is stale; abandon or review cloud inventory.");
        var stamp=await VerifyHead(state,ct).ConfigureAwait(false);
        var review=new GooglePreviewReview(account,state.Generation,intent.BaselineId,stamp,profile,null,null);
        var p=profile.AsLocalWithoutPassword();
        var published=await io.Find(p,intent.Id,ct).ConfigureAwait(false);
        bool uploaded=false;
        if(published is null){
            var local=CloudPreview.ReadLocal(store,p,true);
            if(local is null||local.Hash!=intent.Hash){
                if(!automatic)throw new InvalidOperationException("Original capture unavailable; do not retry with a different image.");
                // Exact immutable ID is absent and original bytes are gone.
                // Retire only the local retry; do not delete any cloud object.
                Recheck(review);ct.ThrowIfCancellationRequested();
                GooglePreviewIntent.Complete(store,intent);
                return new(false,false,false,0);
            }
            Recheck(review);ct.ThrowIfCancellationRequested();
            published=await io.Publish(p,local,intent.Id,ct).ConfigureAwait(false);uploaded=true;
        }
        if(published.Version.File.Id!=intent.Id||published.Preview.Hash!=intent.Hash)throw new InvalidDataException("Pending HMI upload verification failed.");
        var latest=await io.ReadLatest(p,ct).ConfigureAwait(false)??throw new InvalidOperationException("HMI publication not visible; review again.");
        Recheck(review);
        if(await VerifyHead(state,ct).ConfigureAwait(false)!=stamp)throw new InvalidOperationException("Cloud profiles changed during HMI recovery.");
        Recheck(review);ct.ThrowIfCancellationRequested();
        bool cached=false;
        if(!automatic || (CloudPreview.ReadLocal(store,p,true) is null&&CloudPreview.ReadCached(store,p) is null)){
            store.InstallCloudPreview(p,latest.Preview);cached=true;
        }
        if(automatic)new GooglePreviewObservation(intent.Hash,latest.Preview.Hash,CloudPreview.VisualSample(latest.Preview.Png)).Save(store,account,p);
        GooglePreviewIntent.Complete(store,intent);
        return new(uploaded,cached,latest.Version!=published.Version,0);
    }

}
