package remote;

import javafx.application.*;
import javafx.geometry.*;
import javafx.scene.*;
import javafx.scene.control.*;
import javafx.scene.input.*;
import javafx.scene.layout.*;
import javafx.stage.Stage;
import java.awt.SystemTray;
import java.awt.TrayIcon;
import java.nio.file.*;
import java.util.*;
import java.util.function.Consumer;
import java.util.stream.Collectors;
import static remote.UI.*;

public class Main extends Application {
    private final TreeItem<Profile> root = new TreeItem<>();
    private final TreeView<Profile> tree = new TreeView<>(root);
    private final TabPane tabs = new TabPane();
    private final Map<Tab, Runnable> releases = new LinkedHashMap<>();
    private final Set<Stage> windows = new HashSet<>();
    private final TextField search = new TextField();
    private final Label title = new Label(), subtitle = new Label(), summary = new Label();
    private final VBox heading = new VBox(10, title, subtitle, new Separator());
    private final BorderPane config = new BorderPane();
    private final HBox actions = new HBox(8);
    private Node sidebar;
    private boolean editing;
    private final Button connect = button("打开连接", () -> selected().forEach(p -> open(p, false, false)));
    private final Button files = button("文件管理", () -> selected().forEach(p -> open(p, true, false)));
    private Stage stage;
    private Vault vault;
    private SplitPane split;
    private TrayIcon tray;
    private boolean exiting;

    public static void main(String[] args) { launch(args); }

    @Override public void start(Stage primary) {
        try {
            com.sun.jna.platform.win32.Shell32.INSTANCE.SetCurrentProcessExplicitAppUserModelID(
                    new com.sun.jna.WString("SimpleRemote.Java8"));
        } catch (RuntimeException | LinkageError ignored) { /* Stage icons still work without taskbar grouping. */ }
        owner = stage = primary;
        Path path = Paths.get(System.getProperty("remote.home",
                Paths.get(System.getProperty("user.home"), ".simpleremote8").toString()), "connections.vault");
        Platform.setImplicitExit(false);
        while (vault == null) {
            try {
                boolean locked = Vault.requiresPassword(path);
                String secret = locked ? password("解锁 SimpleRemote", false) : "";
                if (secret == null) { Platform.exit(); return; }
                char[] pass = secret.toCharArray();
                try { vault = new Vault(path, pass); }
                catch (javax.crypto.AEADBadTagException ex) {
                    if (!locked) throw new java.io.IOException("自动解锁失败，连接库可能已损坏。请保留原文件。", ex);
                    message(error(ex));
                } finally { Arrays.fill(pass, '\0'); }
            } catch (Exception | LinkageError ex) {
                message("无法打开连接库\n" + path + "\n" + error(ex));
                Platform.exit();
                return;
            }
        }
        showWorkspace(primary, vault);
    }

    void showWorkspace(Stage primary, Vault store) {
        owner = stage = primary;
        vault = store;
        java.security.Security.addProvider(new org.bouncycastle.jce.provider.BouncyCastleProvider());
        primary.setTitle("SimpleRemote  ·  远程连接管理");
        primary.getIcons().setAll(Icons.WINDOWS);
        Properties preferences = vault.snapshot();
        sidebar = sidebar();
        split = new SplitPane(sidebar, home());
        split.setDividerPositions(Double.parseDouble(preferences.getProperty("split", "0.26")));
        Tab home = new Tab("主页", split);
        home.setClosable(false);
        tabs.getTabs().add(home);
        tabs.setTabClosingPolicy(TabPane.TabClosingPolicy.ALL_TABS);
        tabs.getTabs().addListener((javafx.collections.ListChangeListener<Tab>) c -> {
            while (c.next()) for (Tab tab : c.getRemoved()) {
                Runnable release = releases.remove(tab);
                if (release != null) release.run();
            }
        });
        Scene scene = scene(tabs, Integer.parseInt(preferences.getProperty("width", "1100")),
                Integer.parseInt(preferences.getProperty("height", "710")));
        scene.getAccelerators().put(new KeyCodeCombination(KeyCode.F11), () -> primary.setFullScreen(!primary.isFullScreen()));
        primary.setScene(scene);
        primary.setMinWidth(820);
        primary.setMinHeight(540);
        primary.setOnCloseRequest(e -> {
            e.consume();
            if (tray != null) primary.hide(); else quit();
        });
        refresh();
        setupTray();
        primary.show();
        primary.setMaximized(Boolean.parseBoolean(preferences.getProperty("maximized")));
    }

