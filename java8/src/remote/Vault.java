package remote;

import com.sun.jna.platform.win32.Crypt32Util;
import com.sun.jna.platform.win32.WinCrypt;
import java.io.*;
import java.nio.channels.*;
import java.nio.file.*;
import java.security.*;
import java.util.*;
import javax.crypto.*;
import javax.crypto.spec.*;

/** All writes replace a complete authenticated snapshot, including the host pins. */
final class Vault implements AutoCloseable {
    private static final int LEGACY_PASSWORD = 0x53524a01;
    private static final int LEGACY_WINDOWS = 0x53524a02;
    private static final int PASSWORD = 0x53524a03;
    private static final int WINDOWS = 0x53524a04;
    private static final int KEY_BITS = 128;
    private static final SecureRandom RNG = new SecureRandom();
    private final Path file;
    private final FileChannel lock;
    private final Properties data = new Properties();
    private byte[] keyInfo;
    private int mode;
    private SecretKey key;

    static boolean requiresPassword(Path file) throws IOException {
        if (Files.notExists(file)) return false;
        try (DataInputStream in = new DataInputStream(Files.newInputStream(file))) {
            int mode = in.readInt();
            return mode == PASSWORD || mode == LEGACY_PASSWORD;
        }
    }

    Path location() { return file; }
    boolean hasPassword() { return mode == PASSWORD; }

    Vault(Path file, char[] password) throws Exception {
        this.file = file.toAbsolutePath();
        Files.createDirectories(this.file.getParent());
        lock = FileChannel.open(this.file.resolveSibling(file.getFileName() + ".lock"),
                StandardOpenOption.CREATE, StandardOpenOption.WRITE);
        try {
            if (lock.tryLock() == null) throw new IOException("此连接库已在另一个窗口打开");
            if (Files.notExists(this.file)) {
                changePassword(password);
            } else {
                boolean legacy;
                try (DataInputStream in = new DataInputStream(Files.newInputStream(this.file))) {
                    mode = in.readInt();
                    legacy = mode == LEGACY_PASSWORD || mode == LEGACY_WINDOWS;
                    if (legacy && Cipher.getMaxAllowedKeyLength("AES") < 256)
                        throw new IOException("旧连接库使用 AES-256。请先在支持 AES-256 的 Java 8 上用新版程序打开并转换，再使用此连接库。");
                    boolean protectedByPassword = mode == PASSWORD || mode == LEGACY_PASSWORD;
                    int bits = legacy ? 256 : KEY_BITS;
                    if (protectedByPassword) {
                        keyInfo = new byte[16];
                        in.readFully(keyInfo);
                        key = derive(password, keyInfo, bits);
                    } else if (mode == WINDOWS || mode == LEGACY_WINDOWS) {
                        int length = in.readInt();
                        if (length < 1 || length > 65536) throw new IOException("连接库密钥长度异常");
                        keyInfo = new byte[length];
                        in.readFully(keyInfo);
                        byte[] raw;
                        try { raw = Crypt32Util.cryptUnprotectData(keyInfo, WinCrypt.CRYPTPROTECT_UI_FORBIDDEN); }
                        catch (RuntimeException ex) { throw new IOException("当前 Windows 账户无法解锁此连接库，请使用原账户和原电脑打开", ex); }
                        try {
                            if (raw.length != bits / 8) throw new IOException("连接库密钥长度异常");
                            key = new SecretKeySpec(raw, "AES");
                        } finally { Arrays.fill(raw, (byte)0); }
                    } else throw new IOException("连接库格式不正确");
                    byte[] iv = new byte[12];
                    in.readFully(iv);
                    long remaining = Files.size(this.file) - (protectedByPassword ? 16 : 20) - keyInfo.length;
                    if (remaining < 16) throw new IOException("连接库内容不完整");
                    byte[] encrypted = new byte[Math.toIntExact(remaining)];
                    in.readFully(encrypted);
                    byte[] plain = cipher(Cipher.DECRYPT_MODE, key, iv).doFinal(encrypted);
                    try { data.load(new ByteArrayInputStream(plain)); }
                    finally { Arrays.fill(plain, (byte)0); }
                }
                // Replace only after authentication, parsing and closing the old file.
                if (legacy) changePassword(mode == LEGACY_PASSWORD ? password : new char[0]);
            }
        } catch (Exception | LinkageError ex) {
            lock.close();
            throw ex;
        }
    }

