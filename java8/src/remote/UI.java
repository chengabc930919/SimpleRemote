package remote;

import javafx.application.Platform;
import javafx.geometry.Insets;
import javafx.scene.Node;
import javafx.scene.control.*;
import javafx.scene.image.Image;
import javafx.scene.layout.*;
import javafx.stage.Stage;
import javafx.stage.Window;
import java.util.concurrent.*;

final class UI {
    static Window owner;
    static final class Icons {
        static final Image[] WINDOWS = java.util.stream.IntStream.of(16, 24, 32, 48, 64, 128)
                .mapToObj(n -> new Image(UI.class.getResource("/logo-" + n + ".png").toExternalForm()))
                .toArray(Image[]::new);
        static final Image TRAY = WINDOWS[2];
    }

    private static void prepare(Dialog<?> dialog) {
        if (owner != null && owner.isShowing()) dialog.initOwner(owner);
        else ((Stage)dialog.getDialogPane().getScene().getWindow()).getIcons().setAll(Icons.WINDOWS);
    }

    static final ExecutorService pool = Executors.newCachedThreadPool(r -> daemon(r, "remote-worker"));
    static Thread daemon(Runnable r, String name) {
        Thread t = new Thread(r, name);
        t.setDaemon(true);
        return t;
    }

    static <T> T ask(Callable<T> call) throws Exception {
        if (Platform.isFxApplicationThread()) return call.call();
        FutureTask<T> result = new FutureTask<>(call);
        Platform.runLater(result);
        return result.get();
    }

    static Button button(String text, Runnable click) {
        Button b = new Button(text);
        b.setOnAction(e -> click.run());
        return b;
    }

    static MenuItem item(String text, Runnable click) {
        MenuItem b = new MenuItem(text);
        b.setOnAction(e -> click.run());
        return b;
    }

    static void message(String text) {
        Alert a = new Alert(Alert.AlertType.INFORMATION, text, ButtonType.OK);
        prepare(a);
        a.setTitle("SimpleRemote");
        a.setHeaderText(null);
        a.showAndWait();
    }

    static boolean confirm(String title, String text) {
        Alert a = new Alert(Alert.AlertType.CONFIRMATION, text, ButtonType.YES, ButtonType.NO);
        prepare(a);
        a.setTitle("SimpleRemote");
        a.setHeaderText(title);
        a.getDialogPane().setPrefWidth(530);
        ((Button)a.getDialogPane().lookupButton(ButtonType.YES)).setDefaultButton(false);
        ((Button)a.getDialogPane().lookupButton(ButtonType.NO)).setDefaultButton(true);
        a.setOnShown(e -> a.getDialogPane().lookupButton(ButtonType.NO).requestFocus());
        return a.showAndWait().orElse(ButtonType.NO) == ButtonType.YES;
    }

    static String prompt(String label, String initial) {
        TextInputDialog d = new TextInputDialog(initial);
        prepare(d);
        d.setTitle("SimpleRemote");
        d.setHeaderText(label);
        return d.showAndWait().orElse(null);
    }

    static final class Form extends GridPane {
        int row;
        Form() {
            setHgap(16);
            setVgap(10);
            setPadding(new Insets(12));
            setPrefWidth(470);
        }
        <T extends Node> T field(String label, T node) {
            addRow(row++, new Label(label), node);
            GridPane.setHgrow(node, Priority.ALWAYS);
            if (node instanceof Region) ((Region)node).setMaxWidth(Double.MAX_VALUE);
            return node;
        }
        TextField text(String name, String value) { return field(name, new TextField(value)); }
        PasswordField secret(String label, String value) {
            PasswordField hidden = new PasswordField();
            hidden.setText(value);
            TextField visible = new TextField();
            visible.textProperty().bindBidirectional(hidden.textProperty());
            CheckBox show = new CheckBox("显示");
            visible.visibleProperty().bind(show.selectedProperty());
            hidden.visibleProperty().bind(show.selectedProperty().not());
            StackPane stack = new StackPane(hidden, visible);
            HBox.setHgrow(stack, Priority.ALWAYS);
            HBox box = new HBox(8, stack, show);
            box.setAlignment(javafx.geometry.Pos.CENTER_LEFT);
            field(label, box);
            return hidden;
        }
    }

    static boolean dialog(String title, Node body) {
        Dialog<ButtonType> d = new Dialog<>();
        d.setTitle(title);
        prepare(d);
        d.getDialogPane().setContent(body);
        d.getDialogPane().getButtonTypes().addAll(ButtonType.OK, ButtonType.CANCEL);
        d.setResizable(true);
        try { return d.showAndWait().orElse(ButtonType.CANCEL) == ButtonType.OK; }
        finally { d.getDialogPane().setContent(null); }
    }

    static String password(String title, boolean repeat) {
        Form form = new Form();
        PasswordField pass = form.secret(repeat ? "主密码" : "密码", "");
        PasswordField again = repeat ? form.secret("再次输入", "") : null;
        while (dialog(title, form)) {
            if (!repeat || (!pass.getText().isEmpty() && pass.getText().equals(again.getText())))
                return pass.getText();
            message("请两次输入相同的非空主密码");
        }
        return null;
    }

    static final Connection.Questions questions = new Connection.Questions() {
        public boolean trust(String endpoint, String fingerprint) throws Exception {
            return ask(() -> confirm("首次连接 " + endpoint,
                    "请向服务器管理员核对下列主机密钥指纹。确认一致后才可继续。\n\n" + fingerprint + "\n\n保存并连接？"));
        }
        public String password(String message) throws Exception { return ask(() -> UI.password(message, false)); }
    };

    static String error(Throwable t) {
        while (t.getCause() != null && t instanceof ExecutionException) t = t.getCause();
        if (t instanceof javax.crypto.AEADBadTagException) return "主密码不正确或连接库已损坏";
        return t.getMessage() == null ? t.getClass().getSimpleName() : t.getMessage();
    }
}