    private Scene scene(Parent content, int width, int height) {
        Scene scene = new Scene(content, width, height);
        scene.getStylesheets().add(getClass().getResource("/style.css").toExternalForm());
        return scene;
    }

    private Node home() {
        title.getStyleClass().add("title");
        subtitle.setWrapText(true);
        summary.getStyleClass().add("muted");
        connect.getStyleClass().add("primary");
        config.setPadding(new Insets(18, 24, 14, 24));
        config.getStyleClass().add("home");
        actions.setPadding(new Insets(10, 0, 0, 0));
        config.setBottom(actions);
        return config;
    }

    private Node sidebar() {
        MenuButton add = new MenuButton("＋ 新建");
        for (String type : Arrays.asList("SSH", "Telnet", "RDP", "目录"))
            add.getItems().add(item(type, () -> create(type)));
        search.setPromptText("搜索名称、主机或备注");
        search.textProperty().addListener((o, a, b) -> refresh());
        tree.setShowRoot(false);
        tree.getSelectionModel().setSelectionMode(SelectionMode.MULTIPLE);
        tree.getSelectionModel().getSelectedItems().addListener(
                (javafx.collections.ListChangeListener<TreeItem<Profile>>) c -> details());
        tree.setCellFactory(view -> new TreeCell<Profile>() {
            {
                addEventFilter(MouseEvent.MOUSE_PRESSED, e -> {
                    if (e.getButton() != MouseButton.SECONDARY || isEmpty()) return;
                    if (!isSelected()) tree.getSelectionModel().clearAndSelect(getIndex());
                    e.consume();
                });
                setOnDragDetected(e -> {
                    if (isEmpty()) return;
                    if (!isSelected()) tree.getSelectionModel().clearAndSelect(getIndex());
                    Dragboard board = startDragAndDrop(TransferMode.MOVE);
                    ClipboardContent content = new ClipboardContent();
                    content.putString(getItem().id);
                    board.setContent(content);
                    e.consume();
                });
                setOnDragOver(e -> {
                    if (validDrop(e)) e.acceptTransferModes(TransferMode.MOVE);
                    e.consume();
                });
                setOnDragDropped(e -> {
                    if (validDrop(e)) {
                        moveTo(getItem());
                        e.setDropCompleted(true);
                    }
                    e.consume();
                });
            }
            private boolean validDrop(DragEvent e) {
                if (isEmpty() || !getItem().folder() || !(e.getGestureSource() instanceof TreeCell)) return false;
                TreeCell<?> source = (TreeCell<?>)e.getGestureSource();
                return source.getTreeView() == tree && !descendants(Profile.all(vault.snapshot())).contains(getItem().id);
            }
            protected void updateItem(Profile p, boolean empty) {
                super.updateItem(p, empty);
                setText(empty || p == null ? null : p.toString());
                if (empty || p == null) { setGraphic(null); return; }
                Label badge = new Label(p.folder() ? "▰" : p.get("type"));
                badge.getStyleClass().add("badge");
                setGraphic(badge);
                setOnMouseClicked(e -> {
                    if (e.getClickCount() == 2 && e.getButton() == MouseButton.PRIMARY && !isEmpty())
                        open(getItem(), false, false);
                });
            }
        });
        tree.setOnKeyPressed(e -> {
            switch (e.getCode()) {
                case ENTER: connect.fire(); break;
                case F2: edit(); break;
                case DELETE: remove(); break;
                case ESCAPE: tree.getSelectionModel().clearSelection(); break;
                case A: if (e.isControlDown()) tree.getSelectionModel().selectAll(); break;
                default: return;
            }
            e.consume();
        });
        ContextMenu menu = new ContextMenu(item("连接", connect::fire),
                item("在独立窗口打开", () -> selected().forEach(p -> open(p, false, true))),
                item("打开文件管理", files::fire), new SeparatorMenuItem(),
                item("编辑", this::edit), item("复制连接", this::duplicate),
                item("移动到目录", this::move), item("删除所选", this::remove));
        tree.setContextMenu(menu);
        tree.addEventFilter(ContextMenuEvent.CONTEXT_MENU_REQUESTED, e -> {
            if (e.isKeyboardTrigger()) return;
            Node n = e.getPickResult().getIntersectedNode();
            while (n != null && !(n instanceof TreeCell)) n = n.getParent();
            if (n == null || ((TreeCell<?>)n).isEmpty()) e.consume();
        });
        menu.setOnShowing(e -> {
            List<Profile> items = selected();
            menu.getItems().get(0).setDisable(connect.isDisabled());
            menu.getItems().get(1).setDisable(connect.isDisabled());
            menu.getItems().get(2).setDisable(files.isDisabled());
            menu.getItems().get(4).setDisable(items.size() != 1);
            menu.getItems().get(5).setDisable(items.size() != 1 || items.get(0).folder());
            menu.getItems().get(6).setDisable(items.isEmpty());
            menu.getItems().get(7).setDisable(items.isEmpty());
        });
        VBox.setVgrow(tree, Priority.ALWAYS);
        Region space = new Region();
        HBox.setHgrow(space, Priority.ALWAYS);
        HBox header = new HBox(6, summary, space, add);
        header.setAlignment(Pos.CENTER_LEFT);
        VBox side = new VBox(10, header, search, tree, new Separator(),
                new HBox(8, button("设置", this::settings), button("关于", this::about)));
        side.setMinWidth(225);
        side.setPadding(new Insets(14));
        side.getStyleClass().add("side");
        return side;
    }

