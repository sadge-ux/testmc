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
    private readonly NativeSourceDecompiler _nativeDecompiler = new();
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

    private async void RunDecompiler_Click(object sender, RoutedEventArgs e)
    {
        var mdlDialog = new OpenFileDialog
        {
            Title = "Wybierz model Source 1 do eksportu",
            Filter = "Model Source 1 (*.mdl)|*.mdl",
            CheckFileExists = true
        };
        if (mdlDialog.ShowDialog() != true) return;

        var output = Path.Combine(OutputPathBox.Text, "GModToSbox_Import", "ModelExport",
            Path.GetFileNameWithoutExtension(mdlDialog.FileName));
        try
        {
            StatusText.Text = "Odczytywanie MDL / VVD / VTX...";
            Log($"NATIVE DECOMPILER START: {mdlDialog.FileName}");
            Log($"KATALOG EKSPORTU: {output}");
            var result = await _nativeDecompiler.DecompileAsync(mdlDialog.FileName, output);
            Log($"MODEL: {result.ModelName}; MDL v{result.MdlVersion}; checksum 0x{unchecked((uint)result.Checksum):X8}");
            Log($"GEOMETRIA: {result.VertexCount} wierzchołków; {result.MeshCount} meshów");
            Log($"OBJ: {result.ObjPath}");
            Log($"SMD (szkielet + skinning): {result.SmdPath}");
            Log($"QC: {result.QcPath}");
            Log($"INFO: {result.InfoPath}");
            StatusText.Text = $"Eksport zakończony • {result.VertexCount} wierzchołków • {result.MeshCount} meshów • SMD ze skinningiem";
            MessageBox.Show($"Eksport zakończony.\n\nModel: {result.ModelName}\nWierzchołki: {result.VertexCount}\nMeshe: {result.MeshCount}\n\nSMD: {result.SmdPath}\nQC: {result.QcPath}\nOBJ: {result.ObjPath}\n\nSMD zawiera szkielet referencyjny i wagi kości. Animacje nadal nie są eksportowane.",
                "Wbudowany decompiler", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Log($"BŁĄD DEKOMPILACJI: {ex.Message}");
            StatusText.Text = "Eksport nie powiódł się.";
            MessageBox.Show(ex.Message, "Błąd dekompilacji", MessageBoxButton.OK, MessageBoxImage.Error);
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
            var path = await _builder.BuildAsync(_lastReport);
            Log($"Paczka przygotowana: {path}");
            foreach (var note in _lastReport.Notes)
                Log($"INFO: {note}");
            foreach (var warning in _lastReport.Warnings)
                Log($"OSTRZEŻENIE: {warning}");
            StatusText.Text = "Paczka została przygotowana.";
            MessageBox.Show($"Gotowe!\n\n{path}\n\nOtwórz README-IMPORT.txt, aby dokończyć import w s&box.",
                "Konwersja 0.7", MessageBoxButton.OK, MessageBoxImage.Information);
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
