package org.orbireach.mobile;

import java.io.IOException;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.security.cert.CertificateExpiredException;
import javax.net.ssl.SSLHandshakeException;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.spec.ECGenParameterSpec;
import java.util.ArrayList;
import java.util.Base64;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import org.json.JSONArray;
import org.json.JSONObject;
import org.orbireach.mobile.core.DeviceCsr;
import org.orbireach.mobile.core.DirectoryCommand;
import org.orbireach.mobile.core.DirectoryTransport;

public final class MobileDirectoryProbe {
    public static void main(String[] args) throws Exception {
        rejectSelfConsistentGarbage();
        validateSnapshot();
        cancelDuringConnect();
        stopBeforeCallback();
        traceIsRedacted();
        connectionTimeoutPhasesAreDistinct();
        lateCallbacksCannotOverwriteReplacement();
        trackedResourceReleasedAfterConnectorFailure();
        wrappedCertificateFailureIsDistinct();
        runNewBoundaries();
        enrollmentLifecycle();
        boundedProfileFile();
        System.out.println("PASS profile, directory, cancellation and diagnostics");
    }

    private static void sinkFailureDoesNotAbort() throws Exception {
        Socket raw = new Socket();
        final String[] failure = {null};
        DirectorySession attempt = new DirectorySession(Runnable::run, new DirectorySession.Listener() {
            public void onDirectory(DirectorySnapshot snapshot) { }
            public void onStopped(String message) { failure[0] = message; }
        }, event -> { throw new IllegalStateException("private-fixture-sentinel"); });
        attempt.run(current -> {
            current.track(raw);
            throw new IOException("private-fixture-sentinel");
        });
        if (!raw.isClosed() || failure[0] == null || failure[0].contains("private-fixture-sentinel")) {
            throw new AssertionError("throwing diagnostic sink prevents cleanup or terminal UI");
        }
    }

    private static void sessionCannotBeReused() throws Exception {
        Screen ui = new Screen();
        final int[] attempts = {0};
        ui.session.run(current -> { attempts[0]++; throw new IOException("fixture"); });
        ui.session.run(current -> { attempts[0]++; throw new IOException("fixture"); });
        ui.drain();
        if (attempts[0] != 1) throw new AssertionError("ended attempt reopened transport");
    }

    private static void runNewBoundaries() throws Exception {
        int failures = 0;
        try { sinkFailureDoesNotAbort(); System.out.println("PASS diagnostic sink failure"); }
        catch (Exception | AssertionError failure) {
            failures++; System.out.println("FAIL diagnostic sink failure boundary: " + failure.getClass().getSimpleName());
        }
        try { sessionCannotBeReused(); System.out.println("PASS one-shot directory lifecycle"); }
        catch (Exception | AssertionError failure) {
            failures++; System.out.println("FAIL one-shot directory lifecycle: " + failure.getClass().getSimpleName());
        }
        if (failures != 0) throw new AssertionError("new lifecycle failures: " + failures);
    }

    private static void enrollmentLifecycle() {
        EnrollmentAttempt state = new EnrollmentAttempt();
        int first = state.begin();
        if (!state.active(first) || state.begin() != -1 || !state.choose(first, 1)) {
            throw new AssertionError("single active export");
        }
        if (state.acceptResult(2) || state.onStop() || !state.active(first)) {
            throw new AssertionError("wrong picker response must not invalidate pending export");
        }
        if (!state.acceptResult(1) || state.acceptResult(1) || !state.onStop() || state.active(first)) {
            throw new AssertionError("matching selector once; background invalidates completed selection");
        }
        int replacement = state.begin();
        if (replacement == first || state.choose(first, 2) || !state.choose(replacement, 2)) {
            throw new AssertionError("stale attempt cannot start replacement selector");
        }
        if (!state.acceptResult(2) || !state.active(replacement)) throw new AssertionError("active profile review");
        state.finish();
        if (state.active(replacement) || state.busy() || state.acceptResult(2)) {
            throw new AssertionError("finished review cannot be repeated or saved");
        }
        System.out.println("PASS exact enrollment selector and generation lifecycle");
    }

    private static void boundedProfileFile() throws Exception {
        byte[] exact = new byte[MobileProfile.MAX_BYTES];
        java.util.Arrays.fill(exact, (byte)'a');
        if (PublicProfileFile.read(new java.io.ByteArrayInputStream(exact), MobileProfile.MAX_BYTES).length()
                != MobileProfile.MAX_BYTES) throw new AssertionError("exact byte bound");
        for (byte[] data : new byte[][]{new byte[MobileProfile.MAX_BYTES + 1], {(byte)0xff}}) {
            try {
                PublicProfileFile.read(new java.io.ByteArrayInputStream(data), MobileProfile.MAX_BYTES);
                throw new AssertionError("oversize or invalid UTF8 accepted");
            } catch (IOException expected) {
                // 拒绝不完整或越界公开数据。
            }
        }
        System.out.println("PASS bounded and strict UTF-8 profile read");
    }

