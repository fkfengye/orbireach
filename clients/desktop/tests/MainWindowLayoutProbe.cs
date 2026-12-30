using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using RemoteLink;

internal static class MainWindowLayoutProbe
{
    private static readonly string[] LayoutFields =
    {
        "online", "myName", "myId", "count", "sessionState", "sessionNote", "status",
        "target", "searchBox", "devices", "deviceEmpty", "steps", "secureHint",
        "connect", "end", "copyId", "second", "invitation", "incomingTitle"
    };

    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var window = new MainForm())
        {
            // 只创建隐藏窗口句柄，不触发 Shown，因此不会启动体验组或真实网络服务。
            var handle = window.Handle;
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Missing window handle");
            typeof(MainForm).GetField("layoutReady", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(window, true);
            VerifySize(window, new Size(1260, 810));
            VerifySize(window, new Size(1480, 950));
            window.Close();
        }
        return 0;
    }

    private static void VerifySize(MainForm window, Size size)
    {
        window.Size = size;
        window.PerformLayout();
        Console.WriteLine("DPI {0} client {1}x{2}", window.DeviceDpi, window.ClientSize.Width, window.ClientSize.Height);

        foreach (string name in LayoutFields)
        {
            var field = typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            var control = field.GetValue(window) as Control;
            if (control == null || control.Width <= 0 || control.Height <= 0)
                throw new InvalidOperationException("Invalid control geometry: " + name);
            Rectangle bounds = control.Bounds;
            Console.WriteLine("{0} {1},{2},{3},{4}", name, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }

        foreach (string name in new[] { "navAssistance", "navMyDevices", "navUserSettings" })
        {
            var found = window.Controls.Find(name, true);
            if (found.Length != 1) throw new InvalidOperationException("Missing navigation: " + name);
            Rectangle bounds = found[0].Bounds;
            Console.WriteLine("{0} {1},{2},{3},{4}", name, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
    }
}
