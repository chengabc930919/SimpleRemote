import java.io.*;
import java.net.*;
import java.nio.file.*;
import java.util.*;
import java.util.jar.*;

/** Load the original dependency JARs intact, including signed providers and JNA resources. */
public final class Launcher {
    public static void main(String[] args) throws Exception {
        URL app = Launcher.class.getProtectionDomain().getCodeSource().getLocation();
        List<URL> urls = new ArrayList<>();
        urls.add(app);
        Path dir = Files.createTempDirectory("simpleremote-");
        dir.toFile().deleteOnExit();
        try (JarFile jar = new JarFile(new File(app.toURI()))) {
            Enumeration<JarEntry> entries = jar.entries();
            while (entries.hasMoreElements()) {
                JarEntry entry = entries.nextElement();
                if (!entry.getName().matches("lib/[A-Za-z0-9._-]+[.]jar")) continue;
                Path file = dir.resolve(entry.getName().substring(4));
                file.toFile().deleteOnExit();
                try (InputStream in = jar.getInputStream(entry)) {
                    Files.copy(in, file);
                }
                urls.add(file.toUri().toURL());
            }
        }
        // Cached resource connections would keep the temporary JARs locked on Windows.
        new URL("jar:" + app + "!/").openConnection().setDefaultUseCaches(false);
        // Keep JavaFX from the JRE while loading the app and its libraries together.
        try (URLClassLoader loader = new URLClassLoader(urls.toArray(new URL[0]),
                Launcher.class.getClassLoader().getParent())) {
            Thread.currentThread().setContextClassLoader(loader);
            Class.forName("remote.Main", true, loader).getMethod("main", String[].class)
                    .invoke(null, (Object)args);
        }
    }
}
