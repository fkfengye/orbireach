package org.orbireach.mobile;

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
    private static final int BLUE = 0xff4654ce, INK = 0xff18213c, MUTED = 0xff626e89;
    private final Activity owner;
    private final TextView code, status;
    private final LinearLayout peers;
    private final Button connect, disconnect, prepare, importProfile;
    private AlertDialog pairing;

    MainScreen(Activity owner, Runnable start, Runnable end, Runnable exportRequest,
               Runnable chooseProfile, Runnable deviceCheck) {
        this.owner = owner;
        ScrollView scroll = new ScrollView(owner);
        LinearLayout page = new LinearLayout(owner);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setPadding(dp(24), dp(30), dp(24), dp(24));
        page.setBackgroundColor(0xfff4f6fb);
        scroll.addView(page);
        owner.setContentView(scroll);
        page.addView(text("OrbiReach", 28, INK));
        page.addView(text("我的设备", 19, INK));
        page.addView(text("本机设备码", 14, MUTED));
        code = text("— — —", 34, BLUE);
        status = text("尚未连接", 15, MUTED);
        page.addView(code);
        page.addView(status);
        connect = button(page, "连接我的电脑", start);
        disconnect = button(page, "断开", end);
        prepare = button(page, "首次添加 · 获取设备申请", exportRequest);
        importProfile = button(page, "导入电脑连接配置", chooseProfile);
        page.addView(text("在线设备", 19, INK));
        peers = new LinearLayout(owner);
        peers.setOrientation(LinearLayout.VERTICAL);
        page.addView(peers);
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
        new AlertDialog.Builder(owner).setTitle("设备适配检测").setMessage(note).setPositiveButton("关闭", null).show();
    }

    void clear(String note) {
        if (pairing != null) pairing.dismiss();
        pairing = null;
        status.setText(note);
        code.setText("— — —");
        peers.removeAllViews();
    }

    private int dp(int size) {
        return (int) (owner.getResources().getDisplayMetrics().density * size + 0.5f);
    }

    private TextView text(String value, int size, int color) {
        TextView view = new TextView(owner);
        view.setText(value);
        view.setTextSize(size);
        view.setTextColor(color);
        view.setPadding(0, dp(10), 0, dp(8));
        return view;
    }

    private Button button(LinearLayout parent, String label, Runnable action) {
        Button button = new Button(owner);
        button.setText(label);
        button.setTextColor(INK);
        button.setOnClickListener(ignored -> action.run());
        parent.addView(button);
        return button;
    }

    private static String format(String value) {
        return value.substring(0, 3) + " " + value.substring(3, 6) + " " + value.substring(6);
    }
}
