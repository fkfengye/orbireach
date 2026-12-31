package org.orbireach.mobile.core;

import java.nio.charset.StandardCharsets;

/** 手机仅有目录和配对命令；没有屏幕或输入命令。 */
public final class DirectoryCommand {
    public final String op;
    private final String peer, fp, proposal;

    private DirectoryCommand(String op, String peer, String fp, String proposal) {
        this.op = op;
        this.peer = peer;
        this.fp = fp;
        this.proposal = proposal;
    }

    public static DirectoryCommand list() {
        return new DirectoryCommand("list", "", "", "");
    }

    public static DirectoryCommand begin(String peer, String fp) {
        if (!hex(peer, 32) || !hex(fp, 64)) throw new IllegalArgumentException();
        return new DirectoryCommand("begin", peer, fp, "");
    }

    public static DirectoryCommand decide(String proposal, String fp, boolean approved) {
        if (!hex(proposal, 32) || !hex(fp, 64)) throw new IllegalArgumentException();
        return new DirectoryCommand(approved ? "approve" : "reject", "", fp, proposal);
    }

    public static DirectoryCommand revoke(String fp) {
        if (!hex(fp, 64)) throw new IllegalArgumentException();
        return new DirectoryCommand("revoke", "", fp, "");
    }

    public static boolean hex(String value, int length) {
        return value != null && value.length() == length && value.matches("[0-9a-f]+");
    }

    public byte[] canonical() {
        String value = "{\"op\":\"" + op + "\"";
        if (!peer.isEmpty()) value += ",\"peerId\":\"" + peer + "\"";
        if (!fp.isEmpty()) value += ",\"fingerprint\":\"" + fp + "\"";
        if (!proposal.isEmpty()) value += ",\"proposalId\":\"" + proposal + "\"";
        return (value + "}").getBytes(StandardCharsets.UTF_8);
    }
}
