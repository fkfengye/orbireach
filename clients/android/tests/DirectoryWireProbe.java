package org.orbireach.mobile.core;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;

/** Pure in-memory framing probe: no socket, identity or Android permission. */
public final class DirectoryWireProbe {
    private static byte[] response(int status, int size, byte[] payload) throws IOException {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        DataOutputStream out = new DataOutputStream(bytes);
        out.writeByte(status);
        out.writeInt(size);
        out.write(payload);
        return bytes.toByteArray();
    }

    private static void reject(int status, int size, byte[] payload) throws IOException {
        ByteArrayOutputStream written = new ByteArrayOutputStream();
        DirectoryWire wire = new DirectoryWire(new ByteArrayInputStream(response(status, size, payload)), written);
        try {
            wire.exchange(DirectoryCommand.list());
            throw new AssertionError("invalid reply accepted");
        } catch (IOException expected) {
            if (status != 0x50 && written.size() != 1) throw new AssertionError("directory written after denied status");
        }
    }

    public static void main(String[] args) throws Exception {
        byte[] json = "{\"fixture\":true}".getBytes(StandardCharsets.UTF_8);
        ByteArrayOutputStream sent = new ByteArrayOutputStream();
        DirectoryWire wire = new DirectoryWire(new ByteArrayInputStream(response(0x50, json.length, json)), sent);
        if (!new String(json, StandardCharsets.UTF_8).equals(wire.exchange(DirectoryCommand.list()))) {
            throw new AssertionError("response mismatch");
        }
        DataInputStream frame = new DataInputStream(new ByteArrayInputStream(sent.toByteArray()));
        if (frame.readUnsignedByte() != 0x51 || frame.readUnsignedByte() != 0x44) {
            throw new AssertionError("operation mismatch");
        }
        byte[] canonical = new byte[frame.readInt()];
        frame.readFully(canonical);
        if (!Arrays.equals(canonical, DirectoryCommand.list().canonical()) || frame.read() != -1) {
            throw new AssertionError("command bytes mismatch");
        }
        reject(0x00, 1, new byte[]{'x'});
        reject(0x50, 0, new byte[0]);
        reject(0x50, 262145, new byte[0]);
        reject(0x50, 10, new byte[]{'x'});
        reject(0x50, 1, new byte[]{(byte)0xff});
        System.out.println("PASS 6 directory wire cases: canonical bytes, denied status, bounds, truncation, malformed UTF-8");
    }
}
