package remote;

import javafx.application.Application;
import javafx.application.Platform;
import javafx.scene.Scene;
import javafx.scene.control.*;
import javafx.scene.input.KeyCode;
import javafx.scene.input.KeyEvent;
import javafx.stage.Stage;
import javafx.animation.PauseTransition;
import javafx.util.Duration;

public class Checks extends Application {
    public static void main(String[] args) throws Exception {
        UI.daemon(() -> {
            try { Thread.sleep(90000); } catch (InterruptedException ignored) { return; }
            fail(new AssertionError("Checks timed out"));
        }, "test-timeout").start();
        if (System.getenv("SR_LATENCY_JUMP_PIN") != null)
            java.security.Security.addProvider(new org.bouncycastle.jce.provider.BouncyCastleProvider());
        else ProtocolChecks.run();
        launch(args);
    }

    private static void fail(Throwable ex) {
        ex.printStackTrace();
        System.exit(1);
    }

    public void start(Stage stage) {
        Thread.setDefaultUncaughtExceptionHandler((t, e) -> fail(e));
        UI.owner = stage;
        Platform.setImplicitExit(false);
        if (System.getenv("SR_LATENCY_JUMP_PIN") != null) {
            LatencyChecks.run(stage);
            return;
        }
        UI.Form form = new UI.Form();
        form.secret("主密码", "");
        Platform.runLater(() -> {
            javafx.scene.control.DialogPane pane = (javafx.scene.control.DialogPane) form.getScene().getRoot();
            assert ((Stage)pane.getScene().getWindow()).getIcons().size() == 6;
            assert UI.Icons.TRAY.getWidth() == 32 && !UI.Icons.TRAY.isError();
            ((javafx.scene.control.Button)pane.lookupButton(javafx.scene.control.ButtonType.OK)).fire();
        });
        assert UI.dialog("测试连接库", form);
        Screen screen = new Screen();
        stage.setScene(new Scene(screen.view, 680, 400));
        stage.setOpacity(0);
        stage.show();
        PauseTransition timeout = new PauseTransition(Duration.seconds(25));
        timeout.setOnFinished(e -> fail(new AssertionError("Terminal timeout")));
        timeout.play();
        StringBuilder input = new StringBuilder();
        // Simulate missing ES APIs before Screen runs the bundled compatibility scripts.
        screen.engine.getLoadWorker().stateProperty().addListener((o, old, state) -> {
            if (state == javafx.concurrent.Worker.State.SUCCEEDED) {
                screen.engine.executeScript("window.Map=window.Set=window.Promise=undefined;" +
                        "window.queueMicrotask=function(){};" +
                        "Event.prototype.composedPath=KeyboardEvent.prototype.getModifierState=undefined;" +
                        "Array.prototype.includes=String.prototype.includes=Object.entries=undefined;");
                assert Boolean.TRUE.equals(screen.engine.executeScript("typeof Map==='undefined'"));
            }
        });
        screen.start(new Profile(), s -> {
            if (s.startsWith("E")) fail(new AssertionError(s));
            if (s.startsWith("D")) input.append(s.substring(1));
        }, () -> {
            assert Boolean.TRUE.equals(screen.engine.executeScript(
                    "typeof Promise==='function' && new Map().size===0 && new Set().size===0" +
                    " && [1].includes(1) && 'abc'.includes('b') && Object.entries({a:1}).length===1"));
            screen.engine.executeScript(
                    "var mouse=document.createEvent('MouseEvents');" +
                    "mouse.initMouseEvent('mousemove',true,true,window,0,20,20,20,20,false,false,false,false,0,null);" +
                    "term.element.querySelector('.xterm-screen').dispatchEvent(mouse);" +
                    "var key=document.createEvent('KeyboardEvent');key.initEvent('keydown',true,true);" +
                    "Object.defineProperty(key,'keyCode',{value:76});Object.defineProperty(key,'ctrlKey',{value:true});" +
                    "term.textarea.dispatchEvent(key);");
            assert "\f".equals(input.toString()) : "Expected Ctrl+L from legacy DOM events";
            input.setLength(0);
            checkComposition(screen);
            assert "canvas".equals(screen.engine.executeScript("term.options.rendererType"));
            assert Boolean.TRUE.equals(screen.engine.executeScript(
                    "term.options.fontSize===18 && term.options.theme.background==='#000000'"));
            screen.write("\033[32m终端 OK\033[0m");
            PauseTransition wait = new PauseTransition(Duration.millis(800));
            wait.setOnFinished(e -> {
                String line = String.valueOf(screen.engine.executeScript(
                        "term.buffer.active.getLine(0).translateToString(true)"));
                assert "/测试".equals(input.toString()) : "IME composition sent: " + input;
                screen.engine.executeScript("letter('keydown',67);letter('keypress',99);letter('keyup',67)");
                assert "/测试c".equals(input.toString()) : "Latin input sent: " + input;
                screen.view.requestFocus();
                screen.focus();
                assert Boolean.TRUE.equals(screen.engine.executeScript("document.activeElement===term.textarea"));
                for (boolean shift : new boolean[]{false, true}) {
                    screen.view.fireEvent(new KeyEvent(KeyEvent.KEY_PRESSED, "", "c", KeyCode.C, shift, false, false, false));
                    screen.view.fireEvent(new KeyEvent(KeyEvent.KEY_TYPED, shift ? "C" : "c", "", KeyCode.UNDEFINED, shift, false, false, false));
                    screen.view.fireEvent(new KeyEvent(KeyEvent.KEY_RELEASED, "", "c", KeyCode.C, shift, false, false, false));
                }
                assert "/测试ccC".equals(input.toString()) : "JavaFX input sent: " + input;
                screen.paste("echo test '中文' \\");
                if (!line.contains("终端 OK") || !input.toString().endsWith("echo test '中文' \\"))
                    fail(new AssertionError(line + " / " + input));
                screen.engine.executeScript("term.select(0,0,7)");
                assert "终端 OK".equals(screen.selection()) : screen.selection();
                // Force an error on a later frame. Replacing the renderer must preserve the terminal.
                assert Boolean.TRUE.equals(screen.engine.executeScript(
                        "var renderer=term._core._renderService._renderer;" +
                        "renderer._renderLayers[0].onGridChanged=function(){throw Error('test frame')};" +
                        "renderer.renderRows(0,0);term.options.rendererType==='dom' && " +
                        "term.buffer.active.getLine(0).translateToString(true)==='终端 OK'"));
                System.out.println("Terminal OK " + screen.engine.executeScript("term.cols+'x'+term.rows"));
                try {
                    java.nio.file.Path path = java.nio.file.Files.createTempDirectory("workspace").resolve("test.vault");
                    Vault vault = new Vault(path, java.util.UUID.randomUUID().toString().toCharArray());
                    Profile p = new Profile().set("type", "SSH").set("name", "开发服务器")
                            .set("host", "localhost").set("port", "22").set("user", "test");
                    vault.update(p::save);
                    Main app = new Main();
                    screen.dispose();
                    app.showWorkspace(stage, vault);
                    assert stage.getIcons().size() == 6 && stage.getIcons().stream().noneMatch(i -> i.isError());
                    stage.getScene().getRoot().applyCss();
                    stage.getScene().getRoot().layout();
                    javafx.scene.control.TreeView<?> tree = (javafx.scene.control.TreeView<?>)stage.getScene().lookup(".tree-view");
                    assert tree.getExpandedItemCount() == 1;
                    assert stage.getScene().getRoot() instanceof TabPane;
                    TabPane tabs = (TabPane)stage.getScene().getRoot();
                    click(tabs, "SSH");
                    tabs.applyCss();
                    tabs.layout();
                    javafx.scene.layout.BorderPane config = (javafx.scene.layout.BorderPane)tabs.lookup(".home");
                    assert config.getTop() == null;
                    assert !hasLabel(config, "备注") && !hasLabel(config, "会话选项");
                    checkFonts(tabs);
                    assert config.lookup("#remoteDir") != null;
                    assert "18".equals(((ComboBox<?>)config.lookup("#terminalFontSize")).getValue());
                    javax.imageio.ImageIO.write(javafx.embed.swing.SwingFXUtils.fromFXImage(
                            stage.getScene().snapshot(null), null), "png", new java.io.File("build/new-ssh.png"));
                    click(tabs, "取消");
                    assert config.getTop() != null;
                    click(tabs, "Telnet");
                    checkFonts(tabs);
                    click(tabs, "取消");
                    tree.getSelectionModel().select(0);
                    assert hasLabel(config, "备注") && hasLabel(config, "会话选项");
                    System.out.println("New SSH form and existing profile OK");
                    assert tabs.getTabs().get(0).getText().equals("主页");
                    assert tabs.getTabs().get(0).getContent() instanceof SplitPane;
                    assert tree.getContextMenu().getItems().stream().anyMatch(i -> "编辑".equals(i.getText()));
                    assert tree.getContextMenu().getItems().stream().anyMatch(i -> "删除所选".equals(i.getText()));
                    tabs.applyCss();
                    tabs.layout();
                    checkFonts(tabs);
                    Profile legacy = new Profile().set("type", "SSH").set("font", "Legacy Mono");
                    Editor defaults = new Editor(vault.snapshot(), legacy, true);
                    assert defaults.apply() && "Legacy Mono".equals(legacy.get("font"));
                    assert tabs.lookup("#localDir") != null && tabs.lookup("#remoteDir") != null;
                    assert tabs.lookupAll(".button").stream().noneMatch(n -> n instanceof Button && "跳板机".equals(((Button)n).getText()));
                    javax.imageio.ImageIO.write(javafx.embed.swing.SwingFXUtils.fromFXImage(
                            stage.getScene().snapshot(null), null), "png", new java.io.File("build/workspace.png"));
                    System.out.println("Workspace OK");
                    timeout.stop();
                    if (System.getenv("SR_TEST_PORT") != null) {
                        p.set("host", "127.0.0.1").set("port", System.getenv("SR_TEST_PORT"))
                            .set("password", System.getenv("SR_TEST_PASS"));
                        vault.pin(p.endpoint(), System.getenv("SR_TEST_PIN"));
                        vault.update(d -> d.setProperty("local", path.getParent().toString()));
                        vault.update(p::save);
                        ((TextField)tabs.lookup("#localDir")).setText(path.getParent().toString());
                        ((TextField)tabs.lookup("#remoteDir")).setText("/");
                        click(tabs, "取消");
                        ((TextField)tabs.lookup(".side .text-field")).setText("开发");
                        tree.getSelectionModel().select(0);
                        tabs.applyCss();
                        tabs.layout();
                        ((TextField)tabs.lookup("#localDir")).setText(path.getParent().toString());
                        ((TextField)tabs.lookup("#remoteDir")).setText("/");
                        click(tabs, "保存");
                        Profile saved = new Profile(vault.snapshot(), p.id);
                        assert saved.get("localDir").equals(path.getParent().toString());
                        assert saved.get("remoteDir").equals("/");
                        click(tabs, "文件管理");
                        Browser files = (Browser)tabs.getSelectionModel().getSelectedItem().getContent();
                        waitForFiles(stage, files, app, 60);
                    } else {
                        app.stop();
                        Platform.exit();
                    }
                } catch (Throwable ex) { fail(ex); }
            });
            wait.play();
        });
    }

