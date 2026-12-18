package remote;

import com.jcraft.jsch.*;
import java.io.*;
import java.nio.file.*;
import java.util.*;
import java.util.function.LongConsumer;

final class Transfers {
    private final ChannelSftp sftp;
    private final LongConsumer progress;
    Transfers(ChannelSftp sftp, LongConsumer progress) {
        this.sftp = sftp;
        this.progress = progress;
    }

    static void name(String value) throws IOException {
        if (value.isEmpty() || value.equals(".") || value.equals("..") ||
                value.matches("(?s).*[\\\\/:*?\"<>|\\p{Cntrl}].*") || value.endsWith(".") || value.endsWith(" ") ||
                value.matches("(?i)(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\\..*)?"))
            throw new IOException("不安全或 Windows 不支持的文件名");
    }

    static String child(String base, String name) throws IOException {
        name(name);
        path(base);
        return (base.endsWith("/") ? base : base + "/") + name;
    }

    static void path(String base) throws IOException {
        if (!base.startsWith("/") || base.matches("(?s).*[\\\\*?\\p{Cntrl}].*"))
            throw new IOException("请使用不含通配符的远程绝对路径");
    }

    @SuppressWarnings("unchecked")
    static List<ChannelSftp.LsEntry> entries(ChannelSftp sftp, String base) throws Exception {
        path(base);
        List<ChannelSftp.LsEntry> items = new ArrayList<>();
        for (ChannelSftp.LsEntry e : sftp.ls(base)) {
            String name = e.getFilename();
            if (!name.equals(".") && !name.equals("..")) items.add(e);
        }
        return items;
    }

    static SftpATTRS stat(ChannelSftp sftp, String remote) throws Exception {
        path(remote);
        try { return sftp.lstat(remote); }
        catch (SftpException ex) {
            if (ex.id == ChannelSftp.SSH_FX_NO_SUCH_FILE) return null;
            throw ex;
        }
    }

    private final SftpProgressMonitor monitor = new SftpProgressMonitor() {
        long done;
        public void init(int op, String src, String dst, long max) { done = 0; }
        public boolean count(long bytes) {
            progress.accept(done += bytes);
            return !Thread.currentThread().isInterrupted();
        }
        public void end() {}
    };

    static void check() throws InterruptedIOException {
        if (Thread.currentThread().isInterrupted()) throw new InterruptedIOException("已取消");
    }

    void upload(Path local, String remote, boolean replace) throws Exception {
        check();
        if (Files.isSymbolicLink(local)) throw new IOException("不跟随本地符号链接");
        SftpATTRS old = stat(sftp, remote);
        if (old != null && !replace) throw new FileAlreadyExistsException(remote);
        if (Files.isDirectory(local, LinkOption.NOFOLLOW_LINKS)) {
            if (old == null) sftp.mkdir(remote);
            else if (!old.isDir() || old.isLink()) throw new IOException("目标不是普通目录");
            try (DirectoryStream<Path> children = Files.newDirectoryStream(local)) {
                for (Path next : children) upload(next, child(remote, next.getFileName().toString()), replace);
            }
            return;
        }
        if (!Files.isRegularFile(local, LinkOption.NOFOLLOW_LINKS) ||
                old != null && (old.isLink() || !old.isReg())) throw new IOException("只能上传普通文件");
        String tmp = remote.substring(0, remote.lastIndexOf('/') + 1) + ".sr-" + UUID.randomUUID();
        try {
            try (InputStream in = Files.newInputStream(local, LinkOption.NOFOLLOW_LINKS)) {
                sftp.put(in, tmp, monitor);
            }
            check();
            if (old != null) sftp.chmod(old.getPermissions() & 0777, tmp);
            if (!replace && stat(sftp, remote) != null) throw new FileAlreadyExistsException(remote);
            sftp.rename(tmp, remote);
        } catch (Exception ex) {
            try { sftp.rm(tmp); } catch (Exception ignored) {}
            throw ex;
        }
    }

    void download(String remote, Path local, boolean replace) throws Exception {
        check();
        SftpATTRS attr = stat(sftp, remote);
        if (attr == null || attr.isLink() || Files.isSymbolicLink(local)) throw new IOException("路径不存在或是符号链接");
        if (Files.exists(local, LinkOption.NOFOLLOW_LINKS) && !replace)
            throw new FileAlreadyExistsException(local.toString());
        if (attr.isDir()) {
            Files.createDirectories(local);
            for (ChannelSftp.LsEntry e : entries(sftp, remote)) {
                String name = e.getFilename();
                String next = child(remote, name);
                download(next, local.resolve(name), replace);
            }
            return;
        }
        if (!attr.isReg()) throw new IOException("只能下载普通文件");
        Path tmp = Files.createTempFile(local.toAbsolutePath().getParent(), ".sr-", ".part");
        try {
            try (OutputStream out = Files.newOutputStream(tmp)) { sftp.get(remote, out, monitor); }
            check();
            if (replace) Files.move(tmp, local, StandardCopyOption.REPLACE_EXISTING);
            else Files.move(tmp, local);
        } finally { Files.deleteIfExists(tmp); }
    }

    static void deleteRemote(ChannelSftp sftp, String remote) throws Exception {
        check();
        path(remote);
        if (remote.equals("/") || remote.endsWith("/..") || remote.endsWith("/.")) throw new IOException("禁止删除此路径");
        SftpATTRS a = sftp.lstat(remote);
        if (a.isDir() && !a.isLink()) {
            for (ChannelSftp.LsEntry e : entries(sftp, remote)) deleteRemote(sftp, child(remote, e.getFilename()));
            sftp.rmdir(remote);
        } else sftp.rm(remote);
    }

    static void deleteLocal(Path local) throws Exception {
        check();
        if (local.toAbsolutePath().normalize().getParent() == null) throw new IOException("禁止删除根目录");
        if (Files.isDirectory(local, LinkOption.NOFOLLOW_LINKS)) {
            try (DirectoryStream<Path> children = Files.newDirectoryStream(local)) {
                for (Path child : children) deleteLocal(child);
            }
        }
        Files.delete(local);
    }
}