    private List<Profile> selected() {
        return tree.getSelectionModel().getSelectedItems().stream().filter(Objects::nonNull)
                .map(TreeItem::getValue).filter(Objects::nonNull).collect(Collectors.toList());
    }

    private void details() {
        if (editing) return;
        config.setTop(heading);
        List<Profile> list = selected();
        Profile p = list.size() == 1 ? list.get(0) : null;
        title.setText(p != null ? p.toString() : list.isEmpty() ? "选择或新建连接" : "已选择 " + list.size() + " 项");
        subtitle.setText(p == null ? "从左侧连接树选择服务器，支持 Ctrl 和 Shift 多选。"
                : p.folder() ? "目录" : p.get("type") + "    " + p.endpoint() + "    " + p.get("user"));
        connect.setDisable(list.stream().allMatch(Profile::folder));
        files.setDisable(list.stream().noneMatch(x -> x.is("SSH")));
        actions.getChildren().setAll(connect, files);
        if (p == null) {
            VBox body = new VBox(16, new Label("快速新建"), new HBox(10, button("SSH", () -> create("SSH")),
                    button("Telnet", () -> create("Telnet")), button("RDP", () -> create("RDP"))),
                    new Label("双击打开会话   ·   右键编辑或删除   ·   F11 全屏"));
            body.setPadding(new Insets(26, 0, 0, 0));
            config.setCenter(body);
        } else displayEditor(p, false);
    }

    private void refresh() {
        tree.getSelectionModel().clearSelection();
        root.getChildren().clear();
        root.setExpanded(true);
        String query = search.getText().trim().toLowerCase(Locale.ROOT);
        Map<String, TreeItem<Profile>> items = new LinkedHashMap<>();
        for (Profile p : Profile.all(vault.snapshot())) {
            if (p.is("跳板机")) continue;
            if (!query.isEmpty() && !(p + " " + p.get("host") + " " + p.get("description"))
                    .toLowerCase(Locale.ROOT).contains(query)) continue;
            TreeItem<Profile> node = new TreeItem<>(p);
            node.setExpanded(true);
            items.put(p.id, node);
        }
        for (TreeItem<Profile> node : items.values()) {
            TreeItem<Profile> parent = items.get(node.getValue().get("parent"));
            (parent == null ? root : parent).getChildren().add(node);
        }
        summary.setText("主机列表  ·  " + items.values().stream().filter(n -> !n.getValue().folder()).count());
        details();
    }

    private void update(Consumer<Properties> edit) {
        String previous = selected().size() == 1 ? selected().get(0).id : null;
        try {
            vault.update(edit);
            refresh();
            if (previous != null) selectProfile(previous);
        }
        catch (Exception ex) { message(error(ex)); }
    }

    private void selectProfile(String id) {
        for (int i = 0; i < tree.getExpandedItemCount(); i++) {
            if (tree.getTreeItem(i).getValue().id.equals(id)) {
                tree.getSelectionModel().clearAndSelect(i);
                tree.scrollTo(i);
                return;
            }
        }
    }

    private void create(String type) {
        Profile p = Profile.defaults(vault.snapshot(), type);
        if (!p.is("跳板机") && !selected().isEmpty()) {
            Profile parent = selected().get(0);
            p.set("parent", parent.folder() ? parent.id : parent.get("parent"));
        }
        edit(p);
    }

    private void edit() {
        if (selected().size() == 1) edit(selected().get(0));
        else message("请选中一项再编辑");
    }

