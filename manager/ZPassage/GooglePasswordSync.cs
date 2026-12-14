// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ZPassage;

internal static class GooglePasswordSync
{
    private const int MaxPasswordBytes = 65536;
    private const int HeaderBytes = 29; // schema byte, 96-bit nonce, 128-bit GCM tag
    private const int PaddingBlock = 256;
    internal const int MaxRecordBytes = HeaderBytes + MaxPasswordBytes + PaddingBlock;

    internal sealed record Observation(string? LocalBlobHash, string? CloudHash);
    private sealed record State(string Account, Dictionary<string, Observation> Slots);
    private static string StatePath(ProfileStore store) => Path.Combine(store.Root, "oauth-tokens", "password-sync-v1.json");
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static string? LocalHash(byte[]? blob) => blob is { Length: > 0 } ? Hash(blob) : null;

    private static State? Load(ProfileStore store)
    {
        using var file = File.Exists(StatePath(store)) ? File.OpenRead(StatePath(store)) : null;
        if (file is null) return null;
        if (file.Length > 4 * 1024 * 1024) throw new InvalidDataException("Password sync state too large.");
        var state = JsonSerializer.Deserialize<State>(file) ?? throw new InvalidDataException("Invalid password sync state.");
        if (state.Slots is null || state.Slots.Count > 10000) throw new InvalidDataException("Invalid password sync state.");
        return state;
    }

    internal static bool IsAllowed(ProfileStore store, string account) => Load(store)?.Account == account;
    internal static void Allow(ProfileStore store, string account)
    {
        if (!IsAllowed(store, account)) Save(store, new(account, new()));
    }

    private static void Save(ProfileStore store, State state) =>
        ProfileStore.AtomicWrite(StatePath(store), JsonSerializer.SerializeToUtf8Bytes(state));

    internal static string Slot(PlcProfile profile) =>
        Hash(Encoding.UTF8.GetBytes(profile.Id + "\n" + ProfileStore.CredentialEndpoint(profile)));

    private static byte[] AssociatedData(string account, string slot, string id) =>
        Encoding.UTF8.GetBytes($"Z-Passage.PLCPassword.v1\n{account}\n{slot}\n{id}");

    internal static byte[] Encrypt(byte[] key, string account, string slot, string id, ReadOnlySpan<byte> password)
    {
        if (password.Length > MaxPasswordBytes) throw new InvalidDataException("Password exceeds sync limit.");
        int payloadSize = ((password.Length + sizeof(int) + PaddingBlock - 1) / PaddingBlock) * PaddingBlock;
        byte[] payload = new byte[payloadSize], result = new byte[HeaderBytes + payloadSize];
        try {
            BinaryPrimitives.WriteInt32LittleEndian(payload, password.Length);
            password.CopyTo(payload.AsSpan(sizeof(int)));
            result[0] = 1;
            RandomNumberGenerator.Fill(result.AsSpan(1, 12));
            using var cipher = new AesGcm(key, 16);
            cipher.Encrypt(result.AsSpan(1, 12), payload, result.AsSpan(HeaderBytes), result.AsSpan(13, 16), AssociatedData(account, slot, id));
            return result;
        } finally { CryptographicOperations.ZeroMemory(payload); }
    }

    internal static byte[] Decrypt(byte[] key, string account, string slot, string id, byte[] record)
    {
        if (record.Length < HeaderBytes + PaddingBlock || record.Length > MaxRecordBytes ||
            record[0] != 1 || (record.Length - HeaderBytes) % PaddingBlock != 0)
            throw new InvalidDataException("Invalid encrypted password record.");
        byte[] payload = new byte[record.Length - HeaderBytes];
        try {
            using var cipher = new AesGcm(key, 16);
            cipher.Decrypt(record.AsSpan(1, 12), record.AsSpan(HeaderBytes), record.AsSpan(13, 16), payload, AssociatedData(account, slot, id));
            int count = BinaryPrimitives.ReadInt32LittleEndian(payload);
            if (count < 0 || count > MaxPasswordBytes || count > payload.Length - sizeof(int))
                throw new InvalidDataException("Invalid encrypted password length.");
            return payload.AsSpan(sizeof(int), count).ToArray();
        } finally { CryptographicOperations.ZeroMemory(payload); }
    }

    internal static bool ShouldUpload(Observation? previous, string? local, string? remote)
    {
        // A new installation's empty local field never erases a cloud record.
        // When both sides changed the same password, prefer the latest committed
        // cloud value. Distinct profiles merge independently.
        if (previous is null) return local is not null && remote is null;
        if (previous.CloudHash != remote) return false;
        return previous.LocalBlobHash != local;
    }

