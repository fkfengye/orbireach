using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using RemoteLink;

internal static class RustCoreAbiProbe
{
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--missing")
            return RequireMissingLibraryFailure();
        if (args.Length == 1 && args[0] == "--incompatible")
            return RequireIncompatibleLibraryFailure();

        FriendlyDeviceCode.CheckRuntime();
        var valid = new[] { "100000000", "123456789", "999999999", "123000000" };
        var invalid = new[] { null, "", "000000000", "012345678", "99999999",
            "1000000000", "123 456789", "123-456789", "１２３４５６７８９",
            "+12345678", "12345678a", "12345678\u00a0" };
        foreach (string candidate in valid)
            Require(FriendlyDeviceCode.Valid(candidate), "valid device code rejected");
        foreach (string candidate in invalid)
            Require(!FriendlyDeviceCode.Valid(candidate), "invalid device code accepted");

        Require(FriendlyDeviceCode.Normalize("123-456 789") == "123456789", "normalization changed");
        Require(FriendlyDeviceCode.Format("123456789") == "123 456 789", "format changed");
        var expected = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "orbireach_ffi.dll");
        bool loaded = false;
        foreach (ProcessModule module in Process.GetCurrentProcess().Modules)
            if (String.Equals(module.FileName, expected, StringComparison.OrdinalIgnoreCase))
                loaded = true;
        Require(loaded, "Production device-code validation did not load the adjacent Rust DLL");
        Console.WriteLine("PASS 16 input rules, 2 presentation rules, production Rust DLL loaded from application directory");
        return 0;
    }

    private static int RequireMissingLibraryFailure()
    {
        try
        {
            FriendlyDeviceCode.CheckRuntime();
        }
        catch (DllNotFoundException)
        {
            Console.WriteLine("PASS missing DLL denies startup");
            return 0;
        }
        throw new InvalidOperationException("Missing DLL must not permit validation or managed fallback");
    }

    private static int RequireIncompatibleLibraryFailure()
    {
        try
        {
            FriendlyDeviceCode.CheckRuntime();
        }
        catch (InvalidOperationException)
        {
            Console.WriteLine("PASS incompatible ABI denies startup");
            return 0;
        }
        throw new InvalidOperationException("Wrong ABI must not permit startup");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
