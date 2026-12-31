package org.orbireach.mobile;

/** 仅 UI 线程操作的登记尝试状态。回执必须对应本次系统选择器。 */
final class EnrollmentAttempt {
    private int generation;
    private int request;
    private boolean busy;

    int begin() {
        if (busy) return -1;
        busy = true;
        return ++generation;
    }

    boolean busy() { return busy; }
    int current() { return generation; }
    boolean active(int attempt) { return busy && attempt == generation; }

    boolean choose(int attempt, int requestCode) {
        if (!active(attempt) || request != 0 || requestCode == 0) return false;
        request = requestCode;
        return true;
    }

    boolean acceptResult(int requestCode) {
        if (!busy || request == 0 || request != requestCode) return false;
        request = 0;
        return true;
    }

    void finish() {
        busy = false;
        request = 0;
        generation++;
    }

    boolean onStop() {
        // 系统文件选择器使 Activity 暂停；仅精确匹配的回执可继续本次请求。
        if (request != 0) return false;
        boolean interrupted = busy;
        finish();
        return interrupted;
    }
}
