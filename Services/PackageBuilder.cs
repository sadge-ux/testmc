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

    private readonly NativeSourceDecompiler _nativeDecompiler = new();

    public async Task<string> BuildAsync(
        AssetReport report,
        CancellationToken cancellationToken = default)
    {
        var outputRoot = Path.Combine(report.OutputPath, "GModToSbox_Import");
        var sourceRoot = report.ImportMode == "Single MDL"
            ? Path.GetDirectoryName(report.SourcePath)!
            : report.SourcePath;

        Directory.CreateDirectory(outputRoot);
        var assetsRoot = Path.Combine(outputRoot, "SourceAssets");
        var convertedRoot = Path.Combine(outputRoot, "TexturesConverted");
        var modelExportRoot = Path.Combine(outputRoot, "ModelExport");
        Directory.CreateDirectory(assetsRoot);
        Directory.CreateDirectory(convertedRoot);
        Directory.CreateDirectory(modelExportRoot);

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

        // Native Source 1 reader: no Crowbar executable or external decompiler is required.
        foreach (var model in report.Models)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var input = Path.Combine(sourceRoot, model.RelativePath);
            if (!File.Exists(input))
            {
                model.Status = "Pominięto: nie znaleziono pliku MDL.";
                report.Warnings.Add($"MDL nie istnieje: {model.RelativePath}");
                continue;
            }

            var modelOutput = Path.Combine(modelExportRoot, SafeName(model.Name));
            try
            {
                report.Notes.Add($"Natywny odczyt modelu: {model.RelativePath}");
                var result = await _nativeDecompiler.DecompileAsync(input, modelOutput, cancellationToken);
                model.ExportedModelFiles = new List<string>
                {
                    Path.GetRelativePath(outputRoot, result.ObjPath),
                    Path.GetRelativePath(outputRoot, result.InfoPath)
                };
                model.Status = $"OBJ: {result.VertexCount} wierzchołków, {result.MeshCount} meshów.";
                report.Notes.Add($"MDL OK: {model.Name} — {result.VertexCount} wierzchołków / {result.MeshCount} meshów.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                model.Status = $"Natywny eksport nieudany: {ex.Message}";
                report.Warnings.Add($"MDL {model.Name}: {ex.Message}");
            }
        }

        var options = new JsonSerializerOptions { WriteIndented = true };
        var reportPath = Path.Combine(outputRoot, "conversion-report.json");
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, options), cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(outputRoot, "README-IMPORT.txt"), BuildReadme(report), cancellationToken);
        return outputRoot;
    }

    private static string BuildReadme(AssetReport report)
    {
        var exported = report.Models.Sum(x => x.ExportedModelFiles.Count);
        return $"""
        GMod -> s&box Converter 0.6

        SourceAssets/
          Oryginalne zasoby wykryte w addonie.

        TexturesConverted/
          Tekstury VTF przekonwertowane do PNG (obsługiwane formaty 2D).

        ModelExport/
          Geometria OBJ i model-info.json z wbudowanego czytnika Source 1.
          Liczba wyeksportowanych plików: {exported}

        JAK DOKOŃCZYĆ IMPORT W S&BOX:
        1. Otwórz projekt w s&box i uruchom edytor ModelDoc.
        2. Utwórz nowy model i zaimportuj wyeksportowany OBJ.
        3. Sprawdź skalę, orientację i przypisania materiałów. Szkielet i wagi wymagają osobnego etapu.
        4. Zapisz/skomplikuj model w ModelDoc. To ModelDoc tworzy właściwy plik .vmdl.
        5. Skonfiguruj materiały Source 2 (.vmat) i sprawdź tekstury.

        WAŻNE:
        - Program nie generuje binarnego .vmdl. Nie da się go uzyskać przez zmianę rozszerzenia.
        - Dekompilacja geometrii jest wykonywana przez wbudowany czytnik MDL/VVD/VTX; Crowbar nie jest wymagany.
        - Eksport OBJ zachowuje pozycje, normalne, UV, trójkąty i podział na meshe.
        - OBJ nie zachowuje skinningu, szkieletu, animacji ani flexów; informacje o kościach są w model-info.json.
        - Modele wymagające nieobsługiwanych wariantów plików mogą zostać pominięte z opisem w raporcie.
        - Animacje, fizyka, flexy, sekwencje i rig wymagają osobnej weryfikacji.
        - Citizen i niezależne postacie nie mają automatycznego retargetingu w tej wersji.
        - VMT jest analizowany, ale parametry shaderów trzeba ręcznie dopasować do Source 2.

        MODELE:
        {string.Join(Environment.NewLine, report.Models.Select(x => $"- {x.Name}: {x.Status}"))}
        """;
    }

    private static string SafeName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "model" : cleaned;
    }

    private static string TrimLog(string value) =>
        string.IsNullOrWhiteSpace(value) ? "" : value.Trim().Length > 1200 ? value.Trim()[..1200] : value.Trim();
}
