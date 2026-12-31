package org.orbireach.mobile;

import java.util.UUID;
import java.util.concurrent.TimeUnit;
import java.util.function.Consumer;

/** 仅固定分类和异常类型。诊断 sink 不能影响关闭、取消或 UI 状态。 */
final class MobileDiagnostics {
    private final Consumer<String> sink;
    private final String traceId = UUID.randomUUID().toString();
    private volatile String lastSinkFailure;

    MobileDiagnostics(Consumer<String> sink) { this.sink = sink; }
    String reference() { return traceId.substring(0, 8); }
    String lastSinkFailure() { return lastSinkFailure; }

    void report(String event, String stage, String reason, long start, Throwable failure) {
        long elapsed = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - start);
        String type = failure == null ? "" : failure.getClass().getSimpleName();
        try {
            sink.accept("{\"traceId\":\"" + traceId + "\",\"event\":\"" + event
                    + "\",\"stage\":\"" + stage + "\",\"reason\":\"" + reason
                    + "\",\"elapsedMs\":" + elapsed + ",\"errorType\":\"" + type + "\"}");
        } catch (RuntimeException | LinkageError sinkError) {
            lastSinkFailure = sinkError.getClass().getSimpleName();
        }
    }
}
