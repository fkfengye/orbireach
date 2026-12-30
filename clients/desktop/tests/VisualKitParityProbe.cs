using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;
using RemoteLink;

internal static class VisualKitParityProbe
{
    private static readonly Assembly Runtime = typeof(MainForm).Assembly;

    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var window = new Form { Size = new Size(1000, 600), BackColor = Color.White })
        {
            // 仅创建测试控件句柄，绘制到内存，不显示窗口或采集用户屏幕。
            IntPtr handle = window.Handle;
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Missing fixture window");
            VerifyControls(window);
        }
        return 0;
    }

    private static Control Create(string name, params object[] arguments)
    {
        Type type = Runtime.GetType("RemoteLink." + name, true);
        return (Control)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, arguments, null);
    }

    private static void Field(Control control, string name, object value)
    {
        control.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SetValue(control, value);
    }

    private static void VerifyControls(Form window)
    {
        using (var hero = Create("HeroCard"))
        {
            hero.Size = new Size(620, 260);
            window.Controls.Add(hero);
            Render(hero, "hero-wide");
            hero.Size = new Size(430, 220);
            Render(hero, "hero-compact");
            VerifyButtons(hero);
        }

        using (var card = Create("RoundedCard"))
        {
            card.Size = new Size(320, 120);
            window.Controls.Add(card);
            Render(card, "card");
            VerifyIcons(card);
            using (var chip = Create("DotChip"))
            {
                chip.Text = "Online";
                chip.Size = new Size(150, 34);
                card.Controls.Add(chip);
                Render(chip, "status-chip");
            }
            using (var strip = Create("StepStrip"))
            {
                strip.Size = new Size(270, 60);
                card.Controls.Add(strip);
                var stage = strip.GetType().GetProperty("Stage");
                for (int index = 0; index < 3; index++)
                {
                    stage.SetValue(strip, index, null);
                    Render(strip, "step-" + index);
                }
            }
        }
    }

    private static void VerifyButtons(Control parent)
    {
        using (var button = Create("SoftButton"))
        {
            button.Text = "Connect";
            button.Size = new Size(142, 40);
            button.Location = new Point(25, 130);
            parent.Controls.Add(button);
            Field(button, "IconName", "arrow");
            Render(button, "button-normal");
            Field(button, "hovered", true);
            Render(button, "button-hover");
            Field(button, "pressed", true);
            Render(button, "button-pressed");
            button.Enabled = false;
            Render(button, "button-disabled");
        }
    }

    private static void VerifyIcons(Control parent)
    {
        foreach (string name in new[] { "link", "monitor", "devices", "settings", "help", "copy", "arrow", "search", "shield", "plus", "stop" })
        {
            using (var icon = Create("IconTile", name, Color.FromArgb(235, 237, 255), Color.FromArgb(77, 87, 229)))
            {
                icon.Size = new Size(46, 46);
                parent.Controls.Add(icon);
                Render(icon, "icon-" + name);
            }
        }
    }

    private static void Render(Control control, string name)
    {
        control.CreateControl();
        using (var bitmap = new Bitmap(control.Width, control.Height))
        using (var bytes = new MemoryStream())
        using (var sha = SHA256.Create())
        {
            control.DrawToBitmap(bitmap, new Rectangle(Point.Empty, control.Size));
            bitmap.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
            string digest = BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-", "");
            Console.WriteLine("PIXEL {0} {1}x{2} {3}", name, control.Width, control.Height, digest);
        }
    }
}
