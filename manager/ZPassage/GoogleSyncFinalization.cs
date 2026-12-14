// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

// No network, no UI, no credentials in the journal. The caller must obtain the
// graph from the verified account session and resolve conflicts before staging.
internal static class GoogleSyncFinalization
{
    internal static CloudConfiguration Projection(CloudConfiguration value)
    {
        value.Validate();
        return value with { Schema = 1, DeletedIds = new(),
            LegacyDefaultPlc = null,
            Profiles = value.Profiles.OrderBy(p => p.Id, StringComparer.Ordinal).ToList() };
    }
    internal static bool SameProjection(CloudConfiguration a, CloudConfiguration b) =>
        Projection(a).Serialize().SequenceEqual(Projection(b).Serialize());
    internal static void VerifyGraphAnchor(GoogleSyncState state, GoogleConfigCommit[] graph)
    {
        if (state.Baseline is null && state.BaselineCommitId is null) return;
        if (state.Baseline is null || state.BaselineCommitId is null)
            throw new InvalidOperationException("Unanchored legacy baseline requires explicit migration.");
        if (!GoogleConfigGraph.Validate(graph).MatchesBaseline(state.BaselineCommitId,state.Baseline))
            throw new InvalidOperationException("Previously committed cloud baseline is missing or changed.");
    }
    internal static void VerifyStage(GoogleSyncState state, GoogleConfigCommit commit, GoogleConfigCommit[] graph,
        CloudConfiguration expected, bool destructiveChangesApproved)
    {
        var heads = GoogleConfigCommit.Heads(graph);
        VerifyGraphAnchor(state, graph);
        if (!heads.SequenceEqual(commit.Parents.OrderBy(p => p, StringComparer.Ordinal)))
            throw new InvalidOperationException("Cloud heads changed; replan before staging.");
        // Includes graph capacity, missing/duplicate parents and all parent tombstones.
        _ = GoogleConfigCommit.Heads(graph.Append(commit));
        VerifyLocalChanges(commit.Configuration, expected, destructiveChangesApproved);
    }
    internal static void VerifyLocalChanges(CloudConfiguration configuration, CloudConfiguration expected, bool destructiveChangesApproved)
    {
        var target = configuration.Profiles.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var deleted = configuration.DeletedIds.ToHashSet(StringComparer.Ordinal);
        foreach (var p in expected.Profiles) {
            if (!target.TryGetValue(p.Id, out var next)) {
                if (!deleted.Contains(p.Id)) throw new InvalidDataException("Local profile removed without deletion marker.");
                if (!destructiveChangesApproved) throw new InvalidOperationException("Local deletion requires approval.");
            } else if ((p.Ip != next.Ip || p.Port != next.Port) && !destructiveChangesApproved)
                throw new InvalidOperationException("Endpoint change requires approval.");
        }
    }
    internal static void VerifyCompletion(GoogleSyncState state, GoogleConfigCommit[] graph)
    {
        var commit = state.PendingCommit ?? throw new InvalidOperationException("No pending commit.");
        if (state.PendingLocalSnapshot is null) throw new InvalidOperationException("Legacy pending intent requires explicit recovery.");
        var heads = GoogleConfigCommit.Heads(graph);
        VerifyGraphAnchor(state, graph);
        var remote = graph.SingleOrDefault(c => c.Id == commit.Id);
        if (remote is null || !remote.Serialize().SequenceEqual(commit.Serialize()) || heads.Length != 1 || heads[0] != commit.Id)
            throw new InvalidOperationException("Pending commit is not the verified sole cloud head; retain pending intent.");
    }

    internal static List<string> UnconfirmedRemovals(Configuration current, CloudConfiguration target)
    {
        var resolved = target.DeletedIds.Concat(target.Profiles.Select(p => p.Id)).ToHashSet(StringComparer.Ordinal);
        return current.LocallyRemovedPlcIds.Where(id => !resolved.Contains(id)).ToList();
    }

    internal static Configuration Apply(Configuration current, CloudConfiguration target)
    {
        target.Validate();
        if (target.Schema != 2) throw new InvalidDataException("Schema 2 target required.");
        var remote = target.Profiles.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var prior = current.Profiles.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var profiles = new List<PlcProfile>();
        foreach (var id in current.Profiles.Select(p => p.Id).Concat(remote.Keys.OrderBy(x => x, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal)) {
            if (!remote.TryGetValue(id, out var p)) continue;
            var next = p.AsLocalWithoutPassword();
            if (prior.TryGetValue(id, out var old)) {
                next = next.WithLocalPassword(old);
                if (ProfileStore.CredentialEndpoint(old) == ProfileStore.CredentialEndpoint(next))
                    next = next with { Window = old.Window?.Clone() };
            }
            profiles.Add(next);
        }
        var result = current with { Profiles = profiles, Language = target.Language, Theme = target.Theme,
            AutoReconnect = target.AutoReconnect, RetrySeconds = target.RetrySeconds, RetryLimit = target.RetryLimit,
            LocallyRemovedPlcIds = UnconfirmedRemovals(current, target) };
        result.Validate(); return result;
    }
}
