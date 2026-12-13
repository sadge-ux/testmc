using System.Diagnostics;
using System.Text;

namespace GModToSboxConverter.Services;

public sealed class ExternalToolRunner
{
    private static readonly string[] ExportExtensions =
    [
        ".fbx", ".dmx", ".smd", ".obj", ".qc", ".qci", ".vta", ".vrd"
    ];

    public async Task<ExternalToolResult> RunCrowbarAsync(
        string executable,
        string inputMdl,
        string outputDirectory,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(executable))
            throw new FileNotFoundException("Nie znaleziono Crowbar Command Line.", executable);
        if (!File.Exists(inputMdl))
            throw new FileNotFoundException("Nie znaleziono wejściowego pliku MDL.", inputMdl);

        Directory.CreateDirectory(outputDirectory);
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(inputMdl)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        // Crowbar CLI: CrowbarCommandLineDecomp.exe -p model.mdl -o output-folder
        startInfo.ArgumentList.Add("-p");
        startInfo.ArgumentList.Add(Path.GetFullPath(inputMdl));
        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add(Path.GetFullPath(outputDirectory));

        using var process = new Process { StartInfo = startInfo };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };

        if (!process.Start())
            throw new InvalidOperationException("Nie udało się uruchomić Crowbar Command Line.");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            process.WaitForExit();
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var exports = Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories)
            .Where(x => ExportExtensions.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase))
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ExternalToolResult(process.ExitCode, stdout.ToString(), stderr.ToString(), exports);
    }
}

public sealed record ExternalToolResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    List<string> ExportedModels);
