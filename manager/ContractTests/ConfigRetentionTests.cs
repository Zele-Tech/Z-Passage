// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
internal static class ConfigRetentionTests
{
    private static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    private static void Reject(Action action,string name){try{action();}catch(Exception e) when(e is InvalidDataException or InvalidOperationException){Console.WriteLine("PASS: "+name);return;}throw new Exception(name);}
    private static async Task RejectAsync(Func<Task> action,string name){try{await action();}catch(Exception e) when(e is InvalidDataException or InvalidOperationException or IOException){Console.WriteLine("PASS: "+name);return;}throw new Exception(name);}
    internal static async Task RunAsync(string directory)
    {
        var p=new PlcProfile{Name="Old PLC",Ip="192.0.2.1"};
        var q=new PlcProfile{Name="Current PLC",Ip="192.0.2.2"};
        var original=CloudConfiguration.FromLocal(new Configuration{Profiles=new(){p,q}}) with {Schema=2};
        var initial=new GoogleConfigCommit{Id="original",Configuration=original};
        var current=original with {Profiles=new(){original.Profiles[1]},DeletedIds=new(){p.Id},Theme="dark"};
        var head=new GoogleConfigCommit{Id="current",Parents=new[]{initial.Id},Configuration=current};
        var graph=new[]{initial,head};
        Check(GoogleConfigRetention.Plan(graph).Action==ConfigRetentionAction.CreateCheckpoint,"history requires checkpoint before pruning");
        var cp=GoogleConfigRetention.CreateCheckpoint(graph,"checkpoint");
        Check(cp.Schema==2&&cp.Receipts!.Length==2&&cp.Configuration.Serialize().SequenceEqual(current.Serialize()),"checkpoint is exact no-op retaining all ancestor receipts");
        Check(!System.Text.Encoding.UTF8.GetString(cp.Serialize()).Contains("Old PLC"),"checkpoint excludes old deleted profile details");
        Check(GoogleConfigCommit.Parse(cp.Serialize()).Serialize().SequenceEqual(cp.Serialize()),"checkpoint roundtrip canonical bytes");
        var all=graph.Append(cp).ToArray();
        Check(GoogleConfigRetention.Covered(all,cp.Id).Length==2,"only covered physical ancestors are prune candidates");
        Check(GoogleConfigRetention.Covered(new[]{cp,head},cp.Id).Single().Id==head.Id,"interrupted prune can resume with remaining ancestor");
        var compact=GoogleConfigGraph.Validate(new[]{cp});
        Check(compact.Heads.SequenceEqual(new[]{cp.Id})&&compact.MatchesBaseline(initial.Id,initial.Configuration)&&compact.MatchesPublication(initial),"long-offline baseline and exact pending commit remain verifiable");
        Check(!compact.MatchesBaseline(initial.Id,initial.Configuration with {Theme="light"}),"stale baseline with different bytes rejected");
        Reject(()=>GoogleConfigGraph.Validate(new[]{cp,initial with {Configuration=original with {Theme="light"}}}),"physical data contradicting checkpoint receipt rejected");
        Reject(()=>GoogleConfigGraph.Validate(new[]{cp with {Receipts=cp.Receipts!.Where(r=>r.Id!=initial.Id).ToArray()}}),"missing ancestor receipt rejected");
        Reject(()=>GoogleConfigGraph.Validate(new[]{cp with {Configuration=current with {Theme="light"}}}),"checkpoint cannot change configuration");
        Reject(()=>GoogleConfigGraph.Validate(new[]{cp with {Receipts=cp.Receipts!.Append(new GoogleConfigReceipt{Id="unrelated",CommitHash=new string('a',64),ConfigurationHash=new string('b',64)}).ToArray()}}),"unrelated receipts rejected");
        Reject(()=>GoogleConfigGraph.Validate(new[]{cp with {Receipts=cp.Receipts!.Select(r=>r.Id==initial.Id?r with {Parents=new[]{head.Id}}:r).ToArray()}}),"cycle in pruned receipts rejected");
        var late=new GoogleConfigCommit{Id="late",Parents=new[]{initial.Id},Configuration=original with {Language="hr"}};
        var mixed=new[]{cp,late};
        var branches=GoogleBranchMerge.Plan(mixed);
        Check(branches.CommonBase is null&&branches.Conflicts.Count!=0,"pruned common base does not invent a configuration");
        var choices=branches.Conflicts.ToDictionary(x=>x.Key,_=>cp.Id,StringComparer.Ordinal);
        var merged=GoogleBranchMerge.Plan(mixed,choices).Configuration!;
        Check(merged.DeletedIds.Contains(p.Id)&&merged.Profiles.All(x=>x.Id!=p.Id),"stale branch cannot resurrect checkpoint tombstones");
        Reject(()=>GoogleConfigRetention.Covered(mixed,cp.Id),"unmerged competing head blocks pruning");
        var cp2=GoogleConfigRetention.CreateCheckpoint(graph,"checkpoint-two");
        Check(GoogleConfigCommit.Heads(new[]{cp,cp2}).Length==2,"concurrent checkpoints preserve both heads");
        var resolved=new GoogleConfigCommit{Id="resolved",Parents=new[]{cp.Id,cp2.Id},Configuration=current};
        var next=GoogleConfigRetention.CreateCheckpoint(new[]{cp,cp2,resolved},"checkpoint-three");
        Check(GoogleConfigGraph.Validate(new[]{next}).MatchesPublication(cp)&&GoogleConfigGraph.Validate(new[]{next}).MatchesBaseline(initial.Id,original),"next checkpoint flattens previous receipts");
        var wrong=new GoogleConfigCommit{Id="bad-child",Parents=new[]{cp.Id},Configuration=original};
        Reject(()=>GoogleConfigGraph.Validate(new[]{cp,wrong}),"physical descendant must preserve deletion markers");
        // Coordinator: verified local state, durable checkpoint publication,
        // partial batch removal, restart, and old-PC anchor adoption.
        var store=new ProfileStore(Path.Combine(directory,"retention"));
        store.Update(c=>c with {Profiles=new(){q},Theme="dark"});
        var account=GoogleSyncState.AccountKey("client","retention");
        var state=GoogleSyncState.Bind(store,account,true);
        state=GoogleSyncState.StageExistingHead(store,account,state.Generation,graph,CloudConfiguration.FromLocal(store.Load()),false);
        state=GoogleSyncState.CompletePending(store,account,state.Generation,graph);
        var cloud=graph.ToList();int allocated=0,published=0,removed=0;bool failAfterDelete=false;
        var io=new GoogleSyncIo(ct=>Task.FromResult(cloud.ToArray()),ct=>Task.FromResult(false),ct=>Task.FromResult("retention-"+(++allocated)),
            (commit,ct)=>{published++;cloud.Add(GoogleConfigCommit.Parse(commit.Serialize()));return Task.CompletedTask;},
            (verified,id,candidate,ct)=>{
                Check(GoogleConfigRetention.Covered(verified,id).Any(x=>x.Id==candidate.Id),"fake delete receives verified coverage");
                cloud.RemoveAll(x=>x.Id==candidate.Id);removed++;
                if(failAfterDelete){failAfterDelete=false;throw new IOException("lost delete reply");}
                return Task.CompletedTask;
            });
        var coordinator=new GoogleSyncCoordinator(store,account,io,_=>false);
        var review=await coordinator.PrepareRetentionAsync(default);
        await RejectAsync(()=>coordinator.PublishCheckpointAsync(review,false,default),"checkpoint requires explicit approval");
        state=await coordinator.PublishCheckpointAsync(review,true,default);
        Check(state.BaselineCommitId=="retention-1"&&state.PendingCommit is null&&published==1,"checkpoint uses existing durable commit journal");
        review=await coordinator.PrepareRetentionAsync(default);
        await RejectAsync(()=>coordinator.PruneReviewedHistoryAsync(review,false,default),"history erase requires explicit approval");
        failAfterDelete=true;
        await RejectAsync(()=>coordinator.PruneReviewedHistoryAsync(review,true,default),"lost delete reply leaves a valid partial graph");
        Check(removed==1&&GoogleConfigGraph.Validate(cloud).MatchesBaseline(initial.Id,original),"partial erase still proves old anchor");
        await RejectAsync(()=>coordinator.PruneReviewedHistoryAsync(review,true,default),"stale prune review rejected after partial deletion");
        coordinator=new GoogleSyncCoordinator(store,account,io,_=>false);
        review=await coordinator.PrepareRetentionAsync(default);
        var result=await coordinator.PruneReviewedHistoryAsync(review,true,default);
        Check(result.Removed==1&&result.Remaining==0&&!result.GraphChanged&&cloud.Count==1,"fresh review completes bounded prune");
        var oldStore=new ProfileStore(Path.Combine(directory,"retention-old"),()=>false);
        oldStore.Update(c=>c with {Profiles=new(){p,q}});
        var oldState=GoogleSyncState.Bind(oldStore,account,true);
        oldState=GoogleSyncState.StageExistingHead(oldStore,account,oldState.Generation,new[]{initial},CloudConfiguration.FromLocal(oldStore.Load()),false);
        oldState=GoogleSyncState.CompletePending(oldStore,account,oldState.Generation,new[]{initial});
        var oldCoordinator=new GoogleSyncCoordinator(oldStore,account,io,_=>false);
        var oldReview=await oldCoordinator.PrepareAsync(default);
        Check(oldReview.RequiresDestructiveApproval&&oldReview.Merge!.Cloud!.Profiles.All(x=>x.Id!=p.Id),"offline PC reviews tombstones after compaction");
        oldState=await oldCoordinator.ApplyAsync(oldReview,true,true,default);
        Check(oldState.BaselineCommitId==state.BaselineCommitId&&oldStore.Load().Profiles.Count==1&&published==1,"old PC adopts checkpoint without history recreation");
    }
}
