package dev.overmap;

import com.mojang.brigadier.arguments.IntegerArgumentType;
import com.mojang.brigadier.context.CommandContext;
import com.mojang.logging.LogUtils;
import net.minecraft.commands.CommandSourceStack;
import net.minecraft.commands.Commands;
import net.minecraft.core.BlockPos;
import net.minecraft.network.chat.Component;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.entity.Entity;
import net.minecraft.world.level.Level;
import net.minecraft.world.level.LevelAccessor;
import net.minecraft.world.level.storage.LevelResource;
import net.neoforged.bus.api.IEventBus;
import net.neoforged.fml.ModContainer;
import net.neoforged.fml.common.Mod;
import net.neoforged.fml.config.ModConfig;
import net.neoforged.fml.loading.FMLPaths;
import net.neoforged.neoforge.common.NeoForge;
import net.neoforged.neoforge.event.RegisterCommandsEvent;
import net.neoforged.neoforge.event.level.BlockEvent;
import net.neoforged.neoforge.event.level.ChunkEvent;
import net.neoforged.neoforge.event.level.ExplosionEvent;
import net.neoforged.neoforge.event.server.ServerStartedEvent;
import net.neoforged.neoforge.event.server.ServerStoppingEvent;
import net.neoforged.neoforge.event.tick.ServerTickEvent;
import org.slf4j.Logger;

@Mod("overmap")
public final class OverMapMod {
    private static final Logger LOG = LogUtils.getLogger();

    private MinecraftServer server;
    private ServerLevel overworld;
    private TileStore store;
    private Renderer renderer;
    private WebServer web;
    private long tick;
    private volatile String playersJson = "[]";
    private volatile String settingsJson = "{}";

    public OverMapMod(IEventBus modBus, ModContainer container) {
        container.registerConfig(ModConfig.Type.COMMON, Config.SPEC);

        NeoForge.EVENT_BUS.addListener(this::onServerStarted);
        NeoForge.EVENT_BUS.addListener(this::onServerStopping);
        NeoForge.EVENT_BUS.addListener(this::onTick);
        NeoForge.EVENT_BUS.addListener(this::onCommands);
        NeoForge.EVENT_BUS.addListener(this::onBreak);
        NeoForge.EVENT_BUS.addListener(this::onPlace);
        NeoForge.EVENT_BUS.addListener(this::onExplosion);
        NeoForge.EVENT_BUS.addListener(this::onChunkLoad);
    }

    String playersJson() {
        return playersJson;
    }

    String settingsJson() {
        return settingsJson;
    }

    // ---------------------------------------------------------------- cykl życia

    private void onServerStarted(ServerStartedEvent e) {
        server = e.getServer();
        overworld = server.overworld();
        store = new TileStore(FMLPaths.GAMEDIR.get().resolve("overmap").resolve("tiles").toFile(), Config.MAX_ZOOM_OUT.get());
        renderer = new Renderer(server, overworld, store, server.getWorldPath(LevelResource.ROOT).resolve("region"));

        BlockPos sp = overworld.getSharedSpawnPos();
        settingsJson = "{\"world\":\"overworld\""
                + ",\"spawn\":{\"x\":" + sp.getX() + ",\"z\":" + sp.getZ() + "}"
                + ",\"zoomOut\":" + store.maxZoomOut()
                + ",\"showPlayers\":" + Config.SHOW_PLAYERS.get()
                + ",\"showSpawn\":" + Config.SHOW_SPAWN.get() + "}";

        try {
            web = new WebServer(this, store, Config.BIND.get(), Config.PORT.get());
            web.start();
            LOG.info("OverMap: mapa działa na porcie {}", Config.PORT.get());
        } catch (Exception ex) {
            LOG.error("OverMap: nie udało się uruchomić serwera WWW na porcie {}: {}", Config.PORT.get(), ex.toString());
        }
    }

    private void onServerStopping(ServerStoppingEvent e) {
        if (web != null) web.stop();
        if (renderer != null) renderer.stop();
        web = null;
        renderer = null;
    }

    private void onTick(ServerTickEvent.Post e) {
        if (renderer == null) return;
        tick++;
        renderer.tick();
        if (tick % 20 == 0) updatePlayers();
        if (Config.AUTO_UPDATE.get() && tick % (Config.RESCAN_SECONDS.get() * 20L) == 0) rescanAroundPlayers();
    }

