// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
namespace ZPassage;

internal static class UpdateScheduleTests
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Update schedule: " + name);
        Console.WriteLine("PASS: update schedule: " + name);
    }

    internal static void Run()
    {
        var s = new UpdateCheckSchedule();
        Check(s.IsDue(1000), "startup immediately due");
        s.Begin(1000);
        Check(!s.IsDue(100000), "no overlapping check");
        s.Complete(2000, true);
        Check(!s.IsDue(3601999) && s.IsDue(3602000), "hour after success");
        s.RequestImmediate(3000);
        Check(!s.IsDue(3000), "recent successful check covers duplicate event");
        s.RequestImmediate(20000);
        Check(s.IsDue(20000), "wake or recovered connectivity brings check forward");
        s.Begin(20000);
        s.RequestImmediate(21000);
        s.RequestImmediate(22000);
        Check(!s.IsDue(50000), "multiple recovery events while busy coalesce");
        s.Complete(23000, true);
        Check(!s.IsDue(38000) && s.IsDue(3623000), "success absorbs pending events");
        s.Begin(4000000);
        s.Complete(4001000, false);
        Check(!s.IsDue(4300999) && s.IsDue(4301000), "five minutes after failure");
        s.RequestImmediate(4002000);
        Check(!s.IsDue(4014999) && s.IsDue(4015000), "recent failure recovery respects minimum interval");
        s.Begin(4015000);
        s.RequestImmediate(4016000);
        s.Complete(4017000, false);
        Check(!s.IsDue(4029999) && s.IsDue(4030000), "failed in-flight check with recovery event retries promptly");
        s.Begin(4030000);
        s.Complete(4050000, false);
        s.RequestImmediate(4051000);
        Check(s.IsDue(4051000), "network recovery after slow failure checks immediately");
        s.Begin(4051000);
        s.Complete(4052000, true);
        Check(!s.IsDue(4053000), "successful manual or automatic check resets deadline");
        Console.WriteLine("PASS: update scheduling contract");
    }
}
