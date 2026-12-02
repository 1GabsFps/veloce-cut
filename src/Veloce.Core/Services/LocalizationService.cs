using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Veloce.Core.Services;

public enum AppLanguage
{
    PtBr,
    EnUs
}

public class LocalizationService : INotifyPropertyChanged
{
    private static readonly Lazy<LocalizationService> _instance = new(() => new LocalizationService());
    public static LocalizationService Instance => _instance.Value;

    private AppLanguage _currentLanguage = AppLanguage.PtBr;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public LocalizationService()
    {
        // Default to auto-detecting system UI culture
        AutoDetectLanguage();
    }

    public void AutoDetectLanguage()
    {
        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        SetLanguage(culture.Equals("pt", StringComparison.OrdinalIgnoreCase) ? AppLanguage.PtBr : AppLanguage.EnUs);
    }

    public void SetLanguageFromCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            AutoDetectLanguage();
            return;
        }

        if (code.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            SetLanguage(AppLanguage.EnUs);
        }
        else
        {
            SetLanguage(AppLanguage.PtBr);
        }
    }

    public void SetLanguage(AppLanguage lang)
    {
        if (_currentLanguage != lang)
        {
            _currentLanguage = lang;
            OnPropertyChanged(string.Empty);
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ToggleLanguage()
    {
        SetLanguage(_currentLanguage == AppLanguage.PtBr ? AppLanguage.EnUs : AppLanguage.PtBr);
    }

    public AppLanguage CurrentLanguage => _currentLanguage;
    public bool IsPortuguese => _currentLanguage == AppLanguage.PtBr;
    public bool IsEnglish => _currentLanguage == AppLanguage.EnUs;
    public string CurrentLanguageCode => IsPortuguese ? "pt-BR" : "en-US";
    public string LanguageToggleButtonText => IsPortuguese ? "PT" : "EN";
    public string LanguageToggleTooltip => IsPortuguese
        ? "Idioma: Português (Clique para alternar para Inglês)"
        : "Language: English (Click to switch to Portuguese)";

    // --- Window & Header ---
    public string WindowTitle => "VELOCE";
    public string OpenVideoTooltip => IsPortuguese ? "Abrir vídeo de gameplay (Ctrl+O)" : "Open gameplay video (Ctrl+O)";
    public string SelectVideoPrompt => IsPortuguese ? "Selecionar Vídeo" : "Browse Video";
    public string DragDropHint => IsPortuguese ? "Arraste e solte seu vídeo de gameplay aqui" : "Drag and drop your gameplay video here";
    public string SupportedFormatsHint => IsPortuguese ? "MP4, MKV, MOV ou AVI (60, 120, 240 FPS)" : "MP4, MKV, MOV or AVI (60, 120, 240 FPS)";

    // --- Timeline & Transport ---
    public string Play => IsPortuguese ? "Play" : "Play";
    public string Pause => IsPortuguese ? "Pausar" : "Pause";
    public string PlayPauseTooltip => IsPortuguese ? "Reproduzir / Pausar (Barra de Espaço)" : "Play / Pause (Spacebar)";
    public string StepBack1FrameTooltip => IsPortuguese ? "Voltar 1 Frame (Seta Esquerda)" : "Step Back 1 Frame (Left Arrow)";
    public string StepForward1FrameTooltip => IsPortuguese ? "Avançar 1 Frame (Seta Direita)" : "Step Forward 1 Frame (Right Arrow)";
    public string StepBack1SecTooltip => IsPortuguese ? "Voltar 1 Segundo (Shift + Seta Esquerda)" : "Step Back 1 Second (Shift + Left Arrow)";
    public string StepForward1SecTooltip => IsPortuguese ? "Avançar 1 Segundo (Shift + Seta Direita)" : "Step Forward 1 Second (Shift + Right Arrow)";
    public string StepBack60SecTooltip => IsPortuguese ? "Voltar 60 Segundos (Page Down / Ctrl + Seta Esquerda)" : "Step Back 60 Seconds (Page Down / Ctrl + Left Arrow)";
    public string StepForward60SecTooltip => IsPortuguese ? "Avançar 60 Segundos (Page Up / Ctrl + Seta Direita)" : "Step Forward 60 Seconds (Page Up / Ctrl + Right Arrow)";
    public string JumpToStartTooltip => IsPortuguese ? "Ir para o Início do Vídeo (Home)" : "Jump to Video Start (Home)";
    public string JumpToEndTooltip => IsPortuguese ? "Ir para o Fim da Timeline (End)" : "Jump to Timeline End (End)";
    public string PrevKeyframeTooltip => IsPortuguese ? "Keyframe Anterior (Seta Baixo)" : "Previous Keyframe (Down Arrow)";
    public string NextKeyframeTooltip => IsPortuguese ? "Próximo Keyframe (Seta Cima)" : "Next Keyframe (Up Arrow)";

    // --- Markers & Cut ---
    public string SetMarkerATooltip => IsPortuguese ? "Definir Início [A] (Atalho: A, I ou [)" : "Set Start [A] (Shortcut: A, I or [)";
    public string SetMarkerBTooltip => IsPortuguese ? "Definir Fim [B] (Atalho: B, O ou ])" : "Set End [B] (Shortcut: B, O or ])";
    public string ClearSelectionTooltip => IsPortuguese ? "Limpar Seleção (Atalho: X)" : "Clear Selection (Shortcut: X)";
    public string CutButtonText => IsPortuguese ? "Recortar" : "Cut";
    public string CutButtonTooltip => IsPortuguese ? "Remove o trecho selecionado da timeline (Tecla Delete)" : "Remove selected segment from timeline (Delete key)";
    public string UndoButtonTooltip => IsPortuguese ? "Desfaz o último corte (Ctrl+Z)" : "Undo last cut (Ctrl+Z)";
    public string JumpToMarkerATooltip => IsPortuguese ? "Clique para pular para o Marcador [A]" : "Click to jump to Marker [A]";
    public string JumpToMarkerBTooltip => IsPortuguese ? "Clique para pular para o Marcador [B]" : "Click to jump to Marker [B]";
    public string NoSelectionText => IsPortuguese ? "Sem seleção" : "No selection";
    public string SelectionPrefix => IsPortuguese ? "Seleção" : "Selection";
    public string SeamTooltipPrefix => IsPortuguese ? "Emenda de corte em" : "Cut seam at";

    // --- Presets & Settings Panel ---
    public string MotionBlurSectionTitle => IsPortuguese ? "PERFIL DE MOTION BLUR" : "MOTION BLUR PROFILE";
    public string EditPresetTooltip => IsPortuguese ? "Editar parâmetros do preset selecionado" : "Edit selected preset parameters";
    public string NewPresetTooltip => IsPortuguese ? "Criar novo preset de motion blur" : "Create new motion blur preset";
    public string MixAudioTitle => IsPortuguese ? "Mixar faixas de áudio" : "Mix audio tracks";
    public string MixAudioSubtitle => IsPortuguese ? "Funde jogo + microfone (amix)" : "Merge game + mic tracks (amix)";
    public string MixAudioTooltip => IsPortuguese
        ? "Quando ativado, detecta todas as faixas de áudio gravadas (ex: OBS/ShadowPlay) e as mescla em uma única faixa estéreo balanceada."
        : "When enabled, detects all recorded audio streams (e.g. OBS/ShadowPlay) and blends them into a single balanced stereo track.";
    public string CompressionSectionTitle => IsPortuguese ? "COMPRESSÃO & SAÍDA" : "COMPRESSION & OUTPUT";
    public string CompressionToggleTitle => IsPortuguese ? "Otimizar para Discord / Web" : "Compress for Discord / Web";
    public string CompressionToggleSubtitle => IsPortuguese ? "Resolução 1080p + H.264 CQ" : "1080p resolution + H.264 CQ";
    public string CompressionToggleTooltip => IsPortuguese
        ? "Comprime o vídeo com aceleração por GPU (NVENC/AMF/QSV) para carregamento rápido e limite de tamanho na web."
        : "Compresses the video using GPU acceleration (NVENC/AMF/QSV) for fast upload and web file size limits.";

    // --- Render Controls & Status ---
    public string CutAndApplyBlurButtonText => IsPortuguese ? "CORTAR & APLICAR BLUR" : "CUT & APPLY BLUR";
    public string CutAndApplyBlurTooltip => IsPortuguese ? "Inicia a renderização dos cortes e aplicação de blur (Ctrl+Enter)" : "Start cutting and rendering motion blur (Ctrl+Enter)";
    public string CancelButtonText => IsPortuguese ? "Cancelar" : "Cancel";
    public string OpenFolderButtonText => IsPortuguese ? "Abrir Pasta" : "Open Folder";
    public string EngineMissingTitle => IsPortuguese ? "Motor de Motion Blur não encontrado" : "Motion Blur Engine Not Found";
    public string EngineMissingSubtitle => IsPortuguese ? "Instale o blur-cli (RIFE/SVP) com 1 clique para habilitar o blur." : "Install blur-cli (RIFE/SVP) with 1 click to enable motion blur.";
    public string InstallEngineButtonText => IsPortuguese ? "Instalar Motor" : "Install Engine";
    public string InstallingEngineText => IsPortuguese ? "Instalando motor..." : "Installing engine...";

    // --- Status Messages ---
    public string ReadyStatus => IsPortuguese ? "Pronto" : "Ready";
    public string VideoLoadedStatus(string file, double fps) => IsPortuguese
        ? $"Vídeo carregado: {file} ({fps:F0} FPS)"
        : $"Video loaded: {file} ({fps:F0} FPS)";
    public string CutRemovedStatus => IsPortuguese
        ? "Trecho removido! Timeline virtual atualizada (Frame-Accurate)."
        : "Segment cut! Virtual timeline updated (Frame-Accurate).";
    public string CutUndoneStatus => IsPortuguese
        ? "Corte desfeito! Timeline restaurada."
        : "Cut undone! Timeline restored.";
    public string RenderStarting => IsPortuguese ? "Iniciando renderização..." : "Starting render...";
    public string ProbingAudio => IsPortuguese ? "Analisando faixas de áudio..." : "Probing audio tracks...";
    public string TrimmingSegments => IsPortuguese ? "Cortando segmentos (FFmpeg)..." : "Trimming segments (FFmpeg)...";
    public string ApplyingBlur => IsPortuguese ? "Aplicando Motion Blur (blur-cli)..." : "Applying Motion Blur (blur-cli)...";
    public string CompressingFinal => IsPortuguese ? "Comprimindo vídeo final..." : "Compressing final video...";
    public string Finalizing => IsPortuguese ? "Finalizando..." : "Finalizing...";
    public string RenderCompleted(string file) => IsPortuguese ? $"Renderização concluída! Salvo em: {file}" : $"Render completed! Saved to: {file}";
    public string RenderCancelled => IsPortuguese ? "Renderização cancelada." : "Render cancelled.";
    public string RenderError(string msg) => IsPortuguese ? $"Erro na renderização: {msg}" : $"Render error: {msg}";
    public string ErrorNoticeTitle => IsPortuguese ? "Falha no Processamento" : "Processing Failed";
    public string CopyErrorButton => IsPortuguese ? "Copiar Erro" : "Copy Error";
    public string ViewDetailsButton => IsPortuguese ? "Ver Detalhes" : "View Details";
    public string ErrorDetailsTitle => IsPortuguese ? "Detalhes do Erro - VELOCE" : "Error Details - VELOCE";
    public string OpenLogFileButton => IsPortuguese ? "Abrir Log" : "Open Log";
    public string CopyAllButton => IsPortuguese ? "Copiar Tudo" : "Copy All";
    public string CloseButton => IsPortuguese ? "Fechar" : "Close";
    public string CopiedToast => IsPortuguese ? "Copiado para a área de transferência!" : "Copied to clipboard!";

    // --- Dynamic Cut Summary ---
    public string FormatCutSummary(int count, string original, string remaining, string diff)
    {
        if (count == 0)
        {
            return IsPortuguese
                ? $"Sem cortes | Duração: {remaining}"
                : $"No cuts | Duration: {remaining}";
        }

        var cutWord = count == 1
            ? (IsPortuguese ? "corte" : "cut")
            : (IsPortuguese ? "cortes" : "cuts");

        return $"{count} {cutWord} | {original} → {remaining} ({diff})";
    }

    // --- Preset Editor ---
    public string PresetEditorTitle => IsPortuguese ? "Editar Preset de Motion Blur" : "Edit Motion Blur Preset";
    public string PresetNameLabel => IsPortuguese ? "Nome do Preset" : "Preset Name";
    public string BlurAmountLabel => IsPortuguese ? "Intensidade do Blur (Amount)" : "Blur Intensity (Amount)";
    public string WeightingLabel => IsPortuguese ? "Ponderação (Weighting Distribution)" : "Weighting Distribution";
    public string InterpolationLabel => IsPortuguese ? "Interpolação (Frame Interpolation)" : "Frame Interpolation";
    public string InterpolateCheckboxLabel => IsPortuguese ? "Interpolar quadros (SVP / RIFE)" : "Interpolate frames (SVP / RIFE)";
    public string InterpolateCheckboxSubtext => IsPortuguese
        ? "Recomendado para gravações de 60 FPS. Desative para clipes de 120/240 FPS (mesclagem natural de alta fidelidade sem artefatos)."
        : "Recommended for 60 FPS footage. Disable for 120/240 FPS clips (high-fidelity natural blending without artifacts).";
    public string InterpolationMethodLabel => IsPortuguese ? "Método de Interpolação" : "Interpolation Method";
    public string InterpolatedFpsLabel => IsPortuguese ? "FPS Intermediário Sintético" : "Synthetic Intermediate FPS";
    public string TargetFpsLabel => IsPortuguese ? "FPS de Saída (Output FPS)" : "Output FPS";
    public string GammaCorrectionLabel => IsPortuguese ? "Correção Gamma" : "Gamma Correction";
    public string CompressionCqLabel => IsPortuguese ? "Qualidade de Compressão (CQ / CRF)" : "Compression Quality (CQ / CRF)";
    public string SaveButton => IsPortuguese ? "Salvar" : "Save";
    public string CancelButton => IsPortuguese ? "Cancelar" : "Cancel";
    public string DeletePresetButton => IsPortuguese ? "Excluir Preset" : "Delete Preset";
    public string ConfirmDeletePresetTitle => IsPortuguese ? "Confirmar Exclusão" : "Confirm Deletion";
    public string ConfirmDeletePresetMessage(string name) => IsPortuguese
        ? $"Tem certeza de que deseja excluir o preset '{name}'?"
        : $"Are you sure you want to delete preset '{name}'?";

    protected void OnPropertyChanged([CallerMemberName] string? propName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }
}