    private void checkComposition(Screen screen) {
        // JavaFX WebView reports IME keydowns with keyCode 0 and no key property.
        // The next pinyin key must not make xterm finalize the composition and
        // send the interim text. Wait one turn so xterm records the composition
        // end before dispatching the second keydown, as it does in real input.
        screen.engine.executeScript(
                "function letter(type,code){var e=document.createEvent('KeyboardEvent');" +
                "e.initEvent(type,true,true);Object.defineProperty(e,'key',{value:'c'});" +
                "Object.defineProperty(e,'keyCode',{value:code});Object.defineProperty(e,'which',{value:code});" +
                "if(type==='keypress')Object.defineProperty(e,'charCode',{value:code});term.textarea.dispatchEvent(e)}" +
                "function imeKey(){var e=document.createEvent('KeyboardEvent');e.initEvent('keydown',true,true);" +
                "Object.defineProperty(e,'keyCode',{value:0});Object.defineProperty(e,'which',{value:0});" +
                "term.textarea.dispatchEvent(e)}" +
                "function compose(type,data){var e=document.createEvent('Event');e.initEvent(type,true,true);" +
                "Object.defineProperty(e,'data',{value:data});term.textarea.dispatchEvent(e)}" +
                "term.paste('/');imeKey();compose('compositionstart','');term.textarea.value='c';" +
                "compose('compositionupdate','c');" +
                "setTimeout(function(){imeKey();term.textarea.value='ce';compose('compositionupdate','ce');" +
                "setTimeout(function(){term.textarea.value='测试';compose('compositionend','测试')},10)},10)");
    }