    private void duplicate() {
        if (selected().size() != 1 || selected().get(0).folder()) return;
        Profile p = new Profile();
        p.fields.putAll(selected().get(0).fields);
        edit(p.set("name", p + " 副本"));
    }

    private void edit(Profile original) {
        if (original.is("跳板机")) {
            Profile gateway = new Profile(original.id);
            gateway.fields.putAll(original.fields);
            gateway.fields.remove("parent");
            if (new Editor(vault.snapshot(), gateway).edit()) update(gateway::save);
            return;
        }
        displayEditor(original, true);
    }

    private void displayEditor(Profile original, boolean startEditing) {
        Profile p = new Profile(original.id);
        p.fields.putAll(original.fields);
        Properties data = vault.snapshot();
        boolean fresh = !data.containsKey("item." + p.id + ".type");
        Editor editor = new Editor(data, p);
        ScrollPane scroll = editor.content();
        config.setCenter(scroll);
        Runnable begin = () -> {
            if (editing || config.getCenter() != scroll) return;
            editing = true;
            sidebar.setDisable(true);
            if (editor.newSsh) {
                config.setTop(null);
            } else {
                title.setText((fresh ? "新建 " : "编辑 ") + p.get("type"));
                subtitle.setText("保存或取消后可切换主机");
            }
            Button save = button("保存", () -> saveEditor(p, editor));
            save.getStyleClass().add("primary");
            actions.getChildren().setAll(save, button("取消", () -> {
                editing = false;
                sidebar.setDisable(false);
                details();
            }));
        };
        editor.onChange(begin);
        if (startEditing) {
            begin.run();
            Platform.runLater(() -> {
                Node name = scroll.lookup(".text-field");
                if (name != null) name.requestFocus();
            });
        }
    }

    private void saveEditor(Profile p, Editor editor) {
        if (!editor.apply()) return;
        try {
            vault.update(p::save);
            editing = false;
            sidebar.setDisable(false);
            search.clear();
            refresh();
            selectProfile(p.id);
        } catch (Exception ex) { message(error(ex)); }
    }

    private Set<String> descendants(List<Profile> list) {
        Set<String> ids = selected().stream().map(p -> p.id).collect(Collectors.toSet());
        int count;
        do {
            count = ids.size();
            for (Profile p : list) if (!p.is("跳板机") && ids.contains(p.get("parent"))) ids.add(p.id);
        } while (count != ids.size());
        return ids;
    }

    private void remove() {
        Set<String> ids = descendants(Profile.all(vault.snapshot()));
        if (!ids.isEmpty() && confirm("删除连接与目录", "将同时删除其子项，共 " + ids.size() + " 项，是否继续？"))
            update(data -> ids.forEach(id -> Profile.remove(data, id)));
    }

    private void move() {
        List<Profile> list = Profile.all(vault.snapshot());
        Set<String> excluded = descendants(list);
        if (excluded.isEmpty()) return;
        List<Profile> folders = new ArrayList<>();
        folders.add(new Profile("").set("name", "根目录"));
        for (Profile p : list) if (p.folder() && !excluded.contains(p.id)) folders.add(p);
        ChoiceDialog<Profile> d = new ChoiceDialog<>(folders.get(0), folders);
        d.setHeaderText("移动到目录");
        d.initOwner(stage);
        d.showAndWait().ifPresent(this::moveTo);
    }

    private void moveTo(Profile folder) {
        Set<String> excluded = descendants(Profile.all(vault.snapshot()));
        if (excluded.contains(folder.id)) return;
        update(data -> {
            for (Profile p : selected()) if (!excluded.contains(p.get("parent")))
                data.setProperty("item." + p.id + ".parent", folder.id);
        });
    }

    private void open(Profile saved, boolean file, boolean window) {
        Profile p = saved.effective(vault.snapshot());
        if (p.folder() || file && !p.is("SSH")) return;
        try {
            if (p.is("RDP")) { Rdp.launch(p); return; }
            BorderPane view = file ? new Browser(vault, p) : new Terminal(vault, p);
            Runnable release = () -> {
                if (view instanceof Browser) ((Browser)view).close(); else ((Terminal)view).close();
            };
            String caption = p + (file ? " · SFTP" : "");
            if (window || "独立窗口".equals(p.get("open")) || "全屏".equals(p.get("open"))) {
                Stage w = new Stage();
                w.getIcons().setAll(Icons.WINDOWS);
                windows.add(w);
                w.setTitle(caption);
                w.setScene(scene(view, 1000, 670));
                w.setOnHidden(e -> { windows.remove(w); release.run(); });
                w.show();
                w.setFullScreen("全屏".equals(p.get("open")));
                return;
            }
            Tab tab = new Tab(caption, view);
            MenuItem manage = item("打开文件管理", () -> open(p, true, false));
            manage.setDisable(!p.is("SSH"));
            tab.setContextMenu(new ContextMenu(manage, item("关闭其他", () -> closeTabs(tab)),
                    item("关闭全部", () -> closeTabs(null))));
            releases.put(tab, release);
            tabs.getTabs().add(tab);
            if (!"后台标签".equals(p.get("open"))) tabs.getSelectionModel().select(tab);
        } catch (Exception ex) { message(error(ex)); }
    }

