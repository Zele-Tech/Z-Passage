// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using ZPassage;
internal static class UpdateReleaseTests
{
    internal static async Task RunAsync(string root)
    {
        using var key = RSA.Create(2048);
        var bytes = new byte[] { 1, 2, 3 };
        var origin = new Uri("https://updates.example.invalid/");
        byte[] Manifest(string version = "0.98.0", string channel = "stable", string host = "updates.example.invalid", string folder = "updates", string suffix = "", bool duplicate = false) => JsonSerializer.SerializeToUtf8Bytes(new {
            schema=1, product="Z-Passage", channel, version, notes="Test",
            assets=new[] { "ARM64", duplicate ? "ARM64" : "x64" }.Select(a => new { architecture=a, filename=$"Z-Passage-V0.98-Setup-{a}.exe", url=$"https://{host}/{folder}/Z-Passage-V0.98-Setup-{a}.exe{suffix}", size=3, sha256=Convert.ToHexString(SHA256.HashData(bytes)) }) });
        UpdateAsset? Verify(byte[] data) => UpdateRelease.Verify(data, key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss), key, new Version(0,97,0), Architecture.Arm64, origin);
        void Require(bool value) { if (!value) throw new Exception("Update verification failed"); }
        var valid = Verify(Manifest())!; Require(valid.Architecture == "ARM64");
        Require(Verify(Manifest("0.97.0")) is null); Require(Verify(Manifest(channel:"beta")) is null);
        try { Verify(Manifest(host:"evil.example.invalid")); throw new Exception("Foreign origin accepted"); } catch (InvalidDataException) { }
        foreach (var invalid in new[] { Manifest(folder:"other"), Manifest(suffix:"?token=example"), Manifest(version:"00.98.0"), Manifest(version:"0.98.1"), Manifest(duplicate:true) })
        {
            try { Verify(invalid); throw new Exception("Invalid release metadata accepted"); } catch (InvalidDataException) { }
        }
        try { UpdateRelease.Verify(Manifest(),new byte[256],key,new Version(0,97,0),Architecture.Arm64,origin); throw new Exception("Invalid signature accepted"); } catch (CryptographicException) { }
        var file=Path.Combine(root,"update-test.exe"); File.WriteAllBytes(file,bytes); Require(await UpdateRelease.MatchesAsync(file,valid,default)); File.WriteAllBytes(file,new byte[]{1,2,4}); Require(!await UpdateRelease.MatchesAsync(file,valid,default));
        Console.WriteLine("PASS: signed release, version, channel, origin and file digest");
    }
}
