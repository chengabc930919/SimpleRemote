package remote;

import javafx.animation.PauseTransition;
import javafx.application.Platform;
import javafx.scene.Scene;
import javafx.scene.web.WebEngine;
import javafx.scene.web.WebView;
import javafx.stage.Stage;
import javafx.util.Duration;
import java.nio.file.Files;

/** Measure the same terminal over loopback SSH, both direct and forwarded. */
final class LatencyChecks {
    static void run(Stage stage) {
        try {
            Vault vault = new Vault(Files.createTempDirectory("sr-latency").resolve("test.vault"), new char[0]);
            Profile target = profile("SSH", "SR_TEST_PORT");
            Profile jump = profile("跳板机", "SR_TEST_JUMP");
            vault.pin(target.endpoint(), System.getenv("SR_TEST_PIN"));
            vault.pin(jump.endpoint(), System.getenv("SR_LATENCY_JUMP_PIN"));
            vault.update(jump::save);
            connect(stage, vault, target, jump.id);
        } catch (Exception e) { throw new RuntimeException(e); }
    }

    private static Profile profile(String type, String port) {
        return new Profile().set("type", type).set("name", type).set("host", "127.0.0.1")
                .set("port", System.getenv(port)).set("user", "test").set("password", System.getenv("SR_TEST_PASS"));
    }

    private static void connect(Stage stage, Vault vault, Profile target, String next) {
        long started = System.nanoTime();
        String route = next == null ? "jump" : "direct";
        Terminal terminal = new Terminal(vault, target);
        stage.setOpacity(0);
        stage.setScene(new Scene(terminal, 1100, 710));
        stage.show();
        WebEngine engine = ((WebView)terminal.getCenter()).getEngine();
        PauseTransition poll = new PauseTransition(Duration.millis(100));
        poll.setOnFinished(e -> {
            Object result = engine.executeScript(
                    "if(window.term && !window.samples && term.buffer.active.getLine(0).translateToString(true)==='remote-ready'){" +
                    "var samples=[], start, arrived, send=function(){start=performance.now();term.paste('\\x05')};" +
                    "var original=display;display=function(s){arrived=performance.now();original(s)};" +
                    "term.onRender(function(){var n=samples.length;" +
                    "if(n>=48 || term.buffer.active.getLine(0).translateToString(true).slice(0,8)!=='frame'+('00'+n).slice(-3))return;" +
                    "samples.push([arrived-start,performance.now()-start]);if(n<47)setTimeout(send,20)});send();'ready'}" +
                    "else if(window.samples && samples.length===48) term.options.rendererType+' '+[0,1,2,3].map(function(k){" +
                    "return [0,1].map(function(j){return samples.slice(4).filter(function(s,i){return i%4===k})" +
                    ".map(function(s){return Math.round(s[j])}).sort(function(a,b){return a-b})[5]}).join('/')}).join(' ');else ''");
            if ("ready".equals(result)) {
                System.out.println(route + " create to remote-ready ms (100 ms polling): " +
                        (System.nanoTime() - started) / 1_000_000);
            }
            if ("ready".equals(result) || "".equals(result)) { poll.playFromStart(); return; }
            System.out.println(route +
                    " arrival/render ms (listing, open, page, exit): " + result);
            terminal.close();
            if (next != null) connect(stage, vault, target.set("jump", next), null);
            else {
                try { vault.close(); } catch (Exception ex) { throw new RuntimeException(ex); }
                Platform.exit();
            }
        });
        poll.play();
    }
}
