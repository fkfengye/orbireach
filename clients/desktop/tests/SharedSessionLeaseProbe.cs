using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RemoteLink;

internal static class SharedSessionLeaseProbe
{
    private static readonly DateTimeOffset WallBase =
        new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const long TickBase = 100000;

    private sealed class Clock
    {
        public DateTimeOffset Wall;
        public long Ticks;

        public void Set(string wall, string ticks)
        {
            Wall = WallBase.AddMilliseconds(Parse(wall));
            Ticks = TickBase + Parse(ticks);
        }
    }

    private static long Parse(string text)
    {
        return Int64.Parse(text, CultureInfo.InvariantCulture);
    }

    private static Session Snapshot(string kind, string expires)
    {
        if (kind == "missing") return null;
        var value = new Session
        {
            id = "session", host = "host", viewer = "viewer",
            scope = "view", state = "accepted",
            expires = WallBase.AddMilliseconds(Parse(expires)).ToString("o")
        };
        switch (kind)
        {
            case "accepted": break;
            case "requested": value.state = "requested"; break;
            case "wrong-host": value.host = "other"; break;
            case "wrong-viewer": value.viewer = "other"; break;
            case "wrong-session": value.id = "other"; break;
            default: throw new FormatException("Unknown snapshot: " + kind);
        }
        return value;
    }

    private static string FailureKey(string failure)
    {
        switch (failure)
        {
            case null: return "-";
            case "invalid or stale authorization": return "invalid";
            case "authorization expired": return "expired";
            case "signaling lease expired": return "silence";
            case "unsafe clock": return "clock";
            case "stale signaling response": return "stale";
            case "authorization removed or invalid": return "removed";
            case "authorization regressed": return "regressed";
            case "local stop": return "local-stop";
            default: throw new Exception("Unexpected failure: " + failure);
        }
    }

    private static string Apply(ref SessionSafetyLease lease, Clock clock, string[] row)
    {
        switch (row[1])
        {
            case "begin":
                lease = new SessionSafetyLease(Snapshot(row[5], row[6]),
                    TickBase + Parse(row[4]), () => clock.Wall, () => clock.Ticks);
                return "-";
            case "observe":
                return lease.Observe(Snapshot(row[5], row[6]),
                    TickBase + Parse(row[4])) ? "1" : "0";
            case "stop": lease.Stop("local stop"); return "-";
            case "tick": return "-";
            default: throw new FormatException("Unknown action");
        }
    }

    private static void Equal(string expected, string actual, string label)
    {
        if (expected != actual)
            throw new Exception(label + ": expected " + expected + ", actual " + actual);
    }

    private static void Verify(SessionSafetyLease lease, string observed, string[] row, string label)
    {
        int remaining = lease.Remaining();
        Equal(row[7], lease.Accepted ? "1" : "0", label + " accepted");
        Equal(row[8], remaining.ToString(CultureInfo.InvariantCulture), label + " remaining");
        Equal(row[9], FailureKey(lease.Failure), label + " failure");
        Equal(row[10], observed, label + " result");
    }

    private static void Run(string fixture)
    {
        var clock = new Clock();
        SessionSafetyLease lease = null;
        var seen = new HashSet<string>();
        string current = "";
        int count = 0;
        string[] lines = File.ReadAllLines(fixture);
        for (int i = 1; i < lines.Length; i++)
        {
            string[] row = lines[i].Split('\t');
            string label = "row " + (i + 1);
            if (row.Length != 11) throw new FormatException(label);
            label += " " + row[0];
            if (row[0] != current)
            {
                if (!seen.Add(row[0])) throw new Exception(label + " repeated scenario");
                Equal("begin", row[1], label);
                current = row[0];
                lease = null;
            }
            else if (row[1] == "begin") throw new Exception(label + " duplicate begin");
            clock.Set(row[2], row[3]);
            string observed = Apply(ref lease, clock, row);
            Verify(lease, observed, row, label);
            count++;
        }
        if (seen.Count < 33 || count < 101) throw new Exception("Incomplete fixture");
        Console.WriteLine("PASS " + seen.Count + " scenarios, " + count + " session steps");
    }

