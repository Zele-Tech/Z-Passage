// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
internal static class CommitGraphTests
{
    internal static void Run()
    {
        void Check(bool ok,string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS: "+name); }
        void Reject(Action action,string name) { try { action(); } catch (InvalidDataException) { Console.WriteLine("PASS: "+name); return; } throw new Exception(name); }
        var config=CloudConfiguration.FromLocal(new Configuration()) with { Schema=2 };
        var root=new GoogleConfigCommit { Id="root",Configuration=config };
        var left=new GoogleConfigCommit { Id="left",Parents=new[]{"root"},Configuration=config };
        var right=left with { Id="right" };
        Check(GoogleConfigCommit.Heads(new[]{root,left,right}).SequenceEqual(new[]{"left","right"}),"concurrent changes retain both branches");
        var merge=new GoogleConfigCommit { Id="merge",Parents=new[]{"left","right"},Configuration=config };
        Check(GoogleConfigCommit.Heads(new[]{root,left,right,merge}).SequenceEqual(new[]{"merge"}),"explicit multi-parent merge");
        Check(GoogleConfigCommit.Parse(merge.Serialize()).Serialize().SequenceEqual(merge.Serialize()),"exact commit roundtrip");
        Reject(()=>GoogleConfigCommit.Heads(new[]{left}),"missing parent blocked");
        Reject(()=>GoogleConfigCommit.Heads(new[]{root,root}),"duplicate ID blocked");
        Reject(()=>GoogleConfigCommit.Heads(new[]{left with { Parents=new[]{"right"} },right with { Parents=new[]{"left"} }}),"cycle blocked");
        Reject(()=>GoogleConfigCommit.Heads(new[]{root with {Configuration=config with {DeletedIds=new(){new string('a',32)}}},left}),"lost deletion history blocked");
        Check(GoogleConfigCommit.Heads(new[]{root,right with {Parents=Array.Empty<string>()}}).Length==2,"concurrent initial roots not silently selected");
    }
}
