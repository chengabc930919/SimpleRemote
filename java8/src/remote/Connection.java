package remote;

import com.jcraft.jsch.*;
import org.apache.commons.net.telnet.*;
import java.io.*;
import java.security.MessageDigest;
import java.util.Base64;
import java.util.concurrent.atomic.AtomicBoolean;

final class Connection implements AutoCloseable {
    interface Questions {
        boolean trust(String endpoint, String fingerprint) throws Exception;
        String password(String message) throws Exception;
    }
    private final Vault vault;
    private final Questions questions;
    private final AtomicBoolean closed = new AtomicBoolean();
    private volatile Session session, jump;
    private volatile TelnetClient telnet;
    private volatile ChannelShell shell;
    InputStream input;
    volatile OutputStream output;

    Connection(Vault vault, Questions questions) {
        this.vault = vault;
        this.questions = questions;
    }

    private void checkOpen() throws IOException {
        if (closed.get() || Thread.currentThread().isInterrupted()) throw new IOException("已关闭连接");
    }

    private final class Pins implements HostKeyRepository {
        private final String endpoint;
        private Exception failure;
        Pins(String endpoint) { this.endpoint = endpoint; }
        public int check(String ignored, byte[] key) {
            try {
                checkOpen();
                String fingerprint = "SHA256:" + Base64.getEncoder().withoutPadding()
                        .encodeToString(MessageDigest.getInstance("SHA-256").digest(key));
                String known = vault.snapshot().getProperty("key." + endpoint);
                if (known == null) {
                    if (!questions.trust(endpoint, fingerprint)) throw new IOException("未信任此主机");
                    checkOpen();
                    vault.pin(endpoint, fingerprint);
                } else if (!known.equals(fingerprint)) {
                    throw new IOException(endpoint + " 的主机密钥发生变化，已中止连接。请核实指纹。\n" + fingerprint);
                }
                return OK;
            } catch (Exception ex) { failure = ex; return CHANGED; }
        }
        public String getKnownHostsRepositoryID() { return "SimpleRemote"; }
        public HostKey[] getHostKey() { return new HostKey[0]; }
        public HostKey[] getHostKey(String host, String type) { return getHostKey(); }
        public void add(HostKey k, UserInfo u) {}
        public void remove(String h, String t) {}
        public void remove(String h, String t, byte[] k) {}
    }

    private Session ssh(Profile p, String host, int port, boolean gateway, String route) throws Exception {
        checkOpen();
        JSch jsch = new JSch();
        Pins pins = new Pins(p.endpoint());
        jsch.setHostKeyRepository(pins);
        String password = p.get("password");
        String identity = p.get("identity");
        if (!identity.isEmpty()) {
            jsch.addIdentity(identity);
            Identity key = jsch.getIdentityRepository().getIdentities().firstElement();
            if (key.isEncrypted()) {
                String pass = questions.password("私钥口令 · " + p);
                if (pass == null || !key.setPassphrase(pass.getBytes("UTF-8")))
                    throw new IOException("私钥口令不正确");
            }
        } else if (password.isEmpty()) {
            password = questions.password("SSH 密码 · " + p.get("user") + "@" + p.endpoint());
            if (password == null) throw new IOException("已取消登录");
        }
        Session s = jsch.getSession(p.get("user"), host, port);
        if (gateway) jump = s; else session = s;
        s.setHostKeyAlias(p.endpoint());
        s.setConfig("StrictHostKeyChecking", "yes");
        s.setConfig("PreferredAuthentications", "publickey,password,keyboard-interactive");
        if (!password.isEmpty()) s.setPassword(password);
        s.setSocketFactory(new KeepAliveSocket.Factory(route));
        s.setServerAliveInterval(KeepAliveSocket.IDLE_MS);
        s.setServerAliveCountMax(3);
        try {
            checkOpen();
            s.connect(KeepAliveSocket.CONNECT_MS);
            checkOpen();
            return s;
        } catch (Exception ex) {
            s.disconnect();
            if (pins.failure != null) throw pins.failure;
            throw ex;
        }
    }

    private void connect(Profile p, String protocol) throws Exception {
        p.validate();
        String host = p.get("host");
        int port = p.port();
        Profile gateway = p.jump(vault.snapshot());
        if (gateway != null) {
            gateway.validate();
            Session tunnel = ssh(gateway, gateway.get("host"), gateway.port(), true, protocol + " 跳板机");
            port = tunnel.setPortForwardingL("127.0.0.1", 0, host, port);
            host = "127.0.0.1";
        }
        String route = protocol + (gateway == null ? " 直连" : " 本地隧道");
        if (p.is("SSH")) ssh(p, host, port, false, route);
        else if (p.is("Telnet")) {
            TelnetClient t = new TelnetClient("xterm");
            telnet = t;
            t.setSocketFactory(new KeepAliveSocket.Factory(route));
            t.addOptionHandler(new TerminalTypeOptionHandler("xterm", false, false, true, false));
            t.addOptionHandler(new EchoOptionHandler(false, false, false, true));
            t.addOptionHandler(new SuppressGAOptionHandler(true, true, true, true));
            t.addOptionHandler(new WindowSizeOptionHandler(80, 24, true, false, true, false));
            t.setConnectTimeout(15000);
            checkOpen();
            t.connect(host, port);
            checkOpen();
        } else throw new IOException("不支持此连接类型");
    }

    void terminal(Profile p, int cols, int rows) throws Exception {
        try {
            connect(p, p.is("SSH") ? "SSH" : "Telnet");
            if (telnet != null) {
                input = telnet.getInputStream();
                output = telnet.getOutputStream();
            } else {
                shell = (ChannelShell)session.openChannel("shell");
                shell.setPtyType("xterm-256color", cols, rows, 0, 0);
                input = shell.getInputStream();
                output = shell.getOutputStream();
                shell.connect(15000);
            }
            checkOpen();
            resize(cols, rows);
        } catch (Exception ex) { close(); throw ex; }
    }

    void resize(int cols, int rows) throws IOException {
        if (shell != null && shell.isConnected()) shell.setPtySize(cols, rows, 0, 0);
        TelnetClient t = telnet;
        if (t != null && t.isConnected() && t.getLocalOptionState(TelnetOption.WINDOW_SIZE))
            t.sendSubnegotiation(new WindowSizeOptionHandler(cols, rows).startSubnegotiationLocal());
    }

    ChannelSftp files(Profile p) throws Exception {
        try {
            if (!p.is("SSH")) throw new IOException("SFTP 需要 SSH 连接");
            connect(p, "SFTP");
            ChannelSftp files = (ChannelSftp)session.openChannel("sftp");
            files.connect(15000);
            checkOpen();
            return files;
        } catch (Exception ex) { close(); throw ex; }
    }

    public void close() {
        closed.set(true);
        if (session != null) session.disconnect();
        if (telnet != null && telnet.isConnected()) {
            try { telnet.disconnect(); } catch (IOException ignored) {}
        }
        if (jump != null) jump.disconnect();
    }
}
