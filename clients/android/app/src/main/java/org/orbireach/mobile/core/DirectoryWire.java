package org.orbireach.mobile.core;

import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.ProtocolException;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;

/** 只处理已建立的目录 transport 的既有状态字节和有界 UTF-8 帧。 */
final class DirectoryWire {
    private final DataInputStream input;
    private final DataOutputStream output;

    DirectoryWire(InputStream input, OutputStream output) {
        this.input = new DataInputStream(input);
        this.output = new DataOutputStream(output);
    }

    void status(int op, int expected) throws IOException {
        output.writeByte(op);
        output.flush();
        if (input.readUnsignedByte() != expected) throw new ProtocolException("Status denied");
    }

    String exchange(DirectoryCommand command) throws IOException {
        status(0x51, 0x50);
        byte[] cmd = command.canonical();
        output.writeByte(0x44);
        output.writeInt(cmd.length);
        output.write(cmd);
        output.flush();
        int size = input.readInt();
        if (size < 1 || size > 262144) throw new ProtocolException("Invalid directory frame");
        byte[] data = new byte[size];
        input.readFully(data);
        return StandardCharsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(data)).toString();
    }
}
