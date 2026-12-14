// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
using System.Text.Json;

internal static class SyncMergeTests
{
    internal static void Run()
    {
        void Check(bool value, string name) { if (!value) throw new Exception("Merge: " + name); Console.WriteLine("PASS: merge " + name); }
        var a = new PlcProfile { Id = new string('a',32), Name = "A", Ip = "192.0.2.1", ProtectedPassword = new byte[]{1,2,3}, Window = JsonSerializer.SerializeToElement(new { monitor = "local" }) };
        var b = new PlcProfile { Id = new string('b',32), Name = "B", Ip = "192.0.2.2" };
        var c = new PlcProfile { Id = new string('c',32), Name = "C", Ip = "192.0.2.3" };
        var local = new Configuration { Tray = false, Profiles = new(){a} };
        var baseline = CloudConfiguration.FromLocal(local);
        var remote = CloudConfiguration.FromLocal(new Configuration { Profiles = new(){a,b} });
        var first = GoogleSyncMerge.Plan(local, remote, null);
        Check(first.Conflicts.Count == 0 && first.Local!.Profiles.Count == 2, "first contact union");
        Check(first.Local!.Profiles[0].ProtectedPassword!.SequenceEqual(a.ProtectedPassword!) && first.Local.Profiles[0].Window.HasValue && !first.Local.Tray && first.Local.Profiles[1].ProtectedPassword is null, "local-only data preserved; new profile has no credential");
        Check(!System.Text.Encoding.UTF8.GetString(first.Cloud!.Serialize()).Contains("AQID"), "cloud excludes credential");
        var independent = GoogleSyncMerge.Plan(local with { Profiles = new(){a,c}, Theme="dark" }, remote, baseline);
        Check(independent.Conflicts.Count == 0 && independent.Local!.Profiles.Count == 3 && independent.Local.Theme == "dark", "independent changes");
        var renamed = remote with { Profiles = new(){remote.Profiles[0] with {Name="Remote A"},remote.Profiles[1]} };
        var rename = GoogleSyncMerge.Plan(local, renamed, baseline);
        Check(rename.Local!.Profiles[0].Name == "Remote A" && rename.Local.Profiles[0].ProtectedPassword!.SequenceEqual(a.ProtectedPassword!), "remote rename preserves password");
        var changed = remote with { Profiles = new(){remote.Profiles[0] with {Port=5901},remote.Profiles[1]} };
        var endpoint = GoogleSyncMerge.Plan(local, changed, baseline);
        Check(endpoint.Local!.Profiles[0].ProtectedPassword!.SequenceEqual(a.ProtectedPassword!) && endpoint.ChangedEndpoints.SequenceEqual(new[]{a.Id}) && a.Port==5900 && endpoint.Local.Profiles[0].Port==5901, "port change preserves local credential");
        var moved = GoogleSyncMerge.Plan(local, remote with { Profiles = new(){remote.Profiles[0] with {Ip="192.0.2.9"},remote.Profiles[1]} }, baseline);
        Check(moved.Local!.Profiles[0].ProtectedPassword!.SequenceEqual(a.ProtectedPassword!) && moved.Local.Profiles[0].Ip=="192.0.2.9", "IP change preserves local credential");
        var differentId = a with { Id = b.Id, ProtectedPassword = null };
        Check(differentId.WithLocalPassword(a).ProtectedPassword is null, "different ID never inherits credential even at same endpoint");
        Check(!System.Text.Encoding.UTF8.GetString(moved.Cloud!.Serialize()).Contains("AQID"), "changed endpoint cloud excludes credential");
        var editedLocal = local with { Profiles = new(){a with {Name="Local A"}} };
        var conflict = GoogleSyncMerge.Plan(editedLocal, renamed, baseline);
        Check(conflict.Local is null && conflict.Cloud is null && conflict.Conflicts.Single().Key == "profile:"+a.Id, "divergent edit blocks writes");
        var resolved = GoogleSyncMerge.Plan(editedLocal, renamed, baseline, new Dictionary<string,SyncChoice>{{"profile:"+a.Id,SyncChoice.Remote}});
        Check(resolved.Local!.Profiles[0].Name == "Remote A", "explicit remote resolution");
        var deletion = remote with { Profiles = new(){remote.Profiles[1]} };
        var deleted = GoogleSyncMerge.Plan(local, deletion, baseline);
        Check(deleted.LocalDeletes.SequenceEqual(new[]{a.Id}) && deleted.Local!.Profiles.Count == 1, "remote deletion reported");
        var deleteEdit = GoogleSyncMerge.Plan(editedLocal, deletion, baseline);
        Check(deleteEdit.Conflicts.Single().Kind == "DeleteVsEdit" && deleteEdit.Local is null, "delete versus edit conflict");
        var localDelete = GoogleSyncMerge.Plan(local with { Profiles = new(), LocallyRemovedPlcIds = new() { a.Id } }, remote, baseline);
        Check(localDelete.CloudDeletes.SequenceEqual(new[]{a.Id}) && localDelete.Cloud!.Profiles.Single().Id == b.Id, "local deletion reported");
        Check(GoogleSyncMerge.Plan(local,null,baseline).Conflicts.Single().Kind=="RemoteConfigurationMissing", "missing remote file is not mass deletion");
        Check(GoogleSyncMerge.Plan(local,null,null).Cloud!.Profiles.Single().Id==a.Id, "new cloud initialization");
        Check(GoogleSyncMerge.Plan(local, remote with {Theme="dark"}, null).Local!.Theme=="dark", "first sync uses existing cloud settings");
        var emptyFirst=GoogleSyncMerge.Plan(new Configuration(),remote with {Theme="dark",Language="hr",RetrySeconds=5},null);
        Check(emptyFirst.Conflicts.Count==0&&emptyFirst.Local!.Profiles.Count==2&&emptyFirst.Local.Theme=="dark"&&emptyFirst.Local.Language=="hr"&&emptyFirst.Local.RetrySeconds==5,"new empty PC adopts remote preferences without redundant questions");
        Check(GoogleSyncMerge.Plan(new Configuration{Theme="light"},remote with {Theme="dark"},null).Local!.Theme=="dark","first download replaces local preferences");
        var chosen = GoogleSyncMerge.Plan(local with { Theme = "light" }, remote with {Theme="dark"}, baseline, new Dictionary<string,SyncChoice>{{"settings:theme",SyncChoice.Remote}});
        Check(chosen.Local!.Theme=="dark", "settings choice");
        var defBaseline=baseline with {LegacyDefaultPlc=a.Id};
        var oldWire=CloudConfiguration.Parse(defBaseline.Serialize());
        Check(oldWire.LegacyDefaultPlc==a.Id && oldWire.Serialize().SequenceEqual(defBaseline.Serialize()), "legacy wire field roundtrips without altering commit bytes");
        var defaultConflict = GoogleSyncMerge.Plan(local, deletion, defBaseline);
        Check(defaultConflict.Cloud!.LegacyDefaultPlc is null && defaultConflict.Conflicts.Count==0, "legacy default ignored during merge");
        Check(GoogleSyncFinalization.SameProjection(baseline,defBaseline), "historical default is not a live setting");
        var resurrect = GoogleSyncMerge.Plan(local, deletion, null);
        Check(resurrect.Local!.Profiles.Count==2, "legacy first contact absence not deletion");
        Check(deleted.Cloud!.Schema == 2 && deleted.Cloud.DeletedIds.SequenceEqual(new[]{a.Id}), "deletion produces tombstone");
        var stale = GoogleSyncMerge.Plan(local, deleted.Cloud, null);
        Check(stale.LocalDeletes.SequenceEqual(new[]{a.Id}) && stale.Cloud!.Profiles.All(p=>p.Id!=a.Id), "stale new computer cannot resurrect deleted PLC");
        var rollback = GoogleSyncMerge.Plan(local, remote, deleted.Cloud);
        Check(rollback.Cloud!.DeletedIds.Contains(a.Id) && rollback.Cloud.Profiles.All(p=>p.Id!=a.Id), "baseline retains deletion history");
        Check(CloudConfiguration.Parse(deleted.Cloud.Serialize()).DeletedIds.SequenceEqual(new[]{a.Id}), "tombstone wire roundtrip");
    }
}
