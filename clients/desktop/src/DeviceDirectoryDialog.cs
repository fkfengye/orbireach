using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RemoteLink
{
    // 设备目录只显示已认证的回执。每次命令仍绑定设备指纹，配对和观看分别确认。
    internal sealed class DeviceDirectoryDialog : Form
    {
        private readonly Func<DirectoryCommand, bool> send;
        private readonly SecureViewController viewer;
        private readonly ListView peers = new ListView(), proposals = new ListView();
        private readonly SoftButton invite = new SoftButton(), review = new SoftButton(), revoke = new SoftButton();
        private readonly SoftButton close = new SoftButton(), connect = new SoftButton(), acceptView = new SoftButton();
        private readonly SoftButton declineView = new SoftButton(), endView = new SoftButton();
        private readonly CheckBox receive = new CheckBox();
        private readonly Label viewState = new Label(), status = new Label(), header = new Label();

        private DirectorySnapshot snapshot;
        private bool syncing;

        internal DeviceDirectoryDialog(Func<DirectoryCommand, bool> send, DirectoryResponse initial,
            Action abort = null, long initialTick = 0)
        {
            this.send = send;
            viewer = new SecureViewController(this, send, abort);

            SuspendLayout();
            ConfigureWindow();
            BuildHeader();
            BuildPeerControls();
            BuildProposalControls();
            BuildViewControls();
            BindEvents();
            ResumeLayout(true);
            UpdateDirectory(initial, initialTick);
        }

        private void ConfigureWindow()
        {
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "我的设备 · OrbiReach";
            ClientSize = new Size(680, 615);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Design.Surface;
            Font = Design.Font(10);
        }

        private void BuildHeader()
        {
            At(new IconTile("shield", Design.AccentSoft, Design.Accent), 24, 18, 46, 46);
            At(Caption("我的设备", 17, true, Design.Ink), 84, 18, 570, 30);
            At(header, 84, 49, 570, 24);
            header.Font = Design.Font(10);
            header.ForeColor = Design.Muted;
        }

        private void BuildPeerControls()
        {
            At(Caption("在线设备", 11, true, Design.Ink), 24, 85, 350, 26);
            receive.Name = "directoryReceive";
            receive.Text = "接收连接请求";
            receive.Font = Design.Font(10, true);
            At(receive, 420, 83, 236, 28);

            Configure(peers, "directoryPeers", "设备码", "连接关系", 470, 135);
            At(peers, 24, 115, 632, 135);
            Style(invite, "添加设备", true, "directoryInvite");
            Style(revoke, "移除设备", false, "directoryRevoke");
            Style(connect, "连接", true, "directoryConnect");
            At(connect, 24, 260, 142, 36);
            At(invite, 178, 260, 142, 36);
            At(revoke, 332, 260, 142, 36);
        }

        private void BuildProposalControls()
        {
            At(Caption("待确认的添加请求", 11, true, Design.Ink), 24, 307, 632, 26);
            Configure(proposals, "directoryProposals", "对方设备码", "审批状态", 460, 145);
            At(proposals, 24, 337, 632, 90);
            Style(review, "确认添加", true, "directoryReview");
            Style(close, "关闭", false, "directoryClose");
            At(review, 24, 438, 158, 36);
            At(close, 536, 553, 120, 36);
            status.Name = "directoryResult";
            status.Font = Design.Font(9);
            status.ForeColor = Design.Muted;
            At(status, 198, 438, 450, 36);
        }

        private void BuildViewControls()
        {
            At(Caption("连接状态", 11, true, Design.Ink), 24, 487, 632, 25);
            viewState.Name = "directoryViewStatus";
            viewState.Font = Design.Font(10);
            viewState.ForeColor = Design.Muted;
            At(viewState, 24, 516, 632, 26);
            Style(acceptView, "同意观看", true, "directoryAcceptView");
            Style(declineView, "拒绝", false, "directoryDeclineView");
            Style(endView, "断开连接", false, "directoryEndView");
            At(acceptView, 24, 553, 145, 36);
            At(declineView, 181, 553, 120, 36);
            At(endView, 313, 553, 142, 36);
        }

        private void BindEvents()
        {
            viewer.Changed += RefreshView;
            receive.CheckedChanged += (sender, args) =>
            {
                if (!syncing && !viewer.SetReceive(receive.Checked)) RefreshView();
            };
            connect.Click += (sender, args) => viewer.Request(SelectedPeer());
            acceptView.Click += (sender, args) => viewer.Accept();
            declineView.Click += (sender, args) => viewer.Decline();
            endView.Click += (sender, args) => viewer.End();
            FormClosed += (sender, args) => viewer.Dispose();

            peers.SelectedIndexChanged += (sender, args) => RefreshButtons();
            proposals.SelectedIndexChanged += (sender, args) => RefreshButtons();
            invite.Click += (sender, args) => Invite();
            review.Click += (sender, args) => Review();
            proposals.DoubleClick += (sender, args) => Review();
            revoke.Click += (sender, args) => Revoke();
            close.Click += (sender, args) => Close();
            Shown += (sender, args) => ResizeColumns();
        }

        private void ResizeColumns()
        {
            foreach (var list in new[] { peers, proposals })
            {
                list.Columns[1].Width = Design.Px(this, 145);
                list.Columns[0].Width = Math.Max(100, list.ClientSize.Width - list.Columns[1].Width - Design.Px(this, 8));
            }
        }

        private static Label Caption(string text, float size, bool bold, Color color)
        {
            return new Label
            {
                Text = text, Font = Design.Font(size, bold), ForeColor = color,
                TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent
            };
        }

        private void At(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(x, y, width, height);
            Controls.Add(control);
        }

        private static void Style(SoftButton button, string text, bool primary, string name)
        {
            button.Name = name;
            button.Text = text;
            button.Primary = primary;
            button.FillColor = primary ? Design.Accent : Design.Surface;
            button.TextColor = primary ? Color.White : Design.Ink;
            button.BorderVisible = !primary;
        }

        private static void Configure(ListView list, string name, string first, string last, int firstWidth, int lastWidth)
        {
            list.Name = name;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.ShowItemToolTips = true;
            list.Columns.Add(first, firstWidth);
            list.Columns.Add(last, lastWidth);
            list.Font = Design.Font(9.5f);
        }

        private static string SelectedId(ListView list)
        {
            return list.SelectedItems.Count == 1 ? (string)list.SelectedItems[0].Tag : null;
        }

        private DirectoryPeer SelectedPeer()
        {
            string id = SelectedId(peers);
            return snapshot == null || id == null ? null : snapshot.peers.FirstOrDefault(peer => peer.deviceId == id);
        }

        private DirectoryProposal SelectedProposal()
        {
            string id = SelectedId(proposals);
            return snapshot == null || id == null ? null : snapshot.proposals.FirstOrDefault(proposal => proposal.id == id);
        }

        private void RefreshButtons()
        {
            var peer = SelectedPeer();
            var proposal = SelectedProposal();
            connect.Enabled = viewer.CanRequest(peer);
            invite.Enabled = peer != null && !peer.paired
                && !snapshot.proposals.Any(item => item.peerFingerprint == peer.fingerprint);
            revoke.Enabled = peer != null && peer.paired;
            review.Enabled = proposal != null && proposal.Deadline > DateTimeOffset.UtcNow;
        }

        internal void SetConnecting()
        {
            header.Text = "正在连接设备服务…";
            status.Text = "请稍候";
        }

        internal void SetDisconnected(string explanation)
        {
            UpdateDirectory(null);
            status.Text = explanation;
        }

        private void RefreshView()
        {
            if (IsDisposed || Disposing) return;
            syncing = true;
            try
            {
                receive.Checked = viewer.ReceiveEnabled;
                receive.Enabled = snapshot != null;
            }
            finally
            {
                syncing = false;
            }

            viewState.Text = viewer.Status;
            acceptView.Enabled = declineView.Enabled = viewer.Incoming;
            endView.Enabled = viewer.HasSession;
            RefreshButtons();
        }

        internal void UpdateDirectory(DirectoryResponse response, long observedTick = 0)
        {
            if (IsDisposed || Disposing) return;
            string selectedPeer = SelectedId(peers);
            string selectedProposal = SelectedId(proposals);
            var previous = snapshot;
            snapshot = response == null ? null : response.snapshot;

            RenderDirectory(selectedPeer, selectedProposal);
            UpdateDirectoryStatus(response, previous);

            viewer.Observe(response, observedTick == 0 ? Stopwatch.GetTimestamp() : observedTick);
            RefreshView();
        }

        private void RenderDirectory(string selectedPeer, string selectedProposal)
        {
            peers.BeginUpdate();
            proposals.BeginUpdate();
            try
            {
                peers.Items.Clear();
                proposals.Items.Clear();
                if (snapshot == null) return;
                RenderPeers(selectedPeer);
                RenderProposals(selectedProposal);
            }
            finally
            {
                peers.EndUpdate();
                proposals.EndUpdate();
            }
        }

        private void RenderPeers(string selectedPeer)
        {
            foreach (var peer in snapshot.peers)
            {
                string code = FriendlyDeviceCode.Format(peer.code);
                var row = new ListViewItem(code) { Tag = peer.deviceId, ToolTipText = code };
                row.SubItems.Add(peer.paired ? "已配对" : "未配对");
                peers.Items.Add(row);
                if (peer.deviceId == selectedPeer) row.Selected = true;
            }
        }

        private void RenderProposals(string selectedProposal)
        {
            // 已校验目录中的指纹唯一，以索引一次解析请求所属对端，避免对每行重复搜索。
            var peersByFingerprint = snapshot.peers.ToDictionary(peer => peer.fingerprint);
            foreach (var proposal in snapshot.proposals)
            {
                DirectoryPeer peer;
                if (!peersByFingerprint.TryGetValue(proposal.peerFingerprint, out peer))
                    throw new InvalidDataException("Unknown directory proposal peer");

                string code = FriendlyDeviceCode.Format(peer.code);
                var row = new ListViewItem(code) { Tag = proposal.id, ToolTipText = code };
                row.SubItems.Add(proposal.localApproved ? "等待对方" : proposal.peerApproved ? "对方已批准" : "双方待确认");
                proposals.Items.Add(row);
                if (proposal.id == selectedProposal) row.Selected = true;
            }
        }

        private void UpdateDirectoryStatus(DirectoryResponse response, DirectorySnapshot previous)
        {
            header.Text = snapshot == null ? "连接已失效"
                : "本机 " + FriendlyDeviceCode.Format(snapshot.selfCode) + "  ·  " + snapshot.peers.Length + " 台设备在线";
            if (response == null)
            {
                status.Text = "已断开，操作不可用";
                return;
            }
            if (response.result == "rejected")
            {
                status.Text = "请求被拒绝或已失效";
                return;
            }
            if (previous != null && HasNewPairing(previous))
            {
                status.Text = "双方已确认配对";
                return;
            }

            switch (response.operation)
            {
                case "begin": status.Text = "邀请已发出，等待双方确认"; break;
                case "approve": status.Text = "已批准，等待对方"; break;
                case "reject": status.Text = "配对已取消"; break;
                case "revoke": status.Text = "配对信任已撤销"; break;
            }
        }

        private bool HasNewPairing(DirectorySnapshot previous)
        {
            var unpaired = new HashSet<string>(previous.peers.Where(peer => !peer.paired).Select(peer => peer.fingerprint));
            return snapshot.peers.Any(peer => peer.paired && unpaired.Contains(peer.fingerprint));
        }

        private void Queue(DirectoryCommand command)
        {
            status.Text = send(command) ? "已提交，等待服务确认" : "未提交：连接失效或已有待处理请求";
        }

        private void Invite()
        {
            var peer = SelectedPeer();
            if (peer == null || !invite.Enabled) return;
            Queue(new DirectoryCommand("begin", peer.deviceId, peer.fingerprint));
        }

        private void Review()
        {
            var proposal = SelectedProposal();
            if (proposal == null || proposal.Deadline <= DateTimeOffset.UtcNow) return;
            string localFingerprint = snapshot.selfFingerprint;
            bool accepted;
            using (var dialog = new PairingConsentDialog(proposal.id, localFingerprint,
                proposal.peerFingerprint, proposal.Deadline))
            {
                accepted = dialog.ShowDialog(this) == DialogResult.OK && dialog.Approved;
            }

            if (!ProposalStillCurrent(localFingerprint, proposal))
            {
                status.Text = "审批已失效";
                return;
            }
            if (accepted && proposal.localApproved)
            {
                status.Text = "已批准，请等待对方";
                return;
            }
            Queue(new DirectoryCommand(accepted ? "approve" : "reject",
                fp: proposal.peerFingerprint, proposal: proposal.id));
        }

        private bool ProposalStillCurrent(string localFingerprint, DirectoryProposal proposal)
        {
            // 模态确认过程中可能已断开或更换提案，返回时必须再次验证同一方与有效期。
            return snapshot != null && snapshot.selfFingerprint == localFingerprint
                && snapshot.proposals.Any(item => item.id == proposal.id
                    && item.peerFingerprint == proposal.peerFingerprint && item.Deadline > DateTimeOffset.UtcNow);
        }

        private void Revoke()
        {
            var peer = SelectedPeer();
            if (peer == null || !peer.paired) return;
            var choice = MessageBox.Show(this, "确认撤销与该设备的配对信任？\n" + FriendlyDeviceCode.Format(peer.code),
                "移除设备", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (choice != DialogResult.Yes) return;
            if (snapshot == null || !snapshot.peers.Any(item => item.fingerprint == peer.fingerprint && item.paired)) return;
            Queue(new DirectoryCommand("revoke", fp: peer.fingerprint));
        }
    }
}