    internal static async Task<bool> RunAsync(ProfileStore store, GoogleDriveTransport drive, string account, CancellationToken ct,
        Func<CancellationToken, Task<byte[]>>? testKey = null)
    {
        using var lease = GoogleOperationLease.Acquire(store);
        drive.EnsureCurrentAuthorization();
        var state = Load(store);
        if (state?.Account != account) return false;
        var profiles = store.ReadForSync().Profiles;
        var remote = await drive.ReadPasswordVersionsAsync(ct).ConfigureAwait(false);
        var observed = new Dictionary<string, Observation>(StringComparer.Ordinal);
        var previouslySynced = state.Slots.Where(pair => pair.Value.LocalBlobHash is not null)
            .Select(pair => pair.Value.LocalBlobHash!).ToHashSet(StringComparer.Ordinal);
        byte[]? key = null;
        bool changed = false;
        try {
            foreach (var profile in profiles) {
                ct.ThrowIfCancellationRequested();
                string slot = Slot(profile);
                state.Slots.TryGetValue(slot, out var previous);
                if (previous is not null) observed[slot] = previous;
                string? local = LocalHash(profile.ProtectedPassword);
                remote.TryGetValue(slot, out var versions);
                var latest = versions?.FirstOrDefault();
                string? remoteHash = latest?.File.Hash;
                if (latest is null && previous?.CloudHash is not null) {
                    // A missing or delayed listing is never evidence that a
                    // saved password should be cleared or uploaded again.
                    observed[slot] = previous;
                    continue;
                }
                if (previous == new Observation(local, remoteHash) && versions?.Count is not > 1) {
                    if (remoteHash is not null || local is not null) observed[slot] = previous;
                    continue;
                }
                // Existing profile edits can retain a local DPAPI blob. A new
                // endpoint may only upload a newly saved credential.
                if (previous is null && latest is null && local is not null && previouslySynced.Contains(local)) {
                    observed[slot] = new(local, null);
                    continue;
                }
                bool upload = ShouldUpload(previous, local, remoteHash);
                if (latest is null && !upload) continue;
                key ??= await (testKey?.Invoke(ct) ?? GooglePasswordKey.ReadOrFetchAsync(store, drive, account, ct)).ConfigureAwait(false);
                byte[]? incoming = null, existing = null;
                try {
                    if (latest is not null)
                        incoming = Decrypt(key, account, slot, latest.File.Id, await drive.DownloadPasswordAsync(latest, ct).ConfigureAwait(false));
                    existing = profile.ProtectedPassword is { Length: > 0 } blob
                        ? ProtectedData.Unprotect(blob, null, DataProtectionScope.CurrentUser) : [];
                    if (upload && (latest is null || !CryptographicOperations.FixedTimeEquals(incoming!, existing))) {
                        // Verify that a local edit between the profile read and upload did not change the credential.
                        if (!store.MatchesSyncedPassword(profile)) continue;
                        drive.EnsureCurrentAuthorization();
                        var id = await drive.AllocateCommitIdAsync(true, ct).ConfigureAwait(false);
                        var record = Encrypt(key, account, slot, id, existing);
                        var created = await drive.CreatePasswordAsync(slot, id, record, ct).ConfigureAwait(false);
                        observed[slot] = new(local, created.File.Hash);
                        // A clock tie can place another upload ahead of ours.
                        if (versions is not null && IsNewer(created, versions[0]))
                            await PruneAsync(drive, created, versions, ct).ConfigureAwait(false);
                        continue;
                    }
                    if (latest is null) continue;
                    if (!CryptographicOperations.FixedTimeEquals(incoming!, existing)) {
                        byte[]? protectedPassword = incoming!.Length == 0 ? null :
                            ProtectedData.Protect(incoming, null, DataProtectionScope.CurrentUser);
                        drive.EnsureCurrentAuthorization();
                        if (!store.ApplySyncedPassword(profile, protectedPassword)) continue;
                        local = LocalHash(protectedPassword);
                        changed = true;
                    }
                    observed[slot] = new(local, remoteHash);
                    if (versions!.Count > 1)
                        await PruneAsync(drive, latest, versions.Skip(1), ct).ConfigureAwait(false);
                } finally {
                    if (existing is not null) CryptographicOperations.ZeroMemory(existing);
                    if (incoming is not null) CryptographicOperations.ZeroMemory(incoming);
                }
            }
            ct.ThrowIfCancellationRequested();
            drive.EnsureCurrentAuthorization();
            if (observed.Count != state.Slots.Count || observed.Any(pair =>
                !state.Slots.TryGetValue(pair.Key, out var prior) || prior != pair.Value))
                Save(store, new(account, observed));
            return changed;
        } finally { if (key is not null) CryptographicOperations.ZeroMemory(key); }
    }

    private static bool IsNewer(GoogleDriveTransport.PasswordVersion left, GoogleDriveTransport.PasswordVersion right) =>
        left.Created > right.Created || (left.Created == right.Created && string.CompareOrdinal(left.File.Id, right.File.Id) > 0);

    private static async Task PruneAsync(GoogleDriveTransport drive, GoogleDriveTransport.PasswordVersion latest,
        IEnumerable<GoogleDriveTransport.PasswordVersion> older, CancellationToken ct)
    {
        try { await drive.DeleteOldPasswordsAsync(latest, older, ct).ConfigureAwait(false); }
        catch (HttpRequestException) when (!ct.IsCancellationRequested) { /* Retry cleanup on the next listing. */ }
    }
}
