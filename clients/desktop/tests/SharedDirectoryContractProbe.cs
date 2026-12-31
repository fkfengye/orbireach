using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace RemoteLink
{
    internal static class SharedDirectoryContractProbe
    {
        internal static void Verify(string path)
        {
            int devices = 0, commands = 0;
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] row = line.Split('\t');
                for (int i = 0; i < row.Length; i++)
                    if (row[i] == "~") row[i] = "";
                if (row[0] == "device")
                {
                    Require(row.Length == 4, "device fixture columns");
                    Require(FriendlyDeviceCode.Valid(row[3]) == (row[2] == "1"), row[1]);
                    devices++;
                    continue;
                }
                Require(row[0] == "command" && row.Length == 12, "command fixture columns");
                var command = new DirectoryCommand(row[5], row[6], row[7], row[8],
                    row[9], row[10], ExpandSdp(row[11]));
                Require(command.Valid() == (row[3] == "1"), row[1]);
                commands++;
            }
            Require(devices == 16 && commands == 38, "fixture totals");
            Console.WriteLine("PASS shared directory v1: {0} device, {1} desktop queue", devices, commands);
        }

        private static string ExpandSdp(string value)
        {
            if (value.StartsWith("@ascii:", StringComparison.Ordinal))
                return "v=0" + new string('x', int.Parse(value.Substring(7), CultureInfo.InvariantCulture));
            if (value.StartsWith("@han:", StringComparison.Ordinal))
                return "v=0" + new string('中', int.Parse(value.Substring(5), CultureInfo.InvariantCulture));
            return value;
        }

        private static void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Shared contract: " + name);
        }
    }
}
