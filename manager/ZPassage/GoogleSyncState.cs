// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ZPassage;

// Local workspace binding. No tokens, email addresses, passwords or preview bytes.
// One active binding per local profile database. Each explicit reconnection
// starts from the current cloud data and the current local profiles.
internal sealed class GoogleWorkspaceAccountMismatchException : InvalidOperationException
{
    internal GoogleWorkspaceAccountMismatchException() : base("Local PLC workspace is bound to a different Google account.") {}
}

internal sealed record GoogleSyncState
{
    [JsonRequired] public int Schema { get; init; } = 1;
    [JsonRequired] public string Account { get; init; } = "";
    [JsonRequired] public long Generation { get; init; }
    [JsonRequired] public bool PreviewConsent { get; init; }
    [JsonRequired] public CloudConfiguration? Baseline { get; init; }
    // Optional for legacy migration. Retain exact pending data through verified
    // completion; never discard on timeout.
    public GoogleConfigCommit? PendingCommit { get; init; }
    public string? BaselineCommitId { get; init; }
    public CloudConfiguration? PendingLocalSnapshot { get; init; }
    // An adoption references a pre-existing cloud object; never recreate it
    // if it disappears after staging. False is the legacy upload intent.
    public bool PendingAdoption { get; init; }
    internal const string FileName = "google-sync-state.local.json";
    private const int MaxBytes = 2 * CloudConfiguration.MaxBytes + GoogleConfigCommit.MaxBytes + 65536;
    private static readonly JsonSerializerOptions Json = new() {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 24
    };
    internal static string AccountKey(string clientId, string permissionId)
    {
        if (string.IsNullOrWhiteSpace(clientId) || clientId.Length > 512 || clientId.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(permissionId) || permissionId.Length > 256 || permissionId.Any(char.IsControl))
            throw new InvalidDataException("Invalid Google identity.");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clientId + "\n" + permissionId))).ToLowerInvariant();
    }
    private static void ValidateKey(string key)
    {
        if (key is null || !Regex.IsMatch(key, @"\A[a-f0-9]{64}\z")) throw new InvalidDataException("Invalid account binding.");
    }
    private void Validate()
    {
        ValidateKey(Account);
        if (Schema != 1 || Generation < 0) throw new InvalidDataException("Invalid sync state.");
        if (Baseline is not null) _ = Baseline.Serialize();
        if (BaselineCommitId is not null && (!GoogleConfigCommit.ValidId(BaselineCommitId) || Baseline is null))
            throw new InvalidDataException("Invalid baseline anchor.");
        if (PendingLocalSnapshot is not null) {
            if (PendingCommit is null || PendingLocalSnapshot.Schema != 1) throw new InvalidDataException("Invalid pending local snapshot.");
            _ = PendingLocalSnapshot.Serialize();
        }
        if (PendingAdoption && (PendingCommit is null || PendingLocalSnapshot is null)) throw new InvalidDataException("Invalid pending adoption.");
        if (PendingCommit is not null) {
            _ = PendingCommit.Serialize();
            var deleted = PendingCommit.Configuration.DeletedIds.ToHashSet(StringComparer.Ordinal);
            if (Baseline is not null && Baseline.DeletedIds.Any(id => !deleted.Contains(id)))
                throw new InvalidDataException("Pending commit discarded deletion history.");
        }
    }
    private static string PathFor(ProfileStore store) => Path.Combine(store.Root, FileName);
    private static GoogleSyncState? Read(ProfileStore store) => ReadPath(PathFor(store));
    private static GoogleSyncState? ReadPath(string path)
    {
        // Missing file alone is first contact; corrupt/denied access is NOT first contact.
        FileStream file;
        try { file = File.OpenRead(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (file) {
            if (file.Length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid sync state size.");
            using var doc = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 24 });
            var state = doc.RootElement.Deserialize<GoogleSyncState>(Json) ?? throw new InvalidDataException("Invalid sync state.");
            if (state.Baseline is not null) {
                var baseline = CloudConfiguration.Parse(Encoding.UTF8.GetBytes(doc.RootElement.GetProperty("baseline").GetRawText()));
                if (baseline.Schema != 2) throw new InvalidDataException("Invalid stored baseline schema.");
                state = state with { Baseline = baseline };
            }
            if (state.PendingCommit is not null) {
                var pending = GoogleConfigCommit.Parse(Encoding.UTF8.GetBytes(doc.RootElement.GetProperty("pending_commit").GetRawText()));
                state = state with { PendingCommit = pending };
            }
            if (state.PendingLocalSnapshot is not null) {
                var local = CloudConfiguration.Parse(Encoding.UTF8.GetBytes(doc.RootElement.GetProperty("pending_local_snapshot").GetRawText()));
                state = state with { PendingLocalSnapshot = local };
            }
            state.Validate(); return state;
        }
    }
    private static T Locked<T>(ProfileStore store, Func<T> work)
    {
        string root = Path.GetFullPath(store.Root).ToUpperInvariant();
        string suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)));
        using var mutex = new Mutex(false, "Local\\ZeleTech.ZPassage.GoogleSync." + suffix);
        bool held = false;
        try {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(3)); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("Google sync state busy.");
            return work();
        } finally { if (held) mutex.ReleaseMutex(); }
    }
    private static void Write(ProfileStore store, GoogleSyncState state) => WritePath(PathFor(store),state);
    private static void WritePath(string path,GoogleSyncState state)
    {
        state.Validate(); var bytes = JsonSerializer.SerializeToUtf8Bytes(state, Json);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Sync state too large.");
        ProfileStore.AtomicWrite(path, bytes);
    }
    private static GoogleSyncState? RequireSame(GoogleSyncState? state, string account)
    {
        ValidateKey(account);
        if (state is not null && state.Account != account) throw new GoogleWorkspaceAccountMismatchException();
        return state;
    }
    internal static GoogleSyncState? Load(ProfileStore store, string verifiedAccount) =>
        Locked(store, () => RequireSame(Read(store), verifiedAccount));
    internal static GoogleSyncState Bind(ProfileStore store, string verifiedAccount, bool explicitConsent) => Locked(store, () => {
        if (!explicitConsent) throw new InvalidOperationException("Explicit profile sync consent required.");
        var existing = RequireSame(Read(store), verifiedAccount);
        if (existing is not null) return existing;
        store.ClearSyncRemovalIntents();
        var initial = new GoogleSyncState { Account = verifiedAccount };
        Write(store, initial); return initial;
    });
    // Local state only. Caller pins the newly verified authorization and holds GoogleOperationLease.
    internal static GoogleSyncState? InspectLocalBinding(ProfileStore store) => Locked(store,()=>Read(store));

    // The caller holds GoogleOperationLease and has no active local authorization.
    // This discards local history only. The next connection reads the live cloud.
    internal static void ResetLocalWorkspace(ProfileStore store) => Locked(store, () =>
    {
        store.ClearSyncRemovalIntents();
        GooglePreviewIntent.ForgetLocalRetry(store);
        File.Delete(PathFor(store));
        return true;
    });

    internal static GoogleSyncState SwitchBinding(ProfileStore store,string verifiedAccount,string expectedAccount,long expectedGeneration,bool explicitConsent) => Locked(store,()=>{
        if(!explicitConsent)throw new InvalidOperationException("Explicit account switch consent required.");
        ValidateKey(verifiedAccount);
        var current=Read(store)??throw new InvalidOperationException("Workspace binding missing.");
        if(current.Account!=expectedAccount||current.Generation!=expectedGeneration||current.Account==verifiedAccount)
            throw new InvalidOperationException("Workspace changed; review again.");
        if(current.PendingCommit is not null)throw new InvalidOperationException("Recover original account's pending commit first.");
        GooglePreviewIntent.RequireEmpty(store);
        store.ClearSyncRemovalIntents();
        var next = new GoogleSyncState { Account = verifiedAccount, Generation = checked(current.Generation + 1) };
        Write(store,next);return next;
    });
    private static GoogleSyncState Update(ProfileStore store, string account, long expectedGeneration,
        Func<GoogleSyncState, GoogleSyncState> change) => Locked(store, () => {
        var current = RequireSame(Read(store), account) ?? throw new InvalidOperationException("Google sync consent not recorded.");
        if (current.Generation != expectedGeneration) throw new InvalidOperationException("Sync state changed; replan required.");
        var next = change(current) with { Generation = checked(current.Generation + 1) };
        Write(store, next); return next;
    });
    internal static GoogleSyncState SetPreviewConsent(ProfileStore store, string account, long generation, bool consent) =>
        Update(store, account, generation, state => {
            if (state.PendingCommit is not null) throw new InvalidOperationException("Recover pending commit first.");
            return state with { PreviewConsent = consent };
        });
    internal static GoogleSyncState StageCommit(ProfileStore store, string account, long generation,
        GoogleConfigCommit commit, CloudConfiguration expectedLocal, GoogleConfigCommit[] verifiedGraph,
        bool destructiveChangesApproved) => Locked(store, () => {
        var state = RequireSame(Read(store), account) ?? throw new InvalidOperationException("Google sync consent not recorded.");
        if (state.Generation != generation) throw new InvalidOperationException("Sync state changed; replan required.");
        if (state.PendingCommit is not null) throw new InvalidOperationException("Recover pending commit first.");
        var canonical = GoogleConfigCommit.Parse(commit.Serialize());
        var local = GoogleSyncFinalization.Projection(expectedLocal);
        GoogleSyncFinalization.VerifyStage(state, canonical, verifiedGraph, local, destructiveChangesApproved);
        return store.GuardSyncSnapshot(local, null, () => {
            var next = state with { PendingCommit = canonical, PendingLocalSnapshot = local, Generation = checked(generation + 1) };
            Write(store, next); return next;
        });
    });
    // No-op/read-only sync: adopt an already verified sole head rather than
    // growing the immutable history. Same crash journal as a new upload.
    internal static GoogleSyncState StageExistingHead(ProfileStore store, string account, long generation,
        GoogleConfigCommit[] verifiedGraph, CloudConfiguration expectedLocal, bool destructiveChangesApproved) => Locked(store, () => {
        var state = RequireSame(Read(store), account) ?? throw new InvalidOperationException("Google sync consent not recorded.");
        if (state.Generation != generation || state.PendingCommit is not null) throw new InvalidOperationException("Sync state changed; recover pending commit first.");
        var heads = GoogleConfigCommit.Heads(verifiedGraph);
        GoogleSyncFinalization.VerifyGraphAnchor(state, verifiedGraph);
        if (heads.Length != 1) throw new InvalidOperationException("A sole verified cloud head is required.");
        var head = GoogleConfigCommit.Parse(verifiedGraph.Single(c=>c.Id==heads[0]).Serialize());
        var local = GoogleSyncFinalization.Projection(expectedLocal);
        GoogleSyncFinalization.VerifyLocalChanges(head.Configuration, local, destructiveChangesApproved);
        return store.GuardSyncSnapshot(local, null, () => {
            var next = state with { PendingCommit=head, PendingLocalSnapshot=local, PendingAdoption=true, Generation=checked(generation+1) };
            Write(store,next); return next;
        });
    });
    // An uploaded pending commit can be superseded only when its exact bytes
    // remain in the verified graph. An unknown/failed upload must retry its
    // original ID. Replace the journal atomically, never clear it first.
    internal static GoogleSyncState SupersedePending(ProfileStore store, string account, long generation,
        GoogleConfigCommit replacement, GoogleConfigCommit[] verifiedGraph, CloudConfiguration expectedLocal,
        bool explicitReview, bool destructiveChangesApproved) => Locked(store, () => {
        var state = RequireSame(Read(store), account) ?? throw new InvalidOperationException("Google sync consent not recorded.");
        if (state.Generation != generation || !explicitReview) throw new InvalidOperationException("Pending recovery requires explicit review.");
        var pending = state.PendingCommit ?? throw new InvalidOperationException("No pending commit.");
        if (state.PendingLocalSnapshot is null) throw new InvalidOperationException("Legacy pending intent requires explicit recovery.");
        _=GoogleConfigCommit.Heads(verifiedGraph);
        if (!GoogleConfigGraph.Validate(verifiedGraph).MatchesPublication(pending))
            throw new InvalidOperationException("Retry original pending commit first; exact publication not verified.");
        var nextCommit = GoogleConfigCommit.Parse(replacement.Serialize());
        var local = GoogleSyncFinalization.Projection(expectedLocal);
        GoogleSyncFinalization.VerifyStage(state,nextCommit,verifiedGraph,local,destructiveChangesApproved);
        return store.GuardSyncSnapshot(local,null,()=>{
            var next=state with { PendingCommit=nextCommit, PendingLocalSnapshot=local, PendingAdoption=false, Generation=checked(generation+1) };
            Write(store,next); return next;
        });
    });
    // Recover a published pending commit when the resolved target is already
    // a verified sole descendant. No extra upload or deletion is necessary.
    internal static GoogleSyncState SupersedeWithExistingHead(ProfileStore store, string account, long generation,
        GoogleConfigCommit[] verifiedGraph, CloudConfiguration expectedLocal, bool explicitReview,
        bool destructiveChangesApproved) => Locked(store,()=>{
        var state=RequireSame(Read(store),account) ?? throw new InvalidOperationException("Google sync consent not recorded.");
        if (state.Generation!=generation || !explicitReview) throw new InvalidOperationException("Pending recovery requires explicit review.");
        var pending=state.PendingCommit ?? throw new InvalidOperationException("No pending commit.");
        if (state.PendingLocalSnapshot is null) throw new InvalidOperationException("Legacy pending intent requires explicit recovery.");
        var heads=GoogleConfigCommit.Heads(verifiedGraph);
        GoogleSyncFinalization.VerifyGraphAnchor(state,verifiedGraph);
        if (!GoogleConfigGraph.Validate(verifiedGraph).MatchesPublication(pending) || heads.Length!=1)
            throw new InvalidOperationException("Verified pending publication and sole head required.");
        var head=GoogleConfigCommit.Parse(verifiedGraph.Single(c=>c.Id==heads[0]).Serialize());
        var local=GoogleSyncFinalization.Projection(expectedLocal);
        GoogleSyncFinalization.VerifyLocalChanges(head.Configuration,local,destructiveChangesApproved);
        return store.GuardSyncSnapshot(local,null,()=>{
            var next=state with {PendingCommit=head,PendingLocalSnapshot=local,PendingAdoption=true,Generation=checked(generation+1)};
            Write(store,next); return next;
        });
    });
    // Called only with a fresh graph from the same verified account. No network
    // calls under locks. If profiles were written but state writing failed, the
    // exact target projection is recognised on restart without rewriting profiles.
    internal static GoogleSyncState CompletePending(ProfileStore store, string account, long generation,
        GoogleConfigCommit[] verifiedGraph) => Locked(store, () => {
        var state = RequireSame(Read(store), account) ?? throw new InvalidOperationException("Google sync consent not recorded.");
        if (state.Generation != generation) throw new InvalidOperationException("Sync state changed; replan required.");
        GoogleSyncFinalization.VerifyCompletion(state, verifiedGraph);
        var commit = state.PendingCommit!;
        var next = state with { Baseline = commit.Configuration, BaselineCommitId = commit.Id,
            PendingCommit = null, PendingLocalSnapshot = null, PendingAdoption=false, Generation = checked(generation + 1) };
        return store.GuardSyncSnapshot(state.PendingLocalSnapshot!, commit.Configuration, () => {
            Write(store, next); return next;
        });
    });
    // Legacy unanchored baseline support for internal tests/migration only.
    // Graph completion must use CompletePending.
    internal static GoogleSyncState RecordCommittedBaseline(ProfileStore store, string account, long generation,
        CloudConfiguration committed) => Update(store, account, generation, state => {
        if (state.PendingCommit is not null) throw new InvalidOperationException("Recover pending commit first.");
        if (state.BaselineCommitId is not null) throw new InvalidOperationException("Graph baseline requires verified completion.");
        var canonical = CloudConfiguration.Parse(committed.Serialize());
        if (canonical.Schema != 2) throw new InvalidDataException("Schema 2 baseline required.");
        var deleted = canonical.DeletedIds.ToHashSet(StringComparer.Ordinal);
        if (state.Baseline is not null && state.Baseline.DeletedIds.Any(id => !deleted.Contains(id)))
            throw new InvalidDataException("Deletion history cannot be discarded.");
        return state with { Baseline = canonical };
    });
}
