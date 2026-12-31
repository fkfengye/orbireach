using System;
using System.Runtime.InteropServices;

namespace RemoteLink
{
    internal enum ObservationDecision
    {
        IgnoreOlder = 1,
        KeepDeadline = 2,
        ResetDeadline = 3,
        ShortenDeadline = 4,
        Stale = -1,
        Removed = -2,
        Regressed = -3,
        Expired = -4,
        Invalid = -5
    }

    // 平台传入已校验的事实，不将身份认可或资源控制交给数值 ABI。
    internal static class RustSessionObservation
    {
        private const string Library = "orbireach_ffi.dll";

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern uint orbireach_session_observation_abi_version();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern int orbireach_session_observe_decision(byte phase, byte next,
            byte expiresInFuture, byte tightensDeadline, long started, long lastFresh, long now);

        internal static void CheckRuntime()
        {
            if (orbireach_session_observation_abi_version() != 1
                || Decide("requested", "accepted", true, false, 101, 100, 101) != ObservationDecision.ResetDeadline
                || Decide("accepted", "requested", false, true, 101, 100, 101) != ObservationDecision.Regressed
                || Decide("accepted", null, false, false, 99, 100, 101) != ObservationDecision.IgnoreOlder)
                throw new InvalidOperationException("Incompatible OrbiReach session observation ABI");
        }

        internal static ObservationDecision Decide(string phase, string next, bool expiresInFuture,
            bool tightensDeadline, long started, long lastFresh, long now)
        {
            int result = orbireach_session_observe_decision(RustSessionBudget.PhaseCode(phase),
                RustSessionBudget.PhaseCode(next), expiresInFuture ? (byte)1 : (byte)0,
                tightensDeadline ? (byte)1 : (byte)0, started, lastFresh, now);
            return (ObservationDecision)result;
        }

        internal static string Failure(ObservationDecision decision)
        {
            switch (decision)
            {
                case ObservationDecision.Stale: return "stale signaling response";
                case ObservationDecision.Regressed: return "authorization regressed";
                case ObservationDecision.Expired: return "authorization expired";
                default: return "authorization removed or invalid";
            }
        }
    }
}
