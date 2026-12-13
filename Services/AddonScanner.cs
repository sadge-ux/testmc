using GModToSboxConverter.Models;

namespace GModToSboxConverter.Services;

public sealed class AddonScanner
{
    private static readonly HashSet<string> RelevantExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mdl", ".vvd", ".vtx", ".ani", ".phy", ".vmt", ".vtf",
        ".smd", ".dmx", ".fbx", ".obj", ".png", ".tga", ".jpg", ".jpeg"
    };

    public AssetReport Scan(string sourcePath, string outputPath, bool singleMdl)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !Directory.Exists(singleMdl ? Path.GetDirectoryName(sourcePath)! : sourcePath))
            throw new DirectoryNotFoundException("Nie znaleziono wskazanego folderu lub pliku.");

        var root = singleMdl ? Path.GetDirectoryName(sourcePath)! : sourcePath;
        var allFiles = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => RelevantExtensions.Contains(Path.GetExtension(f)))
            .ToList();

        if (singleMdl)
        {
            var selected = Path.GetFullPath(sourcePath);
            allFiles = allFiles.Where(f => Path.GetFullPath(f).Equals(selected, StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(f).Equals(".vvd", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(f).Equals(".vtx", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(f).Equals(".ani", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(f).Equals(".phy", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(f).Equals(".vmt", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(f).Equals(".vtf", StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var report = new AssetReport
        {
            SourcePath = Path.GetFullPath(sourcePath),
            OutputPath = Path.GetFullPath(outputPath),
            ImportMode = singleMdl ? "Single MDL" : "Addon folder"
        };

        foreach (var file in allFiles)
        {
            report.Files.Add(new AssetFile
            {
                RelativePath = Path.GetRelativePath(root, file),
                Extension = Path.GetExtension(file).ToLowerInvariant(),
                SizeBytes = new FileInfo(file).Length
            });
        }

        var mdlFiles = singleMdl
            ? new[] { Path.GetFullPath(sourcePath) }
            : allFiles.Where(f => Path.GetExtension(f).Equals(".mdl", StringComparison.OrdinalIgnoreCase)).ToArray();

        foreach (var mdl in mdlFiles)
        {
            var dir = Path.GetDirectoryName(mdl)!;
            var stem = Path.GetFileNameWithoutExtension(mdl);
            var companions = allFiles
                .Where(f => Path.GetDirectoryName(f)!.Equals(dir, StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase))
                .Select(f => Path.GetExtension(f).ToLowerInvariant())
                .Distinct()
                .OrderBy(x => x)
                .ToList();

            var hasVvd = companions.Contains(".vvd");
            report.Models.Add(new ModelEntry
            {
                RelativePath = Path.GetRelativePath(root, mdl),
                Name = stem,
                HasVvd = hasVvd,
                CompanionFiles = companions,
                IsDirectlyImportableBySbox = false,
                Status = hasVvd
                    ? "Wykryto MDL i VVD. Wymagana ekstrakcja do FBX/DMX/SMD."
                    : "Brak pliku VVD lub nie znaleziono go obok MDL."
            });
        }

        foreach (var vmt in allFiles.Where(f => Path.GetExtension(f).Equals(".vmt", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                report.Materials.Add(VmtParser.Parse(vmt, root));
            }
            catch (Exception ex)
            {
                report.Warnings.Add($"Nie udało się odczytać VMT {Path.GetRelativePath(root, vmt)}: {ex.Message}");
            }
        }

        if (report.Models.Count == 0)
            report.Warnings.Add("Nie znaleziono plików MDL. Jeśli addon zawiera już FBX/DMX/SMD, można je skopiować do etapu przygotowania.");

        report.Warnings.Add("s&box ModelDoc nie importuje bezpośrednio Source 1 MDL. Model trzeba najpierw wyeksportować do FBX, DMX lub SMD.");
        report.Warnings.Add("Wersja 0.4 uruchamia skonfigurowany dekompilator dla wykrytych modeli MDL. Automatyczny retargeting szkieletów i animacji nie jest jeszcze zaimplementowany.");
        return report;
    }
}
