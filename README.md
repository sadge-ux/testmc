# SADGE AE2 Unlimit

Server-side NeoForge addon targeting:

- Minecraft 1.21.1
- NeoForge 21.1.268
- Applied Energistics 2 19.2.20 (`appliedenergistics2-19.2.20.jar`)
- Java 21

## What it patches

The server-only Mixin targets `appeng.me.cells.BasicCellInventory` and changes:

1. The value returned by `IBasicCellItem#getTotalTypes(ItemStack)`.
2. The hard-coded `63` clamp in the constructor.

Both are replaced with `Integer.MAX_VALUE`, removing the fixed type-count ceiling.

**This does not add bytes to storage cells, change bytes-per-type costs, or make cells infinite.** Normal AE2 byte-capacity accounting remains in place.

## Build on GitHub

1. Create a new empty GitHub repository.
2. Upload the contents of this folder to the repository root.
3. Push the commit or run **Build SADGE AE2 Unlimit** from the Actions tab.
4. The workflow compiles with Java 21 and Gradle 8.10.2.
5. The workflow fails if the Mixin refmap is not generated or is missing from the final JAR.
6. Download the `SADGE-AE2-Unlimit-1.0.1` artifact from the completed workflow run.

Output JAR: `sadgeae2unlimit-1.0.1.jar`.

## Server installation

1. Stop the dedicated server and back up the world.
2. Put `sadgeae2unlimit-1.0.1.jar` in the server `mods` folder next to AE2 19.2.20.
3. Start the server and inspect the startup log for Mixin errors.
4. Test with a spare cell before using valuable storage.

The Mixin is registered in the config's `server` section. Clients do not need this addon. Client-side tooltips may still display the unmodified client-side type cap.

## Compatibility and test status

The metadata declares compatibility only with Minecraft 1.21.1, NeoForge 21.1.268, and AE2 19.2.20.

This package has been checked for project structure and configuration consistency. A real Gradle build and dedicated-server runtime test still need to pass in GitHub Actions / your server environment before it should be considered production-ready.
