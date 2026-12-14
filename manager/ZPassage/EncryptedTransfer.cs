// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Security.Cryptography;
using System.Text;
namespace ZPassage;
// Fixed versioned envelope: magic (8), salt (16), nonce (12), tag (16), ciphertext.
// Authenticated header; no user-controlled iteration count or algorithm downgrade.
public static class EncryptedTransfer
{
    private static readonly byte[] Magic = "ZVEXP001"u8.ToArray();
    private const int Header = 36, Tag = 16, Iterations = 600_000;
    public const int MaxFileSize = 8 * 1024 * 1024 + Header + Tag;
    private static byte[] Key(string password, ReadOnlySpan<byte> salt)
    {
        if (password.Length < 12 || password.Length > 1024) throw new ArgumentException("Export password: 12–1024 characters / Lozinka izvoza: 12–1024 znakova.");
        var bytes = Encoding.UTF8.GetBytes(password);
        try { return Rfc2898DeriveBytes.Pbkdf2(bytes, salt, Iterations, HashAlgorithmName.SHA256, 32); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public static byte[] Encrypt(ReadOnlySpan<byte> plain, string password)
    {
        if (plain.Length > MaxFileSize - Header - Tag) throw new InvalidDataException("Export too large.");
        var output = new byte[Header + Tag + plain.Length]; Magic.CopyTo(output, 0);
        RandomNumberGenerator.Fill(output.AsSpan(8, 28));
        var key = Key(password, output.AsSpan(8, 16));
        try { using var aes = new AesGcm(key, Tag); aes.Encrypt(output.AsSpan(24, 12), plain, output.AsSpan(Header + Tag), output.AsSpan(Header, Tag), output.AsSpan(0, Header)); return output; }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
    public static byte[] Decrypt(ReadOnlySpan<byte> data, string password)
    {
        if (data.Length < Header + Tag || data.Length > MaxFileSize || !data[..8].SequenceEqual(Magic)) throw new InvalidDataException("Invalid encrypted export / Neispravna šifrirana datoteka.");
        var key = Key(password, data.Slice(8, 16)); var plain = new byte[data.Length - Header - Tag];
        try { using var aes = new AesGcm(key, Tag); aes.Decrypt(data.Slice(24, 12), data[(Header + Tag)..], data.Slice(Header, Tag), plain, data[..Header]); return plain; }
        catch { CryptographicOperations.ZeroMemory(plain); throw; }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
