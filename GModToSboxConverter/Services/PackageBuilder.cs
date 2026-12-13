using System.Text.Json;
using GModToSboxConverter.Models;

namespace GModToSboxConverter.Services;

public sealed class PackageBuilder
{
    private static readonly HashSet<string> CopyExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".smd", ".dmx", ".fbx", ".obj", ".vmt", ".vtf", ".png", ".tga", ".jpg", ".jpeg",
        ".mdl", ".vvd", ".vtx", ".ani", ".phy"
    };

    public async Task<string> BuildAsync(AssetReport report, CancellationToken cancellationToken = default)
    {
        var outputRoot = Path.Combine(report.OutputPath, "GModToSbox_Import");
        var sourceRoot = report.ImportMode == "Single MDL"
            ? Path.GetDirectoryName(report.SourcePath)!
            : report.SourcePath;

        Directory.CreateDirectory(outputRoot);
        var assetsRoot = Path.Combine(outputRoot, "SourceAssets");
        var convertedRoot = Path.Combine(outputRoot, "TexturesConverted");
        Directory.CreateDirectory(assetsRoot);
        Directory.CreateDirectory(convertedRoot);

        foreach (var file in report.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CopyExtensions.Contains(file.Extension)) continue;

            var source = Path.Combine(sourceRoot, file.RelativePath);
            if (!File.Exists(source)) continue;

            var destination = Path.Combine(assetsRoot, file.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination, true);

            if (file.Extension.Equals(".vtf", StringComparison.OrdinalIgnoreCase))
            {
                var relativePng = Path.ChangeExtension(file.RelativePath, ".png");
                var pngPath = Path.Combine(convertedRoot, relativePng);
                var success = VtfConverter.ConvertToPng(source, pngPath, out var message);
                if (!success)
                    report.Warnings.Add($"VTF: {file.RelativePath}: {message}");
                else
                    report.Notes.Add($"VTF OK: {relativePng} ({message})");
            }
        }

        var options = new JsonSerializerOptions { WriteIndented = true };
        var reportPath = Path.Combine(outputRoot, "conversion-report.json");
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, options), cancellationToken);

        var readme = """
        GMod -> s&box Converter 0.3

        SourceAssets:
          Oryginalne zasoby wykryte w addonie.

        TexturesConverted:
          Tekstury VTF przekonwertowane do PNG (obsługiwane formaty 2D).
          Dla animowanych tekstur/cubemap eksportowana jest pierwsza klatka/ściana.
          Nieobsługiwane formaty są opisane w conversion-report.json.

        Eksport modelu (0.3):
        - W aplikacji wskaż plik EXE zewnętrznego dekompilatora.
        - Wybierz MDL i ustaw argumenty zgodnie z dokumentacją tego programu.
        - Dostępne placeholdery argumentów: {input} = pełna ścieżka MDL,
          {output} = katalog eksportu. Placeholdery są automatycznie ujmowane w cudzysłowy.
        - Eksport trafia do ModelExport/<nazwa_modelu>/.
        - Program wykrywa wynikowe FBX, DMX, SMD i OBJ; nie zakłada, że
          każdy dekompilator obsługuje taki sam format argumentów.

        WAŻNE:
        - Source 1 .mdl nie jest bezpośrednio importowany przez s&box ModelDoc.
        - Model trzeba wyeksportować do FBX lub DMX przy użyciu zgodnego narzędzia.
        - W ModelDoc utwórz .vmdl z pliku FBX/DMX.
        - Dla postaci utwórz/zaimportuj skeleton i przypisz animacje do tego samego szkieletu.
        - Citizen i niezależne postacie wymagają osobnych profili rig/animacji.
        - VMT jest analizowany; parametry shaderów wymagają mapowania do materiału Source 2.
        """;
        await File.WriteAllTextAsync(Path.Combine(outputRoot, "README-IMPORT.txt"), readme);
        return outputRoot;
    }
}
