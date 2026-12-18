package remote;

import com.jcraft.jsch.*;
import javafx.application.Platform;
import javafx.beans.property.*;
import javafx.geometry.Orientation;
import javafx.scene.control.*;
import javafx.scene.input.*;
import javafx.scene.layout.*;
import javafx.stage.*;
import java.io.*;
import java.nio.file.*;
import java.nio.file.attribute.BasicFileAttributes;
import java.text.SimpleDateFormat;
import java.util.*;
import java.util.concurrent.*;
import java.util.function.Function;
import java.util.stream.Collectors;
import static remote.UI.*;

final class Browser extends BorderPane implements AutoCloseable {
    private final Vault vault;
    private final Profile profile;
    private final ScheduledExecutorService worker =
            Executors.newSingleThreadScheduledExecutor(r -> daemon(r, "sftp"));
    private volatile Connection connection;
    private volatile boolean closed;
    private ChannelSftp sftp;
    private final TextArea log = new TextArea();
    private final ListView<Job> queue = new ListView<>();
    private final Pane local, remote;
    private final List<Edit> edits = new ArrayList<>();
    private final Set<String> editing = new HashSet<>();

    private interface Action { void run() throws Exception; }
    Browser(Vault vault, Profile p) {
        this.vault = vault;
        this.profile = p;
        local = new Pane(false, vault.snapshot().getProperty("local", ""));
        remote = new Pane(true, p.get("remote"));
        SplitPane files = new SplitPane(local, remote);
        log.setEditable(false);
        log.setContextMenu(new ContextMenu(item("清空日志", log::clear)));
        queue.setPlaceholder(new Label("暂无传输任务"));
        queue.setCellFactory(v -> new ListCell<Job>() {
            protected void updateItem(Job job, boolean empty) {
                super.updateItem(job, empty);
                textProperty().unbind();
                if (empty) setText(null); else textProperty().bind(job.label);
            }
        });
        queue.setContextMenu(new ContextMenu(item("开始排队任务", this::runQueue),
                item("取消排队", () -> {
                    Job job = queue.getSelectionModel().getSelectedItem();
                    if (job != null && !job.running && !job.done) {
                        job.canceled = true;
                        job.done = true;
                        job.label.set(job.name + "    已取消");
                    }
                }), item("清空记录", () -> queue.getItems().removeIf(j -> j.done))));
        SplitPane bottom = new SplitPane(queue, log);
        SplitPane split = new SplitPane(files, bottom);
        split.setOrientation(Orientation.VERTICAL);
        split.setDividerPositions(0.75);
        setCenter(split);
        setTop(new ToolBar(button("上传 →", () -> local.transfer(false)),
                button("← 下载", () -> remote.transfer(false)), new Separator(),
                button("开始队列", this::runQueue), button("清空记录", () -> queue.getItems().removeIf(j -> j.done)),
                new Separator(), button("刷新两侧", this::refresh)));
        refresh();
        worker.scheduleWithFixedDelay(this::checkEdits, 2, 2, TimeUnit.SECONDS);
    }

    private ChannelSftp channel() throws Exception {
        if (closed) throw new IOException("已关闭");
        if (sftp == null || !sftp.isConnected() || sftp.isClosed()) {
            if (connection != null) connection.close();
            connection = new Connection(vault, questions);
            if (closed) throw new IOException("已关闭");
            sftp = connection.files(profile);
            info("SFTP 已连接 " + profile.endpoint());
        }
        return sftp;
    }

    private void info(String text) {
        Platform.runLater(() -> {
            if (closed) return;
            if (log.getLength() > 32000) log.deleteText(0, 16000);
            log.appendText(new SimpleDateFormat("HH:mm:ss  ").format(new Date()) + text + "\n");
        });
    }

    private void perform(Action action) {
        if (closed) return;
        worker.execute(() -> {
            if (closed) return;
            try { action.run(); }
            catch (Exception ex) { info("失败  " + error(ex)); }
        });
    }

    private void refresh() {
        if (!closed) { local.load(local.base); remote.load(remote.base); }
    }

