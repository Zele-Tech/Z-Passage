// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ZPassage;

// Immutable, bounded commit graph. No automatic selection of a competing branch.
// Schema 1 ordinary commits retain their original canonical wire shape.
// Schema 2 is a reviewed no-op checkpoint with compact ancestor receipts.
internal sealed record GoogleConfigCommit
{
    internal const int MaxBytes = 5 * 1024 * 1024;
    internal const int MaxCommits = 128;
    internal const long MaxGraphBytes = 64L * 1024 * 1024;
    internal const string Prefix = "z-passage-commit-v1-";
    [JsonRequired] public int Schema { get; init; } = 1;
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string[] Parents { get; init; } = Array.Empty<string>();
    [JsonRequired] public CloudConfiguration Configuration { get; init; } = new();
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public GoogleConfigReceipt[]? Receipts { get; init; }
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 24 };
    internal static bool ValidId(string? id) => id is { Length: > 0 and <= 256 } && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]+\z");
    internal string Name => Prefix + Id + ".json";
    internal byte[] Serialize()
    {
        if (Schema is not (1 or 2) || !ValidId(Id) || Parents is null || Parents.Length > MaxCommits ||
            Parents.Any(p => !ValidId(p) || p == Id) || Parents.Distinct(StringComparer.Ordinal).Count() != Parents.Length ||
            Configuration is null || Configuration.Schema != 2) throw new InvalidDataException("Invalid immutable configuration commit.");
        if(Schema==1&&Receipts is not null||Schema==2&&(Parents.Length!=1||Receipts is null||Receipts.Length is <=0 or >GoogleConfigGraph.MaxReceipts))
            throw new InvalidDataException("Invalid checkpoint shape.");
        if(Receipts is not null){
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var receipt in Receipts){if(receipt is null)throw new InvalidDataException("Missing configuration receipt.");receipt.Validate();if(receipt.Id==Id||!ids.Add(receipt.Id))throw new InvalidDataException("Duplicate or self receipt.");}
        }
        _ = Configuration.Serialize();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, Json);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Commit exceeds size limit.");
        return bytes;
    }
    internal static GoogleConfigCommit Parse(byte[] bytes)
    {
        if (bytes.Length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid commit size.");
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 24 });
        var value = doc.RootElement.Deserialize<GoogleConfigCommit>(Json) ?? throw new InvalidDataException("Missing commit.");
        value = value with { Configuration = CloudConfiguration.Parse(System.Text.Encoding.UTF8.GetBytes(doc.RootElement.GetProperty("configuration").GetRawText())) };
        _ = value.Serialize(); return value;
    }
    // A parent must be physical or covered by a verified checkpoint receipt.
    internal static string[] Heads(IEnumerable<GoogleConfigCommit> commits) => GoogleConfigGraph.Validate(commits).Heads;
}
