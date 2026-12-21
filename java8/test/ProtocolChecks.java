package remote;

import com.jcraft.jsch.ChannelSftp;
import com.sun.jna.Function;
import com.sun.jna.NativeLibrary;
import com.sun.jna.Pointer;
import java.io.*;
import java.lang.reflect.Field;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicInteger;
import javax.crypto.*;
import javax.crypto.spec.*;

final class ProtocolChecks {
    private static final AtomicInteger trusted = new AtomicInteger();
    private static final Connection.Questions answers = new Connection.Questions() {
        public boolean trust(String endpoint, String fingerprint) {
            assert fingerprint.startsWith("SHA256:");
            trusted.incrementAndGet();
            return true;
        }
        public String password(String message) { throw new AssertionError("Unexpected password prompt"); }
    };

    static void run() throws Exception {
        java.security.Security.addProvider(new org.bouncycastle.jce.provider.BouncyCastleProvider());
        if (System.getenv("SR_TEST_KEEPALIVE") != null) keepAlive();
        Path dir = Files.createTempDirectory("sr-checks");
        Path path = dir.resolve("test.vault");
        char[] first = UUID.randomUUID().toString().toCharArray();
        char[] second = UUID.randomUUID().toString().toCharArray();
        legacyVault(dir.resolve("old-password.vault"), first);
        legacyVault(dir.resolve("old-windows.vault"), new char[0]);
        Path auto = dir.resolve("windows.vault");
        String marker = UUID.randomUUID().toString();
        assert !Vault.requiresPassword(auto);
        try (Vault v = new Vault(auto, new char[0])) {
            v.update(d -> d.setProperty("preserve", marker));
            assert !v.hasPassword();
        }
        assert !new String(Files.readAllBytes(auto), StandardCharsets.ISO_8859_1).contains(marker);
        try (Vault v = new Vault(auto, new char[0])) {
            assert marker.equals(v.snapshot().getProperty("preserve"));
            v.changePassword(first);
        }
        assert Vault.requiresPassword(auto);
        try (Vault v = new Vault(auto, first)) {
            assert v.matches(first) && !v.matches(second);
            assert marker.equals(v.snapshot().getProperty("preserve"));
            v.changePassword(new char[0]);
        }
        assert !Vault.requiresPassword(auto);
        try (Vault v = new Vault(auto, new char[0])) {
            assert marker.equals(v.snapshot().getProperty("preserve"));
        }
        System.out.println("Windows DPAPI and optional password OK");
        Profile p = new Profile().set("type", "SSH").set("name", "测试机").set("host", "127.0.0.1")
                .set("port", "22").set("user", "test").set("password", UUID.randomUUID().toString());
        try (Vault v = new Vault(path, first)) {
            Profile dirs = new Profile().set("localDir", dir.toString()).set("remoteDir", "/var");
            assert Browser.initialDirectory(dirs, false, "other").equals(dir.toString());
            assert Browser.initialDirectory(dirs, true, "/tmp").equals("/var");
            assert Browser.initialDirectory(dirs.set("remoteDir", ""), true, "/tmp").equals("~");
            assert Browser.initialDirectory(new Profile(), true, "/tmp|/opt").equals("/tmp");
            v.update(p::save);
            assert !new String(Files.readAllBytes(path), StandardCharsets.ISO_8859_1).contains(p.get("password"));
            try (Vault ignored = new Vault(path, first)) { throw new AssertionError("Lock"); }
            catch (java.nio.channels.OverlappingFileLockException expected) {}
            catch (IOException expected) { assert expected.getMessage().contains("另一个窗口"); }
            v.changePassword(second);
        }
        try (Vault ignored = new Vault(path, first)) { throw new AssertionError("Password"); }
        catch (AEADBadTagException expected) {}
        try (Vault v = new Vault(path, second)) {
            assert Profile.all(v.snapshot()).get(0).fields.equals(p.fields);
            Properties defaults = new Properties();
            Profile template = new Profile().set("type", "SSH").set("font", "Consolas").set("password", "unused");
            template.saveDefaults(defaults);
            assert defaults.size() == 1;
            assert "Consolas".equals(p.set("inherit", "true").effective(defaults).get("font"));
            assert p.effective(defaults).get("password").equals(p.get("password"));
            assert Rdp.settings(p).stream().noneMatch(s -> s.contains(p.get("password")));
            for (String invalid : Arrays.asList("../x", "a\\b", "abc:*", "..", "aux.txt", "a ", "a?", "a/b")) {
                try { Transfers.name(invalid); throw new AssertionError(invalid); }
                catch (IOException expected) {}
            }
            System.out.println("Vault, profile, RDP and filename checks OK");
            telnet(v);
            if (System.getenv("SR_TEST_PORT") != null) ssh(v, dir, p);
        }
        byte[] bytes = Files.readAllBytes(path);
        bytes[bytes.length - 1] ^= 1;
        Files.write(path, bytes);
        try (Vault ignored = new Vault(path, second)) { throw new AssertionError("Tamper"); }
        catch (AEADBadTagException expected) {}
    }

