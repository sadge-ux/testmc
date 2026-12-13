namespace GModToSboxConverter.Models;

public sealed class AssetReport
{
    public string SourcePath { get; set; } = "";
    public string OutputPath { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string ImportMode { get; set; } = "";
    public List<AssetFile> Files { get; set; } = [];
    public List<ModelEntry> Models { get; set; } = [];
    public List<MaterialEntry> Materials { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

public sealed class AssetFile
{
    public string RelativePath { get; set; } = "";
    public string Extension { get; set; } = "";
    public long SizeBytes { get; set; }
}

public sealed class ModelEntry
{
    public string RelativePath { get; set; } = "";
    public string Name { get; set; } = "";
    public bool HasVvd { get; set; }
    public List<string> CompanionFiles { get; set; } = [];
    public bool IsDirectlyImportableBySbox { get; set; }
    public string Status { get; set; } = "";
    public List<string> ExportedModelFiles { get; set; } = [];
}

public sealed class MaterialEntry
{
    public string RelativePath { get; set; } = "";
    public string Shader { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ReferencedTextures { get; set; } = [];
}
