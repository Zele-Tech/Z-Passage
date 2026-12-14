// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using System.Diagnostics;
using System.Security.Cryptography;
namespace ZPassage;

internal static class UpdateInstall
{
    // Conservative check: a connecting, paused or reconnecting HMI is still
    // a running session. Do not request shutdown, send messages or kill it.
    internal static bool HasRunningHmi(ProfileStore store)
    {
        try
        {
            if (store.Load().Profiles.Any(p => SessionSignals.Read(p.Id) != SessionState.Offline)) return true;
            var native = Process.GetProcessesByName("Z-Passage-HMI");
            try { if (native.Length != 0) return true; }
            finally { foreach (var p in native) p.Dispose(); }
            var legacy = Process.GetProcessesByName("vncviewer");
            try
            {
                string expected = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "engine", "vncviewer.exe"));
                foreach (var p in legacy)
                {
                    if (p.HasExited) continue;
                    string? image = p.MainModule?.FileName;
                    if (image is null || Path.GetFullPath(image).Equals(expected, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            finally { foreach (var p in legacy) p.Dispose(); }
            return false;
        }
        catch (Exception) { return true; } // Cannot prove idle: defer.
    }

    // Verify the entire file again at the explicit install request, and keep a
    // read-only sharing handle alive until the shell launch has returned.
    internal static async Task<FileStream> OpenVerifiedAsync(string path, UpdateAsset asset, CancellationToken ct)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Installer is a reparse point.");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        try
        {
            if (stream.Length != asset.Size) throw new InvalidDataException("Installer size mismatch.");
            byte[] digest = await SHA256.HashDataAsync(stream, ct);
            if (!CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(asset.Sha256)))
                throw new CryptographicException("Installer hash mismatch.");
            ct.ThrowIfCancellationRequested();
            return stream;
        }
        catch { await stream.DisposeAsync(); throw; }
    }

    // Normal interactive setup and UAC. No silent flags, privilege bypass or
    // forced exit. Called only after the user's separate install click.
    internal static void StartVerified(FileStream verified)
    {
        using var child = Process.Start(new ProcessStartInfo(verified.Name)
        {
            UseShellExecute = true,
            Arguments = "/ZPassageRestartManager=1",
            WorkingDirectory = Path.GetDirectoryName(verified.Name)!
        }) ?? throw new IOException("Installer process unavailable.");
    }
}
