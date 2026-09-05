using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using SmartPrint.App.Services;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Services;
using SmartPrint.Core.ViewModels;

namespace SmartPrint.App;

public partial class App : Application
{
    private LocalPrintHost? localHost;
    public IServiceProvider Services { get; private set; }

    public new static App Current => (App)Application.Current;

    public App()
    {
        // Catch exceptions that happen before OnStartup
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            MessageBox.Show($"A critical error occurred: {((Exception)args.ExceptionObject).Message}\n\nStack Trace:\n{((Exception)args.ExceptionObject).StackTrace}",
                "Critical Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        InitializeComponent();

        try
        {
            Services = ConfigureServices();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to configure services: {ex.Message}", "Configuration Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    private static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        // Core Services
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IFileTypeService, FileTypeService>();
        services.AddSingleton<ILocalizationService, LocalizationService>();

        // IQueueService needs to be Singleton because it holds the queue state
        services.AddSingleton<AllowedFiles>(_ =>
        {
            var folder = Environment.GetEnvironmentVariable("SMARTPRINT_DATA_DIR") ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartPrint");
            var config = System.IO.Path.Combine(folder, "allowed-folders.json");
            var roots = System.IO.File.Exists(config) ? System.Text.Json.JsonSerializer.Deserialize<string[]>(System.IO.File.ReadAllText(config)) ?? Array.Empty<string>() : Array.Empty<string>();
            return new AllowedFiles(roots);
        });
        services.AddSingleton<IQueueService, QueueService>();

        // Platform Services
        services.AddSingleton<IPrinterService, PrinterService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<PrintEngine>();
        services.AddSingleton<PrintCoordinator>(provider =>
        {
            var folder = Environment.GetEnvironmentVariable("SMARTPRINT_DATA_DIR") ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartPrint");
            return new PrintCoordinator(provider.GetRequiredService<PrintEngine>(), provider.GetRequiredService<IPrinterService>(),
                provider.GetRequiredService<IQueueService>(), provider.GetRequiredService<AllowedFiles>(), System.IO.Path.Combine(folder, "history-v1.json"));
        });
        services.AddSingleton<IPrintEngine>(provider => provider.GetRequiredService<PrintCoordinator>());

        // ViewModels
        services.AddTransient<MainViewModel>();
        services.AddTransient<SettingsViewModel>();

        return services.BuildServiceProvider();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        this.DispatcherUnhandledException += (s, args) =>
        {
            MessageBox.Show($"An unhandled exception occurred: {args.Exception.Message}\n\n{args.Exception.StackTrace}",
                "Critical Error", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
            Current.Shutdown();
        };

        var settings = Services.GetRequiredService<ISettingsService>();
        settings.Load();

        var localization = Services.GetRequiredService<ILocalizationService>();
        localization.SetLanguage(settings.Settings.Language);

        localHost = new LocalPrintHost(Dispatcher, Services.GetRequiredService<PrintCoordinator>(), Services.GetRequiredService<IPrinterService>());

        var mainWindow = new MainWindow();
        mainWindow.DataContext = Services.GetRequiredService<MainViewModel>();
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        localHost?.Dispose();
        (Services as IDisposable)?.Dispose();
        base.OnExit(e);
    }
}
