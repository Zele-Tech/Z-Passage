// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

internal enum ConfigRetentionAction { None, CreateCheckpoint, PruneCovered }
internal sealed record ConfigRetentionPlan(ConfigRetentionAction Action,string? HeadId,int PhysicalCount,long PhysicalBytes,int ReceiptCount,string[] CoveredIds,bool NearCapacity);
internal sealed record GoogleRetentionReview(string Account,long Generation,string GraphStamp,ConfigRetentionPlan Plan);
internal sealed record GoogleRetentionResult(int Removed,int Remaining,bool GraphChanged);

// Pure, bounded retention planner. Checkpoints preserve the exact current
// configuration and all ancestral identities, but not old profile contents.
internal static class GoogleConfigRetention
{
    internal const int RecommendedCommitLimit=96;
    internal const long RecommendedByteLimit=48L*1024*1024;
    internal const int PruneBatchLimit=8;
    internal static ConfigRetentionPlan Plan(GoogleConfigCommit[] commits)
    {
        var graph=GoogleConfigGraph.Validate(commits);
        long bytes=commits.Sum(x=>(long)x.Serialize().Length);
        bool near=commits.Length>=RecommendedCommitLimit||bytes>=RecommendedByteLimit;
        if(graph.Heads.Length!=1||commits.Length<2)return new(ConfigRetentionAction.None,graph.Heads.SingleOrDefaultIfOne(),commits.Length,bytes,graph.Nodes.Count-commits.Length,Array.Empty<string>(),near);
        var head=graph.Physical[graph.Heads[0]];
        if(head.Receipts is not null){
            var covered=Covered(graph,head.Id);
            if(covered.Length!=0)return new(ConfigRetentionAction.PruneCovered,head.Id,commits.Length,bytes,graph.Nodes.Count-commits.Length,covered.Select(x=>x.Id).ToArray(),near);
        }
        return new(ConfigRetentionAction.CreateCheckpoint,head.Id,commits.Length,bytes,graph.Nodes.Count-commits.Length,Array.Empty<string>(),near);
    }
    private static string? SingleOrDefaultIfOne(this string[] ids)=>ids.Length==1?ids[0]:null;
    internal static GoogleConfigCommit CreateCheckpoint(GoogleConfigCommit[] commits,string id)
    {
        var graph=GoogleConfigGraph.Validate(commits);
        if(graph.Heads.Length!=1||commits.Length<2||graph.Nodes.ContainsKey(id)||!GoogleConfigCommit.ValidId(id))
            throw new InvalidOperationException("Reconcile cloud history before creating a checkpoint.");
        var head=graph.Physical[graph.Heads[0]];
        var covered=graph.Ancestors(head.Id).OrderBy(x=>x,StringComparer.Ordinal).Select(x=>graph.Nodes[x]).ToArray();
        if(covered.Length>GoogleConfigGraph.MaxReceipts)throw new InvalidOperationException("Checkpoint receipt capacity reached; reviewed workspace migration required.");
        var checkpoint=new GoogleConfigCommit{Schema=2,Id=id,Parents=new[]{head.Id},Configuration=head.Configuration,Receipts=covered};
        // Prove that all physical data can coexist with the new checkpoint and
        // that its full receipts can validate a graph after ancestor deletion.
        var combined=commits.Append(checkpoint).ToArray();
        _=GoogleConfigGraph.Validate(combined);
        _=GoogleConfigGraph.Validate(new[]{checkpoint});
        return GoogleConfigCommit.Parse(checkpoint.Serialize());
    }
    private static GoogleConfigCommit[] Covered(GoogleConfigGraph graph,string checkpointId)
    {
        if(graph.Heads.Length!=1||graph.Heads[0]!=checkpointId||!graph.Physical.TryGetValue(checkpointId,out var checkpoint)||checkpoint.Receipts is null)
            throw new InvalidOperationException("A verified sole checkpoint head is required.");
        var candidates=checkpoint.Receipts.Where(r=>graph.Physical.ContainsKey(r.Id)).OrderBy(r=>r.Id,StringComparer.Ordinal).ToArray();
        foreach(var r in candidates)if(!r.Matches(GoogleConfigReceipt.From(graph.Physical[r.Id])))throw new InvalidDataException("Covered commit changed.");
        var removed=candidates.Select(r=>r.Id).ToHashSet(StringComparer.Ordinal);
        var remainder=GoogleConfigGraph.Validate(graph.Physical.Values.Where(c=>!removed.Contains(c.Id)));
        if(!remainder.Heads.SequenceEqual(graph.Heads)||remainder.Nodes.Count!=graph.Nodes.Count||graph.Nodes.Any(x=>!remainder.Nodes.TryGetValue(x.Key,out var r)||!r.Matches(x.Value)))
            throw new InvalidDataException("Pruning would discard graph identity or ancestry.");
        return candidates.Select(r=>graph.Physical[r.Id]).ToArray();
    }
    internal static GoogleConfigCommit[] Covered(GoogleConfigCommit[] commits,string checkpointId)=>Covered(GoogleConfigGraph.Validate(commits),checkpointId);
}
