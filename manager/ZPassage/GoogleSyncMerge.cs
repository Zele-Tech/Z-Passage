// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

internal enum SyncChoice { Local, Remote }
internal sealed record SyncConflict(string Key, string Kind, string? ProfileId);
internal sealed record SyncPlan(Configuration? Local, CloudConfiguration? Cloud,
    IReadOnlyList<SyncConflict> Conflicts, IReadOnlyList<string> LocalDeletes,
    IReadOnlyList<string> CloudDeletes, IReadOnlyList<string> ChangedEndpoints);

// Pure three-way planner. No files, credentials, network, processes or HMI commands.
// Baseline must be the last mutually committed snapshot for the SAME authorized
// account; the caller must bind it to that account and guard concurrent commits.
// Missing remote object after a successful sync is NOT a deletion of all profiles.
internal static class GoogleSyncMerge
{
    internal static SyncPlan Plan(Configuration local, CloudConfiguration? remote,
        CloudConfiguration? baseline, IReadOnlyDictionary<string, SyncChoice>? choices = null)
    {
        local.Validate(); remote?.Validate(); baseline?.Validate();
        var current = CloudConfiguration.FromLocal(local);
        var conflicts = new List<SyncConflict>();
        if (baseline is not null && remote is null)
        {
            conflicts.Add(new("remote:missing", "RemoteConfigurationMissing", null));
            return new(null, null, conflicts, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
        }
        if (remote is null)
        {
            var initial = current with { Schema = 2, DeletedIds = local.LocallyRemovedPlcIds.Except(current.Profiles.Select(p=>p.Id), StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToList(), Profiles = current.Profiles.OrderBy(p => p.Id, StringComparer.Ordinal).ToList() };
            _ = initial.Serialize();
            return new(local, initial, conflicts, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
        }

        // First contact takes the saved cloud settings and keeps any new local-only profiles.
        var b = baseline?.Profiles.ToDictionary(p => p.Id) ?? new Dictionary<string, CloudPlcProfile>();
        var l = current.Profiles.ToDictionary(p => p.Id);
        var r = remote.Profiles.ToDictionary(p => p.Id);
        var all = l.Keys.Concat(r.Keys).Concat(b.Keys).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal);
        var merged = new Dictionary<string, CloudPlcProfile>();
        var locallyRemoved = local.LocallyRemovedPlcIds.ToHashSet(StringComparer.Ordinal);
        bool preferRemoteSettings = baseline is null ||
            b.Keys.Any(id => r.ContainsKey(id) && !l.ContainsKey(id) && !locallyRemoved.Contains(id));
        // Tombstones are permanent for this cloud workspace. Re-adding a PLC requires a new ID.
        // A stale PC cannot resurrect a deleted ID even on first contact.
        var deleted = new HashSet<string>(remote.DeletedIds, StringComparer.Ordinal);
        if (baseline is not null) deleted.UnionWith(baseline.DeletedIds);
        deleted.UnionWith(locallyRemoved.Where(id=>!l.ContainsKey(id)));
        T Pick<T>(string key, string kind, string? id, T left, T right, T previous, bool hasBaseline)
        {
            var eq = EqualityComparer<T>.Default;
            if (eq.Equals(left, right)) return left;
            if (hasBaseline && eq.Equals(left, previous)) return right;
            if (hasBaseline && eq.Equals(right, previous)) return left;
            if (choices is not null && choices.TryGetValue(key, out var chosen))
            {
                if (chosen == SyncChoice.Local) return left;
                if (chosen == SyncChoice.Remote) return right;
                throw new InvalidDataException("Invalid conflict resolution.");
            }
            conflicts.Add(new(key, kind, id));
            return left; // provisional only; never exposed as a writable plan with conflicts
        }
        foreach (string id in all)
        {
            l.TryGetValue(id, out var left); r.TryGetValue(id, out var right); b.TryGetValue(id, out var previous);
            if (deleted.Contains(id)) continue; // explicit deletion wins, including stale/offline peers
            if (right is not null && (baseline is null || (left is null && !locallyRemoved.Contains(id))))
            {
                merged.Add(id, right);
                continue;
            }
            // Treat an entire profile as atomic (IP and port cannot be mixed across edits).
            CloudPlcProfile? value = previous is null && (left is null || right is null)
                ? left ?? right
                : Pick("profile:" + id, left is null || right is null ? "DeleteVsEdit" : "ProfileChanged", id, left, right, previous, baseline is not null);
            if (value is not null) merged.Add(id, value);
            else if (previous is not null) deleted.Add(id);
        }
        bool has = baseline is not null;
        var language = preferRemoteSettings ? remote.Language :
            Pick("settings:language", "SettingChanged", null, current.Language, remote.Language, baseline?.Language ?? "system", has);
        var theme = preferRemoteSettings ? remote.Theme :
            Pick("settings:theme", "SettingChanged", null, current.Theme, remote.Theme, baseline?.Theme ?? "system", has);
        // Retry settings are atomic to preserve the policy the user chose.
        var retry = preferRemoteSettings ? (remote.AutoReconnect, remote.RetrySeconds, remote.RetryLimit) : Pick("settings:reconnect", "SettingChanged", null,
            (current.AutoReconnect, current.RetrySeconds, current.RetryLimit),
            (remote.AutoReconnect, remote.RetrySeconds, remote.RetryLimit),
            (baseline?.AutoReconnect ?? true, baseline?.RetrySeconds ?? 2, baseline?.RetryLimit ?? 0), has);
        if (conflicts.Count != 0)
            return new(null, null, conflicts, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
        // Preserve local list order and append new IDs in deterministic order.
        var old = local.Profiles.ToDictionary(p => p.Id);
        var changedEndpoints = new List<string>();
        var profiles = new List<PlcProfile>();
        foreach (var id in local.Profiles.Select(p => p.Id).Concat(merged.Keys.OrderBy(x => x, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal))
        {
            if (!merged.TryGetValue(id, out var p)) continue;
            var next = p.AsLocalWithoutPassword();
            if (old.TryGetValue(id, out var prior))
            {
                next = next.WithLocalPassword(prior);
                if (ProfileStore.CredentialEndpoint(prior) == ProfileStore.CredentialEndpoint(next))
                    next = next with { Window = prior.Window?.Clone() };
                else changedEndpoints.Add(id); // endpoint review and preview cleanup are independent of the saved password
            }
            profiles.Add(next);
        }
        var result = local with { Language = language, Theme = theme, AutoReconnect = retry.Item1,
            RetrySeconds = retry.Item2, RetryLimit = retry.Item3, Profiles = profiles };
        result.Validate();
        var cloud = CloudConfiguration.FromLocal(result);
        // List order is local-only; canonical ordering prevents ping-pong uploads.
        cloud = cloud with { Schema = 2, DeletedIds = deleted.OrderBy(x => x, StringComparer.Ordinal).ToList(), Profiles = cloud.Profiles.OrderBy(p => p.Id, StringComparer.Ordinal).ToList() };
        _ = cloud.Serialize(); // enforce wire-size limit before returning a plan
        return new(result, cloud, conflicts,
            l.Keys.Where(id => !merged.ContainsKey(id)).OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            r.Keys.Where(id => !merged.ContainsKey(id)).OrderBy(x => x, StringComparer.Ordinal).ToArray(), changedEndpoints);
    }
}
