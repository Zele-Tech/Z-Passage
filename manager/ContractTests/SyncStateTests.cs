// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
internal static class SyncStateTests
{
    internal static void Run(string root)
    {
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS: " + name); }
        void Reject(Action action, string name) { try { action(); } catch (Exception e) when (e is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException) { Console.WriteLine("PASS: " + name); return; } throw new Exception(name); }
        var store = new ProfileStore(Path.Combine(root,"sync-state"));
        var a = GoogleSyncState.AccountKey("client-a","user-a");
        var b = GoogleSyncState.AccountKey("client-a","user-b");
        Check(a != b && a != GoogleSyncState.AccountKey("client-b","user-a"), "account and client namespaces isolated");
        Check(GoogleSyncState.Load(store,a) is null,"no initial state");
        Reject(()=>GoogleSyncState.Bind(store,a,false),"no implicit consent");
        var bound = GoogleSyncState.Bind(store,a,true);
        Check(bound.Generation==0 && !bound.PreviewConsent && bound.Baseline is null,"initial consent with preview off");
        Reject(()=>GoogleSyncState.Load(store,b),"other account cannot load baseline");
        Reject(()=>GoogleSyncState.Bind(store,b,true),"other account cannot bind existing workspace");
        var next = GoogleSyncState.SetPreviewConsent(store,a,0,true);
        Check(next.Generation==1 && GoogleSyncState.Load(store,a)!.PreviewConsent,"consent persists");
        Reject(()=>GoogleSyncState.SetPreviewConsent(store,a,0,false),"stale state update blocked");
        var id = new string('a',32);
        var snapshot = CloudConfiguration.FromLocal(new Configuration()) with { Schema=2, DeletedIds=new(){id} };
        var saved = GoogleSyncState.RecordCommittedBaseline(store,a,1,snapshot);
        Check(saved.Generation==2 && GoogleSyncState.Load(store,a)!.Baseline!.DeletedIds.Single()==id,"baseline and deletion history persist");
        Reject(()=>GoogleSyncState.RecordCommittedBaseline(store,a,2,snapshot with {DeletedIds=new()}),"deletion history cannot regress");
        var commit = new GoogleConfigCommit { Id="commit-test", Configuration=snapshot };
        var expected = CloudConfiguration.FromLocal(new Configuration());
        Reject(()=>GoogleSyncState.StageCommit(store,a,2,commit,expected,Array.Empty<GoogleConfigCommit>(),false),"unanchored baseline cannot stage");
        var fresh = new ProfileStore(Path.Combine(root,"sync-state-fresh"));
        GoogleSyncState.Bind(fresh,a,true);
        var staged=GoogleSyncState.StageCommit(fresh,a,0,commit,expected,Array.Empty<GoogleConfigCommit>(),false);
        Check(staged.Generation==1 && GoogleSyncState.Load(fresh,a)!.PendingCommit!.Serialize().SequenceEqual(commit.Serialize()),"pending intent persists exact payload across restart");
        Reject(()=>GoogleSyncState.StageCommit(fresh,a,1,commit with { Id="another" },expected,Array.Empty<GoogleConfigCommit>(),false),"pending intent cannot be replaced");
        Reject(()=>GoogleSyncState.RecordCommittedBaseline(fresh,a,1,snapshot),"pending intent cannot be bypassed by baseline update");
        Reject(()=>GoogleSyncState.SetPreviewConsent(fresh,a,1,false),"state cannot change during pending commit");
        Reject(()=>GoogleSyncState.Load(fresh,b),"another account cannot recover pending intent");
        Reject(()=>GoogleSyncState.SwitchBinding(store,b,a,2,false),"account switch requires explicit consent");
        Reject(()=>GoogleSyncState.SwitchBinding(store,b,a,1,true),"stale account switch blocked");
        Reject(()=>GoogleSyncState.SwitchBinding(fresh,b,a,1,true),"pending configuration blocks account switch");
        var newBinding=GoogleSyncState.SwitchBinding(store,b,a,2,true);
        Check(newBinding.Account==b&&newBinding.Baseline is null&&!newBinding.PreviewConsent,"different account gets independent baseline and consent");
        Reject(()=>GoogleSyncState.Load(store,a),"previous account cannot use new active workspace");
        var restored=GoogleSyncState.SwitchBinding(store,a,b,newBinding.Generation,true);
        Check(restored.Account==a&&restored.Generation>newBinding.Generation&&restored.Baseline is null&&!restored.PreviewConsent,
            "returning to an account starts with no old baseline or preview consent");
        GooglePreviewIntent.Stage(fresh,new GooglePreviewIntent {
            Account=a, Generation=staged.Generation, BaselineId=commit.Id,
            Profile=new CloudPlcProfile {Id=id,Name="Test PLC",Ip="192.0.2.1",Port=5900},
            Id="preview-test", Hash=new string('a',64)
        });
        using (GoogleOperationLease.Acquire(fresh)) GoogleSyncState.ResetLocalWorkspace(fresh);
        Check(GoogleSyncState.Load(fresh,a) is null && GooglePreviewIntent.Read(fresh) is null,
            "explicit disconnect forgets local profile and preview retries");
        File.WriteAllText(Path.Combine(store.Root,GoogleSyncState.FileName),"{broken");
        Reject(()=>GoogleSyncState.Bind(store,a,true),"corruption never resets state implicitly");
    }
}
