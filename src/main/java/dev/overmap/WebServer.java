package dev.overmap;

import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.Executors;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Wbudowany serwer HTTP: strona, kafelki i JSON z graczami. */
final class WebServer {
    private static final Pattern TILE = Pattern.compile("^/tiles/(-?\\d+)/(-?\\d+)_(-?\\d+)\\.png$");

    private final OverMapMod mod;
    private final TileStore store;
    private final HttpServer server;

    WebServer(OverMapMod mod, TileStore store, String bind, int port) throws IOException {
        this.mod = mod;
        this.store = store;
        this.server = HttpServer.create(new InetSocketAddress(bind, port), 0);
        this.server.setExecutor(Executors.newFixedThreadPool(4, r -> {
            Thread t = new Thread(r, "OverMap-http");
            t.setDaemon(true);
            return t;
        }));
        server.createContext("/", this::handle);
    }

    void start() {
        server.start();
    }

    void stop() {
        server.stop(0);
    }

    private void handle(HttpExchange ex) {
        try {
            String path = ex.getRequestURI().getPath();
            if (path.equals("/") || path.equals("/index.html")) {
                try (InputStream in = OverMapMod.class.getResourceAsStream("/overmap_web/index.html")) {
                    byte[] body = in == null ? new byte[0] : in.readAllBytes();
                    send(ex, in == null ? 404 : 200, "text/html; charset=utf-8", body, "no-cache");
                }
            } else if (path.equals("/data/players.json")) {
                send(ex, 200, "application/json", mod.playersJson().getBytes(StandardCharsets.UTF_8), "no-store");
            } else if (path.equals("/data/settings.json")) {
                send(ex, 200, "application/json", mod.settingsJson().getBytes(StandardCharsets.UTF_8), "no-cache");
            } else {
                Matcher m = TILE.matcher(path);
                if (m.matches()) {
                    byte[] png = store.getPng(Integer.parseInt(m.group(1)), Integer.parseInt(m.group(2)), Integer.parseInt(m.group(3)));
                    if (png == null) send(ex, 404, "text/plain", new byte[0], "no-cache");
                    else send(ex, 200, "image/png", png, "max-age=5");
                } else {
                    send(ex, 404, "text/plain", "Not found".getBytes(StandardCharsets.UTF_8), "no-cache");
                }
            }
        } catch (Exception e) {
            try {
                send(ex, 500, "text/plain", new byte[0], "no-cache");
            } catch (Exception ignored) {
            }
        } finally {
            ex.close();
        }
    }

    private void send(HttpExchange ex, int code, String type, byte[] body, String cache) throws IOException {
        ex.getResponseHeaders().set("Content-Type", type);
        ex.getResponseHeaders().set("Cache-Control", cache);
        ex.sendResponseHeaders(code, body.length == 0 ? -1 : body.length);
        if (body.length > 0) {
            try (OutputStream os = ex.getResponseBody()) {
                os.write(body);
            }
        }
    }
}
