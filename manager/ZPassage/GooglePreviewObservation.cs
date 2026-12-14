// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Text.Json;
using System.Text.RegularExpressions;
namespace ZPassage;

// Local-only reference, scoped to verified account + PLC ID + endpoint.
// A reference is the confirmed cloud image, never the previous local capture.
internal sealed record GooglePreviewObservation(string LocalHash,string CloudHash,byte[] Reference)
{
    internal const int SampleLength=160*120*3;
    internal const int ColorTolerance=16;
    internal static int ChangedPixels(ReadOnlySpan<byte> a,ReadOnlySpan<byte> b)
    {
        if(a.Length!=SampleLength||b.Length!=SampleLength)throw new InvalidDataException("Invalid preview sample.");
        int changed=0;
        for(int i=0;i<a.Length;i+=3)
            if(Math.Abs(a[i]-b[i])>ColorTolerance||Math.Abs(a[i+1]-b[i+1])>ColorTolerance||Math.Abs(a[i+2]-b[i+2])>ColorTolerance)changed++;
        return changed;
    }
    internal static bool ShouldUpload(ReadOnlySpan<byte> local,ReadOnlySpan<byte> reference) => ChangedPixels(local,reference)*5>SampleLength/3;
    private static string PathFor(ProfileStore store,string account,PlcProfile profile)
    {
        if(!IsHash(account))throw new InvalidDataException("Invalid preview account.");
        profile.Validate();
        return Path.Combine(store.Root,"oauth-tokens","preview-observations",account,profile.Id+"."+ProfileStore.PreviewEndpointHash(profile)+".json");
    }
    private static bool IsHash(string? s)=>s is not null&&Regex.IsMatch(s,@"\A[a-f0-9]{64}\z");
    private bool Valid()=>IsHash(LocalHash)&&IsHash(CloudHash)&&Reference is {Length:SampleLength};
    internal static GooglePreviewObservation? Load(ProfileStore store,string account,PlcProfile profile)
    {
        try{
            using var f=File.OpenRead(PathFor(store,account,profile));
            if(f.Length is <=0 or >100000)return null;
            var value=JsonSerializer.Deserialize<GooglePreviewObservation>(f);
            return value is not null&&value.Valid()?value:null;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    internal void Save(ProfileStore store,string account,PlcProfile profile)
    {
        if(!Valid())throw new InvalidDataException("Invalid preview observation.");
        ProfileStore.AtomicWrite(PathFor(store,account,profile),JsonSerializer.SerializeToUtf8Bytes(this));
    }
}
