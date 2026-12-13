# GMod → s&box Converter 0.5

Windows WPF utility for preparing Garry's Mod / Source 1 assets for import into s&box.

## Crowbar Command Line integration

The converter has a dedicated Crowbar CLI integration. Select `CrowbarCommandLineDecomp.exe` using **Wybierz Crowbar CLI**. The app supplies the required arguments automatically:

```text
CrowbarCommandLineDecomp.exe -p "input-model.mdl" -o "output-folder"
```

No manual argument configuration or GUI automation is needed. The executable is launched directly with separated process arguments, including paths containing spaces.

Compatible CLI project documentation:
https://github.com/Fer3D/Crowbar-Command-Line

The standard Crowbar desktop GUI (`Crowbar.exe`) is not the same executable and should not be selected in this field. Select the command-line executable.

## Workflow

1. Choose an addon folder or one `.mdl`.
2. Click **Analizuj**.
3. Choose `CrowbarCommandLineDecomp.exe`.
4. Click **Eksportuj model** for a single model, or **Eksportuj paczkę** to process all discovered MDLs.
5. Find results in `GModToSbox_Import/ModelExport/<model-name>/`.

The converter detects exported `.qc`, `.smd`, `.vta`, `.vrd`, `.qci`, `.fbx`, `.dmx`, and `.obj` files.

## Features

- Scan addon directory or one `.mdl` and related assets.
- Inventory models, materials, textures and common interchange formats.
- Parse basic VMT shader parameters.
- Convert supported 2D VTF textures to PNG.
- Copy original source files and write a JSON conversion report.
- Batch-decompile discovered MDL files using Crowbar Command Line.

## Important s&box limitation

This tool prepares/decompiles Source 1 assets. It does **not** create a native `.vmdl` file. Crowbar normally extracts QC/SMD-family source files; import/assembly and material setup still need to be completed in Blender/Source Tools and s&box ModelDoc as appropriate. Skeleton retargeting, flexes, animation conversion, physics and full VMT-to-VMAT translation are not automatic.

## Build

Requires Windows and .NET 10 SDK:

```powershell
dotnet restore
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true
```
