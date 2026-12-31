package org.orbireach.mobile;

import java.net.ProtocolException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Paths;
import org.json.JSONArray;
import org.json.JSONObject;
import org.orbireach.mobile.core.DirectoryCommand;

/** Exercises Android's actual snapshot parser and public pairing factories. */
public final class SharedDirectoryContractProbe {
    private static final String SELF = "11111111111111111111111111111111";
    private static final String FINGERPRINT = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    public static void main(String[] args) throws Exception {
        if (args.length != 1) throw new IllegalArgumentException("fixture path required");
        int devices = 0, factories = 0, unsupported = 0;
        for (String line : Files.readAllLines(Paths.get(args[0]), StandardCharsets.UTF_8)) {
            if (line.isEmpty() || line.startsWith("#")) continue;
            String[] row = line.split("\t", -1);
            for (int i = 0; i < row.length; i++)
                if ("~".equals(row[i])) row[i] = "";
            if ("device".equals(row[0])) {
                require(row.length == 4, "device columns");
                require(validCode(row[3]) == "1".equals(row[2]), row[1]);
                devices++;
                continue;
            }
            require("command".equals(row[0]) && row.length == 12, "command columns");
            if ("-".equals(row[4])) {
                unsupported++;
                continue;
            }
            verifyFactory(row);
            factories++;
        }
        require(devices == 16 && factories == 13 && unsupported == 25, "fixture totals");
        System.out.printf("PASS shared directory v1: %d device, %d mobile factories, %d N/A%n",
                devices, factories, unsupported);
    }

    private static boolean validCode(String code) throws Exception {
        JSONObject snapshot = new JSONObject().put("selfDeviceId", SELF)
                .put("selfFingerprint", FINGERPRINT).put("selfCode", code)
                .put("receiveEnabled", false).put("peers", new JSONArray()).put("proposals", new JSONArray());
        JSONObject response = new JSONObject().put("operation", "list").put("result", "ok").put("snapshot", snapshot);
        try {
            DirectorySnapshot.parse(response.toString(), "list", FINGERPRINT);
            return true;
        } catch (ProtocolException rejected) {
            return false;
        }
    }

    private static void verifyFactory(String[] row) throws Exception {
        DirectoryCommand command;
        try {
            command = create(row);
        } catch (IllegalArgumentException rejected) {
            require("0".equals(row[4]), row[1] + " unexpectedly rejected");
            return;
        }
        require("1".equals(row[4]), row[1] + " unexpectedly accepted");
        JSONObject canonical = new JSONObject(new String(command.canonical(), StandardCharsets.UTF_8));
        require(row[5].equals(canonical.getString("op")), row[1] + " operation");
        String[] keys = {"peerId", "fingerprint", "proposalId"};
        int expectedFields = 1;
        for (int i = 0; i < keys.length; i++) {
            String value = row[i + 6];
            if (!value.isEmpty()) {
                require(value.equals(canonical.getString(keys[i])), row[1] + " field");
                expectedFields++;
            }
        }
        require(canonical.length() == expectedFields, row[1] + " canonical fields");
    }

    private static DirectoryCommand create(String[] row) {
        switch (row[5]) {
            case "list": return DirectoryCommand.list();
            case "begin": return DirectoryCommand.begin(row[6], row[7]);
            case "approve": return DirectoryCommand.decide(row[8], row[7], true);
            case "reject": return DirectoryCommand.decide(row[8], row[7], false);
            case "revoke": return DirectoryCommand.revoke(row[7]);
            default: throw new AssertionError("Fixture incorrectly marks unsupported operation");
        }
    }

    private static void require(boolean condition, String name) {
        if (!condition) throw new AssertionError("Shared contract: " + name);
    }
}
