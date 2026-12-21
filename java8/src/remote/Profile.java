package remote;

import java.util.*;

final class Profile {
    static final String DEFAULT_TERMINAL_SIZE = "18";
    final String id;
    final Properties fields = new Properties();

    Profile() { this(UUID.randomUUID().toString()); }
    Profile(String id) { this.id = id; }
    Profile(Properties data, String id) {
        this(id);
        String prefix = "item." + id + ".";
        for (String k : data.stringPropertyNames())
            if (k.startsWith(prefix)) fields.setProperty(k.substring(prefix.length()), data.getProperty(k));
    }
    Profile set(String key, String value) { fields.setProperty(key, value); return this; }
    String get(String key) { return fields.getProperty(key, ""); }
    String get(String key, String fallback) { return fields.getProperty(key, fallback); }
    boolean is(String type) { return type.equals(get("type")); }
    boolean folder() { return is("目录"); }
    int port() { return Integer.parseInt(get("port")); }
    String endpoint() { return "[" + get("host") + "]:" + port(); }
    public String toString() { return get("name"); }

    void validate() {
        if (get("name").trim().isEmpty()) throw new IllegalArgumentException("请填写名称");
        if (folder()) return;
        String host = get("host");
        if (host.isEmpty() || host.startsWith("-") || host.matches("(?s).*[\\s\\p{Cntrl}/\\\\,\\[\\]\"*?].*"))
            throw new IllegalArgumentException("请填写单独的主机名或 IP，端口请填在端口栏");
        if (get("user").matches("(?s).*\\p{Cntrl}.*")) throw new IllegalArgumentException("用户名含控制字符");
        if (!get("port").matches("[0-9]{1,5}") || port() < 1 || port() > 65535)
            throw new IllegalArgumentException("端口范围为 1 – 65535");
        if ((is("SSH") || is("跳板机")) && get("user").isEmpty())
            throw new IllegalArgumentException("请填写 SSH 用户名");
    }

    void save(Properties data) {
        remove(data, id);
        for (String k : fields.stringPropertyNames()) data.setProperty("item." + id + "." + k, get(k));
    }

    // Only display and redirection options can be shared across machines.
    private static final Set<String> OPTIONS = new HashSet<>(Arrays.asList(
            "open", "encoding", "scheme", "size", "font", "resolution", "depth", "audio", "keys", "speed",
            "redirectclipboard", "redirectprinters", "redirectsmartcards", "redirectcomports", "audiocapturemode", "drives"));

    static Profile defaults(Properties data, String type) {
        Profile template = new Profile().set("type", type);
        for (String key : OPTIONS) {
            String value = data.getProperty("defaults." + type + "." + key);
            if (value != null) template.set(key, value);
        }
        return template;
    }

    void saveDefaults(Properties data) {
        for (String key : OPTIONS) if (fields.containsKey(key))
            data.setProperty("defaults." + get("type") + "." + key, get(key));
    }

    Profile effective(Properties data) {
        if (!"true".equals(get("inherit"))) return this;
        Profile resolved = new Profile(id);
        resolved.fields.putAll(fields);
        OPTIONS.forEach(resolved.fields::remove);
        resolved.fields.putAll(defaults(data, get("type")).fields);
        return resolved;
    }

    static void remove(Properties data, String id) {
        data.keySet().removeIf(k -> k.toString().startsWith("item." + id + "."));
    }

    static List<Profile> all(Properties data) {
        List<Profile> list = new ArrayList<>();
        for (String k : data.stringPropertyNames())
            if (k.startsWith("item.") && k.endsWith(".type"))
                list.add(new Profile(data, k.substring(5, k.length() - 5)));
        list.sort(Comparator.comparing((Profile p) -> !p.folder()).thenComparing(Profile::toString));
        return list;
    }

    Profile jump(Properties data) {
        String ref = get("jump");
        if (ref.isEmpty()) return null;
        if ("default".equals(ref)) ref = data.getProperty("defaultJump", "");
        Profile jump = new Profile(data, ref);
        if (!jump.is("跳板机")) throw new IllegalStateException("请先配置有效的 SSH 跳板机");
        return jump;
    }
}
