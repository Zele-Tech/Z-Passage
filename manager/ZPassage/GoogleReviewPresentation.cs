// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

internal sealed record GoogleReviewOption(string Id,string Value);
internal sealed record GoogleReviewConflict(string Key,bool Branch,GoogleReviewOption[] Options);
internal sealed record GoogleReviewChange(string Scope,string Key,string Before,string After);

// Only allow-listed cloud projections enter presentation. No secrets or raw
// profile database, and no network or mutation from rendering these values.
internal static class GoogleReviewPresentation
{
    internal const int MaxReviewRows=20000;
    internal static string Value(CloudConfiguration? c,string key)
    {
        if(c is null)return "—";
        if(key.StartsWith("profile:",StringComparison.Ordinal)){
            var p=c.Profiles.SingleOrDefault(x=>x.Id==key[8..]);
            return p is null?"—":p.Name+"  •  "+ProfileStore.CredentialEndpoint(p.AsLocalWithoutPassword());
        }
        return key switch{
            "settings:language"=>c.Language,"settings:theme"=>c.Theme,
            "settings:reconnect"=>$"{(c.AutoReconnect?"ON":"OFF")} / {c.RetrySeconds}s / {(c.RetryLimit==0?"∞":c.RetryLimit.ToString())}",
            _=>"—"
        };
    }
    internal static GoogleReviewConflict[] Conflicts(GoogleSyncReview review)
    {
        var nodes=review.Graph.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(review.Branches.Conflicts.Count!=0)return review.Branches.Conflicts.Select(c=>new GoogleReviewConflict(c.Key,true,
            c.CandidateHeads.Select(id=>new GoogleReviewOption(id,Value(nodes[id].Configuration,c.Key))).ToArray())).ToArray();
        return review.Merge?.Conflicts.Select(c=>new GoogleReviewConflict(c.Key,false,c.Kind=="RemoteConfigurationMissing"?Array.Empty<GoogleReviewOption>():new[]{
            new GoogleReviewOption("local",Value(review.Local,c.Key)),new GoogleReviewOption("cloud",Value(review.Branches.Configuration,c.Key))})).ToArray()??Array.Empty<GoogleReviewConflict>();
    }
    internal static GoogleReviewChange[] Changes(CloudConfiguration? before,CloudConfiguration after,string scope)
    {
        var previous=before?.Profiles.ToDictionary(p=>p.Id,StringComparer.Ordinal)??new Dictionary<string,CloudPlcProfile>(StringComparer.Ordinal);
        var next=after.Profiles.ToDictionary(p=>p.Id,StringComparer.Ordinal);
        var changes=new List<GoogleReviewChange>();
        static string Profile(CloudPlcProfile? p)=>p is null?"—":p.Name+"  •  "+ProfileStore.CredentialEndpoint(p.AsLocalWithoutPassword());
        foreach(var id in previous.Keys.Concat(next.Keys).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal)){
            previous.TryGetValue(id,out var a);next.TryGetValue(id,out var b);
            if(a!=b)changes.Add(new(scope,"profile:"+id,Profile(a),Profile(b)));
        }
        foreach(var key in new[]{"settings:language","settings:theme","settings:reconnect"}){
            var old=Value(before,key);var value=Value(after,key);
            bool same=old==value;
            if(!same)changes.Add(new(scope,key,old,value));
        }
        return changes.ToArray();
    }
    internal static GoogleReviewChange[] Changes(GoogleSyncReview review)
    {
        var target=review.Merge?.Cloud??throw new InvalidOperationException("Resolve conflicts before reviewing changes.");
        var list=Changes(review.Local,target,"local").ToList();
        if(review.Branches.Heads.Length==0)list.AddRange(Changes(null,target,"cloud"));
        else foreach(var id in review.Branches.Heads){
            list.AddRange(Changes(review.Graph.Single(c=>c.Id==id).Configuration,target,"cloud:"+id));
            if(list.Count>MaxReviewRows)throw new InvalidOperationException("Review exceeds display limit; no changes applied.");
        }
        if(list.Count>MaxReviewRows)throw new InvalidOperationException("Review exceeds display limit; no changes applied.");
        return list.ToArray();
    }
}
