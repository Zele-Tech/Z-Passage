// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

internal sealed record CloudBranchConflict(string Key, string? ProfileId, string[] CandidateHeads);
internal sealed record CloudBranchPlan(CloudConfiguration? Configuration, string[] Heads,
    string? CommonBase, IReadOnlyList<CloudBranchConflict> Conflicts);

// Merge every verified head simultaneously, not pairwise (which could hide a
// third competing edit). A unique maximal common ancestor is the only valid
// three-way base. Ambiguous histories require explicit choices on differences.
// No timestamps, credentials, local state writes or network calls.
internal static class GoogleBranchMerge
{
    internal static CloudBranchPlan Plan(GoogleConfigCommit[] graph, IReadOnlyDictionary<string,string>? choices = null)
    {
        var index=GoogleConfigGraph.Validate(graph);
        var heads = index.Heads;
        if (heads.Length == 0) return new(null, heads, null, Array.Empty<CloudBranchConflict>());
        var nodes = index.Physical;
        if (heads.Length == 1) return new(nodes[heads[0]].Configuration, heads, heads[0], Array.Empty<CloudBranchConflict>());
        var common = index.Ancestors(heads[0]);
        foreach (var head in heads.Skip(1)) common.IntersectWith(index.Ancestors(head));
        // A unique maximal common ancestor is useful only when its full
        // configuration still exists. Receipt-only base means conservative
        // explicit conflict review, not a fabricated empty baseline.
        var older = common.SelectMany(id => index.Nodes[id].Parents).ToHashSet(StringComparer.Ordinal);
        var bases = common.Where(id => !older.Contains(id)).ToArray();
        string? baseId = bases.Length == 1 && nodes.ContainsKey(bases[0]) ? bases[0] : null;
        var baseline = baseId is null ? null : nodes[baseId].Configuration;
        var branches = heads.Select(id => nodes[id].Configuration).ToArray();
        var conflicts = new List<CloudBranchConflict>();
        var deleted = branches.SelectMany(c => c.DeletedIds).ToHashSet(StringComparer.Ordinal);
        T Pick<T>(string key, string? profileId, (string Head, T Value)[] candidates, T previous, bool hasBase) {
            var eq = EqualityComparer<T>.Default;
            var changed = hasBase ? candidates.Where(x => !eq.Equals(x.Value, previous)).ToArray() : candidates;
            if (changed.Length == 0) return previous;
            if (changed.Select(x => x.Value).Distinct().Count() == 1) return changed[0].Value;
            if (choices is not null && choices.TryGetValue(key, out var chosen)) {
                var match = changed.Where(x => x.Head == chosen).ToArray();
                if (match.Length != 1) throw new InvalidOperationException("Branch choice no longer matches current heads.");
                return match[0].Value;
            }
            conflicts.Add(new(key, profileId, changed.Select(x => x.Head).ToArray()));
            return changed[0].Value; // provisional, not returned as an applicable result
        }
        var maps = branches.Select(c => c.Profiles.ToDictionary(p => p.Id, StringComparer.Ordinal)).ToArray();
        var prior = baseline?.Profiles.ToDictionary(p => p.Id, StringComparer.Ordinal) ?? new Dictionary<string,CloudPlcProfile>(StringComparer.Ordinal);
        var profiles = new List<CloudPlcProfile>();
        foreach (var id in maps.SelectMany(m => m.Keys).Concat(prior.Keys).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)) {
            if (deleted.Contains(id)) continue; // permanent, caller must approve local deletion
            prior.TryGetValue(id, out var previous);
            // Absence in an independent root is not a deletion. Every valid
            // removal of an ancestor's profile has an explicit tombstone.
            var candidates = heads.Select((h,i) => (Head:h, Value:maps[i].GetValueOrDefault(id))).Where(x => x.Value is not null).ToArray();
            if (candidates.Length == 0) continue;
            var selected = Pick("profile:"+id, id, candidates, previous, baseline is not null);
            if (selected is not null) profiles.Add(selected);
        }
        (string Head,T Value)[] Values<T>(Func<CloudConfiguration,T> f) => heads.Select((h,i) => (h,f(branches[i]))).ToArray();
        var language = Pick("settings:language", null, Values(c=>c.Language), baseline?.Language ?? "system", baseline is not null);
        var theme = Pick("settings:theme", null, Values(c=>c.Theme), baseline?.Theme ?? "system", baseline is not null);
        var retry = Pick("settings:reconnect", null, Values(c=>(c.AutoReconnect,c.RetrySeconds,c.RetryLimit)),
            (baseline?.AutoReconnect ?? true, baseline?.RetrySeconds ?? 2, baseline?.RetryLimit ?? 0), baseline is not null);
        if (conflicts.Count != 0) return new(null, heads, baseId, conflicts);
        var result = new CloudConfiguration { Schema=2, Profiles=profiles, DeletedIds=deleted.OrderBy(x=>x,StringComparer.Ordinal).ToList(),
            Language=language, Theme=theme, AutoReconnect=retry.Item1, RetrySeconds=retry.Item2, RetryLimit=retry.Item3 };
        _=result.Serialize();
        return new(result, heads, baseId, conflicts);
    }
}
