// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
namespace ZPassage;

// Same named mutex as the installer. Held only across synchronous launch
// boundaries; the installer holds it through payload replacement. A gate that
// cannot be opened is treated as unavailable, never as permission to launch.
internal sealed class InstallationGate : IDisposable
{
    internal const string Name = @"Global\ZeleTech.ZPassage.Installation.v1";
    private readonly Mutex mutex;
    private InstallationGate(Mutex mutex) { this.mutex = mutex; }
    internal static InstallationGate? TryEnter()
    {
        Mutex? mutex = null;
        bool acquired = false;
        try
        {
            mutex = new Mutex(false, Name);
            try { acquired = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            return acquired ? new InstallationGate(mutex) : null;
        }
        catch (UnauthorizedAccessException) { return null; }
        catch (WaitHandleCannotBeOpenedException) { return null; }
        catch (IOException) { return null; }
        finally { if (!acquired) mutex?.Dispose(); }
    }
    public void Dispose()
    {
        try { mutex.ReleaseMutex(); }
        finally { mutex.Dispose(); }
    }
}