    private static void rejectSelfConsistentGarbage() throws Exception {
        KeyPairGenerator generator = KeyPairGenerator.getInstance("EC");
        generator.initialize(new ECGenParameterSpec("secp256r1"));
        KeyPair device = generator.generateKeyPair();
        byte[] invalid = {1, 2, 3};
        String encoded = Base64.getEncoder().encodeToString(invalid);
        String digest = DeviceCsr.fingerprint(invalid);
        JSONObject profile = new JSONObject()
                .put("version", 1).put("route", "192.168.1.2").put("port", 8788)
                .put("serviceName", "orbireach.test")
                .put("fingerprint", DeviceCsr.fingerprint(device.getPublic().getEncoded()))
                .put("certificate", encoded).put("certificateDigest", digest)
                .put("rootDER", encoded).put("rootDigest", digest);
        try {
            MobileProfile.parse(profile.toString(), device);
            throw new AssertionError("matching hashes allowed invalid certificates to be saved");
        } catch (java.security.GeneralSecurityException expected) {
            // 内容摘要正确也不能代替证书格式及用途校验。
        }
    }

    // 复用互操作测试生成的真实证书，验证导入与登录使用同一个服务根和设备身份。
    public static void checkProfile(KeyPair device, byte[] root, byte[] leaf, int port, byte[] expiredRoot) throws Exception {
        JSONObject data = new JSONObject().put("version", 1).put("route", "192.168.1.2").put("port", port)
                .put("serviceName", "orbireach.test").put("fingerprint", DeviceCsr.fingerprint(device.getPublic().getEncoded()))
                .put("certificate", Base64.getEncoder().encodeToString(leaf))
                .put("certificateDigest", DeviceCsr.fingerprint(leaf))
                .put("rootDER", Base64.getEncoder().encodeToString(root)).put("rootDigest", DeviceCsr.fingerprint(root));
        MobileProfile profile = MobileProfile.parse(data.toString(), device);
        if (!profile.rootDigest.equals(data.getString("rootDigest")) || profile.transport.port != port) {
            throw new AssertionError("wrong service identity for confirmation");
        }
        java.security.cert.CertificateFactory factory = java.security.cert.CertificateFactory.getInstance("X.509");
        java.security.cert.X509Certificate serviceRoot = (java.security.cert.X509Certificate)
                factory.generateCertificate(new java.io.ByteArrayInputStream(root));
        java.security.cert.X509Certificate clientLeaf = (java.security.cert.X509Certificate)
                factory.generateCertificate(new java.io.ByteArrayInputStream(leaf));
        long until = Math.min(serviceRoot.getNotAfter().getTime(), clientLeaf.getNotAfter().getTime());
        if (profile.validUntilMillis != until) throw new AssertionError("Diagnostic expiry mismatch");
        System.out.println("PASS verified profile minimum validity timestamp");
        JSONObject expired = new JSONObject(data.toString())
                .put("rootDER", Base64.getEncoder().encodeToString(expiredRoot))
                .put("rootDigest", DeviceCsr.fingerprint(expiredRoot));
        try {
            MobileProfile.parse(expired.toString(), device);
            throw new AssertionError("expired root accepted");
        } catch (java.security.cert.CertificateExpiredException expected) {
            // 摘要与内容一致，仍须在用户确认前检查有效期。
        }
        for (String field : new String[]{"rootDigest", "certificateDigest", "fingerprint", "serviceName"}) {
            JSONObject changed = new JSONObject(data.toString()).put(field, "invalid value");
            try {
                MobileProfile.parse(changed.toString(), device);
                throw new AssertionError("accepted wrong " + field);
            } catch (java.security.GeneralSecurityException expected) {
                // 确认框不应收到这些配置。
            }
        }
    }

    // 用与手机相同的解析入口读取真实 Go 回执，避免仅靠两边各自的模拟对象验证。
    public static void checkReceipt(String raw, String operation, String identity, boolean rejected) throws Exception {
        DirectorySnapshot directory = DirectorySnapshot.parse(raw, operation, identity);
        if (directory.rejected != rejected || !directory.peers.isEmpty() || !directory.proposals.isEmpty()) {
            throw new AssertionError("unexpected single-device directory");
        }
    }

    private static final String SELF = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static final String PEER = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private static final String PROPOSAL = "cccccccccccccccccccccccccccccccc";

