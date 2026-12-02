using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Veloce.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    private static readonly object _crashLogLock = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            var settings = Veloce.Core.Services.SettingsManager.Load();
            Veloce.Core.Services.LocalizationService.Instance.SetLanguageFromCode(settings.Language);
        }
        catch { }

        var mainWindow = new Views.MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash("DispatcherUnhandledException", e.Exception);
        bool isPt = Veloce.Core.Services.LocalizationService.Instance.IsPortuguese;
        var message = isPt
            ? $"Ocorreu um erro inesperado:\n\n{e.Exception.Message}\n\nOs detalhes foram gravados no log de diagnóstico."
            : $"An unexpected error occurred:\n\n{e.Exception.Message}\n\nDetails were written to the diagnostic log.";
        var title = isPt ? "VELOCE - Erro Inesperado" : "VELOCE - Unexpected Error";
        System.Windows.MessageBox.Show(
            message,
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            LogCrash("AppDomainUnhandledException", ex);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogCrash("UnobservedTaskException", e.Exception);
        e.SetObserved();
    }

    private static void LogCrash(string category, Exception ex)
    {
        try
        {
            lock (_crashLogLock)
            {
                var logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "VELOCE",
                    "logs");
                Directory.CreateDirectory(logDir);
                var logFile = Path.Combine(logDir, "crash.log");
                var entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{category}] {ex}\n\n";
                File.AppendAllText(logFile, entry);
            }
        }
        catch
        {
            // Ignore logging failures
        }
    }
}
