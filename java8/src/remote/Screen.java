package remote;

import javafx.application.Platform;
import javafx.concurrent.Worker;
import javafx.scene.web.*;
import netscape.javascript.JSObject;
import java.io.*;
import java.util.*;
import java.util.function.Consumer;

final class Screen {
    private static final String XTERM = "/META-INF/resources/webjars/xterm/4.19.0/";
    private static final String POLYFILLS = "/META-INF/resources/webjars/core-js-bundle/3.49.0/minified.js";
    final WebView view = new WebView();
    final WebEngine engine = view.getEngine();
    private JSObject window, term;
    private static final int MAX_PENDING = 32768;
    private final StringBuilder pending = new StringBuilder();
    private boolean writing;
    private boolean disposed;

    private static String resource(String path) {
        try (Scanner sc = new Scanner(Screen.class.getResourceAsStream(path), "UTF-8")) {
            return sc.useDelimiter("\\A").next();
        }
    }

    void start(Profile p, Consumer<String> event, Runnable ready) {
        view.setContextMenuEnabled(false);
        engine.setOnAlert(e -> {
            if ("W".equals(e.getData())) written();
            else event.accept(e.getData());
        });
        engine.getLoadWorker().stateProperty().addListener((o, old, state) -> {
            if (disposed) return;
            if (state == Worker.State.FAILED) event.accept("E终端页面加载失败");
            if (state != Worker.State.SUCCEEDED) return;
            String step = "加载兼容脚本";
            try {
                engine.executeScript(resource(POLYFILLS));
                step = "加载 xterm.js";
                engine.executeScript(resource("/xterm-es5.js"));
                step = "初始化终端";
                window = (JSObject)engine.executeScript("window");
                window.call("init", Integer.parseInt(p.get("size", Profile.DEFAULT_TERMINAL_SIZE)),
                        "浅色".equals(p.get("scheme")), p.get("font", "新宋体"));
                term = (JSObject)window.getMember("term");
            } catch (RuntimeException e) {
                event.accept("E" + step + "失败（Java " + System.getProperty("java.version") + "）" + e);
                return;
            }
            ready.run();
        });
        String html = resource("/terminal.html").replace("</head>",
                "<style>" + resource(XTERM + "css/xterm.css") + "</style></head>");
        engine.loadContent(html);
    }

    // Only the reader may wait. One batch is being parsed while the next fills.
    synchronized void receive(char[] data, int length) throws InterruptedException {
        int offset = 0;
        while (offset < length) {
            while (!disposed && pending.length() >= MAX_PENDING) wait();
            if (disposed) return;
            int count = Math.min(length - offset, MAX_PENDING - pending.length());
            pending.append(data, offset, count);
            offset += count;
            schedule();
        }
    }

    // Keep the disconnect message behind the last network data without blocking JavaFX.
    synchronized void write(String data) {
        if (disposed) return;
        pending.append(data);
        schedule();
    }

    private void schedule() {
        if (writing || pending.length() == 0) return;
        writing = true;
        Platform.runLater(this::flush);
    }

    private void flush() {
        String text;
        synchronized (this) {
            if (disposed) return;
            text = pending.toString();
            pending.setLength(0);
            notifyAll();
        }
        try {
            window.call("display", text);
        } catch (RuntimeException ex) {
            written();
            throw ex;
        }
    }

    private synchronized void written() {
        writing = false;
        schedule();
    }

    void focus() { term.call("focus"); }
    void paste(String data) { if (term != null) term.call("paste", data); }
    String selection() { return term == null ? "" : (String)term.call("getSelection"); }
    void dispose() {
        synchronized (this) {
            disposed = true;
            pending.setLength(0);
            notifyAll();
        }
        engine.setOnAlert(null);
        term = window = null;
        engine.load(null);
    }
}
