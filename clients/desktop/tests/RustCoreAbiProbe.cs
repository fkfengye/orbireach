using System;
using System.Globalization;
using System.Runtime.InteropServices;
using RemoteLink;

internal static class RustCoreAbiProbe
{
    [DllImport("orbireach_ffi.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint orbireach_core_abi_version();

    [DllImport("orbireach_ffi.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern byte orbireach_device_code_valid(uint code);

    public static int Main()
    {
        if (orbireach_core_abi_version() != 1) throw new InvalidOperationException("ABI version mismatch");
        uint[] cases =
        {
            0, 1, 99999999, 100000000, 123456789, 123000000,
            500000000, 999999999, 1000000000, UInt32.MaxValue
        };
        foreach (uint candidate in cases)
        {
            bool expected = FriendlyDeviceCode.Valid(candidate.ToString(CultureInfo.InvariantCulture));
            bool actual = orbireach_device_code_valid(candidate) == 1;
            if (expected != actual) throw new InvalidOperationException("Rust/C# device code disagreement");
        }
        Console.WriteLine("PASS ABI version and " + cases.Length + " Rust/C# native device-code parity cases");
        return 0;
    }
}