    private static SecretKey derive(char[] password, byte[] salt, int bits) throws Exception {
        if (password.length == 0) throw new IllegalArgumentException("主密码不能为空");
        PBEKeySpec spec = new PBEKeySpec(password, salt, 600000, bits);
        try {
            return new SecretKeySpec(SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256")
                    .generateSecret(spec).getEncoded(), "AES");
        } finally { spec.clearPassword(); }
    }

    private static Cipher cipher(int mode, SecretKey key, byte[] iv) throws Exception {
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        cipher.init(mode, key, new GCMParameterSpec(128, iv));
        return cipher;
    }

    synchronized void changePassword(char[] password) throws Exception {
        byte[] next;
        SecretKey newKey;
        int nextMode = password.length == 0 ? WINDOWS : PASSWORD;
        if (nextMode == WINDOWS) {
            byte[] raw = new byte[KEY_BITS / 8];
            RNG.nextBytes(raw);
            try {
                next = Crypt32Util.cryptProtectData(raw, WinCrypt.CRYPTPROTECT_UI_FORBIDDEN);
                newKey = new SecretKeySpec(raw, "AES");
            } finally { Arrays.fill(raw, (byte)0); }
        } else {
            next = new byte[16];
            RNG.nextBytes(next);
            newKey = derive(password, next, KEY_BITS);
        }
        write(data, newKey, nextMode, next);
        mode = nextMode;
        keyInfo = next;
        key = newKey;
    }

    synchronized boolean matches(char[] password) throws Exception {
        return hasPassword() && password.length > 0 &&
                MessageDigest.isEqual(key.getEncoded(), derive(password, keyInfo, KEY_BITS).getEncoded());
    }

    private void write(Properties snapshot, SecretKey key, int mode, byte[] info) throws Exception {
        if (!lock.isOpen()) throw new IOException("连接库已关闭");
        byte[] iv = new byte[12];
        RNG.nextBytes(iv);
        ByteArrayOutputStream plain = new ByteArrayOutputStream();
        snapshot.store(plain, null);
        byte[] encrypted = cipher(Cipher.ENCRYPT_MODE, key, iv).doFinal(plain.toByteArray());
        Path tmp = Files.createTempFile(file.getParent(), "sr-", ".tmp");
        try {
            try (FileOutputStream stream = new FileOutputStream(tmp.toFile());
                 DataOutputStream out = new DataOutputStream(stream)) {
                out.writeInt(mode);
                if (mode == WINDOWS) out.writeInt(info.length);
                out.write(info);
                out.write(iv);
                out.write(encrypted);
                stream.getFD().sync();
            }
            Files.move(tmp, file, StandardCopyOption.ATOMIC_MOVE, StandardCopyOption.REPLACE_EXISTING);
        } finally { Files.deleteIfExists(tmp); }
    }

    synchronized Properties snapshot() { return (Properties)data.clone(); }

    synchronized void update(java.util.function.Consumer<Properties> edit) throws Exception {
        Properties next = snapshot();
        edit.accept(next);
        write(next, key, mode, keyInfo);
        data.clear();
        data.putAll(next);
    }

    synchronized void pin(String host, String hash) throws Exception {
        String name = "key." + host;
        String old = data.getProperty(name);
        if (old == null) update(p -> p.setProperty(name, hash));
        else if (!old.equals(hash)) throw new IOException("主机密钥已改变");
    }

    public synchronized void close() throws IOException {
        lock.close();
        data.clear();
        key = null;
    }
}
