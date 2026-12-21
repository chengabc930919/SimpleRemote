package remote;

import javafx.application.Platform;
import javafx.scene.control.*;
import javafx.scene.input.*;
import javafx.scene.layout.*;
import java.io.*;
import java.nio.charset.Charset;
import java.util.concurrent.*;
import static remote.UI.*;

final class Terminal extends BorderPane implements AutoCloseable {
    private final Profile profile;
    private final Vault vault;
    private final Screen screen = new Screen();
    private final Label status = new Label("正在加载终端…");
    private final Button reconnect = button("重新连接", this::connect);
    private final ExecutorService sender = Executors.newSingleThreadExecutor(r -> daemon(r, "terminal-input"));
    private final Charset charset;
    private volatile Connection current;
    private int columns = 80, rows = 24;
    private boolean connected;
    private volatile boolean closed;

    Terminal(Vault vault, Profile p) {
        this.vault = vault;
        profile = p;
        charset = Charset.forName(p.get("encoding", "UTF-8"));
        reconnect.setDisable(true);
        setCenter(screen.view);
        setTop(new ToolBar(new Label(p.get("type") + "   " + p.endpoint()), new Separator(),
                status, reconnect, button("复制", this::copy), button("粘贴", this::paste)));
        screen.view.addEventFilter(KeyEvent.KEY_PRESSED, e -> {
            if (e.getCode() == KeyCode.L && e.isControlDown() && !e.isAltDown()
                    && !e.isShiftDown() && !e.isMetaDown()) {
                // Send form feed to the remote line editor even on older WebKit builds.
                event("D\f");
                e.consume();
            } else if (e.getCode() == KeyCode.INSERT && (e.isControlDown() || e.isShiftDown())) {
                if (e.isControlDown()) copy(); else paste();
                e.consume();
            }
        });
        screen.view.addEventFilter(KeyEvent.KEY_TYPED, e -> {
            if ("\f".equals(e.getCharacter())) e.consume();
        });
        screen.view.setOnContextMenuRequested(e -> { paste(); e.consume(); });
        screen.start(p, this::event, this::connect);
    }

    private void copy() {
        String text = screen.selection();
        if (text.isEmpty()) return;
        ClipboardContent content = new ClipboardContent();
        content.putString(text);
        Clipboard.getSystemClipboard().setContent(content);
    }

    private void paste() {
        String text = Clipboard.getSystemClipboard().getString();
        if (text != null && (text.indexOf('\n') < 0 && text.indexOf('\r') < 0
                || confirm("多行粘贴", "内容包含换行，可能直接执行命令。继续粘贴？"))) screen.paste(text);
    }

    private void event(String msg) {
        if (closed || msg.isEmpty()) return;
        if (msg.startsWith("E")) { status.setText(msg.substring(1)); return; }
        if (msg.startsWith("R")) {
            String[] dimensions = msg.substring(1).split(",");
            columns = Integer.parseInt(dimensions[0]);
            rows = Integer.parseInt(dimensions[1]);
        }
        if (connected) send(current, msg);
    }

    private void send(Connection c, String msg) {
        int cols = columns, lines = rows;
        sender.execute(() -> {
            if (current != c) return;
            try {
                if (msg.startsWith("R")) c.resize(cols, lines);
                if (msg.startsWith("D")) {
                    c.output.write(msg.substring(1).getBytes(charset));
                    c.output.flush();
                }
            } catch (IOException ex) { c.close(); }
        });
    }

    private void connect() {
        if (closed) return;
        reconnect.setDisable(true);
        status.setText("连接中…");
        Connection c = new Connection(vault, questions);
        current = c;
        int initialCols = columns, initialRows = rows;
        pool.execute(() -> {
            String reason = "会话已结束";
            try {
                c.terminal(profile, initialCols, initialRows);
                Platform.runLater(() -> {
                    if (closed) return;
                    connected = true;
                    // A WebView layout change during the handshake could not reach the PTY yet.
                    if (columns != initialCols || rows != initialRows) send(c, "R");
                    status.setText(profile.is("SSH") ? "已连接" : "已连接 · Telnet 明文传输");
                    screen.view.requestFocus();
                    screen.focus();
                });
                Reader reader = new InputStreamReader(c.input, charset);
                char[] buf = new char[8192];
                int n;
                while (!closed && (n = reader.read(buf)) >= 0) screen.receive(buf, n);
            } catch (Exception ex) { reason = error(ex); }
            finally {
                c.close();
                String message = reason;
                Platform.runLater(() -> {
                    if (closed) return;
                    connected = false;
                    current = null;
                    status.setText("已断开");
                    screen.write("\r\n\r\n" + message.replaceAll("\\p{Cntrl}", " ") + "\r\n");
                    reconnect.setDisable(false);
                });
            }
        });
    }

    public void close() {
        closed = true;
        screen.dispose();
        sender.shutdownNow();
        Connection c = current;
        current = null;
        if (c != null) pool.execute(c::close);
    }
}
