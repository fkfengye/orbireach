package org.orbireach.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Typeface;
import android.net.Uri;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.security.cert.CertificateExpiredException;
import java.security.cert.CertificateNotYetValidException;
import java.util.concurrent.Executor;
import java.util.function.Consumer;
import org.orbireach.mobile.core.DeviceCsr;

/** 系统文件选择与本地核对。只处理公开数据，登记期间不发起网络连接。 */
final class EnrollmentFlow {
    private static final int EXPORT = 1, IMPORT = 2;
    private static final String PROFILE = "publicProfile";
    private final Activity owner;
    private final AndroidIdentity identity;
    private final SharedPreferences preferences;
    private final Executor worker;
    private final Consumer<String> status;
    private DeviceCsr pending;
    private AlertDialog dialog;
    private final EnrollmentAttempt lifecycle = new EnrollmentAttempt();
    private final MobileDiagnostics diagnostics = new MobileDiagnostics(event -> android.util.Log.i("OrbiReach.Enrollment", event));

    EnrollmentFlow(Activity owner, AndroidIdentity identity, Executor worker, Consumer<String> status) {
        this.owner = owner;
        this.identity = identity;
        this.worker = worker;
        this.status = status;
        preferences = owner.getPreferences(Activity.MODE_PRIVATE);
    }

    String stored() {
        try {
            return preferences.getString(PROFILE, null);
        } catch (ClassCastException invalid) {
            report("storage", "invalid_profile", invalid);
            return null;
        }
    }

    boolean busy() { return lifecycle.busy(); }

    private void finish(String message) {
        lifecycle.finish();
        pending = null;
        status.accept(message);
    }

    private void post(int attempt, Runnable action) {
        owner.runOnUiThread(() -> {
            if (lifecycle.active(attempt) && !owner.isFinishing() && !owner.isDestroyed()) action.run();
        });
    }

