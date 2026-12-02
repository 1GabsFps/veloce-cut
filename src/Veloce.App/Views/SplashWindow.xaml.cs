using System.Windows;
using Veloce.Core.Services;

namespace Veloce.App.Views;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
        StatusText.Text = LocalizationService.Instance.IsPortuguese
            ? "Inicializando interface e motor de vídeo..."
            : "Initializing UI and video engine...";
    }
}
