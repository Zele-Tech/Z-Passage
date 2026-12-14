// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
internal static class BranchMergeTests
{
    internal static void Run(string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS: "+name); }
        void Reject(Action action,string name) { try { action(); } catch(Exception e) when(e is InvalidDataException or InvalidOperationException) { Console.WriteLine("PASS: "+name); return; } throw new Exception(name); }
        CloudPlcProfile P(char id,string name) => new() { Id=new string(id,32), Name=name,Ip="192.0.2.1",Port=5900 };
        var p=P('a',"Original"); var q=P('b',"New B"); var r=P('c',"New C");
        var config=CloudConfiguration.FromLocal(new Configuration()) with {Schema=2,Profiles=new(){p}};
        var root=new GoogleConfigCommit {Id="root",Configuration=config};
        var left=new GoogleConfigCommit {Id="left",Parents=new[]{root.Id},Configuration=config with {Profiles=new(){p with {Name="Left"},q}}};
        var right=new GoogleConfigCommit {Id="right",Parents=new[]{root.Id},Configuration=config with {Profiles=new(){p,r},Theme="dark"}};
        var graph=new[]{right,root,left};
        var plan=GoogleBranchMerge.Plan(graph);
        Check(plan.CommonBase==root.Id && plan.Conflicts.Count==0 && plan.Configuration!.Profiles.Count==3 && plan.Configuration.Theme=="dark" && plan.Configuration.Profiles[0].Name=="Left","independent branch edits automatically merged");
        // Two historical branches may have chosen different default PLCs. The
        // retired option must not prevent the other data from merging.
        var oldLeft=left with {Configuration=left.Configuration with {LegacyDefaultPlc=q.Id}};
        var oldRight=right with {Configuration=right.Configuration with {LegacyDefaultPlc=r.Id}};
        var retired=GoogleBranchMerge.Plan(new[]{root,oldLeft,oldRight});
        Check(retired.Conflicts.Count==0 && retired.Configuration!.LegacyDefaultPlc is null &&
            retired.Configuration.Profiles.Count==3, "competing legacy defaults do not block profile merge");
        var third=right with {Id="third",Configuration=config with {Profiles=new(){p with {Name="Third"}}}};
        var three=graph.Append(third).ToArray();
        var conflict=GoogleBranchMerge.Plan(three);
        Check(conflict.Configuration is null && conflict.Conflicts.Single().CandidateHeads.SequenceEqual(new[]{"left","third"}),"three heads preserve competing profile edits");
        var chosen=GoogleBranchMerge.Plan(three,new Dictionary<string,string>{{"profile:"+p.Id,"third"}});
        Check(chosen.Configuration!.Profiles.Count==3 && chosen.Configuration.Profiles[0].Name=="Third","explicit choice keeps independent changes");
        Reject(()=>GoogleBranchMerge.Plan(three,new Dictionary<string,string>{{"profile:"+p.Id,"missing"}}),"stale branch choice rejected");
        var deleted=right with {Configuration=config with {Profiles=new(){r},DeletedIds=new(){p.Id}}};
        var tomb=GoogleBranchMerge.Plan(new[]{root,left,deleted});
        Check(tomb.Configuration!.DeletedIds.Contains(p.Id) && tomb.Configuration.Profiles.All(x=>x.Id!=p.Id),"tombstone dominates stale branch profile");
        Reject(()=>GoogleConfigCommit.Heads(new[]{root,deleted with {Configuration=deleted.Configuration with {DeletedIds=new()}}}),"unmarked removal rejected");
        var independent=right with {Parents=Array.Empty<string>(),Configuration=config with {Profiles=new(){r},Theme="dark"}};
        var firstContact=GoogleBranchMerge.Plan(new[]{root,independent});
        Check(firstContact.CommonBase is null && firstContact.Conflicts.Single().Key=="settings:theme","independent roots require setting choice");
        var independentResolved=GoogleBranchMerge.Plan(new[]{root,independent},new Dictionary<string,string>{{"settings:theme","right"}});
        Check(independentResolved.Configuration!.Profiles.Count==2,"independent roots do not erase absent profiles");
        // Criss-cross ancestry: two maximal common bases. Never choose one by ID.
        var mergeA=new GoogleConfigCommit {Id="mergeA",Parents=new[]{left.Id,right.Id},Configuration=plan.Configuration!};
        var mergeB=mergeA with {Id="mergeB",Configuration=plan.Configuration! with {Theme="light"}};
        var ambiguous=GoogleBranchMerge.Plan(graph.Concat(new[]{mergeA,mergeB}).ToArray());
        Check(ambiguous.CommonBase is null && ambiguous.Conflicts.Single().Key=="settings:theme","ambiguous common base requires explicit resolution");
        // Pending replacement and existing head adoption use the same recovery journal.
        string account=GoogleSyncState.AccountKey("client","branch-tests");
        var store=new ProfileStore(Path.Combine(directory,"branch-tests"));
        var local=store.Update(c=>c with {Profiles=new(){p.AsLocalWithoutPassword() with {ProtectedPassword=new byte[]{9}}}});
        var state=GoogleSyncState.Bind(store,account,true);
        var snapshot=CloudConfiguration.FromLocal(local);
        state=GoogleSyncState.StageExistingHead(store,account,state.Generation,new[]{root},snapshot,false);
        state=GoogleSyncState.CompletePending(store,account,state.Generation,new[]{root});
        Check(state.BaselineCommitId==root.Id && store.Load().Profiles[0].ProtectedPassword!.SequenceEqual(new byte[]{9}),"adopting existing cloud head does not create another commit");
        state=GoogleSyncState.StageCommit(store,account,state.Generation,left,snapshot,new[]{root},false);
        var replacement=new GoogleConfigCommit {Id="replacement",Parents=plan.Heads,Configuration=plan.Configuration!};
        Reject(()=>GoogleSyncState.SupersedePending(store,account,state.Generation,replacement,new[]{root,right},snapshot,true,false),"unknown pending publication cannot be discarded");
        Reject(()=>GoogleSyncState.SupersedePending(store,account,state.Generation,replacement,graph,snapshot,false,false),"pending branch recovery requires review");
        state=GoogleSyncState.SupersedePending(store,account,state.Generation,replacement,graph,snapshot,true,false);
        Check(state.PendingCommit!.Id==replacement.Id,"pending journal atomically replaced only after verified publication");
        state=GoogleSyncState.CompletePending(store,account,state.Generation,graph.Append(replacement).ToArray());
        Check(store.Load().Profiles.Count==3 && state.BaselineCommitId==replacement.Id && state.PendingCommit is null,"parallel branch recovery committed safely");
    }
}
