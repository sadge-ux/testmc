using System.Diagnostics;
using System.Text;

namespace GModToSboxConverter.Services;

public sealed class ExternalToolRunner
{
    private static readonly string[] ModelExtensions = [".fbx", ".dmx", ".smd", ".obj"];

    public async Task<ExternalToolResult> RunAsync(
        string executable,
        string argumentsTemplate,
        string inputMdl,
        string outputDirectory,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(executable))
            throw new FileNotFoundException("Nie znaleziono programu dekompilującego.", executable);
        if (!File.Exists(inputMdl))
            throw new FileNotFoundException("Nie znaleziono wejściowego pliku MDL.", inputMdl);
        if (string.IsNullOrWhiteSpace(argumentsTemplate))
            throw new ArgumentException("Podaj argumenty wymagane przez wybrany dekompilator.", nameof(argumentsTemplate));

        Directory.CreateDirectory(outputDirectory);
        var arguments = argumentsTemplate
            .Replace("{input}", Quote(inputMdl), StringComparison.OrdinalIgnoreCase)
            .Replace("{output}", Quote(outputDirectory), StringComparison.OrdinalIgnoreCase);

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            WorkingDirectory = Path.GetDirectoryName(inputMdl)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };

        if (!process.Start())
            throw new InvalidOperationException("Nie udało się uruchomić programu.");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var exports = Directory.Exists(outputDirectory)
            ? Directory.EnumerateFiles(outputDirectory, "*.*", SearchOption.AllDirectories)
                .Where(x => ModelExtensions.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase))
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : [];

        return new ExternalToolResult(process.ExitCode, stdout.ToString(), stderr.ToString(), exports);
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";
}

public sealed record ExternalToolResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    List<string> ExportedModels);
