// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
namespace ZPassage;

// One pending upload per local workspace. No PNG, passwords or tokens in the
// journal. The original local capture must still match the exact hash to retry
// an absent cloud object; an already published object can be verified by ID.
// Callers hold GoogleOperationLease across the complete async operation.
internal sealed record GooglePreviewIntent
{
    [JsonRequired] public int Schema {get;init;}=1;
    [JsonRequired] public string Account {get;init;}="";
    [JsonRequired] public long Generation {get;init;}
    [JsonRequired] public string BaselineId {get;init;}="";
    [JsonRequired] public CloudPlcProfile Profile {get;init;}=new();
    [JsonRequired] public string Id {get;init;}="";
    [JsonRequired] public string Hash {get;init;}="";
    private static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=12};
    private static string PathFor(ProfileStore store)=>Path.Combine(store.Root,"oauth-tokens","preview-pending.local.json");
    private void Validate()
    {
        if(Schema!=1||Generation<0||Account is null||!Regex.IsMatch(Account,@"\A[a-f0-9]{64}\z")||Hash is null||!Regex.IsMatch(Hash,@"\A[a-f0-9]{64}\z")||!GoogleConfigCommit.ValidId(Id)||!GoogleConfigCommit.ValidId(BaselineId)||Profile is null)
            throw new InvalidDataException("Invalid pending HMI preview.");
        Profile.AsLocalWithoutPassword().Validate();
    }
    internal static GooglePreviewIntent? Read(ProfileStore store)
    {
        FileStream file;
        try {file=File.OpenRead(PathFor(store));}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        using(file){
            if(file.Length is <=0 or >16384)throw new InvalidDataException("Invalid pending HMI preview size.");
            var value=JsonSerializer.Deserialize<GooglePreviewIntent>(file,Json)??throw new InvalidDataException("Invalid pending HMI preview.");
            value.Validate();return value;
        }
    }
    internal static void Stage(ProfileStore store,GooglePreviewIntent intent)
    {
        intent.Validate();
        if(Read(store) is not null)throw new InvalidOperationException("Recover pending HMI upload first.");
        ProfileStore.AtomicWrite(PathFor(store),JsonSerializer.SerializeToUtf8Bytes(intent,Json));
    }
    internal static void Complete(ProfileStore store,GooglePreviewIntent intent)
    {
        if(Read(store)!=intent)throw new InvalidOperationException("Pending HMI upload changed.");
        File.Delete(PathFor(store));
    }
    internal static void RequireEmpty(ProfileStore store)
    {
        if(Read(store) is not null)throw new InvalidOperationException("Resolve pending HMI upload first.");
    }
    internal static void ForgetLocalRetry(ProfileStore store) => File.Delete(PathFor(store));
    // Explicitly abandon the retry intent, not the cloud object. An upload
    // with a lost response may already exist; user must review cloud inventory.
    internal static void Abandon(ProfileStore store,string account,bool explicitApproval,GooglePreviewIntent? expectedIntent=null,Action? ensureAuthorized=null)
    {
        using var operation=GoogleOperationLease.Acquire(store);
        var intent=Read(store)??throw new InvalidOperationException("No pending HMI upload.");
        ensureAuthorized?.Invoke();
        if(expectedIntent is not null && intent!=expectedIntent)throw new InvalidOperationException("Pending HMI upload changed; review again.");
        if(!explicitApproval||intent.Account!=account)throw new InvalidOperationException("Explicit same-account abandonment required.");
        Complete(store,intent);
    }
}
