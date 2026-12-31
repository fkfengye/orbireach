using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink
{
    // 原生布局与呈现独立于公开文件检查和一次性审批。
    internal sealed class CertificateCenterView
    {
        private readonly Form owner;
        internal readonly TextBox Identity = new TextBox();
        internal readonly TextBox Document = new TextBox();
        internal readonly Label Heading = new Label();
        internal readonly Label LocalMatch = new Label();
        internal readonly Label Validity = new Label();
        internal readonly Label Scope = new Label();
        internal readonly SoftButton OpenCsr = new SoftButton();
        internal readonly SoftButton OpenCert = new SoftButton();
        internal readonly SoftButton CopyId = new SoftButton();
        internal readonly SoftButton CopyDoc = new SoftButton();
        internal readonly SoftButton Clear = new SoftButton();
        internal readonly SoftButton Close = new SoftButton();
        internal readonly SoftButton Lab = new SoftButton();
        internal readonly SoftButton SaveLab = new SoftButton();

        internal CertificateCenterView(Form owner)
        {
            this.owner = owner;
            ConfigureWindow();
            BuildFileControls();
            BuildStatusControls();
            BuildActions();
        }

        private void ConfigureWindow()
        {
            owner.AutoScaleDimensions = new SizeF(96F, 96F);
            owner.AutoScaleMode = AutoScaleMode.Dpi;
            owner.Text = "证书中心 · OrbiReach";
            owner.ClientSize = new Size(560, 521);
            owner.FormBorderStyle = FormBorderStyle.FixedDialog;
            owner.MaximizeBox = false;
            owner.MinimizeBox = false;
            owner.StartPosition = FormStartPosition.CenterParent;
            owner.BackColor = Design.Surface;
            owner.Font = Design.Font(10);
            At(new IconTile("shield", Design.AccentSoft, Design.Accent), 24, 20, 46, 46);
            At(Caption("证书中心", 17, true, Design.Ink), 84, 20, 450, 32);
            At(Caption("本地公开文件核验 · 不发送、不导入系统证书库", 10, false, Design.Muted), 84, 52, 450, 26);
        }

        private void BuildFileControls()
        {
            Button(OpenCsr, "打开证书申请 (.csr)", "plus", true, "certificateOpenCsr");
            At(OpenCsr, 24, 88, 246, 40);
            Button(OpenCert, "打开设备证书 (.cer / .der)", "shield", false, "certificateOpenCert");
            At(OpenCert, 282, 88, 254, 40);
            Heading.Name = "certificateHeading";
            Heading.Font = Design.Font(11, true);
            Heading.TextAlign = ContentAlignment.MiddleLeft;
            At(Heading, 24, 138, 512, 30);
            At(Caption("设备公钥指纹 · SHA-256", 9.5f, true, Design.Muted), 24, 174, 512, 22);
            SetupFingerprint(Identity, "certificateIdentityFingerprint");
            At(Identity, 24, 198, 512, 60);
            At(Caption("当前文件指纹 · SHA-256（申请 / 证书各不相同）", 9.5f, true, Design.Muted), 24, 264, 512, 22);
            SetupFingerprint(Document, "certificateDocumentFingerprint");
            At(Document, 24, 288, 512, 60);
        }

        private void BuildStatusControls()
        {
            LocalMatch.Name = "certificateLocalMatch";
            LocalMatch.Font = Design.Font(10, true);
            LocalMatch.TextAlign = ContentAlignment.MiddleLeft;
            At(LocalMatch, 24, 354, 512, 23);
            Validity.Name = "certificateValidity";
            Validity.Font = Design.Font(9.5f);
            Validity.TextAlign = ContentAlignment.MiddleLeft;
            At(Validity, 24, 379, 512, 25);
            Scope.Name = "certificateScope";
            Scope.Font = Design.Font(9f);
            Scope.ForeColor = Design.Muted;
            Scope.TextAlign = ContentAlignment.MiddleLeft;
            At(Scope, 24, 405, 512, 24);
        }

        private void BuildActions()
        {
            Button(Lab, "实验签发", "shield", false, "certificateLabIssue");
            At(Lab, 24, 435, 142, 34);
            Button(SaveLab, "保存实验 .cer", "copy", false, "certificateLabSave");
            At(SaveLab, 178, 435, 146, 34);
            At(Caption("临时 CA · 不用于登录", 9f, false, Design.Muted), 333, 433, 203, 38);
            Button(CopyId, "复制设备指纹", "copy", false, "certificateCopyIdentity");
            At(CopyId, 24, 481, 146, 30);
            Button(CopyDoc, "复制文件指纹", "copy", false, "certificateCopyDocument");
            At(CopyDoc, 178, 481, 146, 30);
            Button(Clear, "清空", "", false, "certificateClear");
            At(Clear, 333, 481, 90, 30);
            Button(Close, "关闭", "", false, "certificateClose");
            At(Close, 435, 481, 101, 30);
            Close.DialogResult = DialogResult.Cancel;
            owner.CancelButton = Close;
        }

        internal void Reset(string message, bool failed)
        {
            Identity.Text = Document.Text = "—";
            Heading.Text = message;
            Heading.ForeColor = failed ? Design.Danger : Design.Muted;
            LocalMatch.Text = "本机身份：未核对";
            LocalMatch.ForeColor = Design.Muted;
            Validity.Text = "文件有效期：—";
            Validity.ForeColor = Design.Muted;
            Scope.Text = "尚未配置正式签发、信任链及撤销校验，不能用于登录。";
            CopyId.Enabled = CopyDoc.Enabled = Clear.Enabled = Lab.Enabled = SaveLab.Enabled = false;
        }

        internal void DisplayFingerprints(string identity, string document)
        {
            Identity.Text = Split(identity);
            Document.Text = Split(document);
        }

        internal void SetOpenEnabled(bool enabled)
        {
            OpenCsr.Enabled = OpenCert.Enabled = enabled;
        }

        internal void SetActions(bool hasDocument, bool canIssue, bool canSave)
        {
            CopyId.Enabled = CopyDoc.Enabled = Clear.Enabled = hasDocument;
            Lab.Enabled = canIssue;
            SaveLab.Enabled = canSave;
        }

        private static Label Caption(string text, float size, bool bold, Color color)
        {
            return new Label { Text = text, Font = Design.Font(size, bold), ForeColor = color,
                BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
        }

        private void At(Control control, int x, int y, int width, int height)
        {
            control.Location = new Point(x, y);
            control.Size = new Size(width, height);
            owner.Controls.Add(control);
        }

        private static void Button(SoftButton button, string title, string icon, bool primary, string name)
        {
            button.Text = title;
            button.Name = name;
            button.IconName = icon;
            button.Primary = primary;
            button.FillColor = primary ? Design.Accent : Design.Surface;
            button.TextColor = primary ? Color.White : Design.Ink;
            button.BorderVisible = !primary;
        }

        private static void SetupFingerprint(TextBox box, string name)
        {
            box.Name = name;
            box.AccessibleName = name;
            box.ReadOnly = true;
            box.Multiline = true;
            box.WordWrap = false;
            box.TabStop = false;
            box.Font = new Font("Consolas", 11);
            box.BackColor = Design.Canvas;
            box.ForeColor = Design.Ink;
            box.BorderStyle = BorderStyle.FixedSingle;
        }

        private static string Split(string value)
        {
            return value.Substring(0, 32) + Environment.NewLine + value.Substring(32);
        }
    }
}
