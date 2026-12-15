// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
namespace ZPassage;

// UI-thread-only scheduling policy; elapsed milliseconds supplied by a monotonic clock.
// No networking, persistence, UI or installer side effects.
internal sealed class UpdateCheckSchedule
{
    internal static readonly TimeSpan RegularInterval = TimeSpan.FromHours(1);
    internal static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan EventCoalesceInterval = TimeSpan.FromSeconds(15);
    private long dueAt;
    private long? lastSuccess;
    private long? lastStart;
    private bool running, eventPending;

    internal bool IsDue(long now) => !running && now >= dueAt;

    internal void Begin(long now)
    {
        running = true;
        eventPending = false;
        lastStart = now;
    }

    internal void RequestImmediate(long now)
    {
        if (running) { eventPending = true; return; }
        // A fresh successful check already covers nearly simultaneous wake/network events.
        if (lastSuccess is long success && now - success < EventCoalesceInterval.TotalMilliseconds && lastStart is long previousStart && previousStart <= success) return;
        long earliest = lastStart is long started
            ? Math.Max(now, started + (long)EventCoalesceInterval.TotalMilliseconds) : now;
        dueAt = Math.Min(dueAt, earliest);
    }

    internal void Complete(long now, bool success)
    {
        running = false;
        dueAt = now + (long)(success ? RegularInterval : RetryInterval).TotalMilliseconds;
        if (success) lastSuccess = now;
        else if (eventPending) RequestImmediate(now);
        eventPending = false;
    }
}
