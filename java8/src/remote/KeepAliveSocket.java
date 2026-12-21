package remote;

import com.sun.jna.Native;
import com.sun.jna.Platform;
import com.sun.jna.Pointer;
import com.sun.jna.win32.StdCallLibrary;
import java.io.*;
import java.lang.reflect.Field;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.time.LocalDateTime;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;

/** Configure the actual outgoing socket without a local relay or machine-wide settings. */
final class KeepAliveSocket extends Socket {
    static final int IDLE_MS = 15000;
    static final int CONNECT_MS = 18000;
    private static final int PROBE_MS = 3000;
    private final String route;
    private final AtomicBoolean ended = new AtomicBoolean();
    private volatile long lastRead, lastWrite;
    private volatile int readTimeouts;

    // Commons Net connects the unbound socket itself. JSch requests a connected socket.
    static final class Factory extends org.apache.commons.net.DefaultSocketFactory
            implements com.jcraft.jsch.SocketFactory {
        private final String route;
        Factory(String route) { this.route = route; }
        @Override public Socket createSocket() { return new KeepAliveSocket(route); }
        @Override public Socket createSocket(String host, int port) throws IOException {
            Socket socket = createSocket();
            socket.connect(new InetSocketAddress(host, port), CONNECT_MS);
            return socket;
        }
        public InputStream getInputStream(Socket socket) throws IOException { return socket.getInputStream(); }
        public OutputStream getOutputStream(Socket socket) throws IOException { return socket.getOutputStream(); }
    }

    private KeepAliveSocket(String route) { this.route = route; }

    @Override public void connect(SocketAddress address, int timeout) throws IOException {
        try {
            super.connect(address, timeout);
        } catch (IOException ex) {
            log(route + " 连接失败 " + ex.getClass().getSimpleName());
            try { super.close(); } catch (IOException ignored) {}
            throw ex;
        }
        lastRead = lastWrite = System.nanoTime();
        String result;
        try {
            setKeepAlive(true);
            result = "SO_KEEPALIVE 已开启，使用系统间隔";
            if (Platform.isWindows()) {
                try {
                    int error = Windows.apply(super.getInputStream());
                    result = error == 0 ? "TCP 保活已应用 idle=" + IDLE_MS / 1000 + "s interval=" + PROBE_MS / 1000 + "s"
                            : result + "，WSAIoctl 错误 " + error;
                } catch (Exception | LinkageError ex) {
                    result += "，自定义间隔不可用 " + ex.getClass().getSimpleName();
                }
            }
        } catch (Exception | LinkageError ex) {
            result = "TCP 保活未开启 " + ex.getClass().getSimpleName();
        }
        log(id() + " 连接建立 " + result);
    }

    private interface Windows extends StdCallLibrary {
        Windows API = Native.load("Ws2_32", Windows.class);
        int WSAIoctl(Pointer socket, int code, int[] input, int length, Pointer output, int size,
                     int[] returned, Pointer overlapped, Pointer completion);

        static Pointer handle(InputStream input) throws Exception {
            // JDK 8 on Windows stores SOCKET in FileDescriptor.fd, not the disk file handle.
            FileDescriptor descriptor = ((FileInputStream)input).getFD();
            Field fd = FileDescriptor.class.getDeclaredField("fd");
            fd.setAccessible(true);
            int value = fd.getInt(descriptor);
            if (value == -1) throw new SocketException("Invalid socket");
            return Pointer.createConstant(Integer.toUnsignedLong(value));
        }

        static int apply(InputStream input) throws Exception {
            int[] values = {1, IDLE_MS, PROBE_MS};
            int rc = API.WSAIoctl(handle(input), 0x98000004, values, 12, null, 0, new int[1], null, null);
            if (rc == 0) return 0;
            int error = Native.getLastError();
            return error == 0 ? rc : error;
        }
    }

    @Override public InputStream getInputStream() throws IOException {
        return new FilterInputStream(super.getInputStream()) {
            private int received(int n) {
                if (n < 0) end("对端关闭 EOF");
                else {
                    lastRead = System.nanoTime();
                    readTimeouts = 0;
                }
                return n;
            }
            @Override public int read() throws IOException {
                try { return received(in.read()); }
                catch (IOException e) { failed("接收", e); throw e; }
            }
            @Override public int read(byte[] b, int off, int len) throws IOException {
                try { return received(in.read(b, off, len)); }
                catch (IOException e) { failed("接收", e); throw e; }
            }
        };
    }

    @Override public OutputStream getOutputStream() throws IOException {
        return new FilterOutputStream(super.getOutputStream()) {
            @Override public void write(int b) throws IOException {
                try { out.write(b); lastWrite = System.nanoTime(); }
                catch (IOException e) { failed("发送", e); throw e; }
            }
            @Override public void write(byte[] b, int off, int len) throws IOException {
                try { out.write(b, off, len); lastWrite = System.nanoTime(); }
                catch (IOException e) { failed("发送", e); throw e; }
            }
        };
    }

    private void failed(String direction, IOException ex) {
        // JSch uses normal read timeouts to send its own SSH keepalive requests.
        if (ex instanceof SocketTimeoutException) {
            readTimeouts++;
            return;
        }
        String reason = String.valueOf(ex.getMessage()).contains("Connection reset")
                ? "连接重置 RST" : ex.getClass().getSimpleName();
        end(direction + "异常 " + reason);
    }

    @Override public void close() throws IOException {
        if (isConnected()) end("本地关闭");
        super.close();
    }

    private String id() { return route + " 本机端口=" + getLocalPort(); }

    private void end(String reason) {
        if (!ended.compareAndSet(false, true)) return;
        long now = System.nanoTime();
        log(id() + " 连接断开 " + reason + " 上行空闲=" + TimeUnit.NANOSECONDS.toSeconds(now - lastWrite)
                + "s 下行空闲=" + TimeUnit.NANOSECONDS.toSeconds(now - lastRead) + "s 连续读超时=" + readTimeouts);
    }

    private static synchronized void log(String message) {
        try {
            Path dir = Files.createDirectories(Paths.get(System.getProperty("java.io.tmpdir"), "SimpleRemote8"));
            Path file = dir.resolve("proxy.log");
            boolean rotate = Files.exists(file) && Files.size(file) >= 300 * 1024;
            byte[] line = (LocalDateTime.now() + " " + message + System.lineSeparator()).getBytes(StandardCharsets.UTF_8);
            Files.write(file, line, StandardOpenOption.CREATE, LinkOption.NOFOLLOW_LINKS,
                    rotate ? StandardOpenOption.TRUNCATE_EXISTING : StandardOpenOption.APPEND);
        } catch (Exception ignored) { /* Diagnostics must never prevent connecting or closing. */ }
    }
}
