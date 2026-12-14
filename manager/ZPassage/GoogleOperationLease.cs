// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

// File handle, not a thread-affine mutex: ownership survives await and is
// released automatically if the process dies. Never delete the lock file.
// All mutating sync operations and authorization changes on this workspace
// must share this lease. This is local serialization, not a cloud lock.
internal static class GoogleOperationLease
{
    internal static FileStream Acquire(ProfileStore store)
    {
        var dir=Path.Combine(store.Root,"oauth-tokens");
        Directory.CreateDirectory(dir);
        try { return new FileStream(Path.Combine(dir,"sync-operation.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
        catch(IOException e) { throw new IOException("Another Google operation is active on this PC.",e); }
    }
}
