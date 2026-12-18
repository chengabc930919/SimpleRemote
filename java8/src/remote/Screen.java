package remote;

import javafx.concurrent.Worker;
import javafx.scene.web.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.function.Consumer;

final class Screen {
    private static final String XTERM = "/META-INF/resources/webjars/xterm/4.19.0/";
    final WebView view = new WebView();
    final WebEngine engine = view.getEngine();
    private boolean disposed;

    private static String resource(String path) {
        try (Scanner sc = new Scanner(Screen.class.getResourceAsStream(path), "UTF-8")) {
            return sc.useDelimiter("\\A").next();
        }
    }

    static String encode(String s) {
        return Base64.getEncoder().encodeToString(s.getBytes(StandardCharsets.UTF_8));
    }

    void start(Profile p, Consumer<String> event, Runnable ready) {
        view.setContextMenuEnabled(false);
        engine.setOnAlert(e -> event.accept(e.getData()));
        engine.getLoadWorker().stateProperty().addListener((o, old, state) -> {
            if (disposed) return;
            if (state == Worker.State.FAILED) event.accept("E终端页面加载失败");
            if (state != Worker.State.SUCCEEDED) return;
            try {
                engine.executeScript(resource(XTERM + "lib/xterm.js"));
                engine.executeScript("init(" + Integer.parseInt(p.get("size", "15")) + ","
                        + "浅色".equals(p.get("scheme")) + ",'" + encode(p.get("font", "新宋体")) + "')");
                ready.run();
            } catch (RuntimeException e) { event.accept("E" + e); }
        });
        String html = resource("/terminal.html").replace("</head>",
                "<style>" + resource(XTERM + "css/xterm.css") + "</style></head>");
        engine.loadContent(html);
    }

    void write(String data) { engine.executeScript("display('" + encode(data) + "')"); }
    void paste(String data) { engine.executeScript("paste('" + encode(data) + "')"); }
    String selection() { return String.valueOf(engine.executeScript("term.getSelection()")); }
    void dispose() { disposed = true; engine.setOnAlert(null); engine.load(null); }
}