    private void closeTabs(Tab keep) {
        for (Tab tab : new ArrayList<>(releases.keySet())) if (tab != keep) tabs.getTabs().remove(tab);
        if (keep == null) tabs.getSelectionModel().selectFirst();
    }

    private Node proxies() {
        ListView<Profile> list = new ListView<>();
        list.setPlaceholder(new Label("暂无跳板机。新增后即可在主机配置中选用。"));
        list.setPrefHeight(240);
        Runnable reload = () -> {
            list.getItems().clear();
            Properties data = vault.snapshot();
            for (Profile p : Profile.all(data)) if (p.is("跳板机")) list.getItems().add(p);
            list.setCellFactory(v -> new ListCell<Profile>() {
                protected void updateItem(Profile p, boolean empty) {
                    super.updateItem(p, empty);
                    setText(empty || p == null ? null : p + "   " + p.endpoint() + (p.id.equals(data.getProperty("defaultJump")) ? "    默认" : ""));
                }
            });
        };
        reload.run();
        list.setContextMenu(new ContextMenu(item("编辑", () -> {
                    Profile p = list.getSelectionModel().getSelectedItem();
                    if (p != null) { edit(p); reload.run(); }
                }), item("设为默认", () -> {
                    Profile p = list.getSelectionModel().getSelectedItem();
                    if (p != null) { update(d -> d.setProperty("defaultJump", p.id)); reload.run(); }
                }), item("删除", () -> {
                    Profile p = list.getSelectionModel().getSelectedItem();
                    if (p != null && confirm("删除跳板机", "引用它的连接需要重新选择跳板机。是否删除？")) {
                        update(d -> {
                            Profile.remove(d, p.id);
                            if (p.id.equals(d.getProperty("defaultJump"))) d.remove("defaultJump");
                        });
                        reload.run();
                    }
                })));
        VBox pane = new VBox(12, button("新增跳板机", () -> { create("跳板机"); reload.run(); }),
                list, new Label("右键编辑、删除或设为默认。跳板机变更立即保存。"));
        pane.setPadding(new Insets(12));
        return pane;
    }

    private void changePassword(boolean remove, Runnable reload) {
        try {
            if (vault.hasPassword()) {
                String old = password("验证当前主密码", false);
                if (old == null) return;
                char[] current = old.toCharArray();
                try {
                    if (!vault.matches(current)) { message("当前主密码不正确"); return; }
                } finally { Arrays.fill(current, '\0'); }
            }
            if (remove && !confirm("取消主密码", "当前 Windows 账户将可直接打开连接库。跨电脑迁移前请先重新设置主密码。继续？")) return;
            String secret = remove ? "" : password("设置新的主密码", true);
            if (secret == null) return;
            char[] next = secret.toCharArray();
            try { vault.changePassword(next); }
            finally { Arrays.fill(next, '\0'); }
            reload.run();
            message(remove ? "已取消主密码，下次由此 Windows 账户自动解锁" : "主密码已生效，下次启动需要输入");
        } catch (Exception | LinkageError ex) { message(error(ex)); }
    }

