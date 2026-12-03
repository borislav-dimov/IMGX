using IMGX.App.Services;
using IMGX.App.Views;
using IMGX.Binary;
using IMGX.Core.Interfaces;
using IMGX.Documents;
using IMGX.Forensics;
using IMGX.Imaging;
using IMGX.Infrastructure;
using IMGX.Metadata;
using IMGX.Multimedia;
using IMGX.Privacy;
using IMGX.Reporting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace IMGX.App;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    public static Window? CurrentWindow { get; private set; }
    public Window? MainWindow => CurrentWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try
            {
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IMGX");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "error.log"), $"[{DateTimeOffset.Now:O}] {e.Exception}\n");
            }
            catch { }
        };
        Services = ConfigureServices();
    }

    private static ServiceProvider ConfigureServices()
    {
        var sc = new ServiceCollection();

        sc.AddSingleton<IExternalToolLocator, ExternalToolLocator>();
        sc.AddSingleton<IBinaryReaderFactory, BinaryReaderFactory>();
        sc.AddSingleton<IFormatDetector, FormatDetector>();
        sc.AddSingleton<IHashCalculator, HashCalculator>();
        sc.AddSingleton<IStructureParser, CompositeStructureParser>();
        sc.AddSingleton<IDeepScanner, DeepScanner>();
        sc.AddSingleton<IMetadataProvider, ExifToolMetadataProvider>();
        sc.AddSingleton<IMetadataProvider, NativeBinaryMetadataProvider>();
        sc.AddSingleton<IImageForensicsEngine, ImageForensicsEngine>();
        sc.AddSingleton<IDocumentAnalyzer, DocumentAnalyzer>();
        sc.AddSingleton<IMultimediaAnalyzer, MultimediaAnalyzer>();
        sc.AddSingleton<IPrivacyAnalyzer, PrivacyAnalyzer>();
        sc.AddSingleton<IMetadataSanitizer, MetadataSanitizer>();
        sc.AddSingleton<IFileComparator, FileComparator>();

        var storage = new SqliteStorageService();
        sc.AddSingleton<IHistoryRepository>(storage);
        sc.AddSingleton<ISettingsRepository>(storage);

        sc.AddSingleton<IReportExporter, JsonReportExporter>();
        sc.AddSingleton<IReportExporter, CsvReportExporter>();
        sc.AddSingleton<IReportExporter, TxtReportExporter>();
        sc.AddSingleton<IReportExporter, HtmlReportExporter>();
        sc.AddSingleton<IReportExporter, PdfReportExporter>();

        sc.AddSingleton<IAnalysisOrchestrator, AnalysisOrchestrator>();
        sc.AddSingleton<ThemeService>();
        sc.AddSingleton<AppWorkspaceService>();

        // Views
        sc.AddSingleton<HomeView>();
        sc.AddSingleton<OverviewView>();
        sc.AddSingleton<MetadataView>();
        sc.AddSingleton<LocationView>();
        sc.AddSingleton<BinaryView>();
        sc.AddSingleton<StructureView>();
        sc.AddSingleton<DeepScanView>();
        sc.AddSingleton<PrivacyView>();
        sc.AddSingleton<CompareView>();
        sc.AddSingleton<BatchScanView>();
        sc.AddSingleton<HistoryView>();
        sc.AddSingleton<SettingsView>();
        sc.AddSingleton<AboutView>();

        sc.AddSingleton<MainWindow>();
        return sc.BuildServiceProvider();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var workspace = Services.GetRequiredService<AppWorkspaceService>();
        await workspace.InitializeAsync();

        var win = Services.GetRequiredService<MainWindow>();
        CurrentWindow = win;
        Services.GetRequiredService<ThemeService>().Apply(workspace.Settings);
        win.Closed += (_, _) =>
        {
            if (workspace.Settings.CleanTempFilesOnExit)
            {
                try
                {
                    var tmp = Path.Combine(Path.GetTempPath(), "IMGX_Clipboard");
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                }
                catch { }
            }
        };
        win.Activate();

        // Open file passed via command-line arguments (Explorer context menu or CLI)
        // Open file passed via command-line arguments (Explorer context menu or CLI)
        var cmdArgs = Environment.GetCommandLineArgs();
        if (cmdArgs.Length > 1 && File.Exists(cmdArgs[1]))
        {
            await workspace.OpenFileAsync(cmdArgs[1]);
        }
    }
}
