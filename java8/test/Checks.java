package remote;

import javafx.application.Application;
import javafx.application.Platform;
import javafx.scene.Scene;
import javafx.scene.control.*;
import javafx.stage.Stage;
import javafx.animation.PauseTransition;
import javafx.util.Duration;

public class Checks extends Application {
    public static void main(String[] args) throws Exception {
        UI.daemon(() -> {
            try { Thread.sleep(90000); } catch (InterruptedException ignored) { return; }
            fail(new AssertionError("Checks timed out"));
        }, "test-timeout").start();
        ProtocolChecks.run();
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
        UI.Form form = new UI.Form();
        form.secret("主密码", "");
        Platform.runLater(() -> {
            javafx.scene.control.DialogPane pane = (javafx.scene.control.DialogPane) form.getScene().getRoot();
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
        screen.start(new Profile(), s -> {
            if (s.startsWith("E")) fail(new AssertionError(s));
            if (s.startsWith("D")) input.append(s.substring(1));
        }, () -> {
            screen.write("\033[32m终端 OK\033[0m");
            screen.paste("echo test");
            PauseTransition wait = new PauseTransition(Duration.millis(800));
            wait.setOnFinished(e -> {
                String line = String.valueOf(screen.engine.executeScript(
                        "term.buffer.active.getLine(0).translateToString(true)"));
                if (!line.contains("终端 OK") || !input.toString().contains("echo test"))
                    fail(new AssertionError(line + " / " + input));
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
                tabs.getTabs().remove(1);
                app.stop();
                Platform.exit();
            } catch (Throwable ex) { fail(ex); }
        });
        wait.play();
    }
}