    private static final class Entry {
        final String name, permissions, owner;
        final boolean directory;
        final long size, modified;
        Entry(String name, boolean directory, long size, long modified, String permissions, String owner) {
            this.name = name;
            this.directory = directory;
            this.size = size;
            this.modified = modified;
            this.permissions = permissions;
            this.owner = owner;
        }
        String type() {
            if (directory) return "目录";
            int i = name.lastIndexOf('.');
            return i <= 0 ? "文件" : name.substring(i + 1).toUpperCase(Locale.ROOT);
        }
        String icon() {
            if (directory) return "▰  ";
            if (type().matches("ZIP|JAR|GZ|RAR|7Z")) return "▤  ";
            if (type().matches("JAVA|JS|PY|CS|SH|CMD|CPP|XML")) return "‹›  ";
            return "▧  ";
        }
    }

    private final class Pane extends BorderPane {
        final boolean server;
        final TableView<Entry> table = new TableView<>();
        final ComboBox<String> path = new ComboBox<>();
        final String initial;
        String base;
        int generation;

        Pane(boolean server, String favorites) {
            this.server = server;
            path.setEditable(true);
            path.setMaxWidth(Double.MAX_VALUE);
            HBox.setHgrow(path, Priority.ALWAYS);
            for (String dir : favorites.split("\\|")) if (!dir.trim().isEmpty()) path.getItems().add(dir.trim());
            initial = initialDirectory(profile, server, favorites);
            if (server && !path.getItems().contains("~")) path.getItems().add(0, "~");
            if (!initial.isEmpty() && !path.getItems().contains(initial)) path.getItems().add(0, initial);
            base = initial;
            path.getEditor().setOnAction(e -> load(path.getEditor().getText()));
            path.setOnAction(e -> {
                if (path.getValue() != null && !path.getValue().equals(base)) load(path.getValue());
            });
            HBox nav = new HBox(4, button("↑", this::parent), path, button("刷新", () -> load(base)), button("默认", () -> load(initial)));
            if (!server) nav.getChildren().add(button("浏览", () -> {
                File dir = new DirectoryChooser().showDialog(owner);
                if (dir != null) load(dir.getAbsolutePath());
            }));
            nav.setPadding(new javafx.geometry.Insets(6));
            setTop(new VBox(new Label(server ? "  远程   /   " + profile : "  本地"), nav));
            setCenter(table);
            table.setPlaceholder(new Label("目录为空或尚未加载"));
            table.getSelectionModel().setSelectionMode(SelectionMode.MULTIPLE);
            column("名称", 180, e -> e.icon() + e.name);
            column("大小", 85, e -> e.directory ? null : e.size);
            column("类型", 62, Entry::type);
            column("修改时间", 140, e -> new SimpleDateFormat("yyyy-MM-dd HH:mm").format(new Date(e.modified)));
            column("权限", 106, e -> e.permissions);
            column("所有者", 94, e -> e.owner);
            table.setSortPolicy(v -> {
                Comparator<Entry> order = Comparator.comparing(e -> !e.directory);
                if (v.getComparator() != null) order = order.thenComparing(v.getComparator());
                v.getItems().sort(order.thenComparing(e -> e.name, String.CASE_INSENSITIVE_ORDER));
                return true;
            });
            table.setRowFactory(v -> {
                TableRow<Entry> row = new TableRow<>();
                row.setOnMouseClicked(e -> {
                    if (row.isEmpty() || e.getButton() != MouseButton.PRIMARY || e.getClickCount() != 2) return;
                    Entry entry = row.getItem();
                    if (entry.directory) {
                        try { load(child(entry.name)); } catch (Exception ex) { message(error(ex)); }
                    } else transfer(false);
                });
                return row;
            });
            ContextMenu menu = new ContextMenu(item("刷新    F5", () -> load(base)),
                    item("新建目录", () -> create(true)), item("新建文件", () -> create(false)),
                    item(server ? "下载" : "上传", () -> transfer(false)), item("添加到队列", () -> transfer(true)),
                    item("重命名    F2", this::rename), item("复制完整路径", this::copy));
            if (server) menu.getItems().addAll(item("编辑", () -> edit(false)), item("自定义编辑…", () -> edit(true)),
                    item("修改权限 / 属主", this::permissions));
            menu.getItems().add(item("删除    Delete", this::remove));
            table.setContextMenu(menu);
            table.setOnKeyPressed(e -> {
                switch (e.getCode()) {
                    case F5: load(base); break;
                    case F2: rename(); break;
                    case DELETE: remove(); break;
                    case BACK_SPACE: parent(); break;
                    default: return;
                }
                e.consume();
            });
        }