    private static void legacyVault(Path path, char[] password) throws Exception {
        boolean locked = password.length != 0;
        boolean limited = Cipher.getMaxAllowedKeyLength("AES") < 256;
        try (DataOutputStream out = new DataOutputStream(Files.newOutputStream(path))) {
            out.writeInt(locked ? 0x53524a01 : 0x53524a02);
            if (!limited) {
                java.security.SecureRandom random = new java.security.SecureRandom();
                byte[] key;
                if (locked) {
                    byte[] salt = new byte[16];
                    random.nextBytes(salt);
                    out.write(salt);
                    key = SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256")
                            .generateSecret(new PBEKeySpec(password, salt, 600000, 256)).getEncoded();
                } else {
                    key = new byte[32];
                    random.nextBytes(key);
                    byte[] blob = com.sun.jna.platform.win32.Crypt32Util.cryptProtectData(key);
                    out.writeInt(blob.length);
                    out.write(blob);
                }
                byte[] iv = new byte[12];
                random.nextBytes(iv);
                out.write(iv);
                Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
                cipher.init(Cipher.ENCRYPT_MODE, new SecretKeySpec(key, "AES"), new GCMParameterSpec(128, iv));
                out.write(cipher.doFinal("key.host=trusted\n".getBytes(StandardCharsets.UTF_8)));
            }
        }
        assert Vault.requiresPassword(path) == locked;
        byte[] original = Files.readAllBytes(path);
        if (limited) {
            try (Vault ignored = new Vault(path, password)) { throw new AssertionError("AES limit"); }
            catch (IOException expected) { assert expected.getMessage().contains("AES-256"); }
            assert Arrays.equals(original, Files.readAllBytes(path));
            return;
        }
        if (locked) {
            try (Vault ignored = new Vault(path, new char[]{'x'})) { throw new AssertionError("Password"); }
            catch (AEADBadTagException expected) {}
            assert Arrays.equals(original, Files.readAllBytes(path));
        }
        try (Vault v = new Vault(path, password)) {
            assert v.hasPassword() == locked && v.matches(password) == locked;
            assert "trusted".equals(v.snapshot().getProperty("key.host"));
        }
        assert Files.readAllBytes(path)[3] == (locked ? 3 : 4);
        try (Vault v = new Vault(path, password)) {
            assert "trusted".equals(v.snapshot().getProperty("key.host"));
        }
    }

    // Windows 10 1709+ supports reading the effective TCP_KEEPIDLE and TCP_KEEPINTVL.
    private static void keepAlive() throws Exception {
        try (ServerSocket listener = new ServerSocket(0, 1, InetAddress.getByName("127.0.0.1"));
             Socket client = new KeepAliveSocket.Factory("TCP 测试").createSocket("127.0.0.1", listener.getLocalPort());
             Socket peer = listener.accept()) {
            assert client.getKeepAlive();
            Field wrapped = FilterInputStream.class.getDeclaredField("in");
            wrapped.setAccessible(true);
            FileDescriptor descriptor = ((FileInputStream)wrapped.get(client.getInputStream())).getFD();
            Field fd = FileDescriptor.class.getDeclaredField("fd");
            fd.setAccessible(true);
            Pointer socket = Pointer.createConstant(Integer.toUnsignedLong(fd.getInt(descriptor)));
            Function get = NativeLibrary.getInstance("Ws2_32").getFunction("getsockopt", Function.ALT_CONVENTION);
            for (int option : new int[]{3, 17}) {
                int[] seconds = new int[1];
                int rc = get.invokeInt(new Object[]{socket, 6, option, seconds, new int[]{4}});
                assert rc == 0 && seconds[0] == (option == 3 ? 15 : 3) : option + " = " + seconds[0];
            }
            peer.setSoLinger(true, 0);
            peer.close();
            client.setSoTimeout(3000);
            try { client.getInputStream().read(); throw new AssertionError("Expected reset"); }
            catch (SocketException expected) { assert expected.getMessage().contains("reset"); }
            System.out.println("Windows TCP keepalive 15s/3s and reset OK");
        }
    }

