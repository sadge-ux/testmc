# GMod → s&box Converter 0.7

Windows WPF utility for preparing Garry's Mod / Source 1 assets for import into s&box.

## Native Source 1 model reader

Version 0.7 removes the Crowbar executable requirement. The converter contains its own initial Source 1 studio-model reader and uses the model file set:

- `.mdl` — model structure, material references and bone names;
- `.vvd` — vertex positions, normals and UV coordinates;
- `.dx90.vtx`, `.dx80.vtx`, `.sw.vtx` or `.vtx` — optimized triangle/index data.

The reader validates MDL/VVD/VTX checksums and exports geometry from LOD 0 as Wavefront OBJ + MTL, plus `model-info.json` with model metadata and a bone-name list.

### Current limitations (important)

This is an early native implementation, not a complete replacement for every feature of Crowbar. OBJ does not preserve the skeleton, skinning weights, animations, sequences, flexes, IK, eyeballs or physics. Those are reported as limitations and are not silently represented as converted. Some Source model versions or unusual VTX layouts may be rejected. Models with missing `.vvd` or `.vtx` sidecars cannot export geometry.

Material names are exported as MTL material labels. VMT-to-VMAT conversion is not automatic. The resulting OBJ still needs importing and setup in s&box ModelDoc; the program does not generate native `.vmdl` files.

## Other features

- Scan addon directory or one `.mdl` and related assets.
- Inventory models, materials, textures and common interchange formats.
- Parse basic VMT shader parameters.
- Convert supported 2D VTF textures to PNG.
- Copy original source files and write a JSON conversion report.
- Batch-export discovered MDL files using the built-in reader; no Crowbar installation or path selection.

## Workflow

1. Choose an addon folder or one `.mdl`.
2. Click **Analizuj**.
3. Click **Dekompiluj wybrany MDL** to export one model, or **Eksportuj paczkę** to process all discovered MDLs.
4. Find results in `GModToSbox_Import/ModelExport/<model-name>/`.

## Build

Requires Windows and .NET 10 SDK:

```powershell
dotnet restore
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true
```


## Wersja 0.7 — eksport SMD ze szkieletem i skinningiem

Decompiler zapisuje teraz dodatkowo:

- `model.smd` — siatka referencyjna, hierarchia kości, pozycje/rotacje referencyjne oraz do trzech wpływów kości na wierzchołek;
- `model_idle.smd` — statyczna klatka szkieletu dla przykładowej sekwencji;
- `model.qc` — pomocniczy szablon kompilacji Source;
- `model.obj` / `model.mtl` — dotychczasowy eksport statycznej geometrii;
- `model-info.json` — metadane i ograniczenia eksportu.

### Ograniczenia 0.7

To nie jest jeszcze pełny konwerter animacji ani bezpośredni importer s&box. Nie są eksportowane sekwencje animacji, flexy, IK, eyeballs, fizyka ani kompletne materiały Source do VMAT. SMD/QC wymagają testu na rzeczywistych modelach i w docelowym pipeline. Współrzędne są zachowane w układzie Source; konwersję osi/jednostek należy wykonać w następnym etapie importu.


## Hotfix 0.7.1 — MDL header offsets

Fixed the root `studiohdr_t` field offsets used for bones, textures, skin references, skin families, and body parts. The previous build read several of these values four bytes too early, which could interpret the `cdtextureindex` as a skin count and stop with `Nieprawidłowa tabela skinów MDL`. The skin replacement table is a matrix `short[numskinfamilies][numskinref]`; this exporter currently selects family 0.

This hotfix addresses the reported skin-table parsing failure. It does not claim that every MDL/VVD/VTX variant is supported; test with the model's matching sidecar files. Build still requires the .NET 10 SDK.
