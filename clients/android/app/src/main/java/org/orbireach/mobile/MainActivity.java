package org.orbireach.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.os.Bundle;
import android.util.Log;
import java.time.Instant;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import org.orbireach.mobile.core.DirectoryCommand;
import org.orbireach.mobile.core.PairingCode;
import org.orbireach.mobile.core.SharedCore;

/** 前台协调器。当前版本只连接和配对，不观看、不发送屏幕。 */
public final class MainActivity extends Activity implements DirectorySession.Listener {
    private final AndroidIdentity identity = new AndroidIdentity();
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final MobileDiagnostics diagnostics = new MobileDiagnostics(event -> Log.i("OrbiReach.Main", event));
    private DirectorySession session;
    private DirectorySnapshot directory;
    private EnrollmentFlow enrollment;
    private MainScreen screen;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        if (!prepareSharedCore()) return;
        enrollment = new EnrollmentFlow(this, identity, worker, this::showEnrollmentStatus);
        screen = new MainScreen(this, this::startConnection, () -> stop("已断开"),
                enrollment::exportRequest, enrollment::chooseProfile, this::deviceCheck);
        updateButtons();
    }

    private boolean prepareSharedCore() {
        try {
            SharedCore.checkRuntime();
            return true;
        } catch (RuntimeException | LinkageError failure) {
            diagnostics.report("startup", "CORE", "shared_core_unavailable", System.nanoTime(), failure);
            new AlertDialog.Builder(this).setTitle("OrbiReach")
                    .setMessage("客户端组件缺失或不兼容，请重新安装完整应用。诊断编号 " + diagnostics.reference() + "。")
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
            diagnostics.report("device_check", "PROVIDER", "tls_unavailable", System.nanoTime(), unavailable);
            tls = "待适配";
        }
        String note = "Android API  " + android.os.Build.VERSION.SDK_INT
                + "\nABI  " + android.text.TextUtils.join(", ", android.os.Build.SUPPORTED_ABIS)
                + "\nTLS 1.3  " + tls + "\nWi-Fi IPv4  " + checkedWifiAddress()
                + "\n本机检测结果不代表已连接电脑。";
        screen.showDeviceCheck(note);
    }

    private String checkedWifiAddress() {
        try {
            String address = WifiAddressCheck.read();
            return address.isEmpty() ? "未检测到私有 IPv4" : address;
        } catch (java.net.SocketException | SecurityException unavailable) {
            diagnostics.report("device_check", "NETWORK", "wifi_address_unavailable", System.nanoTime(), unavailable);
            return "无法读取";
        }
    }

    private void showEnrollmentStatus(String message) {
        if (screen == null) return;
        screen.status(message);
        updateButtons();
    }

    private void updateButtons() {
        if (screen == null || enrollment == null) return;
        screen.updateButtons(enrollment.stored() != null, session != null, enrollment.busy());
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (enrollment != null) enrollment.receive(request, result, data);
    }

    private void startConnection() {
        String raw = enrollment.stored();
        if (raw == null || session != null || enrollment.busy()) return;
        screen.status("正在连接…");
        DirectorySession current = new DirectorySession(this::runOnUiThread, this,
                event -> Log.i("OrbiReach.Directory", event));
        session = current;
        updateButtons();
        AndroidDirectoryConnector connector = new AndroidDirectoryConnector(identity, raw);
        worker.execute(() -> current.run(connector));
    }

    @Override public void onDirectory(DirectorySnapshot snapshot) {
        directory = snapshot;
        screen.showDirectory(snapshot, this::selectPeer, this::canReview, this::review);
    }

    private void selectPeer(DirectorySnapshot.Peer peer) {
        if (peer.paired) screen.status("已添加，当前版本仅支持配对");
        else queue(DirectoryCommand.begin(peer.id, peer.fingerprint));
    }

    private boolean canReview(DirectorySnapshot.Proposal proposal) {
        return directory != null && directory.canReview(proposal.id, proposal.fingerprint, Instant.now());
    }

    private void review(DirectorySnapshot.Proposal proposal) {
        if (!canReview(proposal)) {
            screen.status("添加请求已失效");
            return;
        }
        String comparison;
        try {
            comparison = PairingCode.compare(proposal.id, directory.fingerprint, proposal.fingerprint);
        } catch (Exception invalid) {
            diagnostics.report("pairing", "REVIEW", "comparison_failed", System.nanoTime(), invalid);
            stop("无法核对配对码，已断开");
            return;
        }
        screen.showPairing(comparison, () -> canReview(proposal), approve -> decide(proposal, approve));
    }

    private void decide(DirectorySnapshot.Proposal proposal, boolean approve) {
        if (canReview(proposal)) queue(DirectoryCommand.decide(proposal.id, proposal.fingerprint, approve));
        else screen.status("添加请求已失效");
    }

    private void queue(DirectoryCommand command) {
        if (session == null || !session.offer(command)) screen.status("暂不能操作，请稍后重试");
    }

    @Override public void onStopped(String message) { stop(message); }

    private void stop(String note) {
        if (session != null) session.stop();
        session = null;
        directory = null;
        if (screen != null) screen.clear(note);
        updateButtons();
    }

    @Override protected void onStop() {
        if (session != null) stop("已断开");
        if (enrollment != null) enrollment.onStop();
        super.onStop();
    }

    @Override protected void onDestroy() {
        if (session != null) stop("已断开");
        worker.shutdownNow();
        super.onDestroy();
    }
}