    private static void telnet(Vault v) throws Exception {
        try (ServerSocket server = new ServerSocket(0, 1, InetAddress.getByName("127.0.0.1"));
             Connection c = new Connection(v, answers)) {
            FutureTask<Void> task = new FutureTask<>(() -> {
                try (Socket client = server.accept()) {
                    client.setSoTimeout(5000);
                    client.getOutputStream().write("test-ok\r\n".getBytes("UTF-8"));
                    int ch;
                    while ((ch = client.getInputStream().read()) >= 0) if (ch == 'X') return null;
                    throw new AssertionError("No Telnet input");
                }
            });
            UI.daemon(task, "loopback").start();
            c.terminal(new Profile().set("type", "Telnet").set("name", "local").set("host", "127.0.0.1")
                    .set("port", "" + server.getLocalPort()), 90, 30);
            assert "test-ok".equals(new BufferedReader(new InputStreamReader(c.input, "UTF-8")).readLine());
            c.output.write('X');
            c.output.flush();
            task.get(6, TimeUnit.SECONDS);
            System.out.println("Telnet loopback OK");
        }
    }

    private static void ssh(Vault v, Path dir, Profile p) throws Exception {
        p.set("port", System.getenv("SR_TEST_PORT")).set("password", System.getenv("SR_TEST_PASS"));
        try (Connection c = new Connection(v, answers)) {
            c.terminal(p, 90, 30);
            BufferedReader reader = new BufferedReader(new InputStreamReader(c.input, "UTF-8"));
            assert "remote-ready".equals(reader.readLine());
            if (System.getenv("SR_TEST_KEEPALIVE") != null) Thread.sleep(17000);
            c.output.write("你好\n".getBytes("UTF-8"));
            c.output.flush();
            String reply = reader.readLine();
            assert "你好".equals(reply) : "Shell echo = " + reply;
        }
        assert trusted.get() == 1;
        Profile jump = new Profile();
        jump.fields.putAll(p.fields);
        jump.set("port", System.getenv("SR_TEST_JUMP")).set("type", "跳板机");
        v.update(d -> { jump.save(d); d.setProperty("defaultJump", jump.id); });
        p.set("jump", "default");
        try (Connection c = new Connection(v, answers)) {
            ChannelSftp sftp = c.files(p);
            assert trusted.get() == 2;
            if (System.getenv("SR_TEST_KEEPALIVE") != null) Thread.sleep(17000);
            Transfers t = new Transfers(sftp, n -> {});
            Path from = dir.resolve("source"), to = dir.resolve("dest");
            Files.createDirectories(from.resolve("empty"));
            byte[] data = new byte[150000];
            new Random().nextBytes(data);
            Files.write(from.resolve("中文.txt"), data);
            t.upload(from, "/dir", false);
            t.download("/dir", to, false);
            assert Files.isDirectory(to.resolve("empty"));
            assert Arrays.equals(data, Files.readAllBytes(to.resolve("中文.txt")));
            try { t.upload(from, "/dir", false); throw new AssertionError("Overwrite"); }
            catch (FileAlreadyExistsException expected) {}
            t.upload(from, "/dir", true);
            sftp.rename("/dir", "/new");
            Transfers.deleteRemote(sftp, "/new");
            assert Transfers.entries(sftp, "/").isEmpty();
        }
        v.update(d -> d.setProperty("key." + p.endpoint(), "mismatch"));
        try (Connection c = new Connection(v, answers)) {
            c.files(p.set("jump", ""));
            throw new AssertionError("Untrusted host connected");
        } catch (IOException expected) { assert expected.getMessage().contains("密钥"); }
        assert trusted.get() == 2;
        System.out.println("SSH, key pinning, jump host and SFTP round trip OK");
    }
}
