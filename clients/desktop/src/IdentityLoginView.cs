using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink
{
    // 控件构造、布局和展示独立于身份输入校验及登录用例。
    internal sealed class IdentityLoginView
    {
        private readonly Form owner;
        internal readonly TextBox Route = new TextBox();
        internal readonly TextBox Port = new TextBox();
        internal readonly TextBox Name = new TextBox();
        internal readonly TextBox RootHash = new TextBox();
        internal readonly TextBox CertHash = new TextBox();
        internal readonly TextBox IdentityHash = new TextBox();
        internal readonly SoftButton RootButton = new SoftButton();
        internal readonly SoftButton CertButton = new SoftButton();
        internal readonly SoftButton Start = new SoftButton();
        internal readonly SoftButton Stop = new SoftButton();
        internal readonly SoftButton DirectoryButton = new SoftButton();
        internal readonly LinkLabel SaveDefault = new LinkLabel();
        internal readonly CheckBox Consent = new CheckBox();
        internal readonly Label Result = new Label();
        internal readonly Label Detail = new Label();

        internal IdentityLoginView(Form owner, bool canSave)
        {
            this.owner = owner;
            ConfigureWindow();
            BuildServiceFields();
            BuildIdentityFields();
            BuildActions(canSave);
        }

        private void ConfigureWindow()
        {
            owner.AutoScaleDimensions = new SizeF(96, 96);
            owner.AutoScaleMode = AutoScaleMode.Dpi;
            owner.Text = "安全登录 · OrbiReach";
            owner.ClientSize = new Size(610, 572);
            owner.FormBorderStyle = FormBorderStyle.FixedDialog;
            owner.MaximizeBox = false;
            owner.MinimizeBox = false;
            owner.StartPosition = FormStartPosition.CenterParent;
            owner.BackColor = Design.Surface;
            owner.Font = Design.Font(10);
            At(new IconTile("shield", Design.AccentSoft, Design.Accent), 24, 18, 46, 46);
            At(Caption("安全身份登录", 17, true, Design.Ink), 84, 17, 502, 30);
            At(Caption("持久身份服务 · TLS 1.3 · 本机 / 私有局域网", 10, false, Design.Muted), 84, 48, 502, 24);
        }

        private void BuildServiceFields()
        {
            At(Caption("服务 IP 地址", 9.5f, true, Design.Ink), 24, 86, 360, 24);
            At(Caption("端口", 9.5f, true, Design.Ink), 449, 86, 130, 24);
            Field(Route, "identityLoginRoute");
            At(Route, 24, 112, 410, 30);
            Field(Port, "identityLoginPort");
            At(Port, 449, 112, 137, 30);
            At(Caption("证书服务名称（必须与 SAN 匹配）", 9.5f, true, Design.Ink), 24, 148, 562, 24);
            Field(Name, "identityLoginName");
            At(Name, 24, 174, 562, 30);
        }

        private void BuildIdentityFields()
        {
            At(Caption("可信服务 CA SHA-256 指纹", 9.5f, true, Design.Ink), 24, 211, 562, 23);
            DigestField(RootHash, "identityLoginRootHash");
            At(RootHash, 24, 235, 405, 49);
            Style(RootButton, "选择 CA", "shield", false, "identityLoginRoot");
            At(RootButton, 441, 235, 145, 49);
            At(Caption("设备证书 SHA-256 指纹", 9.5f, true, Design.Ink), 24, 290, 562, 23);
            DigestField(CertHash, "identityLoginCertHash");
            At(CertHash, 24, 314, 405, 49);
            Style(CertButton, "选择证书", "shield", false, "identityLoginCert");
            At(CertButton, 441, 314, 145, 49);
            At(Caption("匹配的本机身份公钥 SHA-256", 9.5f, true, Design.Ink), 24, 369, 562, 23);
            DigestField(IdentityHash, "identityLoginFingerprint");
            At(IdentityHash, 24, 393, 562, 49);
        }

        private void BuildActions(bool canSave)
        {
            Consent.Name = "identityLoginConsent";
            Consent.Text = "我已核对以上完整指纹，同意退出临时组并使用本机身份登录";
            Consent.ForeColor = Design.Ink;
            At(Consent, 24, 447, 562, 30);
            Result.Name = "identityLoginResult";
            Result.Font = Design.Font(11, true);
            Result.ForeColor = Design.Muted;
            At(Result, 24, 478, 400, 28);
            SaveDefault.Text = "保存为默认服务";
            SaveDefault.Name = "identityLoginSaveDefault";
            SaveDefault.LinkColor = Design.Accent;
            SaveDefault.Font = Design.Font(9);
            At(SaveDefault, 432, 479, 154, 27);
            SaveDefault.Visible = canSave;
            SaveDefault.Enabled = false;
            Detail.Font = Design.Font(9);
            Detail.ForeColor = Design.Muted;
            At(Detail, 24, 507, 562, 23);
            Style(Start, "安全登录", "shield", true, "identityLoginStart");
            Style(Stop, "关闭", "", false, "identityLoginStop");
            At(Start, 24, 533, 180, 34);
            At(Stop, 436, 533, 150, 34);
            Style(DirectoryButton, "设备与配对", "shield", false, "identityLoginDirectory");
            At(DirectoryButton, 216, 533, 208, 34);
            DirectoryButton.Enabled = false;
        }

        private static Label Caption(string text, float size, bool bold, Color color)
        {
            return new Label { Text = text, Font = Design.Font(size, bold), ForeColor = color,
                TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };
        }

        private void At(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(x, y, width, height);
            owner.Controls.Add(control);
        }

        private static void Field(TextBox box, string name)
        {
            box.Name = name;
            box.Font = Design.Font(10);
            box.MaxLength = 253;
        }

        private static void DigestField(TextBox box, string name)
        {
            Field(box, name);
            box.Multiline = true;
            box.ReadOnly = true;
            box.TabStop = false;
            box.WordWrap = false;
            box.Font = new Font("Consolas", 10);
        }

        private static void Style(SoftButton button, string text, string icon, bool primary, string name)
        {
            button.Name = name;
            button.Text = text;
            button.IconName = icon;
            button.Primary = primary;
            button.FillColor = primary ? Design.Accent : Design.Surface;
            button.TextColor = primary ? Color.White : Design.Ink;
            button.BorderVisible = !primary;
        }

        internal static void DisplayDigest(TextBox box, string value)
        {
            box.Text = value == null ? "" : value.Substring(0, 32) + Environment.NewLine + value.Substring(32);
        }

        internal void SetFields(bool enabled, bool valid)
        {
            Route.Enabled = Port.Enabled = Name.Enabled = RootButton.Enabled = CertButton.Enabled = enabled;
            Consent.Enabled = enabled && valid;
        }
    }
}
