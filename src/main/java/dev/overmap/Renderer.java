package dev.overmap;

import com.mojang.logging.LogUtils;
import net.minecraft.nbt.CompoundTag;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.world.level.ChunkPos;
import net.minecraft.world.level.chunk.LevelChunk;
import org.slf4j.Logger;

import java.awt.Graphics2D;
import java.awt.image.BufferedImage;
import java.io.File;
import java.nio.file.Path;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;

/**
 * Kolejka kafelków (1 kafelek = region 32x32 chunków). Cała logika świata działa na głównym
 * wątku serwera; w osobnym wątku tylko zapis PNG. Chunki, które nie istnieją na dysku,
 * są pomijane (mod niczego nie generuje).
 */
final class Renderer {
    private static final Logger LOG = LogUtils.getLogger();

    private static final class TileTask {
        final int tx, ty;
        final int[] cx, cz;
        int next, remaining, inflight, drawn;
        boolean started;
        BufferedImage img;
        volatile boolean finished;

        TileTask(int tx, int ty, int[] cx, int[] cz) {
            this.tx = tx;
            this.ty = ty;
            this.cx = cx;
            this.cz = cz;
            this.remaining = cx.length;
        }
    }

    private final MinecraftServer server;
    private final ServerLevel level;
    private final TileStore store;
    private final Path regionDir;
    private final int chunksPerTick = Config.CHUNKS_PER_TICK.get();
    private final int maxInflight = Config.MAX_INFLIGHT.get();
    private final boolean autoUpdate = Config.AUTO_UPDATE.get();
    private final long intervalTicks = Config.UPDATE_SECONDS.get() * 20L;

    private final ExecutorService writer = Executors.newSingleThreadExecutor(r -> {
        Thread t = new Thread(r, "OverMap-writer");
        t.setDaemon(true);
        return t;
    });
    private final ArrayDeque<TileTask> queue = new ArrayDeque<>();
    private final LinkedHashSet<Long> dirty = new LinkedHashSet<>();
    private long tickCount;

    Renderer(MinecraftServer server, ServerLevel level, TileStore store, Path regionDir) {
        this.server = server;
        this.level = level;
        this.store = store;
        this.regionDir = regionDir;
    }

