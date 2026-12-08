package dev.overmap;

import javax.imageio.ImageIO;
import java.awt.Graphics2D;
import java.awt.RenderingHints;
import java.awt.image.BufferedImage;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.nio.file.AtomicMoveNotSupportedException;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import java.util.Objects;

/**
 * Kafelki na dysku: tiles/<z>/<x>_<y>.png
 * z = 0  -> 1 piksel = 1 blok, kafelek 512x512 = jeden region (r.x.z.mca)
 * z = -k -> 1 piksel = 2^k bloków (generowane na żądanie z kafelków z+1)
 */
final class TileStore {
    static final int SIZE = 512;

    private final File dir;
    private final int maxZoomOut;
    private final Object[] locks = new Object[64];

    TileStore(File dir, int maxZoomOut) {
        this.dir = dir;
        this.maxZoomOut = Math.max(0, maxZoomOut);
        for (int i = 0; i < locks.length; i++) locks[i] = new Object();
    }

    int maxZoomOut() {
        return maxZoomOut;
    }

    private Object lock(int z, int x, int y) {
        return locks[Math.floorMod(Objects.hash(z, x, y), locks.length)];
    }

    private File file(int z, int x, int y) {
        return new File(dir, z + File.separator + x + "_" + y + ".png");
    }

    BufferedImage read(int z, int x, int y) {
        File f = file(z, x, y);
        synchronized (lock(z, x, y)) {
            if (!f.isFile()) return null;
            try {
                return ImageIO.read(f);
            } catch (IOException e) {
                return null;
            }
        }
    }

    private void write(int z, int x, int y, BufferedImage img) throws IOException {
        File f = file(z, x, y);
        synchronized (lock(z, x, y)) {
            f.getParentFile().mkdirs();
            File tmp = new File(f.getPath() + ".tmp");
            ImageIO.write(img, "png", tmp);
            try {
                Files.move(tmp.toPath(), f.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
            } catch (AtomicMoveNotSupportedException e) {
                Files.move(tmp.toPath(), f.toPath(), StandardCopyOption.REPLACE_EXISTING);
            }
        }
    }

    /** Zapisuje kafelek z=0 i unieważnia przybliżone kafelki nad nim. */
    void writeTile(int x, int y, BufferedImage img) throws IOException {
        write(0, x, y, img);
        for (int k = 1; k <= maxZoomOut; k++) {
            int tx = Math.floorDiv(x, 1 << k);
            int ty = Math.floorDiv(y, 1 << k);
            synchronized (lock(-k, tx, ty)) {
                file(-k, tx, ty).delete();
            }
        }
    }

    /** Zwraca bajty PNG albo null, jeśli kafelka nie ma. */
    byte[] getPng(int z, int x, int y) throws IOException {
        if (z > 0 || z < -maxZoomOut) return null;
        File f = file(z, x, y);
        synchronized (lock(z, x, y)) {
            if (f.isFile()) return Files.readAllBytes(f.toPath());
        }
        if (z == 0) return null;
        BufferedImage composed = compose(z, x, y);
        if (composed == null) return null;
        write(z, x, y, composed);
        ByteArrayOutputStream bo = new ByteArrayOutputStream();
        ImageIO.write(composed, "png", bo);
        return bo.toByteArray();
    }

    private BufferedImage compose(int z, int x, int y) {
        BufferedImage out = null;
        Graphics2D g = null;
        for (int dx = 0; dx < 2; dx++) {
            for (int dy = 0; dy < 2; dy++) {
                BufferedImage child = loadAny(z + 1, 2 * x + dx, 2 * y + dy);
                if (child == null) continue;
                if (out == null) {
                    out = new BufferedImage(SIZE, SIZE, BufferedImage.TYPE_INT_ARGB);
                    g = out.createGraphics();
                    g.setRenderingHint(RenderingHints.KEY_INTERPOLATION, RenderingHints.VALUE_INTERPOLATION_BILINEAR);
                }
                g.drawImage(child, dx * (SIZE / 2), dy * (SIZE / 2), SIZE / 2, SIZE / 2, null);
            }
        }
        if (g != null) g.dispose();
        return out;
    }

    private BufferedImage loadAny(int z, int x, int y) {
        BufferedImage img = read(z, x, y);
        if (img != null || z >= 0) return img;
        img = compose(z, x, y);
        if (img != null) {
            try {
                write(z, x, y, img);
            } catch (IOException ignored) {
            }
        }
        return img;
    }
}
