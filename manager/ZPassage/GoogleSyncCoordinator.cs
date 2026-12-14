// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Security.Cryptography;

namespace ZPassage;

// Deliberately internal and not connected to WinUI yet. The review contains
// only whitelist data, never the live Configuration (which contains secrets).
internal sealed record GoogleSyncIo(
    Func<CancellationToken,Task<GoogleConfigCommit[]>> ReadGraph,
    Func<CancellationToken,Task<bool>> HasLegacy,
    Func<CancellationToken,Task<string>> Allocate,
    Func<GoogleConfigCommit,CancellationToken,Task> Publish,
    Func<GoogleConfigCommit[],string,GoogleConfigCommit,CancellationToken,Task>? RemoveCovered=null,Action? EnsureAuthorized=null);
internal sealed record GoogleSyncReview(string Account,long Generation,string GraphStamp,
    CloudConfiguration Local,string[] LocallyRemovedPlcIds,GoogleConfigCommit[] Graph,GoogleSyncState State,
    CloudBranchPlan Branches,SyncPlan? Merge,
    IReadOnlyDictionary<string,string> BranchChoices,IReadOnlyDictionary<string,SyncChoice> LocalChoices,
    bool RequiresDestructiveApproval,bool CanAdoptExistingHead);

internal sealed class GoogleSyncCoordinator
{
    private readonly ProfileStore store;
    private readonly string account;
    private readonly GoogleSyncIo io;
    private readonly Func<string,bool> hmiActive;
    internal GoogleDriveTransport.AccountProfile? AccountProfile { get; private init; }
    internal GoogleSyncCoordinator(ProfileStore store,string verifiedAccount,GoogleSyncIo io,Func<string,bool> hmiActive)
    { this.store=store; account=verifiedAccount; this.io=io; this.hmiActive=hmiActive; }
    internal static async Task<GoogleSyncCoordinator> OpenAsync(ProfileStore store,GoogleDesktopClient client,CancellationToken ct)
    {
        var session=await GoogleDriveTransport.OpenBoundAsync(store,client,ct).ConfigureAwait(false);
        return FromSession(store,session.AccountKey,session.Transport);
    }
    internal static GoogleSyncCoordinator FromSession(ProfileStore store,string verifiedAccount,GoogleDriveTransport drive)
    {
        var io=new GoogleSyncIo(drive.ReadCommitsAsync,
            async token => await drive.ReadConfigurationAsync(token).ConfigureAwait(false) is not null,
            token => drive.AllocateCommitIdAsync(true,token),
            async (commit,token) => { await drive.CreateCommitAsync(commit,true,token).ConfigureAwait(false); },
            (graph,checkpoint,candidate,token)=>drive.DeleteCoveredCommitAsync(graph,checkpoint,candidate,true,token),drive.EnsureCurrentAuthorization);
        return new(store,verifiedAccount,io,id=>SessionSignals.Read(id)!=SessionState.Offline){AccountProfile=drive.Profile};
    }
    internal GoogleSyncState Bind(bool explicitConsent) {
        using var operation=GoogleOperationLease.Acquire(store);
        io.EnsureAuthorized?.Invoke();
        return GoogleSyncState.Bind(store,account,explicitConsent);
    }
    internal GoogleSyncState SetPreviewConsent(bool enabled) {
        using var operation=GoogleOperationLease.Acquire(store);
        var state=State();
        if(enabled) GooglePreviewIntent.RequireEmpty(store);
        if(state.PreviewConsent==enabled)return state;
        return GoogleSyncState.SetPreviewConsent(store,account,state.Generation,enabled);
    }
    internal GoogleSyncState SwitchAccount(string expectedAccount,long expectedGeneration,bool explicitConsent){
        using var operation=GoogleOperationLease.Acquire(store);
        io.EnsureAuthorized?.Invoke();
        return GoogleSyncState.SwitchBinding(store,account,expectedAccount,expectedGeneration,explicitConsent);
    }
    internal string AccountKey=>account;
    internal GoogleSyncState? InspectState(){io.EnsureAuthorized?.Invoke();return GoogleSyncState.Load(store,account);}
    private GoogleSyncState State() => InspectState() ?? throw new InvalidOperationException("Profile sync consent not recorded.");
    private CloudConfiguration Local() => GoogleSyncFinalization.Projection(CloudConfiguration.FromLocal(store.ReadForSync()));
    private (CloudConfiguration Projection, string[] Removals) ReviewLocal()
    {
        var current = store.ReadForSync();
        return (GoogleSyncFinalization.Projection(CloudConfiguration.FromLocal(current)),
            current.LocallyRemovedPlcIds.OrderBy(id => id, StringComparer.Ordinal).ToArray());
    }
    // Read the legacy singleton even when a graph exists. Never silently migrate
    // or overwrite unreviewed cloud data from an older experimental protocol.
    private async Task<GoogleConfigCommit[]> ReadGraph(CancellationToken ct)
    {
        if (await io.HasLegacy(ct).ConfigureAwait(false)) throw new InvalidOperationException("Legacy cloud configuration requires explicit migration.");
        var graph=await io.ReadGraph(ct).ConfigureAwait(false);
        _=GoogleConfigCommit.Heads(graph); return graph;
    }
    internal static string Stamp(GoogleConfigCommit[] graph)
    {
        _=GoogleConfigCommit.Heads(graph);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var node in graph.OrderBy(c=>c.Id,StringComparer.Ordinal)) hash.AppendData(SHA256.HashData(node.Serialize()));
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    private static Configuration AsLocal(CloudConfiguration value) => new() {
        Language=value.Language,Theme=value.Theme,AutoReconnect=value.AutoReconnect,RetrySeconds=value.RetrySeconds,
        RetryLimit=value.RetryLimit,Profiles=value.Profiles.Select(p=>p.AsLocalWithoutPassword()).ToList()
    };
    private static bool SameCloud(CloudConfiguration left,CloudConfiguration right) =>
        GoogleSyncFinalization.SameProjection(left,right) && left.DeletedIds.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(right.DeletedIds.OrderBy(x=>x,StringComparer.Ordinal));
    private static string[] Destructive(CloudConfiguration from,CloudConfiguration to)
    {
        var target=to.Profiles.ToDictionary(p=>p.Id,StringComparer.Ordinal);
        return from.Profiles.Where(p=>!target.TryGetValue(p.Id,out var next) || next.Ip!=p.Ip || next.Port!=p.Port)
            .Select(p=>p.Id).ToArray();
    }
    private static GoogleConfigCommit? PublishedPending(GoogleSyncState state,GoogleConfigCommit[] graph)
    {
        if (state.PendingCommit is null) return null;
        var index=GoogleConfigGraph.Validate(graph);
        if(!index.Nodes.ContainsKey(state.PendingCommit.Id))return null;
        if(!index.MatchesPublication(state.PendingCommit))throw new InvalidDataException("Pending cloud ID contains different bytes.");
        return state.PendingCommit;
    }
    private static GoogleSyncReview BuildReview(GoogleSyncState state,CloudConfiguration local,string[] removals,GoogleConfigCommit[] graph,
        IReadOnlyDictionary<string,string>? branchChoices=null,IReadOnlyDictionary<string,SyncChoice>? localChoices=null)
    {
        GoogleSyncFinalization.VerifyGraphAnchor(state,graph);
        if (state.PendingCommit is not null && (state.PendingLocalSnapshot is null || PublishedPending(state,graph) is null))
            throw new InvalidOperationException("Pending publication not verified; recover original intent first.");
        var bChoices=branchChoices?.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal) ?? new Dictionary<string,string>(StringComparer.Ordinal);
        var lChoices=localChoices?.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal) ?? new Dictionary<string,SyncChoice>(StringComparer.Ordinal);
        var branches=GoogleBranchMerge.Plan(graph,bChoices);
        var snapshot = AsLocal(local) with { LocallyRemovedPlcIds = removals.ToList() };
        // A verified in-flight publication is an earlier edit from this PC.
        // If another edit occurred during publication, compare it to that intent's
        // original local snapshot rather than treating it as first contact.
        var mergeBase=state.Baseline;
        if (state.PendingCommit is not null && state.PendingLocalSnapshot is { } pendingLocal &&
            !GoogleSyncFinalization.SameProjection(local,pendingLocal) &&
            !GoogleSyncFinalization.SameProjection(local,state.PendingCommit.Configuration))
            mergeBase=pendingLocal;
        SyncPlan? merge=branches.Conflicts.Count==0 ? GoogleSyncMerge.Plan(snapshot,branches.Configuration,mergeBase,lChoices) : null;
        var target=merge?.Cloud;
        bool destructive=target is not null && (Destructive(local,target).Length!=0 || graph.Where(c=>branches.Heads.Contains(c.Id)).Any(c=>Destructive(c.Configuration,target).Length!=0));
        bool adopt=target is not null && branches.Heads.Length==1 && SameCloud(graph.Single(c=>c.Id==branches.Heads[0]).Configuration,target);
        return new(state.Account,state.Generation,Stamp(graph),local,removals,graph,state,branches,merge,bChoices,lChoices,destructive,adopt);
    }
    // Resolve genuine competing edits deterministically. A local uncommitted edit
    // wins over a conflicting cloud value; concurrent cloud heads use a stable ID
    // order (IDs are NOT timestamps). Explicit deletion markers always win.
    internal GoogleSyncReview ResolveAutomatically(GoogleSyncReview review)
    {
        if (review.Branches.Conflicts.Count != 0) {
            var choices = review.Branches.Conflicts.ToDictionary(c=>c.Key,
                c=>c.CandidateHeads.OrderBy(id=>id,StringComparer.Ordinal).Last(),StringComparer.Ordinal);
            review=Resolve(review,choices,null);
        }
        if (review.Merge is null) throw new InvalidOperationException("Automatic cloud merge unavailable.");
        if (review.Merge.Conflicts.Any(c=>c.Kind=="RemoteConfigurationMissing"))
            throw new InvalidOperationException("Cloud configuration missing; preserve local data and retry.");
        if (review.Merge.Conflicts.Count != 0) {
            var choices=review.Merge.Conflicts.ToDictionary(c=>c.Key,c=>SyncChoice.Local,StringComparer.Ordinal);
            review=Resolve(review,review.BranchChoices,choices);
        }
        return review;
    }
    // Reconcile an interrupted upload without asking the user. Never discard a
    // durable intent or overwrite newer local changes to complete an old intent.
    internal async Task RecoverAutomaticallyAsync(CancellationToken ct)
    {
        var state=State();
        if (state.PendingCommit is not { } pending) return;
        if (state.PendingLocalSnapshot is not { } expected)
            throw new InvalidOperationException("Unsupported legacy pending intent.");
        using (var operation=GoogleOperationLease.Acquire(store)) {
            GooglePreviewIntent.RequireEmpty(store);
            var graph=await ReadGraph(ct).ConfigureAwait(false);
            GoogleSyncFinalization.VerifyGraphAnchor(state,graph);
            if (PublishedPending(state,graph) is null) {
                if (state.PendingAdoption) throw new InvalidOperationException("Previously existing cloud object missing.");
                _=GoogleConfigCommit.Heads(graph.Append(pending));
                if (State().Generation!=state.Generation) throw new InvalidOperationException("Pending intent changed; retry.");
                ct.ThrowIfCancellationRequested();
                await io.Publish(pending,ct).ConfigureAwait(false);
                graph=await ReadGraph(ct).ConfigureAwait(false);
                if (PublishedPending(state,graph) is null) throw new InvalidOperationException("Publication not yet visible; retry.");
            }
            var local=Local();
            var heads=GoogleConfigCommit.Heads(graph);
            if (heads.Length==1 && heads[0]==pending.Id &&
                (GoogleSyncFinalization.SameProjection(local,expected)||GoogleSyncFinalization.SameProjection(local,pending.Configuration))) {
                RequireNoAffectedHmi(local,pending.Configuration);
                ct.ThrowIfCancellationRequested();
                GoogleSyncState.CompletePending(store,account,state.Generation,graph);
            }
            // Otherwise the next automatic review merges the verified publication
            // and newer local data, and supersedes the old journal atomically.
        }
    }
    internal async Task<GoogleSyncReview> PrepareAsync(CancellationToken ct)
    {
        var state=State(); // consent and binding before any Drive reads
        var graph=await ReadGraph(ct).ConfigureAwait(false);
        var (local, removals) = ReviewLocal();
        return BuildReview(state,local,removals,graph);
    }
    // Resolve on the reviewed snapshot. A new cloud listing cannot change the
    // meaning of a head choice between presenting it and confirming it.
    internal GoogleSyncReview Resolve(GoogleSyncReview review,IReadOnlyDictionary<string,string>? branchChoices,
        IReadOnlyDictionary<string,SyncChoice>? localChoices)
    {
        if (review.Account!=account || review.GraphStamp!=Stamp(review.Graph)) throw new InvalidOperationException("Review no longer valid.");
        return BuildReview(review.State,review.Local,review.LocallyRemovedPlcIds,review.Graph,branchChoices,localChoices);
    }
    private void RequireNoAffectedHmi(CloudConfiguration local,CloudConfiguration target)
    {
        if (Destructive(local,target).Any(hmiActive)) throw new InvalidOperationException("Close affected HMI windows before applying sync.");
        // Early per-profile check. ProfileStore also guards the actual destructive
        // local write against running/starting installed HMI processes.
    }
    internal async Task<GoogleSyncState> ApplyAsync(GoogleSyncReview review,bool explicitReview,
        bool destructiveApproved,CancellationToken ct)
    {
        if (!explicitReview || review.Account!=account || review.Merge?.Cloud is null || review.Merge.Conflicts.Count!=0)
            throw new InvalidOperationException("Explicit resolved review required.");
        using var operation=GoogleOperationLease.Acquire(store);
        GooglePreviewIntent.RequireEmpty(store);
        var state=State();
        if (state.Generation!=review.Generation) throw new InvalidOperationException("Sync state changed; review again.");
        var graph=await ReadGraph(ct).ConfigureAwait(false);
        var (local, removals) = ReviewLocal();
        if (Stamp(graph)!=review.GraphStamp || !GoogleSyncFinalization.SameProjection(local,review.Local) ||
            !removals.SequenceEqual(review.LocallyRemovedPlcIds, StringComparer.Ordinal))
            throw new InvalidOperationException("PLC or cloud data changed; review again.");
        var fresh=BuildReview(state,local,removals,graph,review.BranchChoices,review.LocalChoices);
        var target=fresh.Merge?.Cloud ?? throw new InvalidOperationException("Resolve conflicts first.");
        if (!SameCloud(target,review.Merge.Cloud)) throw new InvalidOperationException("Resolved target changed; review again.");
        if (fresh.RequiresDestructiveApproval && !destructiveApproved) throw new InvalidOperationException("Destructive changes require approval.");
        RequireNoAffectedHmi(local,target);
        ct.ThrowIfCancellationRequested();
        if (fresh.CanAdoptExistingHead) {
            state=state.PendingCommit is null
                ? GoogleSyncState.StageExistingHead(store,account,state.Generation,graph,local,destructiveApproved)
                : GoogleSyncState.SupersedeWithExistingHead(store,account,state.Generation,graph,local,true,destructiveApproved);
        } else {
            // Check limits BEFORE requesting a generated Drive ID. No unbounded
            // growth or automatic deletion of an ancestor still used by a PC.
            var probe=new GoogleConfigCommit {Id="capacity-"+Guid.NewGuid().ToString("N"),Parents=fresh.Branches.Heads,Configuration=target};
            _=GoogleConfigCommit.Heads(graph.Append(probe));
            // Reserve the longest allowed ID for size-limit calculations.
            _=GoogleConfigCommit.Heads(graph.Append(probe with {Id=new string('x',256)}));
            var id=await io.Allocate(ct).ConfigureAwait(false);
            var commit=probe with {Id=id};
            ct.ThrowIfCancellationRequested();
            state=state.PendingCommit is null
                ? GoogleSyncState.StageCommit(store,account,state.Generation,commit,local,graph,destructiveApproved)
                : GoogleSyncState.SupersedePending(store,account,state.Generation,commit,graph,local,true,destructiveApproved);
            // Durable exact intent is recorded before any upload.
            await io.Publish(commit,ct).ConfigureAwait(false);
        }
        // Fresh listing is mandatory; concurrent branches leave the journal
        // intact. No mutex is held over a network call.
        var verified=await ReadGraph(ct).ConfigureAwait(false);
        RequireNoAffectedHmi(Local(),state.PendingCommit!.Configuration);
        ct.ThrowIfCancellationRequested();
        return GoogleSyncState.CompletePending(store,account,state.Generation,verified);
    }
    internal async Task<bool> TryRecoverNonDestructiveAsync(CancellationToken ct)
    {
        var state=State();var pending=state.PendingCommit;var expected=state.PendingLocalSnapshot;
        if(pending is null)return true;
        if(expected is null)return false;
        try{GoogleSyncFinalization.VerifyLocalChanges(pending.Configuration,expected,false);}
        catch(InvalidOperationException){return false;}
        var local=Local();
        if(!GoogleSyncFinalization.SameProjection(local,expected)&&!GoogleSyncFinalization.SameProjection(local,pending.Configuration))return false;
        var graph=await ReadGraph(ct).ConfigureAwait(false);
        GoogleSyncFinalization.VerifyGraphAnchor(state,graph);
        // A deletion/endpoint change can also be destructive to an older cloud
        // parent even when the local snapshot is already updated. Do not auto-approve it.
        foreach(var id in pending.Parents){
            var parent=graph.SingleOrDefault(c=>c.Id==id);
            if(parent is null||Destructive(parent.Configuration,pending.Configuration).Length!=0)return false;
        }
        if(state.Baseline is not null&&Destructive(state.Baseline,pending.Configuration).Length!=0)return false;
        try{await RecoverAsync(true,ct,state.Generation).ConfigureAwait(false);return true;}
        catch(InvalidOperationException){return false;}
    }
    // Explicit recovery; if local data diverged, a verified pending publication
    // can be re-reviewed with PrepareAsync rather than automatically overwriting.
    internal async Task<GoogleSyncState> RecoverAsync(bool explicitReview,CancellationToken ct,long? expectedGeneration=null)
    {
        if (!explicitReview) throw new InvalidOperationException("Explicit recovery required.");
        using var operation=GoogleOperationLease.Acquire(store);
        GooglePreviewIntent.RequireEmpty(store);
        var state=State();
        if(expectedGeneration is not null && state.Generation!=expectedGeneration)throw new InvalidOperationException("Pending profile intent changed; review again.");
        var pending=state.PendingCommit ?? throw new InvalidOperationException("No pending intent.");
        var expected=state.PendingLocalSnapshot ?? throw new InvalidOperationException("Legacy pending intent requires migration.");
        var graph=await ReadGraph(ct).ConfigureAwait(false);
        GoogleSyncFinalization.VerifyGraphAnchor(state,graph);
        var local=Local();
        if (!GoogleSyncFinalization.SameProjection(local,expected) && !GoogleSyncFinalization.SameProjection(local,pending.Configuration))
            throw new InvalidOperationException("Local profiles changed; review required.");
        RequireNoAffectedHmi(local,pending.Configuration);
        if (PublishedPending(state,graph) is null) {
            if (state.PendingAdoption) throw new InvalidOperationException("Previously existing cloud object missing; do not recreate.");
            _=GoogleConfigCommit.Heads(graph.Append(pending)); // all parents still present; capacity and deletion rules
            if (State().Generation!=state.Generation) throw new InvalidOperationException("Pending intent changed; review required.");
            ct.ThrowIfCancellationRequested();
            await io.Publish(pending,ct).ConfigureAwait(false);
        }
        graph=await ReadGraph(ct).ConfigureAwait(false);
        RequireNoAffectedHmi(Local(),pending.Configuration);
        ct.ThrowIfCancellationRequested();
        return GoogleSyncState.CompletePending(store,account,state.Generation,graph);
    }
    // Separate, explicitly reviewed maintenance. Never delete on ordinary sync.
    // Keep local state anchored at the sole verified head before compaction.
    private GoogleRetentionReview RetentionReview(GoogleSyncState state,GoogleConfigCommit[] graph)
    {
        GooglePreviewIntent.RequireEmpty(store);
        if(state.PendingCommit is not null||state.Baseline is null||state.BaselineCommitId is null)
            throw new InvalidOperationException("Complete profile synchronization before history maintenance.");
        GoogleSyncFinalization.VerifyGraphAnchor(state,graph);
        var plan=GoogleConfigRetention.Plan(graph);
        if(plan.HeadId!=state.BaselineCommitId||!GoogleSyncFinalization.SameProjection(Local(),state.Baseline))
            throw new InvalidOperationException("Reconcile local and cloud configuration before history maintenance.");
        return new(account,state.Generation,Stamp(graph),plan);
    }
    internal async Task<GoogleRetentionReview> PrepareRetentionAsync(CancellationToken ct)
    {
        var state=State();
        return RetentionReview(state,await ReadGraph(ct).ConfigureAwait(false));
    }
    private async Task<(GoogleSyncState State,GoogleConfigCommit[] Graph,GoogleRetentionReview Fresh)> VerifyRetentionAsync(GoogleRetentionReview review,ConfigRetentionAction action,bool explicitApproval,CancellationToken ct)
    {
        if(!explicitApproval||review.Account!=account||review.Plan.Action!=action)throw new InvalidOperationException("Explicit history maintenance review required.");
        var state=State();var graph=await ReadGraph(ct).ConfigureAwait(false);var fresh=RetentionReview(state,graph);
        if(fresh.Generation!=review.Generation||fresh.GraphStamp!=review.GraphStamp||fresh.Plan.Action!=action||fresh.Plan.HeadId!=review.Plan.HeadId||!fresh.Plan.CoveredIds.SequenceEqual(review.Plan.CoveredIds))
            throw new InvalidOperationException("History maintenance review changed; review again.");
        return(state,graph,fresh);
    }
    internal async Task<GoogleSyncState> PublishCheckpointAsync(GoogleRetentionReview review,bool explicitApproval,CancellationToken ct)
    {
        using var operation=GoogleOperationLease.Acquire(store);
        var (state,graph,_)=await VerifyRetentionAsync(review,ConfigRetentionAction.CreateCheckpoint,explicitApproval,ct).ConfigureAwait(false);
        // Preflight worst-case allocated ID length before requesting a new ID.
        _=GoogleConfigRetention.CreateCheckpoint(graph,"capacity-"+Guid.NewGuid().ToString("N")+new string('x',215));
        var id=await io.Allocate(ct).ConfigureAwait(false);var checkpoint=GoogleConfigRetention.CreateCheckpoint(graph,id);
        var local=Local();
        if(!GoogleSyncFinalization.SameProjection(local,checkpoint.Configuration))throw new InvalidOperationException("Local data changed; review again.");
        ct.ThrowIfCancellationRequested();
        state=GoogleSyncState.StageCommit(store,account,state.Generation,checkpoint,local,graph,false);
        await io.Publish(checkpoint,ct).ConfigureAwait(false);
        var verified=await ReadGraph(ct).ConfigureAwait(false);ct.ThrowIfCancellationRequested();
        return GoogleSyncState.CompletePending(store,account,state.Generation,verified);
    }
    internal async Task<GoogleRetentionResult> PruneReviewedHistoryAsync(GoogleRetentionReview review,bool explicitApproval,CancellationToken ct)
    {
        using var operation=GoogleOperationLease.Acquire(store);
        var (_,graph,fresh)=await VerifyRetentionAsync(review,ConfigRetentionAction.PruneCovered,explicitApproval,ct).ConfigureAwait(false);
        var remove=io.RemoveCovered??throw new InvalidOperationException("History deletion transport unavailable.");
        var candidates=GoogleConfigRetention.Covered(graph,fresh.Plan.HeadId!);
        // Small reviewed batch; each object is reverified by exact ID and bytes
        // at the transport boundary. No deletion of the checkpoint or unknown
        // concurrent commits. A different graph requires a new review.
        var batch=candidates.Take(GoogleConfigRetention.PruneBatchLimit).ToArray();
        foreach(var candidate in batch){ct.ThrowIfCancellationRequested();await remove(graph,fresh.Plan.HeadId!,candidate,ct).ConfigureAwait(false);}
        var deleted=batch.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
        var expected=graph.Where(x=>!deleted.Contains(x.Id)).ToArray();
        var remaining=await ReadGraph(ct).ConfigureAwait(false);
        bool changed=Stamp(expected)!=Stamp(remaining);
        return new(batch.Count(c=>remaining.All(x=>x.Id!=c.Id)),remaining.Count(x=>candidates.Any(c=>c.Id==x.Id)),changed);
    }

}
