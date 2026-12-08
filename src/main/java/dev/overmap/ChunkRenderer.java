package dev.overmap;

import net.minecraft.core.BlockPos;
import net.minecraft.tags.FluidTags;
import net.minecraft.world.level.biome.Biome;
import net.minecraft.world.level.block.Blocks;
import net.minecraft.world.level.block.state.BlockState;
import net.minecraft.world.level.chunk.LevelChunk;
import net.minecraft.world.level.levelgen.Heightmap;

/** Widok z góry jednego chunka (16x16 pikseli) do tablicy ARGB, z kolorami biomów. Tylko overworld (dół = -64). */
final class ChunkRenderer {
    private static final int MIN_Y = -64;

    private ChunkRenderer() {
    }

    static void render(LevelChunk chunk, int[] out) {
        int[] top = new int[256];
        int[] color = new int[256];
        boolean[] water = new boolean[256];
        boolean[] has = new boolean[256];
        BlockPos.MutableBlockPos pos = new BlockPos.MutableBlockPos();
        int bx = chunk.getPos().getMinBlockX();
        int bz = chunk.getPos().getMinBlockZ();

        for (int z = 0; z < 16; z++) {
            for (int x = 0; x < 16; x++) {
                int i = z * 16 + x;
                int wx = bx + x, wz = bz + z;
                int y = chunk.getHeight(Heightmap.Types.WORLD_SURFACE, x, z) - 1;
                top[i] = MIN_Y;
                while (y >= MIN_Y) {
                    pos.set(wx, y, wz);
                    BlockState st = chunk.getBlockState(pos);
                    if (st.isAir()) {
                        y--;
                        continue;
                    }
                    Biome biome = chunk.getNoiseBiome(wx >> 2, y >> 2, wz >> 2).value();
                    if (st.getFluidState().is(FluidTags.WATER)) {
                        int yy = y;
                        while (yy >= MIN_Y) {
                            pos.set(wx, yy, wz);
                            if (!chunk.getBlockState(pos).getFluidState().is(FluidTags.WATER)) break;
                            yy--;
                        }
                        int depth = y - yy;
                        int bottom = 0;
                        if (yy >= MIN_Y) {
                            pos.set(wx, yy, wz);
                            BlockState bs = chunk.getBlockState(pos);
                            bottom = tint(bs, bs.getMapColor(chunk, pos).col, biome, wx, wz);
                        }
                        if (bottom == 0) bottom = 0x706040;
                        int waterColor = biome.getWaterColor() & 0xFFFFFF;
                        color[i] = mix(bottom, waterColor, clamp(0.4f + depth * 0.04f, 0.4f, 0.92f));
                        water[i] = true;
                        top[i] = y;
                        has[i] = true;
                        break;
                    }
                    int rgb = st.getMapColor(chunk, pos).col;
                    if (rgb == 0) { // przezroczyste (szkło, bariera itp.)
                        y--;
                        continue;
                    }
                    color[i] = tint(st, rgb, biome, wx, wz);
                    top[i] = y;
                    has[i] = true;
                    break;
                }
            }
        }

        for (int z = 0; z < 16; z++) {
            for (int x = 0; x < 16; x++) {
                int i = z * 16 + x;
                if (!has[i]) {
                    out[i] = 0;
                    continue;
                }
                int c = color[i];
                if (!water[i]) {
                    int north = z > 0 ? top[i - 16] : top[i];
                    c = shade(c, clamp(1f + (top[i] - north) * 0.05f, 0.72f, 1.22f));
                }
                out[i] = 0xFF000000 | c;
            }
        }
    }

    /** Kolor zależny od biomu dla trawy i liści (tak jak w grze). */
    private static int tint(BlockState st, int base, Biome biome, int wx, int wz) {
        if (st.is(Blocks.GRASS_BLOCK) || st.is(Blocks.SHORT_GRASS) || st.is(Blocks.TALL_GRASS)
                || st.is(Blocks.FERN) || st.is(Blocks.LARGE_FERN) || st.is(Blocks.SUGAR_CANE)) {
            return biome.getGrassColor(wx, wz) & 0xFFFFFF;
        }
        if (st.is(Blocks.SPRUCE_LEAVES)) return 0x619961;
        if (st.is(Blocks.BIRCH_LEAVES)) return 0x80A755;
        if (st.is(Blocks.OAK_LEAVES) || st.is(Blocks.JUNGLE_LEAVES) || st.is(Blocks.ACACIA_LEAVES)
                || st.is(Blocks.DARK_OAK_LEAVES) || st.is(Blocks.MANGROVE_LEAVES) || st.is(Blocks.VINE)) {
            return biome.getFoliageColor() & 0xFFFFFF;
        }
        return base;
    }

    private static float clamp(float v, float lo, float hi) {
        return Math.max(lo, Math.min(hi, v));
    }

    private static int shade(int rgb, float f) {
        int r = Math.min(255, (int) (((rgb >> 16) & 255) * f));
        int g = Math.min(255, (int) (((rgb >> 8) & 255) * f));
        int b = Math.min(255, (int) ((rgb & 255) * f));
        return (r << 16) | (g << 8) | b;
    }

    private static int mix(int a, int b, float t) {
        int r = (int) (((a >> 16) & 255) * (1 - t) + ((b >> 16) & 255) * t);
        int g = (int) (((a >> 8) & 255) * (1 - t) + ((b >> 8) & 255) * t);
        int bl = (int) ((a & 255) * (1 - t) + (b & 255) * t);
        return (r << 16) | (g << 8) | bl;
    }
}
