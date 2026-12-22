package pl.sadge.ae2unlimit;

import net.neoforged.fml.common.Mod;

/** Server-side patch for the AE2 19.2.20 storage-cell type cap. */
@Mod(SadgeAE2Unlimit.MOD_ID)
public final class SadgeAE2Unlimit {
    public static final String MOD_ID = "sadgeae2unlimit";

    public SadgeAE2Unlimit() {
        // The server-only Mixin is registered through neoforge.mods.toml.
    }
}
