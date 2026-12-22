# SADGE AE2 Unlimit

Server-side NeoForge addon for this exact target:

- Minecraft 1.21.1
- NeoForge 21.1.268
- Applied Energistics 2 19.2.20 (`appliedenergistics2-19.2.20.jar`)
- Java 21

## What it changes

AE2 19.2.20's `BasicCellInventory` reads the cell's declared type count and then clamps it to a hard-coded `63`. This addon patches both operations in the constructor, allowing the byte budget to determine the practical number of types.

It does **not** increase cell bytes, reduce bytes-per-type, or make cells infinite. The normal AE2 byte accounting remains active. With stock cells, the available type count is therefore still limited by the cell's byte capacity and per-type overhead.

## Build on GitHub

1. Create a new empty GitHub repository.
2. Upload the complete contents of this folder (not the enclosing folder itself).
3. Open **Actions** and run **Build SADGE AE2 Unlimit**, or push a commit.
4. Open the completed workflow run and download the `SADGE-AE2-Unlimit` artifact.
5. Put the generated `sadgeae2unlimit-1.0.0.jar` in the server's `mods` folder.
6. Keep AE2 19.2.20 installed. Restart the server fully.

The workflow requires Java 21 and downloads the Gradle/NeoForge dependencies automatically.

## Server-only note

The mixin is declared as a server-side mod and `displayTest` allows clients without this addon to join. Client-side cell tooltips may still display AE2's unmodified local type limit; actual insertion and storage decisions are made by the patched server.

## Important

Back up the world before testing. Test with an empty spare cell first. This build targets AE2 **19.2.20 only**; do not assume compatibility with other AE2 versions.
