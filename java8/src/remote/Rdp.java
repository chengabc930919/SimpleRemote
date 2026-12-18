package remote;

import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;

final class Rdp {
    static final String[] KEYS = {"redirectclipboard", "redirectprinters", "redirectsmartcards",
            "redirectcomports", "audiocapturemode", "drives"};
    static final String[] LABELS = {"剪贴板", "打印机", "智能卡", "串口", "麦克风", "所有本地驱动器"};

    static List<String> settings(Profile p) {
        p.validate();
        String host = p.get("host");
        if (host.contains(":")) host = "[" + host + "]";
        List<String> lines = new ArrayList<>();
        lines.add("full address:s:" + host + ":" + p.port());
        lines.add("username:s:" + p.get("user"));
        lines.add("prompt for credentials:i:1");
        lines.add("authentication level:i:2");
        lines.add("screen mode id:i:" + ("全屏".equals(p.get("resolution")) ? 2 : 1));
        String[] size = p.get("resolution").split("x");
        if (size.length == 2) {
            lines.add("desktopwidth:i:" + Integer.parseInt(size[0]));
            lines.add("desktopheight:i:" + Integer.parseInt(size[1]));
        }
        for (String key : KEYS) {
            boolean on = Boolean.parseBoolean(p.get(key, String.valueOf(key.equals("redirectclipboard"))));
            if (key.equals("drives")) lines.add("drivestoredirect:s:" + (on ? "*" : ""));
            else lines.add(key + ":i:" + (on ? 1 : 0));
        }
        lines.add("session bpp:i:" + Integer.parseInt(p.get("depth", "32")));
        lines.add("audiomode:i:" + Integer.parseInt(p.get("audio", "0")));
        lines.add("keyboardhook:i:" + Integer.parseInt(p.get("keys", "2")));
        lines.add("connection type:i:" + Integer.parseInt(p.get("speed", "7")));
        return lines;
    }

    static void launch(Profile p) throws Exception {
        List<String> config = settings(p);
        Path file = Files.createTempFile("SimpleRemote-", ".rdp");
        try {
            Files.write(file, ("\ufeff" + String.join("\r\n", config) + "\r\n").getBytes(StandardCharsets.UTF_16LE));
            String exe = Paths.get(System.getenv("SystemRoot"), "System32", "mstsc.exe").toString();
            Process process = new ProcessBuilder(exe, file.toString()).start();
            UI.pool.execute(() -> {
                try { process.waitFor(); Files.deleteIfExists(file); }
                catch (Exception ignored) {}
            });
        } catch (Exception ex) {
            Files.deleteIfExists(file);
            throw ex;
        }
    }
}
