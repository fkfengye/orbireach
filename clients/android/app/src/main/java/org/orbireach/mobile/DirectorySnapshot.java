package org.orbireach.mobile;

import java.net.ProtocolException;
import java.time.Instant;
import java.time.format.DateTimeParseException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;
import org.orbireach.mobile.core.DirectoryCommand;
import org.orbireach.mobile.core.SharedCore;

/** 只接受目录与配对快照。所有校验完成后才允许 UI 读取，不发布部分结果。 */
final class DirectorySnapshot {
    final String code;
    final String fingerprint;
    final boolean rejected;
    final List<Peer> peers;
    final List<Proposal> proposals;

    static final class Peer {
        final String id, fingerprint, code;
        final boolean paired;

        Peer(JSONObject item) throws JSONException, ProtocolException {
            id = hex(item, "deviceId", 32);
            fingerprint = hex(item, "fingerprint", 64);
            code = deviceCode(item, "code");
            paired = bool(item, "paired");
            bool(item, "canReceive");
        }
    }

    static final class Proposal {
        final String id, fingerprint;
        final boolean approved;
        final Instant expires;

        Proposal(JSONObject item) throws JSONException, ProtocolException {
            id = hex(item, "id", 32);
            fingerprint = hex(item, "peerFingerprint", 64);
            approved = bool(item, "localApproved");
            require(!bool(item, "peerApproved") || !approved);
            expires = Instant.parse(text(item, "expires"));
        }
    }

    static DirectorySnapshot parse(String raw, String operation, String identity) throws ProtocolException {
        try {
            JSONObject response = new JSONObject(raw);
            require(operation.equals(response.get("operation")));
            String result = text(response, "result");
            require("ok".equals(result) || "rejected".equals(result));
            return new DirectorySnapshot(response.getJSONObject("snapshot"), identity, "rejected".equals(result));
        } catch (JSONException | DateTimeParseException malformed) {
            ProtocolException error = new ProtocolException("Malformed directory");
            error.initCause(malformed);
            throw error;
        }
    }

    private DirectorySnapshot(JSONObject snapshot, String identity, boolean rejected)
            throws JSONException, ProtocolException {
        this.rejected = rejected;
        fingerprint = hex(snapshot, "selfFingerprint", 64);
        code = deviceCode(snapshot, "selfCode");
        String self = hex(snapshot, "selfDeviceId", 32);
        require(fingerprint.equals(identity) && !bool(snapshot, "receiveEnabled"));
        require(!snapshot.has("view") && !snapshot.has("signal"));

        Set<String> fingerprints = new HashSet<>();
        Set<String> ids = new HashSet<>();
        Set<String> codes = new HashSet<>();
        ids.add(self);
        codes.add(code);
        JSONArray devices = snapshot.getJSONArray("peers");
        require(devices.length() <= 23);
        List<Peer> verified = new ArrayList<>();
        for (int i = 0; i < devices.length(); i++) {
            Peer peer = new Peer(devices.getJSONObject(i));
            require(!peer.fingerprint.equals(identity) && fingerprints.add(peer.fingerprint));
            require(ids.add(peer.id) && codes.add(peer.code));
            verified.add(peer);
        }
        peers = Collections.unmodifiableList(verified);
        proposals = proposals(snapshot.getJSONArray("proposals"), fingerprints);
    }

    private static List<Proposal> proposals(JSONArray items, Set<String> peers)
            throws JSONException, ProtocolException {
        require(items.length() <= 23);
        Set<String> ids = new HashSet<>();
        Set<String> pending = new HashSet<>();
        List<Proposal> verified = new ArrayList<>();
        for (int i = 0; i < items.length(); i++) {
            Proposal proposal = new Proposal(items.getJSONObject(i));
            require(ids.add(proposal.id) && peers.contains(proposal.fingerprint) && pending.add(proposal.fingerprint));
            verified.add(proposal);
        }
        return Collections.unmodifiableList(verified);
    }

    boolean canReview(String id, String peer, Instant now) {
        for (Proposal proposal : proposals) {
            if (proposal.id.equals(id) && proposal.fingerprint.equals(peer)) {
                return !proposal.approved && now.isBefore(proposal.expires);
            }
        }
        return false;
    }

    private static String deviceCode(JSONObject item, String field) throws JSONException, ProtocolException {
        String code = text(item, field);
        require(SharedCore.validDeviceCode(code));
        return code;
    }

    private static String hex(JSONObject item, String field, int size) throws JSONException, ProtocolException {
        String value = text(item, field);
        require(DirectoryCommand.hex(value, size));
        return value;
    }

    private static boolean bool(JSONObject item, String field) throws JSONException, ProtocolException {
        Object value = item.get(field);
        require(value instanceof Boolean);
        return (Boolean) value;
    }

    private static String text(JSONObject item, String field) throws JSONException, ProtocolException {
        Object value = item.get(field);
        require(value instanceof String);
        return (String) value;
    }

    private static void require(boolean valid) throws ProtocolException {
        if (!valid) throw new ProtocolException("Invalid directory data");
    }
}