    void stop() {
        writer.shutdown();
        try {
            writer.awaitTermination(5, TimeUnit.SECONDS);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    // ---------------------------------------------------------------- API (główny wątek)

    void markDirty(int cx, int cz) {
        if (autoUpdate) dirty.add(pack(cx, cz));
    }

    /** Wszystkie regiony istniejące na dysku. */
    int startFullRender() {
        File[] files = regionDir.toFile().listFiles((d, n) -> n.matches("r\\.-?\\d+\\.-?\\d+\\.mca"));
        if (files == null) return 0;
        int count = 0;
        for (File f : files) {
            if (f.length() == 0) continue;
            String[] p = f.getName().split("\\.");
            int tx = Integer.parseInt(p[1]);
            int ty = Integer.parseInt(p[2]);
            TileTask t = makeTask(tx, ty, tx * 32, tx * 32 + 31, ty * 32, ty * 32 + 31);
            if (t != null) {
                queue.add(t);
                count++;
            }
        }
        return count;
    }

    /** Kwadrat o danym promieniu (w blokach) wokół punktu. */
    int startArea(int blockX, int blockZ, int radius) {
        int minCx = Math.floorDiv(blockX - radius, 16);
        int maxCx = Math.floorDiv(blockX + radius, 16);
        int minCz = Math.floorDiv(blockZ - radius, 16);
        int maxCz = Math.floorDiv(blockZ + radius, 16);
        int count = 0;
        for (int ty = Math.floorDiv(minCz, 32); ty <= Math.floorDiv(maxCz, 32); ty++) {
            for (int tx = Math.floorDiv(minCx, 32); tx <= Math.floorDiv(maxCx, 32); tx++) {
                TileTask t = makeTask(tx, ty, minCx, maxCx, minCz, maxCz);
                if (t != null) {
                    queue.add(t);
                    count++;
                }
            }
        }
        return count;
    }

    void cancel() {
        queue.clear();
        dirty.clear();
    }

    String status() {
        return "kafelków w kolejce: " + queue.size() + ", zmienionych chunków czeka: " + dirty.size();
    }

    // ---------------------------------------------------------------- wnętrze

    private static long pack(int a, int b) {
        return ((long) a << 32) | (b & 0xffffffffL);
    }

    private TileTask makeTask(int tx, int ty, int minCx, int maxCx, int minCz, int maxCz) {
        int x0 = Math.max(minCx, tx * 32), x1 = Math.min(maxCx, tx * 32 + 31);
        int z0 = Math.max(minCz, ty * 32), z1 = Math.min(maxCz, ty * 32 + 31);
        if (x0 > x1 || z0 > z1) return null;
        int n = (x1 - x0 + 1) * (z1 - z0 + 1);
        int[] cx = new int[n], cz = new int[n];
        int k = 0;
        for (int z = z0; z <= z1; z++) {
            for (int x = x0; x <= x1; x++) {
                cx[k] = x;
                cz[k] = z;
                k++;
            }
        }
        return new TileTask(tx, ty, cx, cz);
    }

    private void enqueueDirty() {
        Map<Long, List<int[]>> byTile = new HashMap<>();
        for (long key : dirty) {
            int cx = (int) (key >> 32);
            int cz = (int) key;
            byTile.computeIfAbsent(pack(Math.floorDiv(cx, 32), Math.floorDiv(cz, 32)), k -> new ArrayList<>())
                    .add(new int[]{cx, cz});
        }
        dirty.clear();
        for (Map.Entry<Long, List<int[]>> e : byTile.entrySet()) {
            int tx = (int) (e.getKey() >> 32);
            int ty = (int) (long) e.getKey();
            List<int[]> l = e.getValue();
            int[] cx = new int[l.size()], cz = new int[l.size()];
            for (int i = 0; i < cx.length; i++) {
                cx[i] = l.get(i)[0];
                cz[i] = l.get(i)[1];
            }
            queue.add(new TileTask(tx, ty, cx, cz));
        }
    }

    /** Wywoływane co tick serwera (główny wątek). */
    void tick() {
        tickCount++;
        if (autoUpdate && tickCount % intervalTicks == 0 && queue.isEmpty() && !dirty.isEmpty()) {
            enqueueDirty();
        }
        TileTask t = queue.peek();
        if (t == null) return;
        if (t.finished) {
            queue.poll();
            if (queue.isEmpty()) LOG.info("OverMap: renderowanie zakończone.");
            return;
        }
        if (!t.started) {
            t.started = true;
            t.img = new BufferedImage(TileStore.SIZE, TileStore.SIZE, BufferedImage.TYPE_INT_ARGB);
            BufferedImage old = store.read(0, t.tx, t.ty);
            if (old != null) {
                Graphics2D g = t.img.createGraphics();
                g.drawImage(old, 0, 0, null);
                g.dispose();
            }
        }
        int budget = chunksPerTick;
        while (budget-- > 0 && t.next < t.cx.length && t.inflight < maxInflight) {
            request(t, t.cx[t.next], t.cz[t.next]);
            t.next++;
        }
    }

    private void request(TileTask t, int cx, int cz) {
        t.inflight++;
        LevelChunk loaded = level.getChunkSource().getChunkNow(cx, cz);
        if (loaded != null) {
            draw(t, loaded);
            complete(t);
            return;
        }
        // sprawdzamy na dysku, czy chunk istnieje i jest w pełni wygenerowany - inaczej getChunk() by go wygenerował
        level.getChunkSource().chunkMap.read(new ChunkPos(cx, cz)).whenComplete((opt, err) ->
                server.execute(() -> {
                    try {
                        if (err == null && opt != null && opt.isPresent() && isFull(opt.get())) {
                            draw(t, level.getChunk(cx, cz));
                        }
                    } catch (Throwable ex) {
                        LOG.warn("OverMap: błąd renderowania chunka {},{}: {}", cx, cz, ex.toString());
                    } finally {
                        complete(t);
                    }
                }));
    }

    private static boolean isFull(CompoundTag tag) {
        String s = tag.getString("Status");
        return s.equals("minecraft:full") || s.equals("full");
    }

    private void draw(TileTask t, LevelChunk chunk) {
        int[] px = new int[256];
        ChunkRenderer.render(chunk, px);
        int ox = Math.floorMod(chunk.getPos().x, 32) * 16;
        int oz = Math.floorMod(chunk.getPos().z, 32) * 16;
        t.img.setRGB(ox, oz, 16, 16, px, 0, 16);
        t.drawn++;
    }

    private void complete(TileTask t) {
        t.inflight--;
        if (--t.remaining == 0) finish(t);
    }

    private void finish(TileTask t) {
        final BufferedImage img = t.img;
        final boolean any = t.drawn > 0;
        try {
            writer.execute(() -> {
                try {
                    if (any) store.writeTile(t.tx, t.ty, img);
                } catch (Exception e) {
                    LOG.warn("OverMap: nie udało się zapisać kafelka {},{}: {}", t.tx, t.ty, e.toString());
                } finally {
                    t.finished = true;
                }
            });
        } catch (Throwable ex) { // writer zamknięty
            t.finished = true;
        }
    }
}
