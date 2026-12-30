package org.orbireach.mobile.core;

import java.io.Closeable;
import java.io.IOException;

/** 单条已认证的目录连接，关闭后不得恢复原来会话。 */
public interface DirectoryTransport extends Closeable {
    String fingerprint();
    String exchange(DirectoryCommand command) throws IOException;
}
