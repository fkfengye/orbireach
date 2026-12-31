package org.orbireach.mobile;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;

/** 只读取有界、严格 UTF-8 的公开配置；调用方拥有并关闭流。 */
final class PublicProfileFile {
    private PublicProfileFile() { }

    static String read(InputStream in, int limit) throws IOException {
        if (in == null || limit <= 0) throw new IOException("Input unavailable");
        ByteArrayOutputStream data = new ByteArrayOutputStream();
        byte[] buffer = new byte[4096];
        int count;
        while ((count = in.read(buffer)) != -1) {
            if (count > limit - data.size()) throw new IOException("Oversize profile");
            data.write(buffer, 0, count);
        }
        return StandardCharsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(data.toByteArray())).toString();
    }
}
