using System;
using System.Runtime.InteropServices;

namespace RemoteLink
{
    // 只桥接纯数值规则。授权快照、时钟采样和资源生命周期仍由客户端负责。
    internal static class RustSessionBudget
    {
        private const string Library = "orbireach_ffi.dll";

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern uint orbireach_session_budget_abi_version();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern long orbireach_session_cap_ms(byte phase);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern byte orbireach_session_request_fresh(long started, long now);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern int orbireach_session_remaining_ms(long wallRemaining,
            long monotonicRemaining, long lastFresh, long now);

        internal static void CheckRuntime()
        {
            if (orbireach_session_budget_abi_version() != 1
                || AuthorizationCap("requested") != 90000 || AuthorizationCap("accepted") != 1800000
                || !IsFresh(100000, 104999) || IsFresh(100000, 105000)
                || Remaining(10000, 10000, 100000, 104999) != 1
                || Remaining(10000, 10000, 100000, 105000) != -2)
                throw new InvalidOperationException("Incompatible OrbiReach session budget");
        }

        internal static int AuthorizationCap(string phase)
        {
            return checked((int)orbireach_session_cap_ms(PhaseCode(phase)));
        }

        internal static byte PhaseCode(string phase)
        {
            return phase == "requested" ? (byte)1 : phase == "accepted" ? (byte)2 : (byte)0;
        }

        internal static bool IsFresh(long started, long now)
        {
            return orbireach_session_request_fresh(started, now) == 1;
        }

        internal static int Remaining(long wallRemaining, long monotonicRemaining,
            long lastFresh, long now)
        {
            return orbireach_session_remaining_ms(wallRemaining, monotonicRemaining, lastFresh, now);
        }

        internal static string Failure(int result)
        {
            if (result == -1) return "authorization expired";
            if (result == -2) return "signaling lease expired";
            return "unsafe clock";
        }
    }
}
