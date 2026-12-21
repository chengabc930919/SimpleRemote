package remote;

import javafx.scene.control.*;
import javafx.scene.layout.*;
import javafx.stage.FileChooser;
import javafx.stage.DirectoryChooser;
import javafx.scene.Node;
import javafx.scene.Parent;
import java.awt.GraphicsEnvironment;
import java.awt.font.FontRenderContext;
import java.io.File;
import java.util.*;
import static remote.UI.*;

final class Editor {
    final boolean newSsh;
    private final boolean template;
    private final Profile p;
    private final Form form = new Form();
    private final List<Runnable> reads = new ArrayList<>();
    private static String[] fonts;

    // Windows may report the same family by either its Chinese or English name.
    static String[] terminalFonts() {
        if (fonts != null) return fonts;
        Set<String> names = new LinkedHashSet<>();
        names.add("新宋体");
        FontRenderContext metrics = new FontRenderContext(null, true, true);
        for (String name : GraphicsEnvironment.getLocalGraphicsEnvironment().getAvailableFontFamilyNames(Locale.CHINA)) {
            if (name.startsWith("@") || name.equalsIgnoreCase("NSimSun")) continue;
            java.awt.Font f = new java.awt.Font(name, java.awt.Font.PLAIN, 16);
            if (f.canDisplay('W') && f.getStringBounds("ii", metrics).getWidth() ==
                    f.getStringBounds("WW", metrics).getWidth()) names.add(name);
        }
        return fonts = names.toArray(new String[0]);
    }

    private TextField field(String label, String key, String fallback) {
        TextField text = form.text(label, p.get(key, fallback));
        reads.add(() -> p.set(key, text.getText().trim()));
        return text;
    }

    private ComboBox<String> options(String label, String key, String initial, String... values) {
        ComboBox<String> box = form.field(label, new ComboBox<>());
        box.getItems().addAll(values);
        box.setValue(p.get(key, initial));
        reads.add(() -> p.set(key, box.getValue()));
        return box;
    }

    private void index(String label, String key, int offset, int fallback, String... values) {
        ComboBox<String> box = form.field(label, new ComboBox<>());
        box.getItems().addAll(values);
        box.getSelectionModel().select(Integer.parseInt(p.get(key, String.valueOf(fallback))) - offset);
        reads.add(() -> p.set(key, "" + (box.getSelectionModel().getSelectedIndex() + offset)));
    }

    Editor(Properties data, Profile p) {
        this(data, p, false);
    }

    Editor(Properties data, Profile p, boolean template) {
        this.template = template;
        this.p = p;
        newSsh = !template && p.is("SSH") && p.get("name").isEmpty()
                && !data.containsKey("item." + p.id + ".type");
        if (template) { optionsForType(); return; }
        field("名称", "name", "");
        if (p.folder()) return;
        field("主机或 IP", "host", "");
        field("端口", "port", p.is("RDP") ? "3389" : p.is("Telnet") ? "23" : "22");
        if (!p.is("Telnet")) field("用户名", "user", "");
        if (p.is("SSH") || p.is("跳板机")) {
            PasswordField password = form.secret("密码", p.get("password"));
            password.setPromptText("留空则连接时询问");
            reads.add(() -> p.set("password", password.getText()));
            TextField path = new TextField(p.get("identity"));
            path.setPromptText("可选，私钥口令将在连接时询问");
            HBox.setHgrow(path, Priority.ALWAYS);
            form.field("私钥文件", new HBox(6, path, button("浏览", () -> {
                File file = new FileChooser().showOpenDialog(owner);
                if (file != null) path.setText(file.getAbsolutePath());
            })));
            reads.add(() -> p.set("identity", path.getText().trim()));
        }
        if (p.is("SSH") || p.is("Telnet")) {
            ComboBox<Profile> jump = form.field("跳板机", new ComboBox<>());
            jump.getItems().add(new Profile("").set("name", "直连"));
            jump.getItems().add(new Profile("default").set("name", "跟随全局默认"));
            for (Profile item : Profile.all(data)) if (item.is("跳板机")) jump.getItems().add(item);
            for (Profile j : jump.getItems()) if (j.id.equals(p.get("jump"))) jump.setValue(j);
            jump.setPromptText("原跳板机已删除，请重新选择");
            reads.add(() -> {
                if (jump.getValue() == null) throw new IllegalArgumentException("请选择跳板机或直连");
                p.set("jump", jump.getValue().id);
            });
            if (p.is("SSH")) {
                String oldLocal = data.getProperty("local", "").split("\\|", -1)[0].trim();
                TextField local = new TextField(p.get("localDir", newSsh ? "" : oldLocal));
                local.setId("localDir");
                local.setPromptText("留空使用桌面");
                HBox.setHgrow(local, Priority.ALWAYS);
                form.field("默认本地目录", new HBox(6, local, button("浏览", () -> {
                    File folder = new DirectoryChooser().showDialog(owner);
                    if (folder != null) local.setText(folder.getAbsolutePath());
                })));
                reads.add(() -> p.set("localDir", local.getText().trim()));
                String previous = p.get("remote").split("\\|", -1)[0].trim();
                TextField remote = field("默认远程目录", "remoteDir", previous);
                remote.setId("remoteDir");
                remote.setPromptText("留空使用远程家目录，可填 / 或 ~/目录");
                field("常用远程目录", "remote", "").setPromptText("多个目录用 | 分隔");
            }
        }
        if (newSsh) {
            optionsForType();
            return;
        }
        field("备注", "description", "");
        if (!p.is("跳板机")) {
            CheckBox inherit = form.field("会话选项", new CheckBox("跟随协议默认设置"));
            inherit.setSelected(Boolean.parseBoolean(p.get("inherit")));
            reads.add(() -> p.set("inherit", String.valueOf(inherit.isSelected())));
            int first = form.getChildren().size();
            optionsForType();
            for (int i = first; i < form.getChildren().size(); i++)
                form.getChildren().get(i).disableProperty().bind(inherit.selectedProperty());
        }
    }

