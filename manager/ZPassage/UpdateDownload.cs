// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Runtime.InteropServices;
using System.Security.Cryptography;
namespace ZPassage;

// Explicit-download primitive. It never launches a process or removes an existing installer.
internal static class UpdateDownload
{
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token, out IntPtr path);
    internal static string DownloadsFolder()
    {
        Guid id = new("374DE290-123F-4565-9164-39C4925E467B");
        int hr = SHGetKnownFolderPath(in id, 0, IntPtr.Zero, out IntPtr ptr);
        try { Marshal.ThrowExceptionForHR(hr); return Marshal.PtrToStringUni(ptr) ?? throw new IOException("Downloads folder unavailable."); }
        finally { if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr); }
    }
    private static async Task<bool> IsReusableAsync(string path, UpdateAsset asset, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;
            return await UpdateRelease.MatchesAsync(path, asset, ct);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
    internal static async Task<string?> FindVerifiedAsync(UpdateAsset asset, string directory, CancellationToken ct)
    {
        if (Path.GetFileName(asset.FileName) != asset.FileName || asset.Url.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException("Invalid download metadata.");
        if (!Directory.Exists(directory)) return null;
        string destination = Path.Combine(directory, asset.FileName);
        if (await IsReusableAsync(destination, asset, ct)) return destination;
        string stem = Path.GetFileNameWithoutExtension(asset.FileName);
        foreach (var candidate in Directory.EnumerateFiles(directory, stem + "-*.exe"))
        {
            ct.ThrowIfCancellationRequested();
            string candidateStem = Path.GetFileNameWithoutExtension(candidate);
            if (!candidateStem.StartsWith(stem + "-", StringComparison.OrdinalIgnoreCase)) continue;
            string suffix = candidateStem[(stem.Length + 1)..];
            if (Guid.TryParseExact(suffix, "N", out _) && await IsReusableAsync(candidate, asset, ct)) return candidate;
        }
        return null;
    }
    internal static async Task<string> DownloadAsync(UpdateAsset asset, string directory, IProgress<long>? progress, CancellationToken ct)
    {
        if (await FindVerifiedAsync(asset, directory, ct) is { } reusable) return reusable;
        Directory.CreateDirectory(directory);
        string destination = Path.Combine(directory, asset.FileName);
        string partial = Path.Combine(directory, ".z-passage-" + Guid.NewGuid().ToString("N") + ".part");
        bool ownsPartial = false;
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(20) };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(20));
            var token = timeout.Token;
            using var response = await client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != asset.Size) throw new InvalidDataException("Unexpected installer size.");
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                ownsPartial = true;
                byte[] buffer = new byte[81920]; long total = 0;
                for (int n; (n = await input.ReadAsync(buffer.AsMemory(), token)) > 0;)
                {
                    total += n;
                    if (total > asset.Size) throw new InvalidDataException("Installer exceeds declared size.");
                    await output.WriteAsync(buffer.AsMemory(0, n), token); progress?.Report(total);
                }
                if (total != asset.Size) throw new InvalidDataException("Incomplete installer.");
                await output.FlushAsync(token);
            }
            if (!await UpdateRelease.MatchesAsync(partial, asset, token)) throw new CryptographicException("Installer hash mismatch.");
            token.ThrowIfCancellationRequested();
            // Never overwrite an unrelated file, even if it has the release's name.
            if (File.Exists(destination)) destination = Path.Combine(directory, Path.GetFileNameWithoutExtension(asset.FileName) + "-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Move(partial, destination, overwrite: false); ownsPartial = false;
            return destination;
        }
        finally { if (ownsPartial) try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
