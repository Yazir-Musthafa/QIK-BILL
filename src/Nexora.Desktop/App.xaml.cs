using Nexora.Reporting;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexora.Accounting;
using Nexora.Application;
using Nexora.Desktop.Services;
using Nexora.Desktop.ViewModels;
using Nexora.Infrastructure;
using Nexora.Printing;
using Nexora.Infrastructure.Persistence.Providers;
using Nexora.Infrastructure.Storage;
using Serilog;
using Serilog.Formatting.Json;

namespace Nexora.Desktop;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private Mutex? _instanceMutex;
    private bool _ownsMutex;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            _instanceMutex = new Mutex(true, "Local\\QIKSuite.Desktop", out _ownsMutex);
            if (!_ownsMutex)
            {
                MessageBox.Show("QIK Suite is already running. Switch to its open window to continue.",
                    "QIK Suite", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            // Creates %LocalAppData%\QIKSuite, copying data across from the pre-rename Nexora folder if needed.
            // QIKSUITE_DATA_DIR is used by automated UI tests to keep runs isolated from real user data.
            var appDataRoot = Environment.GetEnvironmentVariable("QIKSUITE_DATA_DIR");
            var data = string.IsNullOrWhiteSpace(appDataRoot)
                ? DataDirectory.Prepare(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
                : new DataDirectoryResult(System.IO.Path.GetFullPath(appDataRoot),
                    System.IO.Path.Combine(System.IO.Path.GetFullPath(appDataRoot), DataDirectory.DatabaseFileName), false);
            if (!string.IsNullOrWhiteSpace(appDataRoot)) Directory.CreateDirectory(data.Path);
            var dataDirectory = data.Path;
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.File(new JsonFormatter(), Path.Combine(dataDirectory, "logs", "qiksuite-.jsonl"),
                    rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14,
                    fileSizeLimitBytes: 5 * 1024 * 1024, rollOnFileSizeLimit: true,
                    flushToDiskInterval: TimeSpan.FromSeconds(2))
                .CreateLogger();

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            _services = ConfigureServices(data.DatabasePath).BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });

            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "unknown";
            Log.Information("Application starting; version {Version}; runtime {Runtime}", version, Environment.Version.ToString());
            if (data.MigratedFromLegacy) Log.Information("Data copied from the previous Nexora data folder; the old folder was left in place");
            var workspace = _services.GetRequiredService<IWorkspaceService>();
            await workspace.InitializeAsync();
            Controls.QikDataGrid.LayoutStore = new TableLayoutStore(_services.GetRequiredService<Application.Preferences.UserPreferenceService>());
            var window = _services.GetRequiredService<MainWindow>();
            MainWindow = window;
            await window.InitializeAsync();
            window.Show();
            _services.GetRequiredService<BackupMonitor>().Start();
            _services.GetRequiredService<SessionMonitor>().Start();
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            Log.Information("Workspace initialization completed");
        }
        catch (Exception exception)
        {
            // Startup failures are almost always resource/dictionary or permission problems. The full
            // exception (with inner chain) is needed to identify them; no business data is involved.
            Log.Fatal("Startup failed: {Exception}", exception.ToString());
            MessageBox.Show("QIK Suite could not start. Check that your Windows user can write to its local application-data folder, " +
                "close other QIK Suite windows, and try again. Your existing company data has not been intentionally removed.",
                "QIK Suite could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>Composition root. Public so the registration can be verified without starting WPF.</summary>
    public static IServiceCollection ConfigureServices(string databasePath)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.AddSerilog(dispose: false);
            // EF logs every SQL statement at Information. That is useful during development but
            // floods the Windows log in Release and hides real errors.
            builder.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        });
        services.AddNexoraApplication();
        services.AddNexoraAccounting();
        services.AddNexoraInfrastructure(new SqliteDatabaseProvider(databasePath));
        var encodedAdminHash = typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(x => x.Key == "QikAdminPasswordHashBase64")?.Value;
        if (string.IsNullOrWhiteSpace(encodedAdminHash))
            throw new InvalidOperationException("QIK Suite was not built with the private administrator password verifier. Configure QIK_ADMIN_PASSWORD_HASH_BASE64 or admin-build.props before building.");
        var adminHash = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encodedAdminHash));
        services.AddSingleton<Nexora.Infrastructure.Licensing.LocalActivationStore>(sp => new(
            Path.Combine(Path.GetDirectoryName(databasePath)!, "local-activation.db"),
            sp.GetRequiredService<Nexora.Application.Security.IPasswordHasher>(), adminPasswordHash: adminHash));
        services.AddSingleton<Nexora.Application.Abstractions.ISessionPersistence>(sp =>
            new Nexora.Infrastructure.SessionPersistence.FileSessionPersistence(
                Path.Combine(Path.GetDirectoryName(databasePath)!, "session.dat")));
        services.AddSingleton<Nexora.Application.Licensing.ILocalActivationStore>(sp => sp.GetRequiredService<Nexora.Infrastructure.Licensing.LocalActivationStore>());
        services.AddSingleton<Nexora.Application.Licensing.IActivationAccess>(sp => sp.GetRequiredService<Nexora.Infrastructure.Licensing.LocalActivationStore>());
        services.AddSingleton<Nexora.Application.Licensing.LocalAdministrator>();
        services.AddSingleton<Nexora.Application.Licensing.LocalAdministrationService>(sp => new(
            sp.GetRequiredService<Nexora.Application.Licensing.ILocalActivationStore>(),
            sp.GetRequiredService<Nexora.Application.Abstractions.IWorkspaceStore>(),
            sp.GetRequiredService<Nexora.Application.Licensing.LocalAdministrator>()));
        services.AddSingleton<Nexora.Application.Abstractions.ISessionContext>(sp => new Nexora.Application.Licensing.LicensedSessionContext(
            new Nexora.Application.Abstractions.SessionContext(), sp.GetRequiredService<Nexora.Application.Licensing.IActivationAccess>()));
        services.AddNexoraPrinting();
        services.AddNexoraReporting();
        services.AddSingleton<Nexora.Printing.IPrinterGateway, Services.Printing.WindowsPrinterGateway>();
        services.AddSingleton<Services.Printing.PrintActions>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<ReportDrillActions>();
        services.AddSingleton<BackupMonitor>();
        services.AddSingleton<SessionMonitor>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<ToastService>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<SetupWizardViewModel>();
        services.AddTransient<LoginViewModel>();
        services.AddTransient<LocalAdminViewModel>();
        services.AddTransient<ViewModels.Settings.ChangePasswordViewModel>();
        services.AddSingleton<MainWindow>();
        return services;
    }

    private int _fatalDialogShown;
    private readonly object _failureGate = new();
    private readonly HashSet<string> _reportedFailures = [];
    private int _repeatCount;
    private DateTimeOffset _lastFailureLog;

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var exception = e.Exception;
        e.Handled = true;

        // A broken template is retried by WPF dozens of times a second during layout. Log every
        // distinct failure in full once (including the inner exception chain, which carries the
        // missing resource/dictionary name), then only a throttled summary. Otherwise the log grows
        // by megabytes per second and the useful first error is lost between repeats.
        var signature = exception.GetType().FullName + "|" + exception.Message + "|" +
            (exception.StackTrace?.Split('\n').FirstOrDefault() ?? "");
        bool first;
        int repeats;
        lock (_failureGate)
        {
            first = _reportedFailures.Add(signature);
            repeats = first ? 0 : ++_repeatCount;
        }

        if (first || DateTimeOffset.UtcNow - _lastFailureLog > TimeSpan.FromSeconds(5))
        {
            if (first)
                Log.Error("Unhandled interface error (full exception and inner chain): {Exception}", exception.ToString());
            else
                Log.Warning("Repeated interface error; count {Count}; {Exception}", repeats, exception.ToString());
            _lastFailureLog = DateTimeOffset.UtcNow;
        }

        // One unexpected UI error must never be allowed to spawn hundreds of modal dialogs.
        if (Interlocked.Exchange(ref _fatalDialogShown, 1) != 0) return;

        try
        {
            MessageBox.Show("QIK Suite encountered an unexpected error and must close. Reopen the application and retry your last action. " +
                "If the problem continues, send the log in %LOCALAPPDATA%\\QIKSuite\\logs to your administrator.",
                "QIK Suite needs to close", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // The message box itself can fail while the dispatcher is unwinding; logging above is enough.
        }

        Log.CloseAndFlush();
        Shutdown(1);

        // If a stuck layout loop keeps the dispatcher alive, make sure the process really exits
        // instead of leaving a dialog behind while it burns CPU and memory.
        var escape = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Send,
            (_, _) => Environment.Exit(1), Dispatcher.CurrentDispatcher);
        escape.Start();
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log.Error("Unobserved background error: {Exception}", e.Exception.ToString());
        e.SetObserved();
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Log.Fatal("Process terminated after an unhandled error: {Exception}", e.ExceptionObject.ToString());
        Log.CloseAndFlush();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        _services?.Dispose();
        Log.Information("Application stopped; exit code {ExitCode}", e.ApplicationExitCode);
        Log.CloseAndFlush();
        if (_ownsMutex) _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}

/// <summary>Saves table layouts per signed-in user through the application preference service.</summary>
internal sealed class TableLayoutStore(Nexora.Application.Preferences.UserPreferenceService preferences) : Controls.ITableLayoutStore
{
    public Task<string?> LoadAsync(string key) => preferences.GetAsync(key);

    public Task SaveAsync(string key, string value) => preferences.SetAsync(key, value);
}