    private void checkFonts(TabPane tabs) {
        tabs.applyCss();
        tabs.layout();
        ComboBox<?> font = (ComboBox<?>)tabs.lookup("#terminalFont");
        assert font != null && !font.isEditable() && "新宋体".equals(font.getValue());
        assert font.getItems().equals(java.util.Arrays.asList(
                "新宋体", "Consolas", "Cascadia Mono", "Courier New", "Lucida Console"));
    }

    private boolean hasLabel(javafx.scene.Parent pane, String name) {
        pane.applyCss();
        pane.layout();
        return pane.lookupAll(".label").stream().anyMatch(n -> n instanceof Label && name.equals(((Label)n).getText()));
    }

    private void click(TabPane tabs, String name) {
        tabs.applyCss();
        tabs.layout();
        tabs.lookupAll(".button").stream().filter(n -> n instanceof Button)
                .map(n -> (Button)n).filter(b -> name.equals(b.getText())).findFirst().get().fire();
    }

    private void waitForFiles(Stage stage, Browser files, Main app, int retries) {
        PauseTransition wait = new PauseTransition(Duration.millis(250));
        wait.setOnFinished(e -> {
            try {
                boolean ready = files.lookupAll(".combo-box").stream()
                        .map(n -> ((javafx.scene.control.ComboBox<?>)n).getValue())
                        .anyMatch("/"::equals);
                if (!ready && retries > 0) { waitForFiles(stage, files, app, retries - 1); return; }
                assert ready : "SFTP folder was not loaded";
                assert files.lookupAll(".table-view").size() == 2;
                assert files.getWidth() >= stage.getScene().getWidth() - 12 : "Sidebar still visible";
                TabPane tabs = (TabPane)stage.getScene().getRoot();
                tabs.getTabs().remove(1);
                assert tabs.getSelectionModel().getSelectedIndex() == 0;
                System.out.println("SFTP UI OK");
                click(tabs, "打开连接");
                Terminal terminal = (Terminal)tabs.getSelectionModel().getSelectedItem().getContent();
                waitForShell(tabs, terminal, app, 80);
            } catch (Throwable ex) { fail(ex); }
        });
        wait.play();
    }