    private static SessionSafetyLease StartLease(Clock clock)
    {
        clock.Set("0", "0");
        return new SessionSafetyLease(Snapshot("accepted", "60000"), clock.Ticks,
            () => clock.Wall, () => clock.Ticks);
    }

    private static void VerifyClockBoundary()
    {
        var clock = new Clock();
        var lease = StartLease(clock);
        long started = clock.Ticks + 1000;
        // 直接处理迟到的响应，不先调用 Remaining 或模拟 UI 定时器。
        clock.Set("5000", "5000");
        Equal("0", lease.Observe(Snapshot("accepted", "90000"), started) ? "1" : "0", "late reply");
        Equal("silence", FailureKey(lease.Failure), "late reply failure");
        clock.Set("5001", "5001");
        Equal("0", lease.Observe(Snapshot("accepted", "90000"), clock.Ticks) ? "1" : "0", "no revival");

        lease = StartLease(clock);
        started = clock.Ticks + 1000;
        clock.Set("4999", "4999");
        Equal("1", lease.Observe(Snapshot("accepted", "90000"), started) ? "1" : "0", "just before cutoff");
        Equal("1001", lease.Remaining().ToString(CultureInfo.InvariantCulture), "poll start budget");
        clock.Set("6000", "6000");
        Equal("0", lease.Remaining().ToString(CultureInfo.InvariantCulture), "poll start cutoff");

        lease = StartLease(clock);
        clock.Wall = clock.Wall.AddTicks(-1);
        Equal("0", lease.Remaining().ToString(CultureInfo.InvariantCulture), "submillisecond rollback");
        Equal("clock", FailureKey(lease.Failure), "submillisecond rollback failure");
        clock.Set("0", "0");
        var sub = Snapshot("accepted", "1");
        sub.expires = clock.Wall.AddTicks(9999).ToString("o");
        lease = new SessionSafetyLease(sub, clock.Ticks, () => clock.Wall, () => clock.Ticks);
        Equal("0", lease.Remaining().ToString(CultureInfo.InvariantCulture), "submillisecond expiry");
        Console.WriteLine("PASS late response, polling origin and submillisecond boundary");
    }

    private static void VerifyPlatformBoundary()
    {
        var clock = new Clock();
        var lease = StartLease(clock);
        clock.Set("1000", "1000");
        var wrong = Snapshot("accepted", "90000");
        wrong.scope = "control";
        Equal("0", lease.Observe(wrong, clock.Ticks) ? "1" : "0", "observe scope");
        Equal("removed", FailureKey(lease.Failure), "scope denied");

        lease = StartLease(clock);
        clock.Set("1000", "1000");
        Equal("1", lease.Observe(Snapshot("accepted", "60000"), clock.Ticks) ? "1" : "0", "fresh session");
        long old = clock.Ticks - 1;
        clock.Set("2000", "2000");
        var invalid = Snapshot("accepted", "90000");
        invalid.expires = "2026-01-01T00:02:00";
        Equal("1", lease.Observe(invalid, old) ? "1" : "0", "old invalid offset ignored");
        Equal("4000", lease.Remaining().ToString(CultureInfo.InvariantCulture), "old invalid no renewal");
        Equal("0", lease.Observe(invalid, clock.Ticks) ? "1" : "0", "new invalid offset rejected");
        Equal("removed", FailureKey(lease.Failure), "offset denied");
        Console.WriteLine("PASS scope, explicit timezone and stale invalid snapshot boundary");
    }

    private static int Main(string[] args)
    {
        try
        {
            RustSessionBudget.CheckRuntime();
            RustSessionObservation.CheckRuntime();
            if (args.Length != 1) throw new ArgumentException("Expected fixture path");
            if (args[0] == "--check-runtime") return 0;
            Run(args[0]);
            VerifyClockBoundary();
            VerifyPlatformBoundary();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
