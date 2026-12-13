using System.Collections.ObjectModel;
using System.Windows;
using Microsoft.Win32;
using GModToSboxConverter.Models;
using GModToSboxConverter.Services;

namespace GModToSboxConverter;

public partial class MainWindow : Window
{
    private readonly AddonScanner _scanner = new();
    private readonly PackageBuilder _builder = new();
    private readonly ExternalToolRunner _toolRunner = new();
    private readonly ObservableCollection<AssetFile> _assets = [];
    private AssetReport? _lastReport;
    private bool _singleMdl;

    public MainWindow()
    {
        InitializeComponent();
        AssetsGrid.ItemsSource = _assets;
        OutputPathBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "GModToSbox_Output");
    }

    private void ChooseAddon_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Wybierz folder addonu Garry's Mod" };
        if (dialog.ShowDialog() == true)
        {
            SourcePathBox.Text = dialog.FolderName;
            _singleMdl = false;
            Log($"Wybrano folder addonu: {dialog.FolderName}");
        }
    }

    private void ChooseMdl_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Wybierz model Source 1",
            Filter = "Model MDL (*.mdl)|*.mdl",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() == true)
        {
            SourcePathBox.Text = dialog.FileName;
            _singleMdl = true;
            Log($"Wybrano pojedynczy MDL: {dialog.FileName}");
        }
    }

    private void ChooseDecompiler_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Wybierz CrowbarCommandLineDecomp.exe",
            Filter = "Programy (*.exe)|*.exe|Wszystkie pliki (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() == true)
        {
            DecompilerPathBox.Text = dialog.FileName;
            DecompilerArgsBox.Text = "Automatyczne argumenty: -p {input} -o {output}";
            Log($"Wybrano Crowbar Command Line: {dialog.FileName}");
            Log("Argumenty Crowbara są wbudowane — nie trzeba ich ręcznie wpisywać.");
        }
    }

    private async void RunDecompiler_Click(object sender, RoutedEventArgs e)
    {
        var mdlDialog = new OpenFileDialog
        {
            Title = "Wybierz model MDL do eksportu",
            Filter = "Model Source 1 (*.mdl)|*.mdl",
            CheckFileExists = true
        };
        if (mdlDialog.ShowDialog() != true) return;

        var exe = DecompilerPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(exe))
        {
            MessageBox.Show("Wybierz najpierw plik EXE dekompilatora.");
            return;
        }

        var output = Path.Combine(OutputPathBox.Text, "GModToSbox_Import", "ModelExport",
            Path.GetFileNameWithoutExtension(mdlDialog.FileName));
        try
        {
            StatusText.Text = "Uruchamianie dekompilatora...";
            Log($"START: {mdlDialog.FileName}");
            Log($"KATALOG EKSPORTU: {output}");
            var result = await _toolRunner.RunCrowbarAsync(exe,
                mdlDialog.FileName, output);
            Log($"KOD ZAKOŃCZENIA: {result.ExitCode}");
            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
                Log(result.StandardOutput.Trim());
            if (!string.IsNullOrWhiteSpace(result.StandardError))
                Log($"STDERR: {result.StandardError.Trim()}");
            foreach (var file in result.ExportedModels)
                Log($"WYEKSPORTOWANO: {file}");

            StatusText.Text = result.ExitCode == 0
                ? $"Proces zakończony • znalezione eksporty: {result.ExportedModels.Count}"
                : $"Program zakończył się kodem {result.ExitCode}";
            MessageBox.Show(
                $"Proces zakończony kodem: {result.ExitCode}\nZnalezione pliki QC/SMD/FBX/DMX/OBJ: {result.ExportedModels.Count}\n\n{output}\n\nSprawdź log programu, jeśli eksport się nie powiódł.",
                "Eksport modelu", MessageBoxButton.OK,
                result.ExitCode == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log($"BŁĄD EKSPORTU: {ex.Message}");
            StatusText.Text = "Eksport nie powiódł się.";
            MessageBox.Show(ex.Message, "Błąd eksportu", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ChooseOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Wybierz folder wyjściowy" };
        if (dialog.ShowDialog() == true)
            OutputPathBox.Text = dialog.FolderName;
    }

    private void Analyze_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(SourcePathBox.Text))
            {
                MessageBox.Show("Najpierw wybierz folder addonu albo plik MDL.");
                return;
            }

            Directory.CreateDirectory(OutputPathBox.Text);
            _lastReport = _scanner.Scan(SourcePathBox.Text, OutputPathBox.Text, _singleMdl);
            _assets.Clear();
            foreach (var file in _lastReport.Files)
                _assets.Add(file);

            Log($"Analiza zakończona. Pliki: {_lastReport.Files.Count}");
            Log($"Modele MDL: {_lastReport.Models.Count}");
            Log($"Materiały VMT: {_lastReport.Materials.Count}");
            foreach (var model in _lastReport.Models)
                Log($"MODEL: {model.RelativePath} — {model.Status}");
            foreach (var warning in _lastReport.Warnings)
                Log($"OSTRZEŻENIE: {warning}");

            StatusText.Text = $"Analiza zakończona • {_lastReport.Files.Count} plików • {_lastReport.Models.Count} modeli";
        }
        catch (Exception ex)
        {
            Log($"BŁĄD: {ex.Message}");
            MessageBox.Show(ex.Message, "Błąd analizy", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Build_Click(object sender, RoutedEventArgs e)
    {
        if (_lastReport is null)
        {
            MessageBox.Show("Najpierw uruchom analizę.");
            return;
        }

        try
        {
            StatusText.Text = "Przygotowywanie paczki...";
            var decompiler = DecompilerPathBox.Text.Trim();
            if (_lastReport.Models.Count > 0 && string.IsNullOrWhiteSpace(decompiler))
            {
                var choice = MessageBox.Show(
                    "Nie wybrano dekompilatora MDL. Paczka zostanie przygotowana z teksturami i plikami źródłowymi, ale bez eksportu geometrii. Kontynuować?",
                    "Brak dekompilatora", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (choice != MessageBoxResult.Yes) return;
            }
            var path = await _builder.BuildAsync(_lastReport, decompiler, DecompilerArgsBox.Text);
            Log($"Paczka przygotowana: {path}");
            foreach (var note in _lastReport.Notes)
                Log($"INFO: {note}");
            foreach (var warning in _lastReport.Warnings)
                Log($"OSTRZEŻENIE: {warning}");
            StatusText.Text = "Paczka została przygotowana.";
            MessageBox.Show($"Gotowe!\n\n{path}\n\nOtwórz README-IMPORT.txt, aby dokończyć import w s&box.",
                "Konwersja 0.5", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Log($"BŁĄD: {ex.Message}");
            MessageBox.Show(ex.Message, "Błąd eksportu", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "Wystąpił błąd.";
        }
    }

    private void Log(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }
}