    private void optionsForType() {
        if (p.is("SSH") || p.is("Telnet")) {
            options("打开方式", "open", "标签页", "标签页", "后台标签", "独立窗口", "全屏");
            options("字符集", "encoding", "UTF-8", "UTF-8", "GB18030", "Big5", "ISO-8859-1");
            options("配色", "scheme", "深色", "深色", "浅色");
            ComboBox<String> fonts = options("终端字体", "font", "新宋体", terminalFonts());
            fonts.setId("terminalFont");
            if (!fonts.getItems().contains(fonts.getValue())) fonts.getItems().add(fonts.getValue());
            options("字号", "size", Profile.DEFAULT_TERMINAL_SIZE, "12", "13", "14", "15", "16", "18", "20", "22", "24", "28")
                    .setId("terminalFontSize");
        }
        if (p.is("RDP")) {
            options("屏幕", "resolution", "自动", "自动", "全屏", "1024x768", "1280x720", "1366x768", "1600x900", "1920x1080");
            options("色深", "depth", "32", "15", "16", "24", "32");
            index("网络", "speed", 1, 7, "调制解调器", "低速宽带", "卫星", "高速宽带", "广域网", "局域网", "自动");
            index("声音", "audio", 0, 0, "本机播放", "远程播放", "不播放");
            index("组合键", "keys", 0, 2, "本机", "远程", "仅全屏远程");
            FlowPane devices = form.field("重定向", new FlowPane(10, 8));
            devices.setPrefWrapLength(300);
            for (int i = 0; i < Rdp.KEYS.length; i++) {
                String key = Rdp.KEYS[i];
                CheckBox box = new CheckBox(Rdp.LABELS[i]);
                box.setSelected(Boolean.parseBoolean(p.get(key, String.valueOf(i == 0))));
                devices.getChildren().add(box);
                reads.add(() -> p.set(key, String.valueOf(box.isSelected())));
            }
        }
    }

    ScrollPane content() {
        ScrollPane scroll = new ScrollPane(form);
        scroll.setFitToWidth(true);
        scroll.setPrefViewportWidth(490);
        scroll.getStyleClass().add("profile-form");
        return scroll;
    }

    void onChange(Runnable changed) {
        watch(form, changed);
    }

    private void watch(Node node, Runnable changed) {
        if (node instanceof TextField)
            ((TextField)node).textProperty().addListener((o,a,b) -> changed.run());
        else if (node instanceof ComboBox)
            ((ComboBox<?>)node).valueProperty().addListener((o,a,b) -> changed.run());
        else if (node instanceof CheckBox && !"显示".equals(((CheckBox)node).getText()))
            ((CheckBox)node).selectedProperty().addListener((o,a,b) -> changed.run());
        else if (node instanceof Pane)
            for (Node child : ((Parent)node).getChildrenUnmodifiable()) watch(child, changed);
    }

    boolean apply() {
        try {
            for (Runnable read : reads) read.run();
            if (!template) p.validate();
            return true;
        } catch (IllegalArgumentException ex) { message(error(ex)); return false; }
    }

    boolean edit() {
        ScrollPane scroll = content();
        scroll.setMaxHeight(javafx.stage.Screen.getPrimary().getVisualBounds().getHeight() * 0.74);
        while (dialog((template ? "默认设置" : "连接管理") + "  /  " + p.get("type"), scroll)) {
            if (apply()) return true;
        }
        return false;
    }
}