    private static JSONObject valid() throws Exception {
        JSONObject peer = new JSONObject().put("deviceId", "22222222222222222222222222222222")
                .put("fingerprint", PEER).put("code", "223456789").put("paired", false).put("canReceive", false);
        JSONObject proposal = new JSONObject().put("id", PROPOSAL).put("peerFingerprint", PEER)
                .put("localApproved", false).put("peerApproved", false).put("expires", "2030-01-01T00:00:00Z");
        return new JSONObject().put("selfCode", "123456789").put("selfFingerprint", SELF)
                .put("selfDeviceId", "11111111111111111111111111111111").put("receiveEnabled", false)
                .put("peers", new JSONArray().put(peer)).put("proposals", new JSONArray().put(proposal));
    }

    private static String receipt(JSONObject snapshot) throws Exception {
        return new JSONObject().put("operation", "list").put("result", "ok").put("snapshot", snapshot).toString();
    }

    private static void invalid(JSONObject snapshot) throws Exception {
        try {
            DirectorySnapshot.parse(receipt(snapshot), "list", SELF);
            throw new AssertionError("invalid snapshot accepted");
        } catch (java.net.ProtocolException expected) {
            // 数据非法必须终止该连接。
        }
    }

    private static void validateSnapshot() throws Exception {
        DirectorySnapshot result = DirectorySnapshot.parse(receipt(valid()), "list", SELF);
        java.time.Instant deadline = java.time.Instant.parse("2030-01-01T00:00:00Z");
        if (!result.canReview(PROPOSAL, PEER, deadline.minusMillis(1))
                || result.canReview(PROPOSAL, PEER, deadline) || result.canReview(PROPOSAL, SELF, deadline)) {
            throw new AssertionError("proposal binding or expiration");
        }
        invalid(valid().put("view", new JSONObject()));
        invalid(valid().put("signal", new JSONObject()));
        invalid(valid().put("receiveEnabled", "false"));
        invalid(valid().put("selfFingerprint", PEER));
        invalid(valid().put("selfCode", "223456789"));
        JSONObject snapshot = valid();
        snapshot.getJSONArray("proposals").getJSONObject(0).put("peerFingerprint", SELF);
        invalid(snapshot);
        snapshot = valid();
        snapshot.getJSONArray("peers").put(snapshot.getJSONArray("peers").get(0));
        invalid(snapshot);
    }

    private static final class Screen implements DirectorySession.Listener {
        final List<Runnable> pending = new ArrayList<>();
        final List<String> logs = new ArrayList<>();
        final CountDownLatch queued = new CountDownLatch(1);
        final DirectorySession session = new DirectorySession(task -> {
            pending.add(task);
            queued.countDown();
        }, this, logs::add);
        int deliveries;
        String error;

        public void onDirectory(DirectorySnapshot current) { deliveries++; }
        public void onStopped(String message) { error = message; }

        void drain() {
            for (Runnable callback : pending) callback.run();
        }
    }

    private static void cancelDuringConnect() throws Exception {
        Screen ui = new Screen();
        CountDownLatch started = new CountDownLatch(1);
        Socket socket = new Socket();
        Thread worker = new Thread(() -> ui.session.run(attempt -> {
            attempt.track(socket);
            started.countDown();
            Thread.sleep(5000);
            throw new AssertionError("cancelled connect was not interrupted");
        }));
        worker.start();
        if (!started.await(2, TimeUnit.SECONDS)) throw new AssertionError("connect never started");
        ui.session.stop();
        worker.join(1000);
        ui.drain();
        if (worker.isAlive() || !socket.isClosed() || ui.error != null) throw new AssertionError("cancelled connect");
    }

    private static void stopBeforeCallback() throws Exception {
        Screen ui = new Screen();
        String response = receipt(valid());
        CountDownLatch started = new CountDownLatch(1);
        DirectoryTransport transport = new DirectoryTransport() {
            public String fingerprint() { return SELF; }
            public String exchange(DirectoryCommand command) throws IOException {
                started.countDown();
                return response;
            }
            public void close() { }
        };
        Thread worker = new Thread(() -> ui.session.run(attempt -> transport));
        worker.start();
        if (!started.await(2, TimeUnit.SECONDS)) throw new AssertionError("no directory exchange");
        if (!ui.queued.await(2, TimeUnit.SECONDS)) throw new AssertionError("missing snapshot callback");
        if (!ui.session.offer(DirectoryCommand.begin("22222222222222222222222222222222", PEER))
                || ui.session.offer(DirectoryCommand.list())) throw new AssertionError("queue capacity");
        ui.session.stop();
        worker.join(1000);
        if (ui.pending.isEmpty()) throw new AssertionError("expected a queued snapshot");
        ui.drain();
        if (ui.deliveries != 0 || ui.error != null || worker.isAlive()) throw new AssertionError("stale UI callback");
    }

