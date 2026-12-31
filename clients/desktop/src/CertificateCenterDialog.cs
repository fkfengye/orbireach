using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink
{
    // 窗口只编排用户动作与本地实验：不安装信任根，不创建身份或授权会话。
    internal sealed class CertificateCenterDialog : Form
    {
        private readonly CertificateCenterView view;
        private readonly CertificateCenterState state;
        private readonly CertificateLabWorkflow workflow;
        private readonly Func<string, byte[]> selectFile;
        private readonly Func<byte[], bool> labWriter;
        private readonly ClientDiagnostics diagnostics;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        private bool busy;
        internal bool LabBusy { get { return busy; } }

        public CertificateCenterDialog(ILocalIdentityStore store, ICertificateInspector service = null,
            Func<string, byte[]> chooser = null, Func<DateTimeOffset> clock = null,
            Func<byte[], bool> labWriter = null, ClientDiagnostics diagnostics = null,
            Func<byte[], string, string, CancellationToken, Task<LocalEnrollmentLabSession>> begin = null)
        {
            if (store == null) throw new ArgumentNullException("store");
            this.diagnostics = diagnostics ?? new ClientDiagnostics("certificate_center");
            state = new CertificateCenterState(store, service ?? new LocalCertificateInspector(),
                clock ?? (() => DateTimeOffset.UtcNow), this.diagnostics);
            workflow = new CertificateLabWorkflow(state.InspectAsync, this.diagnostics, begin);
            selectFile = chooser ?? SelectFile;
            this.labWriter = labWriter ?? SaveLabCertificate;

            SuspendLayout();
            view = new CertificateCenterView(this);
            BindEvents();
            ResumeLayout(true);
            Reset("请选择一个公开 DER 文件", false);
        }

        private void BindEvents()
        {
            view.OpenCsr.Click += async (s, e) => await Open("csr");
            view.OpenCert.Click += async (s, e) => await Open("certificate");
            view.CopyId.Click += (s, e) => Copy(state.Current == null ? null : state.Current.IdentityFingerprint);
            view.CopyDoc.Click += (s, e) => Copy(state.Current == null ? null : state.Current.DocumentFingerprint);
            view.Lab.Click += async (s, e) => await RunLab();
            view.SaveLab.Click += (s, e) => SaveLab();
            view.Clear.Click += (s, e) => Reset("请选择一个公开 DER 文件", false);
            timer.Tick += (s, e) => UpdateValidity();
            Shown += (s, e) => timer.Start();
            FormClosing += (s, e) => { timer.Stop(); workflow.Dispose(); };
        }

        private bool Alive { get { return !IsDisposed && !Disposing; } }

        private void Reset(string message, bool failed)
        {
            state.Reset();
            view.Reset(message, failed);
        }

        private async Task Open(string mode)
        {
            if (busy) return;
            byte[] der;
            try { der = selectFile(mode); }
            catch (Exception error)
            {
                diagnostics.Report("selection", "file_read_failed", error);
                Reset("无法读取文件 · 仅支持有界公开 DER", true);
                return;
            }
            if (der == null) return;

            Reset("正在核验公开文件…", false);
            busy = true;
            view.SetOpenEnabled(false);
            try
            {
                var document = await state.InspectAsync(mode, der);
                if (!Alive) return;
                state.SetPublic(document);
                RenderDocument();
                view.Heading.ForeColor = Design.Accent;
                view.Heading.Text = mode == "csr" ? "申请格式与签名有效 · 未签发" : "证书格式与用途有效 · 信任未验证";
                RefreshActions();
            }
            catch (Exception error)
            {
                diagnostics.Report("inspection", "document_rejected", error);
                if (Alive) Reset("核验失败 · 文件格式、用途或组件不可用", true);
            }
            finally
            {
                busy = false;
                if (Alive) view.SetOpenEnabled(true);
            }
        }

        private void RenderDocument()
        {
            view.DisplayFingerprints(state.Current.IdentityFingerprint, state.Current.DocumentFingerprint);
            ShowLocalMatch();
            UpdateValidity();
        }

        private void RefreshActions()
        {
            view.SetActions(state.Current != null, state.CanIssue, state.CanSave);
        }

        private bool ConfirmLab(LocalEnrollmentLabSession session)
        {
            if (!Alive) return false;
            using (var approval = new EnrollmentApprovalDialog(session.ProposalId, session.RequestDigest,
                session.IdentityFingerprint, session.Expires, null, true))
            {
                return approval.ShowDialog(this) == DialogResult.OK && approval.Approved
                    && approval.ProposalId == session.ProposalId && approval.RequestDigest == session.RequestDigest
                    && approval.IdentityFingerprint == session.IdentityFingerprint;
            }
        }

        private async Task RunLab()
        {
            if (busy || !state.CanIssue) return;
            CertificateCenterDocument request = state.Current;
            busy = true;
            view.SetOpenEnabled(false);
            view.SetActions(false, false, false);
            view.Heading.Text = "准备本地一次性实验审批…";
            view.Heading.ForeColor = Design.Muted;
            try
            {
                var issued = await workflow.Run(request, ConfirmLab);
                if (!Alive) return;
                if (issued == null)
                {
                    view.Heading.Text = "已取消或拒绝 · 未签发";
                    view.Heading.ForeColor = Design.Muted;
                    return;
                }
                state.SetIssued(request, issued);
                view.Heading.Text = "实验签发成功 · 不可用于正式登录";
                view.Heading.ForeColor = Design.Accent;
                view.Scope.Text = "临时 CA 已关闭；不安装信任根，不授予登录或配对权限。";
                RenderDocument();
            }
            catch (Exception error)
            {
                diagnostics.Report("lab", "issuance_failed", error);
                state.ClearLabResult();
                if (Alive)
                {
                    view.Heading.Text = "实验签发失败 · 未发放证书";
                    view.Heading.ForeColor = Design.Danger;
                }
            }
            finally { CompleteAfterModal(); }
        }

        private void CompleteAfterModal()
        {
            // 模态审批会暂时禁用父窗口；退栈后再恢复按钮。
            if (!Alive || !IsHandleCreated)
            {
                busy = false;
                return;
            }
            try { BeginInvoke(new Action(FinishLab)); }
            catch (InvalidOperationException error)
            {
                state.ClearLabResult();
                busy = false;
                diagnostics.Report("lab", "restore_dispatch_failed", error);
            }
        }

        private void FinishLab()
        {
            if (Alive)
            {
                RefreshActions();
                view.SetOpenEnabled(true);
            }
            busy = false;
        }

        private void SaveLab()
        {
            if (busy || !state.CanSave) return;
            try
            {
                if (labWriter(state.LabCertificate()))
                    view.Scope.Text = "已保存公开实验证书；不可用于正式登录。";
            }
            catch (Exception error)
            {
                diagnostics.Report("save", "public_certificate_save_failed", error);
                view.Scope.Text = "保存失败，请选择新文件；未覆盖原有文件。";
            }
        }

        private bool SaveLabCertificate(byte[] der)
        {
            using (var dialog = new SaveFileDialog { Title = "保存公开实验证书", Filter = "DER 证书 (*.cer)|*.cer",
                DefaultExt = "cer", FileName = "orbireach-lab-only.cer", AddExtension = true,
                CheckPathExists = true, OverwritePrompt = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                using (var file = new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(der, 0, der.Length);
                return true;
            }
        }

        private void ShowLocalMatch()
        {
            switch (state.LocalMatch())
            {
                case CertificateLocalMatch.Missing:
                    view.LocalMatch.Text = "本机身份：尚未创建，不自动生成";
                    view.LocalMatch.ForeColor = Design.Muted;
                    break;
                case CertificateLocalMatch.Match:
                    view.LocalMatch.Text = "本机身份：公钥匹配（不代表信任或已登录）";
                    view.LocalMatch.ForeColor = Design.Accent;
                    break;
                case CertificateLocalMatch.Mismatch:
                    view.LocalMatch.Text = "本机身份：公钥不匹配";
                    view.LocalMatch.ForeColor = Design.Danger;
                    break;
                default:
                    view.LocalMatch.Text = "本机身份：无法读取，未验证";
                    view.LocalMatch.ForeColor = Design.Danger;
                    break;
            }
        }

        private void UpdateValidity()
        {
            if (state.Current == null) return;
            CertificateTimeState time = state.TimeState();
            string date = time == CertificateTimeState.Request || time == CertificateTimeState.Unavailable
                ? "" : state.Current.End.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
            switch (time)
            {
                case CertificateTimeState.Request:
                    view.Validity.Text = "申请不是证书，不存在登录有效期。";
                    view.Validity.ForeColor = Design.Muted;
                    break;
                case CertificateTimeState.Future:
                    view.Validity.Text = "时间状态：尚未生效 · 到期 " + date;
                    view.Validity.ForeColor = Design.Danger;
                    break;
                case CertificateTimeState.Expired:
                    view.Validity.Text = "时间状态：已过期 · " + date;
                    view.Validity.ForeColor = Design.Danger;
                    break;
                case CertificateTimeState.Current:
                    view.Validity.Text = "时间范围内 · 到期 " + date + "（本地时间）";
                    view.Validity.ForeColor = Design.Accent;
                    break;
                default:
                    view.Validity.Text = "时间状态：无法读取，未验证";
                    view.Validity.ForeColor = Design.Danger;
                    break;
            }
        }

        private byte[] SelectFile(string mode)
        {
            bool csr = mode == "csr";
            using (var dialog = new OpenFileDialog { Title = csr ? "选择公开证书申请" : "选择公开设备证书",
                Filter = csr ? "DER 证书申请 (*.csr)|*.csr" : "公开 DER 证书 (*.cer;*.der)|*.cer;*.der",
                CheckFileExists = true, Multiselect = false, RestoreDirectory = true })
            {
                return dialog.ShowDialog(this) == DialogResult.OK
                    ? LocalCertificateInspector.ReadSelectedFile(dialog.FileName, mode) : null;
            }
        }

        private void Copy(string value)
        {
            if (value == null) return;
            try { Clipboard.SetText(value); }
            catch (Exception error)
            {
                diagnostics.Report("clipboard", "copy_failed", error);
                MessageBox.Show(this, "无法复制，请选择指纹文本手动复制。", "证书中心");
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                if (workflow != null) workflow.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