    // ---------------------------------------------------------------- gracze

    private static String q(String s) {
        return "\"" + s.replace("\\", "\\\\").replace("\"", "\\\"") + "\"";
    }

    private void updatePlayers() {
        StringBuilder sb = new StringBuilder("[");
        boolean first = true;
        for (ServerPlayer p : server.getPlayerList().getPlayers()) {
            if (p.level().dimension() != Level.OVERWORLD || p.isSpectator() || p.isInvisible()) continue;
            if (!first) sb.append(',');
            first = false;
            sb.append("{\"name\":").append(q(p.getName().getString()))
                    .append(",\"uuid\":\"").append(p.getUUID())
                    .append("\",\"x\":").append(p.blockPosition().getX())
                    .append(",\"z\":").append(p.blockPosition().getZ()).append('}');
        }
        playersJson = sb.append(']').toString();
    }

    private void rescanAroundPlayers() {
        int r = Config.RESCAN_RADIUS.get();
        for (ServerPlayer p : server.getPlayerList().getPlayers()) {
            if (p.level().dimension() != Level.OVERWORLD) continue;
            int cx = p.blockPosition().getX() >> 4;
            int cz = p.blockPosition().getZ() >> 4;
            for (int dx = -r; dx <= r; dx++) {
                for (int dz = -r; dz <= r; dz++) renderer.markDirty(cx + dx, cz + dz);
            }
        }
    }

    // ---------------------------------------------------------------- zmiany w świecie

    private void markBlock(LevelAccessor level, BlockPos pos) {
        if (renderer != null && level instanceof ServerLevel sl && sl.dimension() == Level.OVERWORLD) {
            renderer.markDirty(pos.getX() >> 4, pos.getZ() >> 4);
        }
    }

    private void onBreak(BlockEvent.BreakEvent e) {
        markBlock(e.getLevel(), e.getPos());
    }

    private void onPlace(BlockEvent.EntityPlaceEvent e) {
        markBlock(e.getLevel(), e.getPos());
    }

    private void onExplosion(ExplosionEvent.Detonate e) {
        for (BlockPos p : e.getAffectedBlocks()) markBlock(e.getLevel(), p);
    }

    private void onChunkLoad(ChunkEvent.Load e) {
        if (renderer != null && e.isNewChunk() && e.getLevel() instanceof ServerLevel sl && sl.dimension() == Level.OVERWORLD) {
            renderer.markDirty(e.getChunk().getPos().x, e.getChunk().getPos().z);
        }
    }

    // ---------------------------------------------------------------- komendy

    private void onCommands(RegisterCommandsEvent e) {
        e.getDispatcher().register(Commands.literal("overmap")
                .requires(s -> s.hasPermission(2))
                .then(Commands.literal("fullrender").executes(c -> {
                    int n = renderer.startFullRender();
                    reply(c, "dodano " + n + " regionów do renderowania.");
                    return n;
                }))
                .then(Commands.literal("render")
                        .executes(c -> area(c, 500))
                        .then(Commands.argument("radius", IntegerArgumentType.integer(16, 20000))
                                .executes(c -> area(c, IntegerArgumentType.getInteger(c, "radius")))))
                .then(Commands.literal("cancel").executes(c -> {
                    renderer.cancel();
                    reply(c, "anulowano kolejkę.");
                    return 1;
                }))
                .then(Commands.literal("status").executes(c -> {
                    reply(c, renderer.status());
                    return 1;
                })));
    }

    private int area(CommandContext<CommandSourceStack> c, int radius) {
        Entity ent = c.getSource().getEntity();
        BlockPos center = (ent != null && ent.level() == overworld) ? ent.blockPosition() : overworld.getSharedSpawnPos();
        int n = renderer.startArea(center.getX(), center.getZ(), radius);
        reply(c, "renderuję promień " + radius + " bloków (" + n + " kafelków).");
        return n;
    }

    private static void reply(CommandContext<CommandSourceStack> c, String msg) {
        c.getSource().sendSuccess(() -> Component.literal("OverMap: " + msg), false);
    }
}