    private void waitForShell(TabPane tabs, Terminal terminal, Main app, int retries) {
        PauseTransition wait = new PauseTransition(Duration.millis(250));
        wait.setOnFinished(e -> {
            try {
                javafx.scene.web.WebView web = (javafx.scene.web.WebView)terminal.getCenter();
                Object ready = web.getEngine().executeScript(
                        "!!window.term && term.buffer.active.getLine(0).translateToString(true).indexOf('remote-ready')>=0");
                if (!Boolean.TRUE.equals(ready) && retries > 0) { waitForShell(tabs, terminal, app, retries - 1); return; }
                assert Boolean.TRUE.equals(ready) : "Missing shell output";
                assert web.getWidth() >= tabs.getWidth() - 12 : "Terminal not full width";
                assert web.getEngine().executeScript("term.options.fontFamily").toString().contains("新宋体");
                System.out.println("SSH UI OK, WebView " + web.getWidth() + " / tabs " + tabs.getWidth());
                checkClear(tabs, web, app, false, 40);
            } catch (Throwable ex) { fail(ex); }
        });
        wait.play();
    }

    private void checkClear(TabPane tabs, javafx.scene.web.WebView web, Main app, boolean resized, int retries) {
        if (retries == 40) {
            if (resized) web.getEngine().executeScript("term.resize(93,27)");
            web.fireEvent(new KeyEvent(KeyEvent.KEY_PRESSED, "", "l", KeyCode.L, false, true, false, false));
            web.fireEvent(new KeyEvent(KeyEvent.KEY_TYPED, "\f", "", KeyCode.UNDEFINED, false, true, false, false));
        }
        PauseTransition wait = new PauseTransition(Duration.millis(150));
        wait.setOnFinished(e -> {
            try {
                String size = web.getEngine().executeScript("term.cols+'x'+term.rows").toString();
                String line = web.getEngine().executeScript("term.buffer.active.getLine(0).translateToString(true)").toString();
                if (!line.equals("xterm-256color " + size) && retries > 0) {
                    checkClear(tabs, web, app, resized, retries - 1);
                    return;
                }
                assert line.equals("xterm-256color " + size) : "Remote PTY: " + line + ", local: " + size;
                System.out.println("Ctrl+L and PTY size OK " + line);
                if (!resized) { checkClear(tabs, web, app, true, 40); return; }
                web.getEngine().executeScript(
                        "var batches=[], originalDisplay=display;" +
                        "display=function(s){batches.push(s);originalDisplay(s)};" +
                        "term.paste(String.fromCharCode(4))");
                checkBurst(tabs, web, app, 80);
            } catch (Throwable ex) { fail(ex); }
        });
        wait.play();
    }

    private void checkBurst(TabPane tabs, javafx.scene.web.WebView web, Main app, int retries) {
        PauseTransition wait = new PauseTransition(Duration.millis(150));
        wait.setOnFinished(e -> {
            try {
                boolean done = Boolean.TRUE.equals(web.getEngine().executeScript(
                        "term.buffer.active.getLine(0).translateToString(true)==='burst-done'"));
                if (!done && retries > 0) { checkBurst(tabs, web, app, retries - 1); return; }
                assert done : "Terminal output stalled";
                StringBuilder expected = new StringBuilder("\033[?1049h");
                for (int i = 0; i < 2048; i++)
                    expected.append(i).append(" 中文 abcdefghijklmnopqrstuvwxyz 0123456789\r\n");
                expected.append("\033[?1049l\033[2J\033[Hburst-done");
                assert expected.toString().equals(web.getEngine().executeScript("batches.join('')")) : "Burst mismatch";
                System.out.println("Ordered output OK: " + expected.length() + " chars, " +
                        web.getEngine().executeScript("batches.length") + " batches");
                tabs.getTabs().remove(1);
                app.stop();
                Platform.exit();
            } catch (Throwable ex) { fail(ex); }
        });
        wait.play();
    }
}
