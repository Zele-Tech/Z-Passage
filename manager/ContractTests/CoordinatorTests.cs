// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
internal static class CoordinatorTests
{
    private sealed class Cloud
    {
        internal List<GoogleConfigCommit> Graph=new();
        internal int Reads, Allocations, Uploads;
        internal bool Legacy, LoseReply;
        internal Action<GoogleConfigCommit>? AfterPublish;
        internal GoogleSyncIo Io => new(
            ct=>{ct.ThrowIfCancellationRequested();Reads++;return Task.FromResult(Graph.Select(x=>GoogleConfigCommit.Parse(x.Serialize())).ToArray());},
            ct=>{ct.ThrowIfCancellationRequested();return Task.FromResult(Legacy);},
            ct=>{ct.ThrowIfCancellationRequested();Allocations++;return Task.FromResult("allocated-"+Allocations);},
            (commit,ct)=>{
                ct.ThrowIfCancellationRequested();Uploads++;
                var existing=Graph.SingleOrDefault(x=>x.Id==commit.Id);
                if (existing is null) Graph.Add(GoogleConfigCommit.Parse(commit.Serialize()));
                else if (!existing.Serialize().SequenceEqual(commit.Serialize())) throw new InvalidDataException("Mock immutable mismatch");
                AfterPublish?.Invoke(commit);
                if (LoseReply) {LoseReply=false;throw new IOException("Simulated lost reply");}
                return Task.CompletedTask;
            });
    }
    internal static async Task RunAsync(string directory)
    {
        void Check(bool ok,string name) {if (!ok) throw new Exception(name);Console.WriteLine("PASS: "+name);}
        async Task Reject(Func<Task> action,string name) {try {await action();} catch(Exception e) when(e is InvalidDataException or InvalidOperationException or IOException or OperationCanceledException) {Console.WriteLine("PASS: "+name);return;} throw new Exception(name);}
        var store=new ProfileStore(Path.Combine(directory,"coordinator"),()=>false);
        var account=GoogleSyncState.AccountKey("client","coordinator");
        var cloud=new Cloud(); bool active=false;
        var coordinator=new GoogleSyncCoordinator(store,account,cloud.Io,_=>active);
        var p=new PlcProfile {Name="First",Ip="192.0.2.1",ProtectedPassword=new byte[]{5}};
        store.Update(c=>c with {Profiles=new(){p}});
        await Reject(()=>coordinator.PrepareAsync(default),"no sync reads without account consent");
        Check(cloud.Reads==0,"consent gate precedes network");
        coordinator.Bind(true);
        var proposal=await coordinator.PrepareAsync(default);
        await Reject(()=>coordinator.ApplyAsync(proposal,false,false,default),"no upload without explicit reviewed plan");
        Check(cloud.Uploads==0,"no implicit upload");
        var committed=await coordinator.ApplyAsync(proposal,true,false,default);
        Check(cloud.Uploads==1 && committed.PendingCommit is null && committed.BaselineCommitId=="allocated-1","first reviewed upload and local completion");
        var unchanged=await coordinator.PrepareAsync(default);
        Check(unchanged.CanAdoptExistingHead,"unchanged sync adopts existing head");
        committed=await coordinator.ApplyAsync(unchanged,true,false,default);
        Check(cloud.Uploads==1 && cloud.Allocations==1,"no history growth on unchanged sync");
        var anchor=cloud.Graph.Single();
        var renamed=anchor.Configuration with {Profiles=new(){anchor.Configuration.Profiles[0] with {Name="Cloud rename"}}};
        var remote=new GoogleConfigCommit {Id="remote",Parents=new[]{anchor.Id},Configuration=renamed};cloud.Graph.Add(remote);
        committed=await coordinator.ApplyAsync(await coordinator.PrepareAsync(default),true,false,default);
        Check(cloud.Uploads==1 && store.Load().Profiles[0].Name=="Cloud rename" && store.Load().Profiles[0].ProtectedPassword!.SequenceEqual(new byte[]{5}),"remote-only adoption preserves local password");
        var moved=remote.Configuration with {Profiles=new(){remote.Configuration.Profiles[0] with {Ip="192.0.2.2"}}};
        var endpoint=new GoogleConfigCommit {Id="endpoint",Parents=new[]{remote.Id},Configuration=moved};cloud.Graph.Add(endpoint);
        var destructive=await coordinator.PrepareAsync(default);
        Check(destructive.RequiresDestructiveApproval,"endpoint change explicitly reviewed");
        await Reject(()=>coordinator.ApplyAsync(destructive,true,false,default),"endpoint change without approval blocked");
        active=true;await Reject(()=>coordinator.ApplyAsync(destructive,true,true,default),"affected live HMI blocks preflight");active=false;
        committed=await coordinator.ApplyAsync(destructive,true,true,default);
        Check(store.Load().Profiles[0].ProtectedPassword!.SequenceEqual(new byte[]{5}) && store.Load().Profiles[0].Ip=="192.0.2.2","changed endpoint preserves local credential");
        store.Update(c=>c with {Theme="dark"});
        var stale=await coordinator.PrepareAsync(default);
        store.Update(c=>c with {Theme="light"});
        await Reject(()=>coordinator.ApplyAsync(stale,true,false,default),"stale local review cannot commit");
        var retry=await coordinator.PrepareAsync(default);cloud.LoseReply=true;
        await Reject(()=>coordinator.ApplyAsync(retry,true,false,default),"lost publish reply leaves durable intent");
        var pending=GoogleSyncState.Load(store,account)!;
        Check(pending.PendingCommit is not null && cloud.Graph.Any(x=>x.Id==pending.PendingCommit.Id),"exact uploaded intent retained");
        int uploads=cloud.Uploads;
        await Reject(()=>coordinator.RecoverAsync(true,default,pending.Generation+1),"stale reviewed recovery generation blocked");
        Check(cloud.Uploads==uploads && GoogleSyncState.Load(store,account)!.PendingCommit is not null,"stale recovery leaves journal intact");
        Check(await coordinator.TryRecoverNonDestructiveAsync(default),"ordinary pending profile recovered automatically");
        committed=coordinator.InspectState()!;
        Check(cloud.Uploads==uploads && committed.PendingCommit is null,"recovery does not reupload published commit");
        var baseline=cloud.Graph.Single(x=>x.Id==committed.BaselineCommitId);
        store.Update(c=>c with {Language="hr"});
        cloud.AfterPublish=commit=>{
            var sibling=new GoogleConfigCommit {Id="sibling",Parents=new[]{baseline.Id},Configuration=baseline.Configuration with {Theme="dark"}};
            cloud.Graph.Add(sibling);cloud.AfterPublish=null;
        };
        await Reject(async()=>{await coordinator.ApplyAsync(await coordinator.PrepareAsync(default),true,false,default); },"competing cloud head prevents completion");
        pending=GoogleSyncState.Load(store,account)!;Check(pending.PendingCommit is not null,"competing write retains pending commit");
        var branch=await coordinator.PrepareAsync(default);
        Check(branch.Branches.Heads.Length==2 && branch.Merge?.Cloud is not null,"independent cloud branches and local changes reviewed together");
        committed=await coordinator.ApplyAsync(branch,true,false,default);
        Check(committed.PendingCommit is null && store.Load().Language=="hr" && store.Load().Theme=="dark" && GoogleConfigCommit.Heads(cloud.Graph).Length==1,"parallel cloud recovery integrates both changes");
        cloud.Legacy=true;await Reject(()=>coordinator.PrepareAsync(default),"legacy config requires explicit migration");cloud.Legacy=false;
        var other=new GoogleSyncCoordinator(store,GoogleSyncState.AccountKey("client","other"),cloud.Io,_=>false);
        await Reject(()=>other.PrepareAsync(default),"other Google account blocked");
        // A full graph still permits read-only adoption. A new write fails
        // without allocating an ID or deleting any history.
        var fullStore=new ProfileStore(Path.Combine(directory,"coordinator-full"));
        var fullCloud=new Cloud();
        var empty=CloudConfiguration.FromLocal(new Configuration()) with {Schema=2};
        for (int i=0;i<GoogleConfigCommit.MaxCommits;i++) fullCloud.Graph.Add(new GoogleConfigCommit {Id="node-"+i,Parents=i==0?Array.Empty<string>():new[]{"node-"+(i-1)},Configuration=empty});
        var full=new GoogleSyncCoordinator(fullStore,GoogleSyncState.AccountKey("client","full"),fullCloud.Io,_=>false);
        full.Bind(true);
        await full.ApplyAsync(await full.PrepareAsync(default),true,false,default);
        Check(fullCloud.Allocations==0 && fullCloud.Uploads==0,"full graph allows existing-head adoption");
        fullStore.Update(c=>c with {Profiles=new(){p}});
        await Reject(async()=>{await full.ApplyAsync(await full.PrepareAsync(default),true,false,default); },"full graph blocks new write safely");
        Check(fullCloud.Allocations==0 && fullCloud.Graph.Count==GoogleConfigCommit.MaxCommits,"capacity checked before ID allocation, no pruning");

        var laptop = new ProfileStore(Path.Combine(directory,"coordinator-second-laptop"),()=>false);
        laptop.Update(c => c with { Language="hr", Theme="dark", RetryLimit=20 });
        var saved = CloudConfiguration.FromLocal(new Configuration {
            Language="system", Theme="light", RetrySeconds=5, RetryLimit=10, Profiles=new(){p}
        }) with { Schema=2, LegacyDefaultPlc=p.Id };
        var shared = new Cloud { Graph = new(){new GoogleConfigCommit {Id="saved-cloud",Configuration=saved}} };
        var second = new GoogleSyncCoordinator(laptop,account,shared.Io,_=>false);
        second.Bind(true);
        var pull = await second.PrepareAsync(default);
        Check(pull.CanAdoptExistingHead && !pull.RequiresDestructiveApproval, "first pull uses saved cloud data without extra approval");
        await second.ApplyAsync(pull,true,false,default);
        Check(GoogleSyncFinalization.SameProjection(CloudConfiguration.FromLocal(laptop.Load()),saved) &&
            laptop.Load().Profiles.Single().ProtectedPassword is null && shared.Uploads==0 && shared.Allocations==0,
            "second laptop received exact settings and profiles with no cloud write or password transfer");
        laptop.Update(c => c with { Profiles=new(), Language="hr" });
        pull = await second.PrepareAsync(default);
        Check(pull.CanAdoptExistingHead && !pull.RequiresDestructiveApproval &&
            GoogleReviewPresentation.Changes(pull).All(row => row.Scope=="local"),
            "a missing local PLC and different language cannot become cloud edits");
        await second.ApplyAsync(pull,true,false,default);
        Check(shared.Uploads==0 && shared.Allocations==0 && laptop.Load().Profiles.Single().Id==p.Id &&
            laptop.Load().Language=="system", "repaired an existing second laptop from the original cloud snapshot");
        laptop.RemoveProfile(p.Id, trackForSync: true);
        var intentional = await second.PrepareAsync(default);
        Check(intentional.RequiresDestructiveApproval && intentional.Merge!.CloudDeletes.Single()==p.Id,
            "explicit local removal still reaches the deletion review");
        await second.ApplyAsync(intentional,true,true,default);
        Check(shared.Graph.Last().Configuration.DeletedIds.Contains(p.Id) && laptop.Load().LocallyRemovedPlcIds.Count==0,
            "confirmed removal publishes a tombstone and consumes local intent");

        var rejoinStore = new ProfileStore(Path.Combine(directory,"coordinator-rejoin"));
        var rejoinCloud = new Cloud { Graph = new() { new GoogleConfigCommit {Id="original-cloud",Configuration=saved with {LegacyDefaultPlc=null}} } };
        var rejoin = new GoogleSyncCoordinator(rejoinStore,account,rejoinCloud.Io,_=>false);
        rejoin.Bind(true);
        await rejoin.ApplyAsync(await rejoin.PrepareAsync(default),true,false,default);
        var kept = new PlcProfile {Name="Kept locally",Ip="192.0.2.5",ProtectedPassword=new byte[]{9}};
        var removed = new PlcProfile {Name="Removed offline",Ip="192.0.2.6"};
        rejoinStore.Update(c => c with { Profiles=c.Profiles.Append(kept).Append(removed).ToList(),
            LocallyRemovedPlcIds = new() { Guid.NewGuid().ToString("N") } });
        using (GoogleOperationLease.Acquire(rejoinStore)) GoogleSyncState.ResetLocalWorkspace(rejoinStore);
        rejoinStore.RemoveProfile(p.Id, trackForSync: false);
        rejoinStore.RemoveProfile(removed.Id, trackForSync: false);
        Check(rejoinStore.Load().Profiles.Single().Id==kept.Id && rejoinStore.Load().LocallyRemovedPlcIds.Count==0,
            "disconnect keeps local devices and offline deletions are not queued for cloud");
        // Also model a pre-upgrade deletion marker left over while signed out.
        rejoinStore.Update(c => c with { LocallyRemovedPlcIds = new() { p.Id } });
        var restarted = rejoin.Bind(true);
        Check(restarted.Baseline is null && rejoinStore.Load().LocallyRemovedPlcIds.Count==0,
            "same-account rejoin does not inherit the old baseline or pre-upgrade deletion markers");
        var combined = await rejoin.PrepareAsync(default);
        Check(!combined.RequiresDestructiveApproval && combined.Merge!.Conflicts.Count==0 && combined.Merge.CloudDeletes.Count==0,
            "joining again merges current local and cloud devices without replaying deletions");
        await rejoin.ApplyAsync(combined,true,false,default);
        var both = rejoinStore.Load();
        Check(rejoinCloud.Uploads==1 && rejoinCloud.Graph.Last().Configuration.DeletedIds.Count==0 &&
            rejoinCloud.Graph.Last().Configuration.Profiles.Select(x=>x.Id).ToHashSet().SetEquals(new[]{p.Id,kept.Id}) &&
            both.Profiles.Select(x=>x.Id).ToHashSet().SetEquals(new[]{p.Id,kept.Id}) &&
            both.Profiles.Single(x=>x.Id==kept.Id).ProtectedPassword!.SequenceEqual(new byte[]{9}),
            "rejoin restores the cloud PLC, uploads the remaining local PLC and keeps its password local");
        // Same automatic path used by the background UI. Two independent PCs,
        // no review or interactive decision on either machine.
        var autoCloud=new Cloud();
        var autoAStore=new ProfileStore(Path.Combine(directory,"auto-A"),()=>false);
        var autoBStore=new ProfileStore(Path.Combine(directory,"auto-B"),()=>false);
        var autoAccount=GoogleSyncState.AccountKey("client","automatic");
        bool autoBActive=false;
        var autoA=new GoogleSyncCoordinator(autoAStore,autoAccount,autoCloud.Io,_=>false);
        var autoB=new GoogleSyncCoordinator(autoBStore,autoAccount,autoCloud.Io,_=>autoBActive);
        autoA.Bind(true);autoB.Bind(true);
        async Task Sweep(GoogleSyncCoordinator c) {
            if(c.InspectState()!.PendingCommit is not null) await c.RecoverAutomaticallyAsync(default);
            var plan=c.ResolveAutomatically(await c.PrepareAsync(default));
            await c.ApplyAsync(plan,true,true,default);
        }
        var a1=new PlcProfile{Name="Delete me",Ip="192.0.2.50"};
        var a2=new PlcProfile{Name="Keep me",Ip="192.0.2.51"};
        autoAStore.Update(c=>c with {Profiles=new(){a1,a2}});
        await Sweep(autoA);await Sweep(autoB);
        Check(autoBStore.Load().Profiles.Count==2,"automatic second PC gets profiles");
        autoAStore.RemoveProfile(a1.Id,true);autoCloud.LoseReply=true;
        await Reject(()=>Sweep(autoA),"automatic destructive upload reply lost");
        await Sweep(autoA);
        Check(autoA.InspectState()!.PendingCommit is null,"automatic destructive journal recovery");
        autoBActive=true;
        await Reject(()=>Sweep(autoB),"automatic sync does not interrupt affected live HMI");
        Check(autoBStore.Load().Profiles.Count==2,"active HMI local profile preserved while waiting");
        autoBActive=false;await Sweep(autoB);
        Check(autoBStore.Load().Profiles.Single().Id==a2.Id && autoAStore.Load().Profiles.Single().Id==a2.Id,"automatic delete propagates on both PCs without review");
        autoBStore.Update(c=>c with {Profiles=c.Profiles.Append(a1).ToList()});
        await Sweep(autoB);
        Check(autoBStore.Load().Profiles.All(x=>x.Id!=a1.Id),"automatic tombstone prevents resurrection");
        autoAStore.Update(c=>c with {Profiles=new(){a2 with {Name="A edit"}}});
        autoBStore.Update(c=>c with {Profiles=new(){a2 with {Name="B edit"}}});
        await Sweep(autoA);await Sweep(autoB);await Sweep(autoA);
        Check(autoAStore.Load().Profiles.Single().Name=="B edit" && autoBStore.Load().Profiles.Single().Name=="B edit","automatic competing edits converge");
        autoAStore.Update(c=>c with {Profiles=new(){a2 with {Name="Pending edit"}}});
        autoCloud.LoseReply=true;await Reject(()=>Sweep(autoA),"automatic interrupted edit");
        autoAStore.Update(c=>c with {Profiles=new(){a2 with {Name="Newer local edit"}}});
        await Sweep(autoA);await Sweep(autoB);
        Check(autoBStore.Load().Profiles.Single().Name=="Newer local edit","new local edit survives interrupted publication");
    }
}
