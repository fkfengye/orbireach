package org.orbireach.mobile;

import java.io.IOException;
import java.net.ConnectException;
import java.net.NoRouteToHostException;
import java.net.ProtocolException;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.charset.CharacterCodingException;
import java.security.cert.CertificateExpiredException;
import java.security.cert.CertificateNotYetValidException;
import java.util.UUID;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.CancellationException;
import java.util.concurrent.Executor;
import java.util.concurrent.TimeUnit;
import java.util.function.Consumer;
import javax.net.ssl.SSLException;
import org.orbireach.mobile.core.DirectoryCommand;
import org.orbireach.mobile.core.DirectoryTransport;

/** 每次连接拥有独立的命令队列、取消标志和回调。旧任务永远不操作后来连接的资源。 */
final class DirectorySession {
    interface Connector {
        DirectoryTransport open(DirectorySession attempt) throws Exception;
    }

    interface Listener {
        void onDirectory(DirectorySnapshot snapshot);
        void onStopped(String message);
    }

    enum Stage { IDENTITY, PROFILE, PROVIDER, CONNECT, DIRECTORY }

    private enum Failure {
        TIMEOUT("连接超时，请检查网络后重试"),
        ROUTE("无法连接电脑，请确认电脑服务已启动且网络可达"),
        IDENTITY("无法使用本机设备密钥，请检查设备身份"),
        CERTIFICATE("证书尚未生效或已过期，请核对时间及证书"),
        PROFILE("电脑配置与本机身份不符或配置无效"),
        PROVIDER("本机无法启用 TLS 1.3，请检查兼容组件"),
        TLS("安全连接未建立，请核对服务和设备证书"),
        PROTOCOL("设备目录数据无效，已断开"),
        DISCONNECTED("连接已结束，请确认电脑服务和设备准入状态"),
        INTERNAL("设备连接异常，请重试");

        final String message;
        Failure(String message) { this.message = message; }
    }

    private final Executor ui;
    private final Listener listener;
    private final Consumer<String> diagnostics;
    private final String traceId = UUID.randomUUID().toString();
    private final ArrayBlockingQueue<DirectoryCommand> commands = new ArrayBlockingQueue<>(1);
    private volatile boolean stopped;
    private volatile boolean online;
    private Thread worker;
    private Socket socket;
    private Stage stage = Stage.CONNECT;

    DirectorySession(Executor ui, Listener listener, Consumer<String> diagnostics) {
        this.ui = ui;
        this.listener = listener;
        this.diagnostics = diagnostics;
    }

    void stage(Stage next) {
        if (stopped) throw new CancellationException();
        stage = next;
    }

    // 在 TCP 建连前登记句柄，避免切到后台后仍等待完整的连接或握手超时。
    synchronized void track(Socket raw) {
        if (stopped) throw new CancellationException();
        if (raw == null || socket != null) throw new IllegalStateException("Connection socket already registered");
        socket = raw;
    }

    synchronized boolean offer(DirectoryCommand command) {
        return online && !stopped && commands.offer(command);
    }

    void run(Connector connector) {
        synchronized (this) {
            if (stopped) return;
            worker = Thread.currentThread();
        }
        long start = System.nanoTime();
        report("start", "none", start);
        try (DirectoryTransport transport = connector.open(this)) {
            if (stopped) return;
            report("connected", "none", start);
            stage(Stage.DIRECTORY);
            poll(transport);
        } catch (Exception | LinkageError cause) {
            if (cause instanceof InterruptedException) Thread.currentThread().interrupt();
            if (!stopped) fail(cause, start);
            if (cause.getSuppressed().length != 0) report("cleanup", "close_failed", start);
        } finally {
            Socket owned;
            synchronized (this) {
                online = false;
                owned = socket;
                socket = null;
                worker = null;
            }
            // 即使连接器在返回 DirectoryTransport 之前失败，也要释放已登记的原始连接。
            closeSocket(owned, start);
            report("closed", stopped ? "cancelled" : "ended", start);
        }
    }

    private void poll(DirectoryTransport transport) throws Exception {
        int polls = 0;
        while (!stopped) {
            DirectoryCommand command = commands.poll();
            if (command == null) command = DirectoryCommand.list();
            long sent = System.nanoTime();
            String response = transport.exchange(command);
            DirectorySnapshot snapshot = DirectorySnapshot.parse(response, command.op, transport.fingerprint());
            if (stopped) return;
            if (polls++ % 30 == 0 || !"list".equals(command.op) || snapshot.rejected) {
                report("directory", snapshot.rejected ? "rejected" : "ok", sent);
            }
            online = true;
            ui.execute(() -> {
                // 回调排队期间可能已经切到后台，不能让旧结果重新点亮设备列表。
                if (!stopped && online) listener.onDirectory(snapshot);
            });
            Thread.sleep(1000);
        }
    }

    private void fail(Throwable cause, long start) {
        Failure failure = classify(cause);
        report("failure", failure.name().toLowerCase(java.util.Locale.ROOT), start);
        ui.execute(() -> {
            if (!stopped) listener.onStopped(failure.message + "（诊断号 " + traceId.substring(0, 8) + "）");
        });
    }

    private Failure classify(Throwable error) {
        if (contains(error, SocketTimeoutException.class)) return Failure.TIMEOUT;
        if (contains(error, CertificateExpiredException.class)
                || contains(error, CertificateNotYetValidException.class)) return Failure.CERTIFICATE;
        if (stage == Stage.IDENTITY) return Failure.IDENTITY;
        if (stage == Stage.PROFILE) return Failure.PROFILE;
        if (stage == Stage.PROVIDER || contains(error, LinkageError.class)) return Failure.PROVIDER;
        if (contains(error, ConnectException.class)
                || contains(error, NoRouteToHostException.class)) return Failure.ROUTE;
        if (contains(error, SSLException.class)
                || contains(error, java.security.GeneralSecurityException.class)) return Failure.TLS;
        if (contains(error, ProtocolException.class)
                || contains(error, CharacterCodingException.class)) return Failure.PROTOCOL;
        return contains(error, IOException.class) ? Failure.DISCONNECTED : Failure.INTERNAL;
    }

    private static boolean contains(Throwable error, Class<? extends Throwable> type) {
        // TLS 提供程序可能包装根异常。限制异常链深度，不读取原始消息或敏感数据。
        for (int depth = 0; error != null && depth < 8; depth++) {
            if (type.isInstance(error)) return true;
            error = error.getCause();
        }
        return false;
    }

    void stop() {
        Socket active;
        synchronized (this) {
            if (stopped) return;
            stopped = true;
            commands.clear();
            if (worker != null) worker.interrupt();
            active = socket;
            socket = null;
        }
        closeSocket(active, System.nanoTime());
    }

    private void closeSocket(Socket active, long start) {
        if (active == null || active.isClosed()) return;
        try {
            active.close();
        } catch (IOException cleanup) {
            report("cleanup", "close_failed", start);
        }
    }

    private void report(String event, String reason, long start) {
        // 仅固定分类和本地计时。异常消息及原始回执可能含设备信息。
        long elapsed = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - start);
        diagnostics.accept("{\"traceId\":\"" + traceId + "\",\"event\":\"" + event
                + "\",\"stage\":\"" + stage + "\",\"reason\":\"" + reason + "\",\"elapsedMs\":" + elapsed + "}");
    }
}
