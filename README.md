# GMod → s&box Converter 0.4

Windows WPF utility for preparing Garry's Mod / Source 1 assets for import into s&box.

## Changes in 0.4
- Build package now runs the configured MDL decompiler for every discovered MDL.
- Per-model output is written to `ModelExport/<model-name>/`.
- Exported FBX, DMX, SMD and OBJ files are listed in `conversion-report.json`.
- Missing decompiler is reported clearly; the app asks before preparing a texture/source-only package.
- Global `System.IO` imports are provided in `GlobalUsings.cs`.
- Decompiler process is terminated if the operation is cancelled.

## Features
- Scan addon directory or one `.mdl` and related assets.
- Inventory models, materials, textures and common interchange formats.
- Parse basic VMT shader parameters.
- Convert supported 2D VTF textures to PNG.
- Copy original source files and write a JSON conversion report.
- Batch-run a user-selected external MDL decompiler.

## Decompiler configuration
Choose a trusted executable and enter arguments required by that exact program.
- `{input}` is replaced with the full input MDL path.
- `{output}` is replaced with the per-model output directory.

The default argument text is only an example. Different decompilers use different command-line syntax.

## Important: `.vmdl` generation
This version does **not** create a native `.vmdl` file. It extracts interchange files (such as FBX/DMX/SMD) using an external tool. The actual `.vmdl` must be authored/compiled by s&box ModelDoc. The package README explains the remaining import steps.

## Build
Requires Windows and .NET 10 SDK:
```powershell
dotnet restore
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true
```

## Limitations
- Geometry, skin weights and animation extraction depend on the selected decompiler.
- No automatic Citizen rig retargeting.
- SMD/OBJ may need an additional conversion/import step.
- VTF support is limited to the formats reported by the converter; cubemaps/animated textures are not fully represented.
- VMT parameters need manual Source 2 material mapping.

## Safety
Only select decompiler executables from sources you trust. The app launches the selected executable locally. Keep backups of original addons.
