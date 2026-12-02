using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Veloce.Core.Services;
using WpfClipboard = System.Windows.Clipboard;
using WpfMessageBox = System.Windows.MessageBox;

namespace Veloce.App.Views;

public partial class ErrorDetailsWindow : Window
{
    private readonly string? _logFilePath;

    public ErrorDetailsWindow(string errorDetails, string? logFilePath = null)
    {
        InitializeComponent();
        Veloce.App.Interop.WindowThemeHelper.EnableDarkTitleBar(this);
        _logFilePath = logFilePath;
        TxtErrorLog.Text = errorDetails;

        var loc = LocalizationService.Instance;
        Title = loc.ErrorDetailsTitle;
        TxtErrorHeader.Text = loc.IsPortuguese
            ? "Ocorreu uma falha no processamento do vídeo"
            : "Video processing failed";
        TxtErrorSubheader.Text = loc.IsPortuguese
            ? "Consulte as saídas do processo abaixo para identificar a causa ou copie para obter suporte."
            : "Check the process output below to identify the cause or copy it for support.";
        TxtCopyAll.Text = loc.CopyAllButton;
        TxtOpenLog.Text = loc.OpenLogFileButton;
        BtnClose.Content = loc.CloseButton;
    }

    private void OnCopyAllClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            WpfClipboard.SetText(TxtErrorLog.Text);
            var loc = LocalizationService.Instance;
            WpfMessageBox.Show(this, loc.CopiedToast, "VELOCE", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch
        {
            // Ignore clipboard errors
        }
    }

    private void OnOpenLogClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _logFilePath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VELOCE",
                "logs",
                "last_render_error.log"
            );

            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            else
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Process.Start("explorer.exe", dir);
                }
            }
        }
        catch (Exception ex)
        {
            var msg = LocalizationService.Instance.IsPortuguese
                ? $"Erro ao abrir arquivo de log: {ex.Message}"
                : $"Error opening log file: {ex.Message}";
            WpfMessageBox.Show(this, msg, "VELOCE", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
