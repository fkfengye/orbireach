using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace RemoteLink
{
    internal static class FriendlyDeviceCode
    {
        private const int CodeLength = 9;
        private const uint ExpectedAbi = 1;
        private const string Library = "orbireach_ffi.dll";

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern uint orbireach_core_abi_version();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern byte orbireach_device_code_valid(uint code);

        internal static void CheckRuntime()
        {
            // 启动时校验 ABI 与最小契约，不允许缺失或不兼容的核心回退。
            if (orbireach_core_abi_version() != ExpectedAbi
                || orbireach_device_code_valid(100000000) != 1
                || orbireach_device_code_valid(99999999) != 0)
                throw new InvalidOperationException("Incompatible OrbiReach core");
        }

        internal static bool Valid(string code)
        {
            uint number;
            return TryReadAsciiCode(code, out number) && orbireach_device_code_valid(number) == 1;
        }

        private static bool TryReadAsciiCode(string code, out uint number)
        {
            number = 0;
            if (code == null || code.Length != CodeLength) return false;
            foreach (char digit in code)
            {
                if (digit < '0' || digit > '9') return false;
                number = number * 10 + (uint)(digit - '0');
            }
            return true;
        }

        internal static string Normalize(string text)
        {
            if (text == null) return "";
            return new string(text.Where(c => c != ' ' && c != '-' && c != '\u00a0').ToArray());
        }

        internal static string Format(string code)
        {
            if (!Valid(code)) return "—";
            return code.Substring(0, 3) + " " + code.Substring(3, 3) + " " + code.Substring(6, 3);
        }
    }
}
