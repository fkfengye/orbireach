using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink
{
    // 主窗口只在此处构建控件和计算响应式位置，连接用例保留在 MainForm。
    public sealed partial class MainForm
    {
        private sealed class LayoutParts
        {
            internal Panel Rail, Content, Header;
            internal RoundedCard LocalCard, InputShell, OwnCard, DeviceCodeCard, DeviceCard, SearchShell, SessionCard;
            internal HeroCard ConnectionHero;
            internal Label BrandBottom, HeroHeading, DeviceFooter;
            internal IconTile SecurityIcon;
            internal Font DeviceCodeFont;
            internal int DeviceCodeDpi;
            internal bool DeviceCodeCompact, Arranging;
        }

        private Label Caption(string value, float size = 10, Color? color = null, bool bold = false)
        {
            return new Label
            {
                Text = value, AutoSize = false, ForeColor = color ?? Ink,
                Font = Design.Font(size, bold), BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        private void LabelAt(Panel parent, Label label, string value, int x, int y,
            int width, int height, float size, Color color, bool bold = false)
        {
            label.Text = value;
            label.Location = new Point(x, y);
            label.Size = new Size(width, height);
            label.ForeColor = color;
            label.Font = Design.Font(size, bold);
            label.BackColor = Color.Transparent;
            label.TextAlign = ContentAlignment.MiddleLeft;
            parent.Controls.Add(label);
        }

        private Button StyleButton(Button button, string text, bool primary = false)
        {
            button.Text = text;
            button.Font = Design.Font(10, true);
            button.Cursor = Cursors.Hand;
            button.Height = 38;
            var soft = button as SoftButton;
            if (soft != null)
            {
                soft.Primary = primary;
                soft.FillColor = primary ? Blue : Color.White;
                soft.TextColor = primary ? Color.White : Ink;
                soft.BorderVisible = !primary;
                soft.BorderColor = Border;
                soft.ForeColor = soft.TextColor;
                return button;
            }

            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Border;
            button.BackColor = primary ? Blue : Color.White;
            button.ForeColor = primary ? Color.White : Ink;
            return button;
        }

        private void At(Control parent, Control control, int x, int y, int width, int height)
        {
            control.Location = new Point(x, y);
            control.Size = new Size(width, height);
            parent.Controls.Add(control);
        }

        private RoundedCard Card()
        {
            return new RoundedCard { Surface = Color.White };
        }

        private SoftButton Nav(string text, string icon, bool selected)
        {
            var button = new SoftButton
            {
                Text = text, IconName = icon, AlignLeft = true, Radius = 10,
                BorderVisible = false, FillColor = selected ? Design.AccentSoft : Design.Surface,
                TextColor = selected ? Blue : Muted, Font = Design.Font(10.5f, selected)
            };
            button.ForeColor = button.TextColor;
            return button;
        }

        private void Construct()
        {
            var parts = new LayoutParts { Content = new Panel { BackColor = Pale } };
            BuildNavigation(parts);
            BuildHeader(parts);
            BuildConnectionHero(parts);
            BuildOwnDeviceCard(parts);
            BuildDeviceList(parts);
            BuildSessionPanel(parts);
            ConfigureStatus();

            parts.Content.Controls.AddRange(new Control[]
            {
                parts.Header, parts.ConnectionHero, parts.OwnCard, parts.DeviceCard, parts.SessionCard, status
            });
            Controls.Add(parts.Content);
            Controls.Add(parts.Rail);
            BindResponsiveLayout(parts);
        }

        private void BuildNavigation(LayoutParts parts)
        {
            var rail = parts.Rail = new Panel { Width = 200, BackColor = Color.White };
            rail.Paint += (sender, args) =>
            {
                using (var pen = new Pen(Border))
                    args.Graphics.DrawLine(pen, rail.Width - 1, 0, rail.Width - 1, rail.Height);
            };
            At(rail, new IconTile("link", Blue, Color.White), 20, 23, 42, 42);
            At(rail, Caption("OrbiReach", 13, Ink, true), 70, 21, 120, 27);
            At(rail, Caption("远 程 联 接", 9, Muted), 71, 47, 112, 20);
            At(rail, Caption("工作空间", 9, Muted, true), 24, 110, 160, 22);

            AddNavigation(rail, "远程协助", "monitor", "navAssistance", 143, true, null);
            AddNavigation(rail, "我的设备", "monitor", "navMyDevices", 194, false, OpenManagedDevices);
            AddNavigation(rail, "设置", "settings", "navUserSettings", 245, false, ShowSettings);
            AddNavigation(rail, "使用帮助", "help", null, 296, false, ShowHelp);

            parts.LocalCard = new RoundedCard
            {
                Surface = Color.FromArgb(248, 249, 253), Outline = Border, Radius = 12
            };
            At(rail, parts.LocalCard, 12, 580, 176, 80);
            At(parts.LocalCard, new IconTile("shield", Design.GreenSoft, Design.Green), 12, 15, 35, 35);
            At(parts.LocalCard, Caption("连接需确认", 9.5f, Ink, true), 55, 13, 112, 22);
            At(parts.LocalCard, Caption("你可随时断开", 8.5f, Muted), 55, 35, 112, 20);
            parts.BrandBottom = Caption("Windows · 开发体验版", 8.5f, Muted);
            parts.BrandBottom.TextAlign = ContentAlignment.MiddleCenter;
            At(rail, parts.BrandBottom, 10, 675, 180, 27);
            rail.Resize += (sender, args) => { if (layoutReady) ArrangeNavigation(parts); };
        }

        private void AddNavigation(Panel rail, string text, string icon, string name,
            int top, bool selected, Action action)
        {
            var button = Nav(text, icon, selected);
            if (name != null) button.Name = name;
            At(rail, button, 12, top, 176, 44);
            if (action != null) button.Click += (sender, args) => action();
        }

        private void ShowHelp()
        {
            MessageBox.Show(this,
                "1. 将本机设备码发给对方。\n2. 输入对方的九位设备码，点击连接。\n"
                + "3. 对方确认同意并选择共享画面后开始。\n\n当前为本机局域体验版，暂只支持屏幕观看，尚未支持跨设备键鼠控制。",
                "使用帮助");
        }

        private void BuildHeader(LayoutParts parts)
        {
            var header = parts.Header = new Panel { BackColor = Pale };
            At(header, Caption("远程协助", 24, Ink, true), 0, 0, 310, 43);
            At(header, Caption("只需设备码，对方确认即可连接。", 10.5f, Muted), 1, 48, 510, 25);
            online.Text = "正在初始化";
            online.ForeColor = Muted;
            online.Chip = Color.FromArgb(232, 236, 244);
            online.Dot = Muted;
            At(header, online, 0, 12, 181, 34);
        }

        private void BuildConnectionHero(LayoutParts parts)
        {
            var hero = parts.ConnectionHero = new HeroCard();
            parts.HeroHeading = Caption("连接对方设备", 19, Color.White, true);
            At(hero, parts.HeroHeading, 24, 22, 300, 37);
            At(hero, Caption("输入对方提供的 9 位设备码", 10, Color.FromArgb(195, 207, 247)), 25, 64, 335, 24);
            At(hero, Caption("对方设备码", 9.5f, Color.FromArgb(218, 226, 255), true), 25, 99, 230, 20);
            parts.InputShell = new RoundedCard
            {
                Surface = Color.White, Outline = Color.FromArgb(217, 224, 251), Radius = 9
            };
            At(hero, parts.InputShell, 25, 124, 340, 45);
            ConfigureTargetInput(parts.InputShell);

            StyleButton(connect, "连接", true);
            var primary = (SoftButton)connect;
            primary.FillColor = Color.FromArgb(239, 241, 255);
            primary.TextColor = Color.FromArgb(52, 61, 166);
            primary.Primary = false;
            primary.IconName = "arrow";
            primary.BorderVisible = false;
            At(hero, connect, 25, 182, 152, 42);
            connect.Enabled = false;
            connect.Click += async (sender, args) => await Request();
            At(hero, Caption("对方同意后观看", 9, Color.FromArgb(195, 209, 255), true), 191, 182, 152, 42);
        }

        private void ConfigureTargetInput(RoundedCard inputShell)
        {
            target.BorderStyle = BorderStyle.None;
            target.BackColor = Color.White;
            target.ForeColor = Ink;
            target.Font = new Font("Consolas", 12);
            At(inputShell, target, 13, 13, 300, 23);
            target.AccessibleName = "对方设备码";
            target.MaxLength = 16;
            target.TextChanged += (sender, args) => ReadyUi();
            target.KeyDown += async (sender, args) =>
            {
                if (args.KeyCode != Keys.Enter || !connect.Enabled) return;
                args.SuppressKeyPress = true;
                await Request();
            };
        }

        private void BuildOwnDeviceCard(LayoutParts parts)
        {
            var card = parts.OwnCard = Card();
            At(card, new IconTile("monitor", Design.AccentSoft, Blue), 22, 23, 42, 42);
            At(card, Caption("本机设备", 14.5f, Ink, true), 75, 21, 230, 28);
            LabelAt(card, myName, "正在登记设备…", 75, 49, 230, 25, 9.5f, Muted);
            At(card, Caption("我的设备码", 10, Muted, true), 22, 91, 200, 25);
            parts.DeviceCodeCard = new RoundedCard
            {
                Surface = Color.FromArgb(246, 247, 251), Outline = Border, Radius = 9
            };
            At(card, parts.DeviceCodeCard, 22, 119, 300, 50);
            LabelAt(parts.DeviceCodeCard, myId, "—", 12, 8, 275, 34, 11, Ink, true);
            myId.AutoEllipsis = true;
            FormClosed += (sender, args) =>
            {
                if (parts.DeviceCodeFont != null) parts.DeviceCodeFont.Dispose();
            };

            StyleButton(copyId, "复制设备码");
            ((SoftButton)copyId).IconName = "copy";
            At(card, copyId, 22, 181, 136, 41);
            copyId.Enabled = false;
            copyId.Click += (sender, args) => CopyLocalDeviceCode();

            StyleButton(groupButton, "我的设备");
            At(card, groupButton, 170, 181, 124, 41);
            groupButton.Click += (sender, args) => OpenManagedDevices();
            groupButton.Visible = false;
            LabelAt(card, hubNote, "", 270, 181, 105, 41, 8.5f, Muted);
            At(card, Caption("发给对方即可", 10, Muted), 170, 181, 190, 41);
            hubNote.Visible = false;
        }

        private void CopyLocalDeviceCode()
        {
            if (api == null || api.Identity == null || !FriendlyDeviceCode.Valid(api.Identity.device.code)) return;
            try
            {
                Clipboard.SetText(FriendlyDeviceCode.Format(api.Identity.device.code));
                SetStatus("已复制设备码，发给对方即可");
            }
            catch (System.Runtime.InteropServices.ExternalException error)
            {
                diagnostics.Report("clipboard", "copy_failed", error);
                SetStatus("复制设备码失败，请重试");
            }
        }

        private void BuildDeviceList(LayoutParts parts)
        {
            var card = parts.DeviceCard = Card();
            At(card, Caption("我的设备", 16, Ink, true), 24, 18, 210, 34);
            LabelAt(card, count, "0 台设备在线", 25, 53, 240, 26, 9.5f, Muted);
            parts.SearchShell = new RoundedCard { Surface = Color.FromArgb(247, 249, 252), Outline = Border, Radius = 9 };
            At(card, parts.SearchShell, 0, 28, 204, 40);
            ConfigureSearch(parts.SearchShell);

            devices.ShowItemToolTips = true;
            devices.Columns.Add("设备名称", 220);
            devices.Columns.Add("状态", 102);
            devices.Columns.Add("能力", 160);
            At(card, devices, 23, 88, 430, 155);
            devices.SelectedIndexChanged += (sender, args) => SelectDeviceCode();
            devices.DoubleClick += async (sender, args) =>
            {
                if (connect.Enabled && devices.SelectedItems.Count == 1) await Request();
            };
            LabelAt(card, deviceEmpty, "", 35, 157, 400, 54, 10, Muted);
            deviceEmpty.TextAlign = ContentAlignment.MiddleCenter;
            deviceEmpty.Visible = false;

            StyleButton(second, "打开体验设备");
            ((SoftButton)second).IconName = "plus";
            At(card, second, 24, 242, 182, 40);
            second.Click += (sender, args) => OpenPreviewDevice();
            parts.DeviceFooter = Caption("本地体验设备", 9, Muted);
            parts.DeviceFooter.TextAlign = ContentAlignment.MiddleRight;
            At(card, parts.DeviceFooter, 215, 244, 225, 40);
        }

        private void ConfigureSearch(RoundedCard shell)
        {
            At(shell, new IconTile("search", Color.FromArgb(247, 249, 252), Muted), 8, 8, 24, 24);
            searchBox.BorderStyle = BorderStyle.None;
            searchBox.Font = Design.Font(10);
            searchBox.BackColor = Color.FromArgb(247, 249, 252);
            searchBox.ForeColor = Ink;
            searchBox.AccessibleName = "搜索设备";
            At(shell, searchBox, 37, 12, 153, 22);

            var placeholder = Caption("搜索设备", 9.5f, Muted);
            At(shell, placeholder, 38, 9, 145, 24);
            placeholder.Click += (sender, args) => searchBox.Focus();
            searchBox.GotFocus += (sender, args) => placeholder.Hide();
            searchBox.LostFocus += (sender, args) => placeholder.Visible = String.IsNullOrEmpty(searchBox.Text);
            searchBox.TextChanged += (sender, args) =>
            {
                placeholder.Visible = String.IsNullOrEmpty(searchBox.Text) && !searchBox.Focused;
                RefreshDeviceList();
            };
        }

        private void SelectDeviceCode()
        {
            if (devices.SelectedItems.Count != 1 || api == null || api.Identity == null) return;
            var device = devices.SelectedItems[0].Tag as Device;
            if (device != null && device.id != api.Identity.device.id)
                target.Text = FriendlyDeviceCode.Format(device.code);
        }

        private void OpenPreviewDevice()
        {
            if (api == null || String.IsNullOrEmpty(groupKey)) return;
            var preview = new MainForm(api.BaseUri.AbsoluteUri, groupKey, "本机测试端-" + DateTime.Now.ToString("HHmmss"));
            preview.Show(this);
        }

        private void BuildSessionPanel(LayoutParts parts)
        {
            var pane = parts.SessionCard = Card();
            At(pane, Caption("连接状态", 15, Ink, true), 23, 18, 230, 34);
            parts.SecurityIcon = new IconTile("shield", Design.GreenSoft, Design.Green);
            At(pane, parts.SecurityIcon, 255, 20, 42, 42);
            LabelAt(pane, sessionState, "等待连接", 24, 77, 280, 35, 17, Blue, true);
            LabelAt(pane, sessionNote, "输入对方设备码或选择在线设备。", 25, 116, 280, 55, 10, Muted);
            BuildInvitation(pane);

            StyleButton(end, "结束会话");
            var stop = (SoftButton)end;
            stop.IconName = "stop";
            stop.TextColor = Design.Danger;
            stop.BorderColor = Color.FromArgb(246, 215, 222);
            At(pane, end, 23, 285, 142, 40);
            end.Enabled = false;
            end.Click += async (sender, args) => await End("会话已结束");
            At(pane, steps, 23, 167, 270, 57);
            secureHint = Caption("对方同意后才能开始观看", 8.5f, Muted);
            At(pane, secureHint, 23, 330, 260, 26);
        }

        private void BuildInvitation(RoundedCard pane)
        {
            invitation = new RoundedCard { Surface = Design.AccentSoft, Outline = Color.FromArgb(216, 222, 255), Radius = 11 };
            At(pane, invitation, 23, 177, 285, 92);
            invitation.Visible = false;
            LabelAt(invitation, incomingTitle, "收到共享邀请", 12, 7, 260, 30, 10, Ink, true);
            StyleButton(accept, "允许观看", true);
            At(invitation, accept, 12, 45, 115, 34);
            accept.Click += async (sender, args) => await Accept();
            StyleButton(decline, "拒绝");
            At(invitation, decline, 137, 45, 90, 34);
            decline.Click += async (sender, args) => await DeclinePreview();
        }

        private void ConfigureStatus()
        {
            status.Text = "准备本机服务…";
            status.Font = Design.Font(9);
            status.ForeColor = Muted;
            status.BackColor = Color.Transparent;
            status.AutoSize = false;
        }

        private void BindResponsiveLayout(LayoutParts parts)
        {
            Resize += (sender, args) => ArrangeLayout(parts);
            parts.Content.Resize += (sender, args) => ArrangeLayout(parts);
            Shown += (sender, args) =>
            {
                layoutReady = true;
                ArrangeLayout(parts);
            };
            DpiChanged += (sender, args) =>
            {
                if (IsHandleCreated) BeginInvoke(new Action(() => ArrangeLayout(parts)));
            };
        }

        private void ArrangeLayout(LayoutParts parts)
        {
            if (!layoutReady || parts.Arranging) return;
            parts.Arranging = true;
            try
            {
                Func<int, int> scale = value => Design.Px(this, value);
                int sideWidth = scale(200);
                parts.Rail.SetBounds(0, 0, sideWidth, ClientSize.Height);
                parts.Content.SetBounds(sideWidth, 0, Math.Max(0, ClientSize.Width - sideWidth), ClientSize.Height);
                int width = parts.Content.ClientSize.Width;
                int height = parts.Content.ClientSize.Height;
                if (width < scale(500) || height < scale(400)) return;

                ArrangeNavigation(parts);
                int margin = scale(24);
                int gap = scale(14);
                int available = width - margin * 2;
                ArrangeTopCards(parts, scale, margin, gap, available);
                ArrangeBottomCards(parts, scale, margin, gap, available, height);
                status.SetBounds(margin, height - scale(34), available, scale(25));
            }
            finally
            {
                parts.Arranging = false;
            }
        }

        private void ArrangeNavigation(LayoutParts parts)
        {
            parts.LocalCard.Top = Math.Max(Design.Px(this, 305), parts.Rail.Height - Design.Px(this, 119));
            parts.BrandBottom.Top = parts.Rail.Height - Design.Px(this, 32);
        }

        private void ArrangeTopCards(LayoutParts parts, Func<int, int> scale, int margin, int gap, int available)
        {
            int targetWidth = (int)((available - gap) * .58);
            int ownWidth = available - gap - targetWidth;
            parts.Header.SetBounds(margin, scale(19), available, scale(86));
            online.Left = Math.Max(scale(340), parts.Header.Width - online.Width - scale(4));

            parts.OwnCard.SetBounds(margin, scale(108), ownWidth, scale(244));
            parts.ConnectionHero.SetBounds(parts.OwnCard.Right + gap, scale(108), targetWidth, scale(244));
            int inputInset = parts.ConnectionHero.Width > scale(470) ? scale(197) : scale(48);
            parts.InputShell.Width = Math.Max(scale(205), Math.Min(scale(340), parts.ConnectionHero.Width - inputInset));
            target.Width = parts.InputShell.Width - scale(28);
            parts.HeroHeading.Width = Math.Max(scale(190), parts.ConnectionHero.Width - scale(160));

            parts.DeviceCodeCard.Width = Math.Max(scale(200), parts.OwnCard.Width - scale(44));
            myId.Width = parts.DeviceCodeCard.Width - scale(25);
            RefreshDeviceCodeFont(parts, scale);
            myName.Width = Math.Max(scale(150), parts.OwnCard.Width - scale(93));
            hubNote.Visible = false;
        }

        private void RefreshDeviceCodeFont(LayoutParts parts, Func<int, int> scale)
        {
            // 按监视器 DPI 和卡片宽度重建像素字体，避免跨屏缩放出现模糊。
            bool compact = parts.DeviceCodeCard.Width < scale(330);
            if (parts.DeviceCodeFont != null && parts.DeviceCodeDpi == DeviceDpi
                && parts.DeviceCodeCompact == compact) return;

            var previous = parts.DeviceCodeFont;
            parts.DeviceCodeDpi = DeviceDpi;
            parts.DeviceCodeCompact = compact;
            parts.DeviceCodeFont = Design.PixelFont(this, compact ? 17f : 22f, true, "Consolas");
            myId.Font = parts.DeviceCodeFont;
            if (previous != null) previous.Dispose();
        }

        private void ArrangeBottomCards(LayoutParts parts, Func<int, int> scale, int margin,
            int gap, int available, int contentHeight)
        {
            int bottomY = scale(366);
            int bottomHeight = Math.Max(scale(270), contentHeight - bottomY - scale(42));
            int deviceWidth = (int)((available - gap) * .64);
            int sessionWidth = available - gap - deviceWidth;
            parts.DeviceCard.SetBounds(margin, bottomY, deviceWidth, bottomHeight);
            parts.SessionCard.SetBounds(parts.DeviceCard.Right + gap, bottomY, sessionWidth, bottomHeight);

            ArrangeDeviceList(parts, scale);
            ArrangeSessionPanel(parts, scale);
        }

        private void ArrangeDeviceList(LayoutParts parts, Func<int, int> scale)
        {
            var card = parts.DeviceCard;
            parts.SearchShell.Left = Math.Max(scale(245), card.Width - scale(226));
            devices.SetBounds(scale(23), scale(88), Math.Max(scale(120), card.Width - scale(46)),
                Math.Max(scale(70), card.Height - scale(148)));
            devices.Columns[0].Width = Math.Max(scale(150), (int)((devices.Width - scale(5)) * .51));
            devices.Columns[1].Width = scale(94);
            devices.Columns[2].Width = Math.Max(scale(100), devices.Width - devices.Columns[0].Width - scale(98));
            deviceEmpty.Width = Math.Max(scale(100), card.Width - scale(70));
            second.Top = card.Height - scale(49);
            parts.DeviceFooter.SetBounds(scale(218), card.Height - scale(49),
                Math.Max(0, card.Width - scale(242)), scale(40));
        }

        private void ArrangeSessionPanel(LayoutParts parts, Func<int, int> scale)
        {
            var pane = parts.SessionCard;
            parts.SecurityIcon.Left = pane.Width - scale(66);
            sessionState.Width = pane.Width - scale(48);
            sessionNote.Width = pane.Width - scale(48);
            invitation.Width = pane.Width - scale(46);
            incomingTitle.Width = invitation.Width - scale(24);
            end.Top = pane.Height - scale(78);
            secureHint.Top = pane.Height - scale(37);
            steps.Width = pane.Width - scale(46);
            steps.Top = Math.Min(scale(171), end.Top - scale(59));
        }
        private Form CreateGroupDialog(out TextBox address, out TextBox input)
        {
            var dialog = new Form
            {
                Text = "设备组连接与授权", Size = new Size(560, 450),
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, Font = Font, BackColor = Color.White
            };
            dialog.SuspendLayout();
            dialog.AutoScaleDimensions = new SizeF(96F, 96F);
            dialog.AutoScaleMode = AutoScaleMode.Dpi;
            BuildCurrentGroupControls(dialog);
            BuildJoinGroupControls(dialog, out address, out input);
            dialog.ResumeLayout(true);
            return dialog;
        }

        private void BuildCurrentGroupControls(Form dialog)
        {
            At(dialog, Caption("本次设备组地址", 11, Ink, true), 24, 18, 480, 28);
            var current = new TextBox
            {
                ReadOnly = true, Text = api != null ? api.BaseUri.AbsoluteUri : "未连接",
                Font = new Font("Consolas", 10)
            };
            At(dialog, current, 24, 48, 510, 30);
            At(dialog, Caption("临时组密钥（仅向你信任的设备提供）", 10, Muted), 24, 83, 490, 28);
            var currentKey = new TextBox { ReadOnly = true, Text = groupKey ?? "", UseSystemPasswordChar = true };
            At(dialog, currentKey, 24, 111, 335, 30);
            var reveal = StyleButton(new SoftButton(), "显示");
            At(dialog, reveal, 366, 108, 78, 34);
            reveal.Click += (sender, args) =>
            {
                currentKey.UseSystemPasswordChar = !currentKey.UseSystemPasswordChar;
                reveal.Text = currentKey.UseSystemPasswordChar ? "显示" : "隐藏";
            };
            var copy = StyleButton(new SoftButton(), "复制");
            At(dialog, copy, 454, 108, 78, 34);
            copy.Click += (sender, args) =>
            {
                if (String.IsNullOrEmpty(groupKey)) return;
                try { Clipboard.SetText(groupKey); }
                catch (System.Runtime.InteropServices.ExternalException error)
                {
                    diagnostics.Report("clipboard", "group_copy_failed", error);
                    SetStatus("复制组密钥失败，请重试");
                }
            };
        }

        private void BuildJoinGroupControls(Form dialog, out TextBox address, out TextBox input)
        {
            At(dialog, Caption("加入其他设备组", 15, Ink, true), 24, 165, 490, 34);
            At(dialog, Caption("地址：本机 HTTP 或可信 HTTPS", 10, Muted), 24, 205, 490, 22);
            address = new TextBox { Text = api != null ? api.BaseUri.AbsoluteUri : "https://", Font = new Font("Consolas", 10) };
            At(dialog, address, 24, 230, 510, 30);
            At(dialog, Caption("登记密钥", 10, Muted), 24, 265, 490, 24);
            input = new TextBox { UseSystemPasswordChar = true };
            At(dialog, input, 24, 292, 510, 30);

            var secureConfig = StyleButton(new SoftButton(), trustedService == null ? "可信服务配置" : "已配置可信服务");
            secureConfig.Name = "groupServiceTrust";
            At(dialog, secureConfig, 24, 338, 176, 42);
            secureConfig.Click += (sender, args) =>
            {
                using (var trust = new ServiceTrustDialog(trustedService))
                {
                    if (trust.ShowDialog(dialog) != DialogResult.OK || trust.SelectedProfile == null) return;
                    trustedService = trust.SelectedProfile;
                    secureConfig.Text = "已配置可信服务";
                }
            };
            var join = StyleButton(new SoftButton(), "加入临时设备组", true);
            At(dialog, join, 362, 338, 172, 42);
            join.DialogResult = DialogResult.OK;
            dialog.AcceptButton = join;
        }

    }
}
