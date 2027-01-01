package org.orbireach.mobile;

import static org.orbireach.mobile.MobileVisualPalette.*;

import android.app.Activity;
import android.app.AlertDialog;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import java.util.function.BooleanSupplier;
import java.util.function.Consumer;
import java.util.function.Predicate;

/** 原生界面只展示已校验目录，不负责连接、身份或授权。 */
final class MainScreen {
    private final MobileVisualTheme theme;
    private final Activity owner;
    private final TextView code, status;
    private final LinearLayout peers;
    private final Button connect, disconnect, prepare, importProfile;
    private AlertDialog pairing;

    MainScreen(Activity owner, Runnable start, Runnable end, Runnable exportRequest,
               Runnable chooseProfile, Runnable deviceCheck) {
        this.owner = owner;
        theme = new MobileVisualTheme(owner);
        ScrollView scroll = new ScrollView(owner);
        LinearLayout page = new LinearLayout(owner);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setPadding(dp(16), dp(24), dp(16), dp(24));
        page.setBackgroundColor(PAGE);
        scroll.addView(page);
        owner.setContentView(scroll);
        page.addView(theme.text("OrbiReach · 寰达", 26, INK, true));
        page.addView(theme.text("我的设备", 19, INK, true));
        LinearLayout local = theme.card(page);
        local.addView(text("本机设备码", 14, MUTED));
        code = theme.text("— — —", 32, BLUE, true);
        status = text("尚未连接", 15, MUTED);
        local.addView(code);
        local.addView(status);
        connect = theme.button(local, "连接我的电脑", start, MobileVisualTheme.Role.PRIMARY);
        disconnect = theme.button(local, "断开", end, MobileVisualTheme.Role.END);

        LinearLayout setup = theme.card(page);
        setup.addView(theme.text("添加电脑", 16, INK, true));
        prepare = button(setup, "首次添加 · 获取设备申请", exportRequest);
        importProfile = button(setup, "导入电脑连接配置", chooseProfile);

        page.addView(theme.text("在线设备", 19, INK, true));
        peers = theme.card(page);
        showDisconnectedPeers();
        page.addView(text("此开发版仅连接和添加设备，暂不发送或观看屏幕。", 13, MUTED));
        button(page, "设备检测", deviceCheck);
    }

    void updateButtons(boolean configured, boolean connected, boolean enrollmentBusy) {
        boolean idle = !connected && !enrollmentBusy;
        connect.setEnabled(idle && configured);
        disconnect.setEnabled(connected);
        prepare.setText(configured ? "重新导出本机设备申请" : "首次添加 · 获取设备申请");
        prepare.setEnabled(idle);
        importProfile.setEnabled(idle);
    }

    void status(String message) { status.setText(message); }

    void showDirectory(DirectorySnapshot snapshot, Consumer<DirectorySnapshot.Peer> select,
                       Predicate<DirectorySnapshot.Proposal> canReview,
                       Consumer<DirectorySnapshot.Proposal> review) {
        code.setText(format(snapshot.code));
        status.setText(snapshot.rejected ? "请求已失效或未通过" : "已连接电脑服务");
        peers.removeAllViews();
        for (DirectorySnapshot.Peer peer : snapshot.peers) {
            String label = format(peer.code) + (peer.paired ? "  已添加" : "  添加设备");
            button(peers, label, () -> select.accept(peer));
        }
        for (DirectorySnapshot.Proposal proposal : snapshot.proposals) {
            if (canReview.test(proposal)) button(peers, "待确认的添加请求", () -> review.accept(proposal));
        }
        if (snapshot.peers.isEmpty()) peers.addView(text("暂无其他在线设备", 14, MUTED));
    }

    void showPairing(String comparison, BooleanSupplier canReview, Consumer<Boolean> decide) {
        CheckBox checked = new CheckBox(owner);
        checked.setText("我已与对方核对配对码一致");
        LinearLayout box = new LinearLayout(owner);
        box.setPadding(dp(22), dp(8), dp(22), dp(8));
        box.setOrientation(LinearLayout.VERTICAL);
        box.addView(text(comparison, 26, BLUE));
        box.addView(checked);
        pairing = new AlertDialog.Builder(owner).setTitle("确认添加设备").setView(box)
                .setNegativeButton("拒绝", (d, w) -> decide.accept(false))
                .setPositiveButton("确认添加", (d, w) -> {
                    if (checked.isChecked()) decide.accept(true);
                }).show();
        Button confirm = pairing.getButton(AlertDialog.BUTTON_POSITIVE);
        confirm.setEnabled(false);
        checked.setOnCheckedChangeListener((v, on) -> confirm.setEnabled(on && canReview.getAsBoolean()));
    }

    void showDeviceCheck(String note) {
        TextView report = theme.text(note, 13, INK, false);
        report.setPadding(dp(16), dp(8), dp(16), dp(8));
        report.setTextIsSelectable(true);
        ScrollView scroll = new ScrollView(owner);
        scroll.addView(report);
        new AlertDialog.Builder(owner).setTitle("设备检测").setView(scroll)
                .setNeutralButton("复制全部", (dialog, which) -> copyReport(note))
                .setPositiveButton("关闭", null).show();
    }

    private void copyReport(String note) {
        android.content.ClipboardManager clipboard = (android.content.ClipboardManager)
                owner.getSystemService(android.content.Context.CLIPBOARD_SERVICE);
        if (clipboard == null) return;
        clipboard.setPrimaryClip(android.content.ClipData.newPlainText("OrbiReach 检测信息", note));
        android.widget.Toast.makeText(owner, "已复制检测信息", android.widget.Toast.LENGTH_SHORT).show();
    }

    void clear(String note) {
        if (pairing != null) pairing.dismiss();
        pairing = null;
        status.setText(note);
        code.setText("— — —");
        showDisconnectedPeers();
    }

    private void showDisconnectedPeers() {
        peers.removeAllViews();
        peers.addView(text("连接后显示可用设备", 14, MUTED));
    }

    private int dp(int size) { return theme.dp(size); }

    private TextView text(String value, int size, int color) {
        return theme.text(value, size, color, false);
    }

    private Button button(LinearLayout parent, String label, Runnable action) {
        return theme.button(parent, label, action, MobileVisualTheme.Role.SECONDARY);
    }

    private static String format(String value) {
        return value.substring(0, 3) + " " + value.substring(3, 6) + " " + value.substring(6);
    }
}