        private <T> void column(String title, double width, Function<Entry,T> value) {
            TableColumn<Entry,T> col = new TableColumn<>(title);
            col.setCellValueFactory(e -> new ReadOnlyObjectWrapper<>(value.apply(e.getValue())));
            col.setPrefWidth(width);
            table.getColumns().add(col);
        }

        void parent() {
            if (server) load(base.length() < 2 ? "/" : base.substring(0, Math.max(1, base.lastIndexOf('/'))));
            else {
                Path p = Paths.get(base).getParent();
                if (p != null) load(p.toString());
            }
        }

        void load(String target) {
            int request = ++generation;
            perform(() -> {
                List<Entry> result = new ArrayList<>();
                String dir;
                if (server) {
                    ChannelSftp s = channel();
                    String dest = target.isEmpty() || target.equals("~") ? s.getHome() :
                            target.startsWith("~/") ? s.getHome() + target.substring(1) : target;
                    Transfers.path(dest);
                    dir = s.realpath(dest);
                    if (!s.stat(dir).isDir()) throw new IOException("这不是目录");
                    for (ChannelSftp.LsEntry e : Transfers.entries(s, dir)) {
                        SftpATTRS a = e.getAttrs();
                        result.add(new Entry(e.getFilename(), a.isDir() && !a.isLink(), a.getSize(),
                                Integer.toUnsignedLong(a.getMTime()) * 1000, a.getPermissionsString(),
                                a.getUId() + "/" + a.getGId()));
                    }
                } else {
                    Path folder = Paths.get(target).toRealPath();
                    dir = folder.toString();
                    try (DirectoryStream<Path> children = Files.newDirectoryStream(folder)) {
                        for (Path next : children) {
                            try {
                                BasicFileAttributes a = Files.readAttributes(next, BasicFileAttributes.class, LinkOption.NOFOLLOW_LINKS);
                                result.add(new Entry(next.getFileName().toString(), a.isDirectory(), a.size(),
                                        a.lastModifiedTime().toMillis(), "", ""));
                            } catch (IOException ignored) {}
                        }
                    }
                }
                Platform.runLater(() -> {
                    if (closed || generation != request) return;
                    base = dir;
                    path.setValue(dir);
                    if (!path.getItems().contains(dir)) path.getItems().add(dir);
                    table.getItems().setAll(result);
                    table.sort();
                });
            });
        }

        String child(String name) throws IOException {
            Transfers.name(name);
            return server ? Transfers.child(base, name) : Paths.get(base).resolve(name).toString();
        }

        List<Entry> selected() { return new ArrayList<>(table.getSelectionModel().getSelectedItems()); }

        void copy() {
            try {
                List<String> paths = new ArrayList<>();
                for (Entry entry : selected()) paths.add(child(entry.name));
                if (paths.isEmpty()) return;
                ClipboardContent data = new ClipboardContent();
                data.putString(String.join("\n", paths));
                Clipboard.getSystemClipboard().setContent(data);
            } catch (Exception ex) { message(error(ex)); }
        }

        void change(Action action) {
            perform(() -> {
                try { action.run(); }
                finally { Platform.runLater(() -> { if (!closed) load(base); }); }
            });
        }

        void create(boolean folder) {
            String name = prompt(folder ? "新建目录" : "新建文件", "");
            if (name == null) return;
            try {
                String full = child(name);
                change(() -> {
                    if (server) {
                        if (Transfers.stat(channel(), full) != null) throw new FileAlreadyExistsException(full);
                        if (folder) channel().mkdir(full);
                        else channel().put(new ByteArrayInputStream(new byte[0]), full);
                    } else if (folder) Files.createDirectory(Paths.get(full));
                    else Files.createFile(Paths.get(full));
                });
            } catch (Exception ex) { message(error(ex)); }
        }

