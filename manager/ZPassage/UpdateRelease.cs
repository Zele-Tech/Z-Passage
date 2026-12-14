// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
namespace ZPassage;

// Verification core only. No network or execution until deployment trust anchor is configured.
internal sealed record UpdateAsset(Version Version, string Architecture, string FileName, Uri Url, long Size, string Sha256, string Notes);
internal static class UpdateRelease
{
    private const long MaximumSize = 512L * 1024 * 1024;
    internal static UpdateAsset? Verify(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signature, RSA trustedKey, Version installed, Architecture architecture, Uri approvedOrigin)
    {
        if (manifest.Length == 0 || manifest.Length > 256 * 1024 || signature.Length > 1024 || trustedKey.KeySize is < 2048 or > 8192 ||
            !trustedKey.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new CryptographicException("Invalid release signature.");
        using var doc = JsonDocument.Parse(manifest.ToArray());
        var root = doc.RootElement;
        RequireUniqueProperties(root);
        if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("product").GetString() != "Z-Passage") throw new InvalidDataException("Invalid manifest.");
        if (root.GetProperty("channel").GetString() != "stable") return null;
        var tag = root.GetProperty("version").GetString() ?? "";
        if (!Regex.IsMatch(tag, @"\A(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\z") || !Version.TryParse(tag, out var version)) throw new InvalidDataException("Invalid version.");
        if (version <= installed) return null;
        var arch = architecture switch { Architecture.Arm64 => "ARM64", Architecture.X64 => "x64", _ => throw new NotSupportedException() };
        var notes = root.GetProperty("notes").GetString() ?? "";
        if (notes.Length > 20000) throw new InvalidDataException("Release notes too long.");
        var assets = root.GetProperty("assets");
        if (assets.GetArrayLength() != 2) throw new InvalidDataException("Expected both installer architectures.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        UpdateAsset? selected = null;
        foreach (var asset in assets.EnumerateArray())
        {
            string candidate = asset.GetProperty("architecture").GetString() ?? "";
            if (candidate is not ("ARM64" or "x64") || !seen.Add(candidate)) throw new InvalidDataException("Unexpected installer architecture.");
            var name = asset.GetProperty("filename").GetString() ?? "";
            string releaseVersion = version.Build == 0 ? version.ToString(2) : version.ToString(3);
            if (name != $"Z-Passage-V{releaseVersion}-Setup-{candidate}.exe") throw new InvalidDataException("Unexpected installer name.");
            var url = new Uri(asset.GetProperty("url").GetString() ?? "", UriKind.Absolute);
            if (url.Scheme != Uri.UriSchemeHttps || approvedOrigin.Scheme != Uri.UriSchemeHttps || url.IdnHost != approvedOrigin.IdnHost || url.Port != approvedOrigin.Port || url.UserInfo.Length != 0 || url.Fragment.Length != 0 || url.Query.Length != 0 || url.AbsolutePath != "/updates/" + name) throw new InvalidDataException("Unapproved installer location.");
            long size = asset.GetProperty("size").GetInt64();
            var sha = asset.GetProperty("sha256").GetString() ?? "";
            if (size <= 0 || size > MaximumSize || !Regex.IsMatch(sha, "^[0-9a-fA-F]{64}$")) throw new InvalidDataException("Invalid installer metadata.");
            if (candidate == arch) selected = new UpdateAsset(version, arch, name, url, size, sha, notes);
        }
        return selected ?? throw new InvalidDataException("Missing installer architecture.");
    }
    private static void RequireUniqueProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!keys.Add(property.Name)) throw new InvalidDataException("Duplicate manifest property.");
                RequireUniqueProperties(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) RequireUniqueProperties(item);
    }
    internal static async Task<bool> MatchesAsync(string file, UpdateAsset asset, CancellationToken ct)
    {
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        if (stream.Length != asset.Size) return false;
        var hash = await SHA256.HashDataAsync(stream, ct);
        return CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(asset.Sha256));
    }
}
