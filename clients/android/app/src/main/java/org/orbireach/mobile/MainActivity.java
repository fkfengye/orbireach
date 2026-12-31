package org.orbireach.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.os.Bundle;
import android.util.Log;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import java.security.KeyPair;
import java.security.Provider;
import java.time.Instant;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import org.orbireach.mobile.core.DirectoryCommand;
import org.orbireach.mobile.core.PairingCode;
import org.orbireach.mobile.core.PrivateDirectoryClient;
import org.orbireach.mobile.core.SharedCore;

/** 仅在前台连接和配对。手机不申请接收观看请求，也不采集画面。 */
public final class MainActivity extends Activity implements DirectorySession.Listener {
    private static final int BLUE = 0xff4654ce, INK = 0xff18213c, MUTED = 0xff626e89;
    private final AndroidIdentity identity = new AndroidIdentity();
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private DirectorySession session;
    private DirectorySnapshot directory;
    private EnrollmentFlow enrollment;
    private TextView code, status;
    private LinearLayout peers;
    private Button connect, disconnect, prepare, importProfile;
    private AlertDialog pairing;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        if (!prepareSharedCore()) return;
        enrollment = new EnrollmentFlow(this, identity, worker, this::showEnrollmentStatus);
        ScrollView scroll = new ScrollView(this);
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setPadding(dp(24), dp(30), dp(24), dp(24));
        page.setBackgroundColor(0xfff4f6fb);
        scroll.addView(page);
        setContentView(scroll);
        page.addView(text("OrbiReach", 28, INK));
        page.addView(text("我的设备", 19, INK));
        page.addView(text("本机设备码", 14, MUTED));
        code = text("— — —", 34, BLUE);
        status = text("尚未连接", 15, MUTED);
        page.addView(code);
        page.addView(status);
        connect = button(page, "连接我的电脑", this::startConnection);
        disconnect = button(page, "断开", () -> stop("已断开"));
        prepare = button(page, "首次添加 · 获取设备申请", enrollment::exportRequest);
        importProfile = button(page, "导入电脑连接配置", enrollment::chooseProfile);
        page.addView(text("在线设备", 19, INK));
        peers = new LinearLayout(this);
        peers.setOrientation(LinearLayout.VERTICAL);
        page.addView(peers);
        page.addView(text("此开发版仅连接和添加设备，暂不发送或观看屏幕。", 13, MUTED));
        button(page, "设备检测", this::deviceCheck);
        updateButtons();
    }

    private boolean prepareSharedCore() {
        try {
            SharedCore.checkRuntime();
            return true;
        } catch (RuntimeException | LinkageError failure) {
            String reference = java.util.UUID.randomUUID().toString().substring(0, 8);
            Log.e("OrbiReach.Core", "stage=startup reason=shared_core_unavailable traceId="
                    + reference + " errorType=" + failure.getClass().getSimpleName());
            new AlertDialog.Builder(this).setTitle("OrbiReach")
                    .setMessage("客户端组件缺失或不兼容，请重新安装完整应用。诊断编号 " + reference + "。")
                    .setPositiveButton("关闭", (dialog, which) -> finish())
                    .setCancelable(false).show();
            return false;
        }
    }

    private void deviceCheck() {
        String tls;
        try {
            tls = AndroidTlsProvider.select() == null ? "系统提供支持" : "应用兼容层提供支持";
        } catch (Exception | LinkageError unavailable) {
            tls = "待适配";
        }
        String note = "Android API  " + android.os.Build.VERSION.SDK_INT
                + "\nABI  " + android.text.TextUtils.join(", ", android.os.Build.SUPPORTED_ABIS)
                + "\nTLS 1.3  " + tls + "\n本机检测结果不代表已连接电脑。";
        new AlertDialog.Builder(this).setTitle("设备适配检测").setMessage(note).setPositiveButton("关闭", null).show();
    }

    private int dp(int size) {
        return (int) (getResources().getDisplayMetrics().density * size + 0.5f);
    }

    private TextView text(String value, int size, int color) {
        TextView view = new TextView(this);
        view.setText(value);
        view.setTextSize(size);
        view.setTextColor(color);
        view.setPadding(0, dp(10), 0, dp(8));
        return view;
    }

    private Button button(LinearLayout parent, String label, Runnable action) {
        Button button = new Button(this);
        button.setText(label);
        button.setTextColor(INK);
        button.setOnClickListener(view -> action.run());
        parent.addView(button);
        return button;
    }

    private void showEnrollmentStatus(String message) {
        status.setText(message);
        updateButtons();
    }

    private void updateButtons() {
        boolean configured = enrollment.stored() != null;
        boolean idle = session == null && !enrollment.busy();
        connect.setEnabled(idle && configured);
        disconnect.setEnabled(session != null);
        prepare.setText(configured ? "重新导出本机设备申请" : "首次添加 · 获取设备申请");
        prepare.setEnabled(idle);
        importProfile.setEnabled(idle);
    }

    private static String format(String value) {
        return value.substring(0, 3) + " " + value.substring(3, 6) + " " + value.substring(6);
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (enrollment != null) enrollment.receive(request, result, data);
    }

    private void startConnection() {
        String raw = enrollment.stored();
        if (raw == null || session != null || enrollment.busy()) return;
        status.setText("正在连接…");
        DirectorySession current = new DirectorySession(this::runOnUiThread, this,
                event -> Log.i("OrbiReach.Directory", event));
        session = current;
        updateButtons();
        worker.execute(() -> current.run(attempt -> {
            attempt.stage(DirectorySession.Stage.IDENTITY);
            KeyPair key = identity.read();
            if (key == null) throw new java.security.GeneralSecurityException("Missing device key");
            attempt.stage(DirectorySession.Stage.PROFILE);
            MobileProfile profile = MobileProfile.parse(raw, key);
            attempt.stage(DirectorySession.Stage.PROVIDER);
            Provider provider = AndroidTlsProvider.select();
            attempt.stage(DirectorySession.Stage.CONNECT);
            return PrivateDirectoryClient.connect(profile.transport, key, provider, attempt::track);
        }));
    }

    @Override public void onDirectory(DirectorySnapshot snapshot) {
        directory = snapshot;
        code.setText(format(snapshot.code));
        status.setText(snapshot.rejected ? "请求已失效或未通过" : "已连接电脑服务");
        peers.removeAllViews();
        for (DirectorySnapshot.Peer peer : snapshot.peers) {
            String label = format(peer.code) + (peer.paired ? "  已添加" : "  添加设备");
            button(peers, label, () -> {
                if (peer.paired) status.setText("已添加，当前版本仅支持配对");
                else queue(DirectoryCommand.begin(peer.id, peer.fingerprint));
            });
        }
        for (DirectorySnapshot.Proposal proposal : snapshot.proposals) {
            if (canReview(proposal)) button(peers, "待确认的添加请求", () -> review(proposal));
        }
        if (snapshot.peers.isEmpty()) peers.addView(text("暂无其他在线设备", 14, MUTED));
    }

    private boolean canReview(DirectorySnapshot.Proposal proposal) {
        return directory != null && directory.canReview(proposal.id, proposal.fingerprint, Instant.now());
    }

    private void review(DirectorySnapshot.Proposal proposal) {
        if (!canReview(proposal)) {
            status.setText("添加请求已失效");
            return;
        }
        String comparison;
        try {
            comparison = PairingCode.compare(proposal.id, directory.fingerprint, proposal.fingerprint);
        } catch (Exception invalid) {
            stop("无法核对配对码，已断开");
            return;
        }
        CheckBox checked = new CheckBox(this);
        checked.setText("我已与对方核对配对码一致");
        LinearLayout box = new LinearLayout(this);
        box.setPadding(dp(22), dp(8), dp(22), dp(8));
        box.setOrientation(LinearLayout.VERTICAL);
        box.addView(text(comparison, 26, BLUE));
        box.addView(checked);
        pairing = new AlertDialog.Builder(this).setTitle("确认添加设备").setView(box)
                .setNegativeButton("拒绝", (d, w) -> decide(proposal, false))
                .setPositiveButton("确认添加", (d, w) -> {
                    if (checked.isChecked()) decide(proposal, true);
                }).show();
        Button confirm = pairing.getButton(AlertDialog.BUTTON_POSITIVE);
        confirm.setEnabled(false);
        checked.setOnCheckedChangeListener((v, on) -> confirm.setEnabled(on && canReview(proposal)));
    }

    private void decide(DirectorySnapshot.Proposal proposal, boolean approve) {
        if (canReview(proposal)) queue(DirectoryCommand.decide(proposal.id, proposal.fingerprint, approve));
        else status.setText("添加请求已失效");
    }

    private void queue(DirectoryCommand command) {
        if (session == null || !session.offer(command)) status.setText("暂不能操作，请稍后重试");
    }

    @Override public void onStopped(String message) {
        stop(message);
    }

    private void stop(String note) {
        if (session != null) session.stop();
        session = null;
        directory = null;
        if (pairing != null) pairing.dismiss();
        pairing = null;
        status.setText(note);
        code.setText("— — —");
        peers.removeAllViews();
        updateButtons();
    }

    @Override protected void onStop() {
        if (session != null) stop("已断开");
        if (enrollment != null) enrollment.onStop();
        super.onStop();
    }

    @Override protected void onDestroy() {
        worker.shutdownNow();
        super.onDestroy();
    }
}