        void rename() {
            if (selected().size() != 1) return;
            String name = selected().get(0).name;
            String next = prompt("重命名", name);
            if (next == null || next.equals(name)) return;
            try {
                String from = child(name), to = child(next);
                change(() -> {
                    if (server) {
                        if (Transfers.stat(channel(), to) != null) throw new FileAlreadyExistsException(to);
                        channel().rename(from, to);
                    } else Files.move(Paths.get(from), Paths.get(to));
                });
            } catch (Exception ex) { message(error(ex)); }
        }

        void remove() {
            try {
                List<String> paths = new ArrayList<>();
                for (Entry e : selected()) paths.add(child(e.name));
                if (paths.isEmpty() || !confirm("永久删除 " + paths.size() + " 项及子目录？",
                        String.join("\n", paths.subList(0, Math.min(8, paths.size()))) + "\n此操作无法撤销。")) return;
                change(() -> {
                    for (String f : paths) {
                        if (server) Transfers.deleteRemote(channel(), f);
                        else Transfers.deleteLocal(Paths.get(f));
                    }
                });
            } catch (Exception ex) { message(error(ex)); }
        }

        void permissions() {
            try {
                List<String> paths = new ArrayList<>();
                for (Entry e : selected()) paths.add(child(e.name));
                if (paths.isEmpty()) return;
                Form form = new Form();
                TextField mode = form.text("八进制权限", ""), uid = form.text("用户 ID", ""), gid = form.text("组 ID", "");
                if (!dialog("修改 " + paths.size() + " 项 · 留空保持原值", form)) return;
                if (!mode.getText().isEmpty() && !mode.getText().matches("[0-7]{3,4}"))
                    throw new IOException("权限示例 644 或 0755");
                int user = uid.getText().isEmpty() ? -1 : Integer.parseUnsignedInt(uid.getText());
                int group = gid.getText().isEmpty() ? -1 : Integer.parseUnsignedInt(gid.getText());
                int permissions = mode.getText().isEmpty() ? -1 : Integer.parseInt(mode.getText(), 8);
                change(() -> {
                    for (String f : paths) {
                        if (channel().lstat(f).isLink()) throw new IOException("不跟随符号链接");
                        if (user != -1) channel().chown(user, f);
                        if (group != -1) channel().chgrp(group, f);
                        if (permissions != -1) channel().chmod(permissions, f);
                    }
                });
            } catch (Exception ex) { message(error(ex)); }
        }

        void transfer(boolean deferred) {
            try {
                for (Entry e : selected()) {
                    Job job = new Job(e.name, server, Paths.get(local.child(e.name)), remote.child(e.name));
                    queue.getItems().add(job);
                    if (!deferred) job.start();
                }
            } catch (Exception ex) { message(error(ex)); }
        }

        void edit(boolean custom) {
            List<Entry> entries = selected();
            if (entries.isEmpty()) return;
            File editor = custom ? new FileChooser().showOpenDialog(owner) : null;
            if (custom && editor == null) return;
            try {
                for (Entry e : entries) if (!e.directory) {
                    String full = child(e.name);
                    perform(() -> beginEdit(full, e.name, editor));
                }
            } catch (Exception ex) { message(error(ex)); }
        }
    }

    static String initialDirectory(Profile p, boolean server, String favorites) {
        String key = server ? "remoteDir" : "localDir";
        String dir = p.get(key).trim();
        if (!p.fields.containsKey(key)) {
            // Existing profiles used the first favorite as the initial location.
            dir = favorites.split("\\|", -1)[0].trim();
        }
        if (server) return dir.isEmpty() ? "~" : dir;
        if (!dir.isEmpty() && new File(dir).isDirectory()) return dir;
        File desktop = javax.swing.filechooser.FileSystemView.getFileSystemView().getHomeDirectory();
        return desktop.isDirectory() ? desktop.getAbsolutePath() : System.getProperty("user.home");
    }

    private void runQueue() { queue.getItems().forEach(Job::start); }