    private static void lateCallbacksCannotOverwriteReplacement() throws Exception {
        Screen oldSuccess = new Screen();
        DirectoryTransport transport = new DirectoryTransport() {
            public String fingerprint() { return SELF; }
            public String exchange(DirectoryCommand command) throws IOException {
                try { return receipt(valid()); }
                catch (Exception error) { throw new IOException(error); }
            }
            public void close() { }
        };
        Thread worker = new Thread(() -> oldSuccess.session.run(attempt -> transport));
        worker.start();
        if (!oldSuccess.queued.await(2, TimeUnit.SECONDS)) throw new AssertionError("missing old callback");
        oldSuccess.session.stop();
        worker.join(1000);
        Screen oldFailure = new Screen();
        oldFailure.session.run(attempt -> { throw new IOException("fixture"); });
        oldFailure.session.stop();
        Screen replacement = new Screen();
        replacement.session.run(attempt -> { throw new SocketTimeoutException(); });
        replacement.drain();
        String current = replacement.error;
        oldSuccess.drain();
        oldFailure.drain();
        if (current == null || !current.equals(replacement.error) || oldSuccess.deliveries != 0
                || oldSuccess.error != null || oldFailure.error != null || worker.isAlive()) {
            throw new AssertionError("cancelled attempt overwrote replacement");
        }
    }

    private static void trackedResourceReleasedAfterConnectorFailure() throws Exception {
        Screen ui = new Screen();
        Socket raw = new Socket();
        ui.session.run(attempt -> {
            attempt.track(raw);
            throw new IOException("test failure after registration");
        });
        boolean closed = raw.isClosed();
        raw.close();
        if (!closed) throw new AssertionError("connector failure leaked registered socket");
    }

    private static void wrappedCertificateFailureIsDistinct() throws Exception {
        Screen ui = new Screen();
        SSLHandshakeException wrapped = new SSLHandshakeException("fixture");
        wrapped.initCause(new CertificateExpiredException("private fixture"));
        ui.session.run(attempt -> { throw wrapped; });
        ui.drain();
        for (String record : ui.logs) {
            JSONObject event = new JSONObject(record);
            if ("failure".equals(event.getString("event"))
                    && "certificate".equals(event.getString("reason"))) return;
        }
        throw new AssertionError("wrapped certificate error lost classification");
    }

    private static void connectionTimeoutPhasesAreDistinct() throws Exception {
        DirectorySession.Stage[] stages = {DirectorySession.Stage.TCP, DirectorySession.Stage.TLS,
                DirectorySession.Stage.LOGIN, DirectorySession.Stage.DIRECTORY};
        DirectoryFailure[] failures = {DirectoryFailure.TCP_TIMEOUT, DirectoryFailure.TLS_TIMEOUT,
                DirectoryFailure.LOGIN_TIMEOUT, DirectoryFailure.DIRECTORY_TIMEOUT};
        for (int index = 0; index < stages.length; index++) {
            final DirectorySession.Stage stage = stages[index];
            if (DirectoryFailure.classify(stage, new SocketTimeoutException()) != failures[index]) {
                throw new AssertionError("Incorrect timeout phase " + stage);
            }
            Screen ui = new Screen();
            ui.session.run(attempt -> {
                attempt.stage(stage);
                throw new SocketTimeoutException("private fixture");
            });
            ui.drain();
            if (ui.error == null || !ui.error.contains(failures[index].message)
                    || ui.error.contains("private fixture")) throw new AssertionError("User phase message");
        }
        System.out.println("PASS four distinct connection timeout phases");
    }

    private static void traceIsRedacted() throws Exception {
        Screen ui = new Screen();
        ui.session.run(attempt -> { throw new SocketTimeoutException("sensitive " + SELF); });
        ui.drain();
        if (ui.error == null || !ui.error.contains("超时") || ui.error.contains(SELF)) throw new AssertionError("user error");
        String traceId = new JSONObject(ui.logs.get(0)).getString("traceId");
        boolean timeout = false;
        for (String record : ui.logs) {
            JSONObject event = new JSONObject(record);
            if (traceId.isEmpty() || !traceId.equals(event.getString("traceId")) || record.contains(SELF)) {
                throw new AssertionError("trace leaked data or lost context");
            }
            if ("failure".equals(event.getString("event")) && "timeout".equals(event.getString("reason"))) {
                timeout = true;
            }
        }
        if (!timeout) throw new AssertionError("missing timeout diagnosis");
    }
}