    void exportRequest() {
        int attempt = lifecycle.begin();
        if (attempt < 0) return;
        status.accept("正在准备本机申请…");
        worker.execute(() -> {
            try {
                DeviceCsr request = DeviceCsr.prepare(identity.createExplicit());
                post(attempt, () -> {
                    pending = request;
                    Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT).setType("application/octet-stream");
                    intent.putExtra(Intent.EXTRA_TITLE, "OrbiReach-device.csr");
                    choose(attempt, intent, EXPORT);
                });
            } catch (Exception error) {
                report("identity", "request_failed", error);
                post(attempt, () -> finish("无法生成设备申请，请检查本机密钥"));
            }
        });
    }

    void chooseProfile() {
        int attempt = lifecycle.begin();
        if (attempt < 0) return;
        status.accept("请选择来自自己电脑的公开配置");
        choose(attempt, new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("*/*"), IMPORT);
    }

    private void choose(int attempt, Intent intent, int request) {
        if (!lifecycle.choose(attempt, request)) return;
        try {
            owner.startActivityForResult(intent.addCategory(Intent.CATEGORY_OPENABLE), request);
        } catch (ActivityNotFoundException | SecurityException unavailable) {
            report("selector", "unavailable", unavailable);
            finish("无法打开系统文件选择器，请检查文件访问权限");
        }
    }

    void receive(int request, int result, Intent data) {
        if (request != EXPORT && request != IMPORT) return;
        if (!lifecycle.acceptResult(request)) return;
        if (result != Activity.RESULT_OK || data == null || data.getData() == null) {
            finish("已取消，原配置未变更");
            return;
        }
        int attempt = lifecycle.current();
        Uri uri = data.getData();
        if (request == IMPORT) {
            worker.execute(() -> readProfile(attempt, uri));
        } else if (pending != null) {
            DeviceCsr csr = pending;
            worker.execute(() -> writeRequest(attempt, uri, csr));
        } else {
            finish("申请已失效，请重新生成");
        }
    }

    private void writeRequest(int attempt, Uri uri, DeviceCsr csr) {
        try (OutputStream out = owner.getContentResolver().openOutputStream(uri, "wt")) {
            if (out == null) throw new IOException("Output unavailable");
            out.write(csr.encoded());
        } catch (IOException | RuntimeException error) {
            report("request", "write_failed", error);
            post(attempt, () -> finish("申请保存失败，请重新选择保存位置"));
            return;
        }
        post(attempt, () -> {
            finish("已保存申请，请在可信电脑上核对两项指纹");
            String details = "请在电脑证书中心打开刚保存的申请，逐项核对完整 SHA-256。重新导出会生成新的申请。\n\n"
                    + "申请文件\n" + lines(csr.requestDigest) + "\n\n设备公钥\n" + lines(csr.publicKeyFingerprint);
            dialog = new AlertDialog.Builder(owner).setTitle("核对本次设备申请")
                    .setView(detailsView(details, null)).setPositiveButton("关闭", null).show();
        });
    }

    private void readProfile(int attempt, Uri uri) {
        try {
            String raw = readBounded(uri);
            MobileProfile profile = MobileProfile.parse(raw, identity.read());
            post(attempt, () -> review(attempt, raw, profile));
        } catch (CertificateExpiredException | CertificateNotYetValidException invalidTime) {
            report("profile", "certificate_time", invalidTime);
            post(attempt, () -> finish("证书尚未生效或已过期，请核对时间及证书"));
        } catch (IOException | SecurityException denied) {
            report("profile", "read_failed", denied);
            post(attempt, () -> finish("配置读取失败，请检查文件大小及访问权限"));
        } catch (Exception invalid) {
            report("profile", "invalid", invalid);
            post(attempt, () -> finish("配置或证书与本机不匹配，原配置未变更"));
        }
    }

    private String readBounded(Uri uri) throws IOException {
        try (InputStream in = owner.getContentResolver().openInputStream(uri)) {
            return PublicProfileFile.read(in, MobileProfile.MAX_BYTES);
        }
    }

    private void review(int attempt, String raw, MobileProfile profile) {
        String details = profile.transport.serviceName + "\n" + profile.transport.route + ":" + profile.transport.port
                + "\n\n服务根证书 SHA-256\n" + lines(profile.rootDigest)
                + "\n\n请与电脑“可信服务配置”显示的地址、服务名称和完整根证书指纹核对。";
        CheckBox checked = new CheckBox(owner);
        checked.setText("我已在可信电脑上核对，以上信息一致");
        String title = stored() == null ? "确认添加电脑" : "确认替换原电脑配置";
        dialog = new AlertDialog.Builder(owner).setTitle(title).setView(detailsView(details, checked))
                .setNegativeButton("取消", (d, w) -> finish("已取消，原配置未变更"))
                .setOnCancelListener(d -> finish("已取消，原配置未变更"))
                .setPositiveButton("保存", (d, w) -> {
                    if (checked.isChecked() && lifecycle.active(attempt)) save(attempt, raw);
                }).show();
        Button save = dialog.getButton(AlertDialog.BUTTON_POSITIVE);
        save.setEnabled(false);
        checked.setOnCheckedChangeListener((view, value) -> save.setEnabled(value && lifecycle.active(attempt)));
    }

    private void save(int attempt, String raw) {
        // 只保存刚刚展示且通过检查的内容，确认后不再从外部 URI 重新读取。
        worker.execute(() -> {
            try {
                boolean saved = preferences.edit().putString(PROFILE, raw).commit();
                if (!saved) report("storage", "commit_failed", null);
                post(attempt, () -> finish(saved ? "已保存电脑配置，点击连接即可" : "配置保存失败，请检查存储空间"));
            } catch (RuntimeException invalid) {
                report("storage", "commit_failed", invalid);
                post(attempt, () -> finish("配置保存失败，请检查存储空间"));
            }
        });
    }

    private static String lines(String digest) {
        return digest.substring(0, 16) + "\n" + digest.substring(16, 32) + "\n"
                + digest.substring(32, 48) + "\n" + digest.substring(48);
    }

    private ScrollView detailsView(String message, CheckBox checked) {
        ScrollView scroll = new ScrollView(owner);
        LinearLayout content = new LinearLayout(owner);
        content.setOrientation(LinearLayout.VERTICAL);
        int inset = Math.round(owner.getResources().getDisplayMetrics().density * 20);
        content.setPadding(inset, inset, inset, inset);
        TextView details = new TextView(owner);
        details.setTypeface(Typeface.MONOSPACE);
        details.setTextSize(15);
        details.setTextIsSelectable(true);
        details.setText(message);
        content.addView(details);
        if (checked != null) content.addView(checked);
        scroll.addView(content);
        return scroll;
    }

    private void report(String stage, String reason, Throwable failure) {
        diagnostics.report("enrollment", stage, reason, System.nanoTime(), failure);
    }

    void onStop() {
        if (dialog != null) dialog.dismiss();
        dialog = null;
        if (lifecycle.onStop()) {
            pending = null;
            status.accept("操作已结束，请检查配置状态");
        }
    }
}
