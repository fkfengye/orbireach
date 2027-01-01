package org.orbireach.mobile;

import java.io.IOException;
import java.net.Socket;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.CancellationException;
import java.util.concurrent.Executor;
import java.util.function.Consumer;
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

    enum Stage { IDENTITY, PROFILE, PROVIDER, CONNECT, TCP, TLS, LOGIN, DIRECTORY }

    private final Executor ui;
    private final Listener listener;
    private final MobileDiagnostics diagnostics;
    private final ArrayBlockingQueue<DirectoryCommand> commands = new ArrayBlockingQueue<>(1);
    private volatile boolean stopped;
    private volatile boolean online;
    private boolean started;
    private Thread worker;
    private Socket socket;
    private volatile Stage stage = Stage.CONNECT;

    DirectorySession(Executor ui, Listener listener, Consumer<String> diagnostics) {
        this.ui = ui;
        this.listener = listener;
        this.diagnostics = new MobileDiagnostics(diagnostics);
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
            if (stopped || started) return;
            started = true;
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
        DirectoryFailure failure = DirectoryFailure.classify(stage, cause);
        diagnostics.report("failure", stage.name(), failure.name().toLowerCase(java.util.Locale.ROOT), start, cause);
        ui.execute(() -> {
            if (!stopped) listener.onStopped(failure.message + "（诊断号 " + diagnostics.reference() + "）");
        });
    }

    void stop() {
        Socket active;
        synchronized (this) {
            if (stopped) return;
            stopped = true;
            online = false;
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
            diagnostics.report("cleanup", stage.name(), "close_failed", start, cleanup);
        }
    }

    private void report(String event, String reason, long start) {
        diagnostics.report(event, stage.name(), reason, start, null);
    }
}
