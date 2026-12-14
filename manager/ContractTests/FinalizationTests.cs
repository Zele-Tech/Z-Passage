// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
internal static class FinalizationTests
{
    internal static void Run(string root)
    {
        void Check(bool ok,string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS: "+name); }
        void Reject(Action action,string name) { try { action(); } catch (Exception e) when (e is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException or IOException) { Console.WriteLine("PASS: "+name); return; } throw new Exception(name); }
        var account = GoogleSyncState.AccountKey("client","account");
        var id = new string('a',32);
        var p = new PlcProfile { Id=id, Name="Original", Ip="192.168.1.10", ProtectedPassword=new byte[]{1} };
        bool engineRunning=false;
        var store = new ProfileStore(Path.Combine(root,"finalize"),()=>engineRunning);
        var local = store.Update(c=>c with { Profiles=new(){p}, Tray=false });
        var expected = CloudConfiguration.FromLocal(local);
        var target = expected with { Schema=2, Profiles=new(){expected.Profiles[0] with { Name="Renamed" }} };
        var first = new GoogleConfigCommit { Id="first", Configuration=target };
        GoogleSyncState.Bind(store,account,true);
        Reject(()=>GoogleSyncState.StageCommit(store,account,0,first,expected with {Theme="dark"},Array.Empty<GoogleConfigCommit>(),false),"stale local stage rejected");
        GoogleSyncState.StageCommit(store,account,0,first,expected,Array.Empty<GoogleConfigCommit>(),false);
        Reject(()=>GoogleSyncState.CompletePending(store,account,1,Array.Empty<GoogleConfigCommit>()),"missing remote intent cannot complete");
        Reject(()=>GoogleSyncState.CompletePending(store,account,1,new[]{first,first with {Id="sibling"}}),"parallel heads retain pending");
        Reject(()=>GoogleSyncState.CompletePending(store,account,1,new[]{first with {Configuration=target with {Theme="dark"}}}),"different remote bytes rejected");
        store.Update(c=>c with { Theme="dark" });
        Reject(()=>GoogleSyncState.CompletePending(store,account,1,new[]{first}),"concurrent local changes not overwritten");
        Check(GoogleSyncState.Load(store,account)!.PendingCommit is not null && store.Load().Theme=="dark","pending and local edit preserved");
        store.Update(c=>c with { Theme=local.Theme, Profiles=new(){p with {ProtectedPassword=new byte[]{2}}} });
        var finished=GoogleSyncState.CompletePending(store,account,1,new[]{first});
        Check(finished.BaselineCommitId==first.Id && finished.PendingCommit is null && finished.PendingLocalSnapshot is null,"anchored baseline and journal clear");
        Check(store.Load().Profiles[0].Name=="Renamed" && store.Load().Profiles[0].ProtectedPassword!.SequenceEqual(new byte[]{2}) && !store.Load().Tray,"latest local credentials and preferences preserved");
        var prior=CloudConfiguration.FromLocal(store.Load());
        var changed=target with {Profiles=new(){target.Profiles[0] with {Ip="192.168.1.11"}}};
        var second=new GoogleConfigCommit {Id="second",Parents=new[]{first.Id},Configuration=changed};
        Reject(()=>GoogleSyncState.StageCommit(store,account,2,second,prior,Array.Empty<GoogleConfigCommit>(),true),"missing baseline blocked");
        Reject(()=>GoogleSyncState.StageCommit(store,account,2,second,prior,new[]{first},false),"endpoint approval required");
        GoogleSyncState.StageCommit(store,account,2,second,prior,new[]{first},true);
        // Exercise the actual guard against deterministic test process state.
        // An unrelated installed HMI must never affect a temporary test workspace.
        var startup=new StartupStore(store);
        startup.Update(c=>{c.Devices[id]=new PlcStartup(10,false,ProfileStore.CredentialEndpoint(p));return c;});
        ProfileStore.AtomicWrite(store.SecretPath(id),new byte[]{42});
        engineRunning=true;
        bool blocked=false;
        try { store.GuardSyncSnapshot(prior,changed,()=>0); }
        catch(InvalidOperationException e) when(e.Message=="Close all HMI windows before destructive cloud changes.") { blocked=true; }
        Check(blocked && store.Load().Profiles[0].Ip==p.Ip && store.Load().Profiles[0].ProtectedPassword!.SequenceEqual(new byte[]{2}) && startup.Load().Devices.ContainsKey(id) && File.Exists(store.SecretPath(id)),"active engine blocks endpoint change before clearing local data");
        engineRunning=false;
        // Require the injected failure itself, not any unrelated exception before the write.
        bool simulated=false;
        try { store.GuardSyncSnapshot<int>(prior,changed,()=>throw new IOException("simulated state write failure")); }
        catch(IOException e) when(e.Message=="simulated state write failure") { simulated=true; }
        Check(simulated,"interrupted state write simulated");
        Check(!startup.Load().Devices.ContainsKey(id) && !File.Exists(store.SecretPath(id)),"old endpoint startup and temporary engine mirror cleared");
        Check(store.Load().Profiles[0].Ip=="192.168.1.11" && store.Load().Profiles[0].ProtectedPassword!.SequenceEqual(new byte[]{2}),"changed endpoint preserves latest local credential");
        store.Update(c=>c with {Profiles=new(){c.Profiles[0] with {ProtectedPassword=new byte[]{3}}}});
        var recovered=GoogleSyncState.CompletePending(store,account,3,new[]{first,second});
        Check(recovered.BaselineCommitId==second.Id && recovered.PendingCommit is null && store.Load().Profiles[0].ProtectedPassword!.SequenceEqual(new byte[]{3}),"recovery does not rewrite already-applied profiles");
        var deleted=changed with {Profiles=new(),DeletedIds=new(){id}};
        var third=new GoogleConfigCommit {Id="third",Parents=new[]{second.Id},Configuration=deleted};
        Reject(()=>GoogleSyncState.StageCommit(store,account,4,third,CloudConfiguration.FromLocal(store.Load()),new[]{first,second},false),"profile deletion approval required");
        GoogleSyncState.StageCommit(store,account,4,third,CloudConfiguration.FromLocal(store.Load()),new[]{first,second},true);
        File.WriteAllText(Path.Combine(store.Root,"profiles.json"),"{broken");
        Reject(()=>GoogleSyncState.CompletePending(store,account,5,new[]{first,second,third}),"corrupt primary cannot fall back silently during sync");
        Check(GoogleSyncState.Load(store,account)!.PendingCommit is not null,"corrupt primary leaves intent intact");
    }
}
