# GMod → s&box Converter 0.3

Windows WPF utility for preparing Garry's Mod / Source 1 assets for manual import into s&box.

## Features
- Scan an addon directory or a single `.mdl` plus companion files.
- Inventory models, materials, textures and common source/export formats.
- Parse basic VMT shader parameters.
- Convert supported 2D VTF textures to PNG.
- Copy original source files and generate a JSON conversion report.
- Launch a user-selected external MDL decompiler with configurable arguments.
- Detect exported FBX, DMX, SMD and OBJ files in the export folder.

## External decompiler integration
The app intentionally does not pretend that all MDL decompilers share one command line.
Choose the executable and enter arguments using:
- `{input}` — selected MDL path
- `{output}` — output directory

Both placeholders are replaced with quoted absolute paths. The default argument string is only an example; replace it with the syntax required by the decompiler you installed.

## Build
Requires Windows and the .NET 10 SDK:
```powershell
dotnet restore
dotnet build -c Release
dotnet run
```

## Current limitations
- This is a pipeline/orchestration tool, not a native Source 1 MDL decoder.
- Actual geometry, skin weights, skeleton and animation extraction depend on the external tool.
- No automatic Citizen rig retargeting is implemented yet.
- VTF support is limited to the formats listed in the conversion report; animated textures and cubemaps are reduced to a single image.
- ModelDoc material creation and final `.vmdl` authoring still happen in s&box.

## Safety / reliability
The selected external executable is launched locally with the arguments entered by the user. Only select tools you trust. Always keep a backup of source addons.