    private final class Job {
        final String name, remoteName;
        final boolean download;
        final Path localName;
        final StringProperty label = new SimpleStringProperty();
        volatile boolean submitted, canceled, running, done;
        long last;
        Job(String file, boolean download, Path localName, String remoteName) {
            name = (download ? "↓ 下载    " : "↑ 上传    ") + file;
            this.localName = localName;
            this.remoteName = remoteName;
            this.download = download;
            label.set(name + "    等待开始");
        }
        void start() {
            if (submitted || done) return;
            submitted = true;
            label.set(name + "    排队中");
            perform(() -> {
                running = true;
                if (canceled) return;
                try {
                    ChannelSftp s = channel();
                    boolean exists = download ? Files.exists(localName, LinkOption.NOFOLLOW_LINKS)
                            : Transfers.stat(s, remoteName) != null;
                    if (exists && !ask(() -> confirm("目标已存在，覆盖同名文件并合并目录？",
                            download ? localName.toString() : remoteName))) {
                        status("已跳过");
                        return;
                    }
                    Transfers transfer = new Transfers(s, bytes -> {
                        if (System.currentTimeMillis() - last > 200) {
                            last = System.currentTimeMillis();
                            status(bytes / 1024 + " KB");
                        }
                    });
                    if (download) transfer.download(remoteName, localName, exists);
                    else transfer.upload(localName, remoteName, exists);
                    status("完成");
                    info(name + "  完成");
                } catch (Exception ex) {
                    status("失败 · " + error(ex));
                    throw ex;
                } finally {
                    done = true;
                    Platform.runLater(Browser.this::refresh);
                }
            });
        }
        void status(String text) { Platform.runLater(() -> label.set(name + "    " + text)); }
    }

    private static final class Edit {
        final String remote;
        final Path file;
        long modified, size;
        int timestamp;
        long remoteSize;
        Edit(String remote, Path file, SftpATTRS attrs) throws Exception {
            this.remote = remote;
            this.file = file;
            modified = Files.getLastModifiedTime(file).toMillis();
            size = Files.size(file);
            timestamp = attrs.getMTime();
            remoteSize = attrs.getSize();
        }
    }

    private void beginEdit(String full, String name, File program) throws Exception {
        if (editing.contains(full)) throw new IOException("该文件已在编辑中");
        Path temp = Files.createTempDirectory("SimpleRemote-edit-").resolve(name);
        SftpATTRS attrs = channel().lstat(full);
        new Transfers(channel(), n -> {}).download(full, temp, false);
        Edit edit = new Edit(full, temp, attrs);
        if (program != null) new ProcessBuilder(program.getAbsolutePath(), temp.toString()).start();
        else if (java.awt.Desktop.isDesktopSupported() && java.awt.Desktop.getDesktop().isSupported(java.awt.Desktop.Action.EDIT))
            java.awt.Desktop.getDesktop().edit(temp.toFile());
        else new ProcessBuilder(Paths.get(System.getenv("SystemRoot"), "System32", "notepad.exe").toString(), temp.toString()).start();
        edits.add(edit);
        editing.add(full);
        info("保存后自动上传，关闭标签停止监视。本地副本 " + temp);
    }

    private void checkEdits() {
        Iterator<Edit> it = edits.iterator();
        while (it.hasNext() && !closed) {
            Edit edit = it.next();
            try {
                long time = Files.getLastModifiedTime(edit.file).toMillis(), length = Files.size(edit.file);
                if (time == edit.modified && length == edit.size) continue;
                Thread.sleep(400);
                if (Files.getLastModifiedTime(edit.file).toMillis() != time || Files.size(edit.file) != length) continue;
                SftpATTRS old = channel().lstat(edit.remote);
                if (old.getMTime() != edit.timestamp || old.getSize() != edit.remoteSize)
                    throw new IOException("远程文件也已变动，请人工合并");
                new Transfers(channel(), n -> {}).upload(edit.file, edit.remote, true);
                SftpATTRS now = channel().lstat(edit.remote);
                edit.remoteSize = now.getSize();
                edit.timestamp = now.getMTime();
                edit.modified = time;
                edit.size = length;
                info("已回传 " + edit.remote);
                Platform.runLater(() -> { if (!closed) remote.load(remote.base); });
            } catch (Exception ex) {
                info("已停止自动上传 " + edit.file + "  " + error(ex));
                editing.remove(edit.remote);
                it.remove();
            }
        }
    }

    public void close() {
        closed = true;
        worker.shutdownNow();
        Connection c = connection;
        if (c != null) pool.execute(c::close);
    }
}