    private void settings() {
        Properties data = vault.snapshot();
        Form form = new Form();
        HBox defaults = new HBox(6);
        for (String type : Arrays.asList("SSH", "Telnet", "RDP")) {
            defaults.getChildren().add(button(type, () -> {
                Properties current = vault.snapshot();
                Profile template = Profile.defaults(current, type);
                if (new Editor(current, template, true).edit()) update(template::saveDefaults);
            }));
        }
        form.field("协议默认设置", defaults);
        TextField dirs = form.text("常用本地目录", data.getProperty("local", ""));
        dirs.setPromptText("多个目录用 | 分隔，默认目录在 SSH 主机中设置");
        CheckBox hide = form.field("系统托盘", new CheckBox("关闭时隐藏到托盘"));
        hide.setSelected(Boolean.parseBoolean(data.getProperty("tray")));
        hide.setDisable(!SystemTray.isSupported());
        TextField location = form.text("连接库位置", vault.location().toString());
        location.setEditable(false);
        location.positionCaret(0);
        Button setPass = new Button(), removePass = new Button("取消主密码");
        Runnable reload = () -> {
            setPass.setText(vault.hasPassword() ? "更改主密码" : "设置主密码");
            removePass.setManaged(vault.hasPassword());
            removePass.setVisible(vault.hasPassword());
        };
        reload.run();
        setPass.setOnAction(e -> changePassword(false, reload));
        removePass.setOnAction(e -> changePassword(true, reload));
        form.field("启动保护", new VBox(6, new HBox(8, setPass, removePass),
                new Label("立即生效。无主密码时由当前 Windows 账户自动解锁。")));
        ComboBox<String> keys = new ComboBox<>();
        for (String k : data.stringPropertyNames()) if (k.startsWith("key.")) keys.getItems().add(k.substring(4));
        form.field("已信任主机", new HBox(8, keys, button("查看指纹", () -> {
            String host = keys.getValue();
            if (host != null && confirm(host, data.getProperty("key." + host) + "\n\n忘记此主机密钥？")) {
                update(d -> d.remove("key." + host));
                keys.getItems().remove(host);
            }
        })));
        TabPane settings = new TabPane(new Tab("常规", form), new Tab("SSH 跳板机", proxies()));
        settings.setTabClosingPolicy(TabPane.TabClosingPolicy.UNAVAILABLE);
        settings.setPrefWidth(570);
        if (dialog("设置", settings)) {
            update(d -> { d.setProperty("local", dirs.getText().trim()); d.setProperty("tray", "" + hide.isSelected()); });
            setupTray();
        }
    }

    private void setupTray() {
        if (!SystemTray.isSupported()) return;
        if (tray != null) { SystemTray.getSystemTray().remove(tray); tray = null; }
        if (!Boolean.parseBoolean(vault.snapshot().getProperty("tray"))) return;
        try {
            java.awt.image.BufferedImage image = javafx.embed.swing.SwingFXUtils.fromFXImage(Icons.TRAY, null);
            java.awt.PopupMenu menu = new java.awt.PopupMenu();
            java.awt.MenuItem show = new java.awt.MenuItem("显示"), exit = new java.awt.MenuItem("退出");
            menu.add(show);
            menu.add(exit);
            java.awt.event.ActionListener restore = e -> Platform.runLater(() -> { stage.show(); stage.toFront(); });
            show.addActionListener(restore);
            exit.addActionListener(e -> Platform.runLater(this::quit));
            tray = new TrayIcon(image, "SimpleRemote", menu);
            tray.setImageAutoSize(true);
            tray.addActionListener(restore);
            SystemTray.getSystemTray().add(tray);
        } catch (Exception e) { tray = null; message(error(e)); }
    }

    private void about() {
        TextArea text = new TextArea();
        try (Scanner sc = new Scanner(getClass().getResourceAsStream("/commands.txt"), "UTF-8")) {
            text.setText(sc.useDelimiter("\\A").next());
        }
        text.setEditable(false);
        text.setPrefSize(650, 470);
        text.positionCaret(0);
        dialog("SimpleRemote  /  快捷键与 Linux 命令", text);
    }

    private void quit() {
        if (exiting) return;
        if (editing && !confirm("尚有未保存的主机配置", "放弃本次编辑并退出？")) return;
        if ((!releases.isEmpty() || !windows.isEmpty()) && !confirm("退出程序", "所有内置会话和传输将结束，是否继续？")) return;
        exiting = true;
        Platform.exit();
    }

    @Override public void stop() throws Exception {
        closeTabs(null);
        new ArrayList<>(windows).forEach(Stage::close);
        if (tray != null) SystemTray.getSystemTray().remove(tray);
        if (vault != null) {
            try {
                if (split != null) vault.update(d -> {
                    d.setProperty("split", String.valueOf(split.getDividerPositions()[0]));
                    d.setProperty("maximized", String.valueOf(stage.isMaximized()));
                    if (!stage.isMaximized() && !stage.isFullScreen()) {
                        d.setProperty("width", String.valueOf((int)stage.getScene().getWidth()));
                        d.setProperty("height", String.valueOf((int)stage.getScene().getHeight()));
                    }
                });
            } finally { vault.close(); }
        }
    }
}
