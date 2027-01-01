import org.orbireach.mobile.core.DeviceCsr;
import org.orbireach.mobile.core.DirectoryCommand;
import org.orbireach.mobile.core.PrivateDirectoryClient;
import java.io.IOException;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicReference;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.security.GeneralSecurityException;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.Provider;
import java.security.Security;
import java.security.spec.ECGenParameterSpec;
import javax.net.ssl.SSLException;

/** 进程间使用一次性软件密钥，不访问真实设备身份。 */
public final class MobileTransportProbe {
    private static Provider provider() throws Exception {
        if (!"1".equals(System.getenv("ORBIREACH_TEST_CONSCRYPT"))) return null;
        Class<?> type = Class.forName("org.conscrypt.Conscrypt");
        Object builder = type.getMethod("newProviderBuilder").invoke(null);
        builder.getClass().getMethod("setName", String.class).invoke(builder, "OrbiReachTestTLS");
        builder.getClass().getMethod("provideTrustManager", boolean.class).invoke(builder, true);
        Provider provider = (Provider) builder.getClass().getMethod("build").invoke(builder);
        if (Security.getProvider(provider.getName()) != null) throw new AssertionError("Global provider");
        System.out.println("PASS application-scoped provider ready");
        return provider;
    }

    private static void denied(PrivateDirectoryClient.Profile profile, KeyPair key, Provider provider) throws Exception {
        try {
            PrivateDirectoryClient.connect(profile, key, provider).close();
            throw new AssertionError("invalid endpoint accepted");
        } catch (GeneralSecurityException | SSLException expected) {
            // 必须在目录操作之前拒绝。
        }
    }

    private static void reportReceipt(String raw, String operation, String identity, boolean rejected) throws Exception {
        if ("1".equals(System.getenv("ORBIREACH_TEST_PROFILE"))) {
            Class.forName("org.orbireach.mobile.MobileDirectoryProbe")
                    .getMethod("checkReceipt", String.class, String.class, String.class, boolean.class)
                    .invoke(null, raw, operation, identity, rejected);
        }
        System.out.println((rejected ? "REJECTED " : "DIRECTORY ") + raw);
    }

    /** 使用隔离的回环 TCP fixture，验证 TLS 握手未完成时取消能主动结束阻塞。 */
    private static void cancelHandshake(KeyPair key, byte[] root, byte[] cert, String fingerprint,
                                        Provider provider) throws Exception {
        InetAddress loopback = InetAddress.getByName("127.0.0.1");
        AtomicReference<Socket> tracked = new AtomicReference<>();
        try (ServerSocket stalled = new ServerSocket(0, 1, loopback)) {
            stalled.setSoTimeout(2500);
            PrivateDirectoryClient.Profile profile = new PrivateDirectoryClient.Profile(
                    "127.0.0.1", stalled.getLocalPort(), "orbireach.test", root, cert, fingerprint);
            FutureTask<PrivateDirectoryClient> task = new FutureTask<>(
                    () -> PrivateDirectoryClient.connect(profile, key, provider, tracked::set));
            Thread worker = new Thread(task, "cancelled-handshake-probe");
            worker.start();
            try (Socket accepted = stalled.accept()) {
                if (!accepted.getInetAddress().isLoopbackAddress() || tracked.get() == null) {
                    throw new AssertionError("fixture did not register loopback socket");
                }
                tracked.get().close();
                try (PrivateDirectoryClient unexpected = task.get(2, TimeUnit.SECONDS)) {
                    throw new AssertionError("cancelled handshake returned " + unexpected.fingerprint());
                } catch (ExecutionException expected) {
                    if (!(expected.getCause() instanceof IOException)) throw expected;
                }
            } finally {
                Socket raw = tracked.get();
                if (raw != null) raw.close();
                worker.join(2500);
            }
            if (worker.isAlive()) throw new AssertionError("cancelled handshake worker blocked");
        }
        System.out.println("PASS cancellation interrupted real TLS handshake");
    }

    public static void main(String[] args) throws Exception {
        Provider provider = provider();
        KeyPairGenerator generator = KeyPairGenerator.getInstance("EC");
        generator.initialize(new ECGenParameterSpec("secp256r1"));
        KeyPair key = generator.generateKeyPair();
        DeviceCsr request = DeviceCsr.prepare(key);
        Files.write(Paths.get(args[0]), request.encoded());
        String approval = request.requestDigest + "\n" + request.publicKeyFingerprint;
        Files.write(Paths.get(args[0] + ".approval"), approval.getBytes(StandardCharsets.US_ASCII));
        for (int i = 0; i < 200 && !Files.exists(Paths.get(args[1])); i++) Thread.sleep(50);
        byte[] cert = Files.readAllBytes(Paths.get(args[1]));
        byte[] root = Files.readAllBytes(Paths.get(args[2]));
        String fp = request.publicKeyFingerprint;
        int port = Integer.parseInt(args[3]);
        String route = args.length > 4 ? args[4] : "127.0.0.1";
        if ("1".equals(System.getenv("ORBIREACH_TEST_PROFILE"))) {
            Class.forName("org.orbireach.mobile.MobileDirectoryProbe")
                    .getMethod("checkProfile", KeyPair.class, byte[].class, byte[].class, int.class, byte[].class)
                    .invoke(null, key, root, cert, port, Files.readAllBytes(Paths.get(args[2] + ".expired")));
        }
        cancelHandshake(key, root, cert, fp, provider);
        denied(new PrivateDirectoryClient.Profile(route, port, "wrong.test", root, cert, fp), key, provider);
        System.out.println("PASS wrong service name denied");
        byte[] other = Files.readAllBytes(Paths.get(args[2] + ".other"));
        denied(new PrivateDirectoryClient.Profile(route, port, "orbireach.test", other, cert, fp), key, provider);
        System.out.println("PASS wrong service root denied");
        PrivateDirectoryClient.Profile valid = new PrivateDirectoryClient.Profile(route, port, "orbireach.test", root, cert, fp);
        java.util.List<PrivateDirectoryClient.Phase> phases = new java.util.ArrayList<>();
        try (PrivateDirectoryClient client = PrivateDirectoryClient.connect(valid, key, provider, socket -> {}, phases::add)) {
            if (!phases.equals(java.util.Arrays.asList(PrivateDirectoryClient.Phase.TCP,
                    PrivateDirectoryClient.Phase.TLS, PrivateDirectoryClient.Phase.LOGIN))) {
                throw new AssertionError("Expected connection phase order");
            }
            System.out.println("PASS real TLS connection phase sequence");
            for (int i = 0; i < 2; i++) {
                reportReceipt(client.list(), "list", fp, false);
                Thread.sleep(500);
            }
            String bad = client.exchange(DirectoryCommand.begin("00000000000000000000000000000000",
                    "1111111111111111111111111111111111111111111111111111111111111111"));
            reportReceipt(bad, "begin", fp, true);
        }
        denied(new PrivateDirectoryClient.Profile("8.8.8.8", port, "orbireach.test", root, cert, fp), key, provider);
        System.out.println("PASS public route denied");
    }
}
