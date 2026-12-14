// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
namespace ZPassage;

// A receipt identifies the canonical old object without retaining names, IPs,
// preferences or image bytes. It is not a signature or proof against a malicious
// writer with the same Drive access; verify physical objects before pruning.
internal sealed record GoogleConfigReceipt
{
    [JsonRequired] public string Id {get;init;}="";
    [JsonRequired] public string[] Parents {get;init;}=Array.Empty<string>();
    [JsonRequired] public string CommitHash {get;init;}="";
    [JsonRequired] public string ConfigurationHash {get;init;}="";
    internal static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    internal void Validate()
    {
        static bool Hash(string? value)=>value is not null&&Regex.IsMatch(value,@"\A[a-f0-9]{64}\z");
        if(!GoogleConfigCommit.ValidId(Id)||Parents is null||Parents.Length>GoogleConfigCommit.MaxCommits||
           Parents.Any(p=>!GoogleConfigCommit.ValidId(p)||p==Id)||Parents.Distinct(StringComparer.Ordinal).Count()!=Parents.Length||
           !Hash(CommitHash)||!Hash(ConfigurationHash))throw new InvalidDataException("Invalid configuration receipt.");
    }
    internal bool Matches(GoogleConfigReceipt other)=>Id==other.Id&&CommitHash==other.CommitHash&&ConfigurationHash==other.ConfigurationHash&&Parents.SequenceEqual(other.Parents);
    internal static GoogleConfigReceipt From(GoogleConfigCommit commit)=>new(){Id=commit.Id,Parents=commit.Parents.ToArray(),CommitHash=Digest(commit.Serialize()),ConfigurationHash=Digest(commit.Configuration.Serialize())};
}

internal sealed class GoogleConfigGraph
{
    internal const int MaxReceipts=4096;
    private const int MaxEdges=65536;
    internal IReadOnlyDictionary<string,GoogleConfigCommit> Physical {get;}
    internal IReadOnlyDictionary<string,GoogleConfigReceipt> Nodes {get;}
    internal string[] Heads {get;}
    private GoogleConfigGraph(Dictionary<string,GoogleConfigCommit> physical,Dictionary<string,GoogleConfigReceipt> nodes,string[] heads)
    {Physical=physical;Nodes=nodes;Heads=heads;}
    internal HashSet<string> Ancestors(string id,bool includeSelf=true)
    {
        var found=new HashSet<string>(StringComparer.Ordinal);var pending=new Stack<string>();pending.Push(id);
        while(pending.TryPop(out var current)){
            if(!Nodes.TryGetValue(current,out var node))throw new InvalidDataException("Missing graph node.");
            if(found.Add(current))foreach(var parent in node.Parents)pending.Push(parent);
        }
        if(!includeSelf)found.Remove(id);return found;
    }
    internal bool MatchesPublication(GoogleConfigCommit commit)=>Nodes.TryGetValue(commit.Id,out var receipt)&&receipt.Matches(GoogleConfigReceipt.From(commit));
    internal bool MatchesBaseline(string id,CloudConfiguration configuration)=>Nodes.TryGetValue(id,out var receipt)&&receipt.ConfigurationHash==GoogleConfigReceipt.Digest(configuration.Serialize());
    internal static GoogleConfigGraph Validate(IEnumerable<GoogleConfigCommit> commits)
    {
        var physical=new Dictionary<string,GoogleConfigCommit>(StringComparer.Ordinal);
        var nodes=new Dictionary<string,GoogleConfigReceipt>(StringComparer.Ordinal);long total=0;int edges=0;
        void Add(GoogleConfigReceipt r){
            r.Validate();
            if(nodes.TryGetValue(r.Id,out var old)){
                if(!old.Matches(r))throw new InvalidDataException("Contradictory configuration receipts.");return;
            }
            edges+=r.Parents.Length;
            if(nodes.Count>=MaxReceipts+GoogleConfigCommit.MaxCommits||edges>MaxEdges)throw new InvalidDataException("Receipt graph limit reached.");
            nodes.Add(r.Id,r);
        }
        foreach(var c in commits){
            total+=c.Serialize().Length;
            if(physical.Count>=GoogleConfigCommit.MaxCommits||total>GoogleConfigCommit.MaxGraphBytes||!physical.TryAdd(c.Id,c))throw new InvalidDataException("Invalid or oversized commit graph.");
            Add(GoogleConfigReceipt.From(c));
            if(c.Receipts is not null)foreach(var receipt in c.Receipts)Add(receipt);
        }
        // Kahn's algorithm, bounded and nonrecursive (untrusted receipts can
        // be much deeper than the physical commit limit).
        var incoming=nodes.ToDictionary(x=>x.Key,x=>x.Value.Parents.Length,StringComparer.Ordinal);
        var children=nodes.Keys.ToDictionary(id=>id,_=>new List<string>(),StringComparer.Ordinal);
        var referenced=new HashSet<string>(StringComparer.Ordinal);
        foreach(var r in nodes.Values)foreach(var parent in r.Parents){
            if(!children.TryGetValue(parent,out var list))throw new InvalidDataException("Missing parent or cyclic commit graph.");
            list.Add(r.Id);referenced.Add(parent);
        }
        var queue=new Queue<string>(incoming.Where(x=>x.Value==0).Select(x=>x.Key));int visited=0;
        while(queue.TryDequeue(out var current)){visited++;foreach(var child in children[current])if(--incoming[child]==0)queue.Enqueue(child);}
        if(visited!=nodes.Count)throw new InvalidDataException("Missing parent or cyclic commit graph.");
        var heads=physical.Keys.Where(id=>!referenced.Contains(id)).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
        if(nodes.Keys.Any(id=>!physical.ContainsKey(id)&&!referenced.Contains(id)))throw new InvalidDataException("Receipt without surviving physical descendant.");
        var graph=new GoogleConfigGraph(physical,nodes,heads);
        foreach(var c in physical.Values){
            if(c.Receipts is not null){
                // A checkpoint is a no-op descendant of one reconciled head.
                // Its receipts must cover exactly its own ancestors, not an
                // unrelated branch or arbitrary ID proposed for deletion.
                var covered=graph.Ancestors(c.Id,false);
                if(!covered.SetEquals(c.Receipts.Select(r=>r.Id)))throw new InvalidDataException("Checkpoint receipt coverage mismatch.");
                if(nodes[c.Parents[0]].ConfigurationHash!=GoogleConfigReceipt.Digest(c.Configuration.Serialize()))throw new InvalidDataException("Checkpoint altered its parent configuration.");
            }
            // Validate against nearest surviving physical ancestors on each
            // path, including paths through pruned objects. For missing
            // intermediate configurations there is no invented merge base.
            var seen=new HashSet<string>(StringComparer.Ordinal);var pending=new Stack<string>(c.Parents);
            var deleted=c.Configuration.DeletedIds.ToHashSet(StringComparer.Ordinal);
            var present=c.Configuration.Profiles.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            while(pending.TryPop(out var parent)){
                if(!seen.Add(parent))continue;
                if(physical.TryGetValue(parent,out var previous)){
                    if(previous.Configuration.DeletedIds.Any(d=>!deleted.Contains(d)))throw new InvalidDataException("Commit discarded deletion history.");
                    if(previous.Configuration.Profiles.Any(x=>!present.Contains(x.Id)&&!deleted.Contains(x.Id)))throw new InvalidDataException("Commit removed a profile without deletion history.");
                }else foreach(var ancestor in nodes[parent].Parents)pending.Push(ancestor);
            }
        }
        return graph;
    }
}
