package dev.overmap;

import net.neoforged.neoforge.common.ModConfigSpec;

/** Plik: config/overmap-common.toml */
final class Config {
    static final ModConfigSpec SPEC;

    static final ModConfigSpec.ConfigValue<String> BIND;
    static final ModConfigSpec.IntValue PORT;
    static final ModConfigSpec.IntValue CHUNKS_PER_TICK;
    static final ModConfigSpec.IntValue MAX_INFLIGHT;
    static final ModConfigSpec.IntValue MAX_ZOOM_OUT;
    static final ModConfigSpec.BooleanValue AUTO_UPDATE;
    static final ModConfigSpec.IntValue UPDATE_SECONDS;
    static final ModConfigSpec.IntValue RESCAN_SECONDS;
    static final ModConfigSpec.IntValue RESCAN_RADIUS;
    static final ModConfigSpec.BooleanValue SHOW_PLAYERS;
    static final ModConfigSpec.BooleanValue SHOW_SPAWN;

    static {
        ModConfigSpec.Builder b = new ModConfigSpec.Builder();

        b.push("web");
        BIND = b.comment("Adres, na którym nasłuchuje mapa").define("bind", "0.0.0.0");
        PORT = b.comment("Port mapy w przeglądarce").defineInRange("port", 25566, 1, 65535);
        b.pop();

        b.push("render");
        CHUNKS_PER_TICK = b.comment("Ile chunków na tick przetwarzać podczas renderowania")
                .defineInRange("chunksPerTick", 4, 1, 64);
        MAX_INFLIGHT = b.comment("Maks. liczba chunków czytanych z dysku naraz")
                .defineInRange("maxInflight", 16, 1, 256);
        MAX_ZOOM_OUT = b.comment("Ile poziomów oddalenia generować")
                .defineInRange("maxZoomOut", 4, 0, 8);
        AUTO_UPDATE = b.comment("Automatyczne odświeżanie mapy po zmianach").define("autoUpdate", true);
        UPDATE_SECONDS = b.comment("Co ile sekund wrzucać zmienione chunki do renderu")
                .defineInRange("updateSeconds", 10, 1, 3600);
        RESCAN_SECONDS = b.comment("Co ile sekund odświeżać okolice graczy (łapie wodę, wzrost itp.)")
                .defineInRange("rescanSeconds", 30, 5, 3600);
        RESCAN_RADIUS = b.comment("Promień (w chunkach) odświeżania wokół gracza")
                .defineInRange("rescanRadius", 6, 0, 16);
        b.pop();

        b.push("map");
        SHOW_PLAYERS = b.define("showPlayers", true);
        SHOW_SPAWN = b.define("showSpawn", true);
        b.pop();

        SPEC = b.build();
    }

    private Config() {
    }
}
