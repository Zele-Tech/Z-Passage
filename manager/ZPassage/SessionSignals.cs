// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;
public enum SessionState { Offline, Connecting, Connected, Retrying, Failed, Paused, Stopped }
// Local kernel objects have no persisted stale status after a process crash.
public static class SessionSignals
{
    private static string Name(string id, string suffix) => $@"Local\ZeleTech.ZPassage.HMI.{id}.{suffix}";
    private static bool IsSet(string id, string suffix)
    {
        if (!EventWaitHandle.TryOpenExisting(Name(id, suffix), out var signal)) return false;
        using (signal) return signal.WaitOne(0);
    }
    public static SessionState Read(string id)
    {
        if (!Mutex.TryOpenExisting(Name(id, "Session"), out var mutex)) return SessionState.Offline;
        // Do not acquire/release the mutex: a transient owner could make a concurrent
        // viewer mistake the observer for a running HMI. The engine publishes Alive.
        using (mutex)
        {
            if (!IsSet(id, "Alive")) return SessionState.Offline;
            if (IsSet(id, "Stopped")) return SessionState.Stopped;
            if (IsSet(id, "Paused")) return SessionState.Paused;
            if (IsSet(id, "Failed")) return SessionState.Failed;
            if (IsSet(id, "Retrying")) return SessionState.Retrying;
            return IsSet(id, "Connected") ? SessionState.Connected : SessionState.Connecting;
        }
    }
    public static bool Refresh(string id)
    {
        if (Read(id) != SessionState.Connected || !EventWaitHandle.TryOpenExisting(Name(id, "RefreshPreview"), out var signal)) return false;
        using (signal) return signal.Set();
    }
}
