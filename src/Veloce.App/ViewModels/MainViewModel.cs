using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Veloce.Core.Exceptions;
using Veloce.Core.Models;
using Veloce.Core.Services;

namespace Veloce.App.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly TimelineManager _timelineManager;
    private readonly PresetManager _presetManager;
    private readonly EnvironmentDetectorService _envDetector;
    private readonly RenderPipelineService _pipelineService;
    private EnvironmentPaths _currentEnv;

    private CancellationTokenSource? _renderCts;
    private DispatcherTimer? _elapsedTimer;
    private Stopwatch? _renderStopwatch;
    private string _presetsFilePath;
    private bool _isEnvInitialized = false;

    public event PropertyChangedEventHandler? PropertyChanged;

    public TimelineManager TimelineManager => _timelineManager;
    public EnvironmentDetectorService EnvDetector => _envDetector;
    public EnvironmentPaths CurrentEnv => _currentEnv;

    public bool IsEngineMissing => _isEnvInitialized && !IsBootstrapping && (string.IsNullOrEmpty(_currentEnv?.BlurCliPath) || !File.Exists(_currentEnv.BlurCliPath));
    public bool ShowEngineBanner => IsEngineMissing || IsBootstrapping || !string.IsNullOrEmpty(BootstrapStatus);

    private bool _isBootstrapping = false;
    public bool IsBootstrapping
    {
        get => _isBootstrapping;
        set
        {
            _isBootstrapping = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsEngineMissing));
            OnPropertyChanged(nameof(ShowEngineBanner));
            OnPropertyChanged(nameof(CanEditTimeline));
        }
    }

    private double _bootstrapProgress = 0;
    public double BootstrapProgress
    {
        get => _bootstrapProgress;
        set { _bootstrapProgress = value; OnPropertyChanged(); }
    }

    private string _bootstrapStatus = string.Empty;
    public string BootstrapStatus
    {
        get => _bootstrapStatus;
        set
        {
            _bootstrapStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowEngineBanner));
        }
    }

    public ObservableCollection<BlurPreset> BlurPresets { get; } = new();
    public ObservableCollection<CompressionPreset> CompressionPresets { get; } = new();

    private BlurPreset? _selectedBlurPreset;
    public BlurPreset? SelectedBlurPreset
    {
        get => _selectedBlurPreset;
        set
        {
            _selectedBlurPreset = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedPresetSummary));
            OnPropertyChanged(nameof(IsBlurQuickEnabled));
        }
    }

    public string SelectedPresetSummary
    {
        get
        {
            if (SelectedBlurPreset == null)
            {
                return Loc.IsPortuguese ? "Nenhum preset selecionado" : "No preset selected";
            }

            if (!SelectedBlurPreset.Enabled || SelectedBlurPreset.BlurAmount <= 0)
            {
                return Loc.IsPortuguese ? "Sem Motion Blur (Apenas corte frame-accurate)" : "No Motion Blur (Frame-accurate cut only)";
            }

            string interpText = SelectedBlurPreset.Interpolate
                ? $"Interp {SelectedBlurPreset.InterpolatedFps}"
                : (Loc.IsPortuguese ? "Sem Interpolação (Quadros Reais)" : "No Interp (Real Frames)");

            return $"{SelectedBlurPreset.OutputFps} FPS • {SelectedBlurPreset.BlurWeighting} • Blur {SelectedBlurPreset.BlurAmount:0.00} • {interpText} • CQ {SelectedBlurPreset.Quality}";
        }
    }

    private CompressionPreset? _selectedCompressionPreset;
    public CompressionPreset? SelectedCompressionPreset
    {
        get => _selectedCompressionPreset;
        set
        {
            _selectedCompressionPreset = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedCompressionSummary));
        }
    }

    public string SelectedCompressionSummary
    {
        get
        {
            if (SelectedCompressionPreset == null || !SelectedCompressionPreset.Enabled ||
                (SelectedCompressionPreset.TargetHeight <= 0 && SelectedCompressionPreset.TargetFps <= 0 && SelectedCompressionPreset.Cq <= 0))
            {
                return Loc.IsPortuguese ? "Original (sem recomprimir)" : "Original (no re-encode)";
            }

            string res = SelectedCompressionPreset.TargetHeight > 0 ? $"{SelectedCompressionPreset.TargetHeight}p" : "Orig";
            string fps = SelectedCompressionPreset.TargetFps > 0 ? $"{SelectedCompressionPreset.TargetFps} FPS" : "Orig FPS";
            return $"{res} • {fps} • CQ {SelectedCompressionPreset.Cq}";
        }
    }

    private string _loadedVideoPath = string.Empty;
    public string LoadedVideoPath
    {
        get => _loadedVideoPath;
        set
        {
            _loadedVideoPath = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasVideoLoaded));
            OnPropertyChanged(nameof(VideoTitle));
            OnPropertyChanged(nameof(CanEditTimeline));
        }
    }

    public bool HasVideoLoaded => !string.IsNullOrEmpty(LoadedVideoPath);
    public string VideoTitle => HasVideoLoaded
        ? Path.GetFileName(LoadedVideoPath)
        : (Loc.IsPortuguese ? "Arraste um vídeo aqui ou clique em Abrir" : "Drag a video here or click Browse");

    private bool _mixAudioTracks = true;
    public bool MixAudioTracks
    {
        get => _mixAudioTracks;
        set { _mixAudioTracks = value; OnPropertyChanged(); }
    }

    private bool _isRendering = false;
    public bool IsRendering
    {
        get => _isRendering;
        set
        {
            _isRendering = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanEditTimeline));
        }
    }

    public bool CanEditTimeline => HasVideoLoaded && !IsRendering;

    private double _renderProgress = 0;
    public double RenderProgress
    {
        get => _renderProgress;
        set { _renderProgress = value; OnPropertyChanged(); }
    }

    private string _renderStatus = LocalizationService.Instance.ReadyStatus;
    public string RenderStatus
    {
        get => _renderStatus;
        set { _renderStatus = value; OnPropertyChanged(); }
    }

    private string _renderStageTitle = LocalizationService.Instance.ReadyStatus;
    public string RenderStageTitle
    {
        get => _renderStageTitle;
        set { _renderStageTitle = value; OnPropertyChanged(); }
    }

    private string _renderDetailText = string.Empty;
    public string RenderDetailText
    {
        get => _renderDetailText;
        set
        {
            _renderDetailText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasRenderDetail));
        }
    }

    public bool HasRenderDetail => !string.IsNullOrWhiteSpace(_renderDetailText);

    private string _renderPercentText = string.Empty;
    public string RenderPercentText
    {
        get => _renderPercentText;
        set { _renderPercentText = value; OnPropertyChanged(); }
    }

    private string _renderElapsedText = string.Empty;
    public string RenderElapsedText
    {
        get => _renderElapsedText;
        set { _renderElapsedText = value; OnPropertyChanged(); }
    }

    public bool IsBlurQuickEnabled
    {
        get => SelectedBlurPreset != null && SelectedBlurPreset.Enabled && SelectedBlurPreset.BlurAmount > 0;
        set
        {
            if (value)
            {
                if (!IsBlurQuickEnabled)
                {
                    var firstBlur = BlurPresets.FirstOrDefault(p => p.Enabled && p.BlurAmount > 0);
                    if (firstBlur != null) SelectedBlurPreset = firstBlur;
                }
            }
            else
            {
                var noBlur = BlurPresets.FirstOrDefault(p => !p.Enabled || p.BlurAmount <= 0);
                if (noBlur != null) SelectedBlurPreset = noBlur;
            }
            OnPropertyChanged();
        }
    }

    private string _lastRenderedPath = string.Empty;
    public string LastRenderedPath
    {
        get => _lastRenderedPath;
        set { _lastRenderedPath = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasCompletedRender)); }
    }

    public bool HasCompletedRender => !string.IsNullOrEmpty(LastRenderedPath) && File.Exists(LastRenderedPath);

    private string _lastErrorDetails = string.Empty;
    public string LastErrorDetails
    {
        get => _lastErrorDetails;
        private set
        {
            if (_lastErrorDetails != value)
            {
                _lastErrorDetails = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    private string _errorSummary = string.Empty;
    public string ErrorSummary
    {
        get => _errorSummary;
        private set
        {
            if (_errorSummary != value)
            {
                _errorSummary = value;
                OnPropertyChanged();
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(_lastErrorDetails);

    public string? LastLogPath { get; private set; }

    private TimeSpan _currentTime = TimeSpan.Zero;
    public TimeSpan CurrentTime
    {
        get => _currentTime;
        set
        {
            _currentTime = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentTimeText));
            OnPropertyChanged(nameof(PlayheadPercent));
        }
    }

    public string CurrentTimeText => $"{FormatTime(CurrentTime)} / {FormatTime(_timelineManager.RemainingDuration)}";
    public string MarkerAText => _timelineManager.HasActiveSelection ? $"[A] {FormatTime(_timelineManager.MarkerA)}" : "[A] --:--.---";
    public string MarkerBText => _timelineManager.HasActiveSelection ? $"[B] {FormatTime(_timelineManager.MarkerB)}" : "[B] --:--.---";

    public string SelectionDurationText
    {
        get
        {
            if (!_timelineManager.HasActiveSelection) return Loc.NoSelectionText;
            var diff = (_timelineManager.MarkerB - _timelineManager.MarkerA).Duration();
            return $"{Loc.SelectionPrefix}: {diff.TotalSeconds:F2}s";
        }
    }

    public bool HasActiveSelection => _timelineManager.HasActiveSelection;
    public int CutCount => _timelineManager.CutCount;
    public int SeamCount => _timelineManager.SeamCount;
    public string OriginalDurationText => FormatTime(_timelineManager.TotalOriginalDuration);
    public string RemainingDurationText => FormatTime(_timelineManager.RemainingDuration);
    public string DurationDiffText
    {
        get
        {
            var saved = _timelineManager.TotalOriginalDuration - _timelineManager.RemainingDuration;
            return saved > TimeSpan.Zero ? $"-{saved.TotalSeconds:F1}s" : "0.0s";
        }
    }

    public string CutSummaryText => Loc.FormatCutSummary(CutCount, OriginalDurationText, RemainingDurationText, DurationDiffText);
    public LocalizationService Loc => LocalizationService.Instance;

    public void ToggleLanguage()
    {
        Loc.ToggleLanguage();
        var settings = SettingsManager.Load();
        settings.Language = Loc.CurrentLanguageCode;
        SettingsManager.Save(null, settings);
        HandleLanguageUpdated();
    }

    private void HandleLanguageUpdated()
    {
        RefreshTimelineProperties();
        OnPropertyChanged(nameof(Loc));
        OnPropertyChanged(nameof(SelectedPresetSummary));
        OnPropertyChanged(nameof(VideoTitle));
        if (RenderStatus == "Pronto" || RenderStatus == "Ready")
        {
            RenderStatus = Loc.ReadyStatus;
        }
    }

    public double PlayheadPercent
    {
        get => _timelineManager.RemainingDuration.TotalMilliseconds > 0
            ? Math.Clamp((CurrentTime.TotalMilliseconds / _timelineManager.RemainingDuration.TotalMilliseconds) * 100.0, 0, 100)
            : 0;
    }

    public double MarkerAPercent
    {
        get => _timelineManager.RemainingDuration.TotalMilliseconds > 0
            ? Math.Clamp((_timelineManager.MarkerA.TotalMilliseconds / _timelineManager.RemainingDuration.TotalMilliseconds) * 100.0, 0, 100)
            : 0;
    }

    public double MarkerBPercent
    {
        get => _timelineManager.RemainingDuration.TotalMilliseconds > 0
            ? Math.Clamp((_timelineManager.MarkerB.TotalMilliseconds / _timelineManager.RemainingDuration.TotalMilliseconds) * 100.0, 0, 100)
            : 100;
    }

    public double SelectionLeftPercent => Math.Min(MarkerAPercent, MarkerBPercent);
    public double SelectionWidthPercent => Math.Max(0.5, Math.Abs(MarkerBPercent - MarkerAPercent));

    public bool CanUndo => _timelineManager.CanUndo;

    public MainViewModel()
    {
        _timelineManager = new TimelineManager();
        _presetManager = new PresetManager();
        _envDetector = new EnvironmentDetectorService();
        _currentEnv = new EnvironmentPaths(string.Empty, "ffmpeg.exe", "ffprobe.exe", null, GpuVendor.Cpu);
        _pipelineService = new RenderPipelineService(_presetManager, new FfmpegCommandBuilder());

        var settings = SettingsManager.Load();
        LocalizationService.Instance.SetLanguageFromCode(settings.Language);
        _renderStatus = LocalizationService.Instance.ReadyStatus;
        _renderStageTitle = LocalizationService.Instance.ReadyStatus;
        LocalizationService.Instance.LanguageChanged += (_, _) => HandleLanguageUpdated();

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var velocePresets = Path.Combine(appData, "VELOCE", "presets.json");
        var legacyPresets = Path.Combine(appData, "QuickBlur", "presets.json");
        _presetsFilePath = File.Exists(velocePresets) || !File.Exists(legacyPresets) ? velocePresets : legacyPresets;

        LoadPresets();
    }

    public async Task InitializeEnvironmentAsync()
    {
        try
        {
            var detected = await Task.Run(() => _envDetector.Detect());
            _currentEnv = detected;
            _isEnvInitialized = true;
            OnPropertyChanged(nameof(CurrentEnv));
            OnPropertyChanged(nameof(IsEngineMissing));
            OnPropertyChanged(nameof(ShowEngineBanner));
        }
        catch
        {
            _isEnvInitialized = true;
            OnPropertyChanged(nameof(IsEngineMissing));
            OnPropertyChanged(nameof(ShowEngineBanner));
        }
    }

    public async Task BootstrapEngineAsync()
    {
        if (IsBootstrapping) return;

        IsBootstrapping = true;
        BootstrapProgress = 0;
        BootstrapStatus = Loc.IsPortuguese ? "Iniciando configuração do motor..." : "Starting engine setup...";

        try
        {
            var progress = new Progress<double>(p => BootstrapProgress = p);
            var status = new Progress<string>(s => BootstrapStatus = s);

            _currentEnv = await BootstrapperService.AutoBootstrapAsync(progress, status);
            RenderStatus = Loc.IsPortuguese
                ? "Motor Tekno Blur configurado e pronto para renderização!"
                : "Tekno Blur engine configured and ready to render!";
        }
        catch (Exception ex)
        {
            BootstrapStatus = Loc.IsPortuguese
                ? $"Erro ao configurar: {ex.Message}"
                : $"Setup error: {ex.Message}";
        }
        finally
        {
            _currentEnv = _envDetector.Detect();
            IsBootstrapping = false;
            OnPropertyChanged(nameof(IsEngineMissing));
            OnPropertyChanged(nameof(CurrentEnv));
        }
    }

    public void LoadPresets(string? preserveSelectedId = null)
    {
        var targetId = preserveSelectedId ?? SelectedBlurPreset?.Id;
        var config = _presetManager.LoadOrCreateDefault(_presetsFilePath);

        BlurPresets.Clear();
        foreach (var bp in config.BlurPresets) BlurPresets.Add(bp);

        if (!string.IsNullOrEmpty(targetId))
        {
            var found = BlurPresets.FirstOrDefault(p => p.Id == targetId || p.Name == targetId);
            SelectedBlurPreset = found ?? (BlurPresets.Count > 0 ? BlurPresets[0] : null);
        }
        else if (BlurPresets.Count > 0)
        {
            SelectedBlurPreset = BlurPresets[0];
        }

        var prevCpId = SelectedCompressionPreset?.Id;
        CompressionPresets.Clear();
        foreach (var cp in config.CompressionPresets) CompressionPresets.Add(cp);

        if (!string.IsNullOrEmpty(prevCpId))
        {
            var foundCp = CompressionPresets.FirstOrDefault(cp => cp.Id == prevCpId);
            SelectedCompressionPreset = foundCp ?? (CompressionPresets.Count > 0 ? CompressionPresets[0] : null);
        }
        else if (CompressionPresets.Count > 1)
        {
            SelectedCompressionPreset = CompressionPresets[1]; // 1080p60 by default
        }
        else if (CompressionPresets.Count > 0)
        {
            SelectedCompressionPreset = CompressionPresets[0];
        }
    }

    public void AddOrUpdateBlurPreset(BlurPreset preset, bool isNew)
    {
        if (isNew)
        {
            preset.Id = "preset_" + Guid.NewGuid().ToString("N")[..8];
            BlurPresets.Add(preset);
            SelectedBlurPreset = preset;
        }
        else
        {
            var existing = BlurPresets.FirstOrDefault(p => p.Id == preset.Id);
            if (existing != null)
            {
                existing.Name = preset.Name;
                existing.Enabled = preset.Enabled;
                existing.BlurAmount = preset.BlurAmount;
                existing.BlurGamma = preset.BlurGamma;
                existing.BlurWeighting = preset.BlurWeighting;
                existing.OutputFps = preset.OutputFps;
                existing.Interpolate = preset.Interpolate;
                existing.InterpolatedFps = preset.InterpolatedFps;
                existing.InterpolationMethod = preset.InterpolationMethod;
                existing.RifeModel = preset.RifeModel;
                existing.Quality = preset.Quality;
                SelectedBlurPreset = existing;
            }
        }
        OnPropertyChanged(nameof(SelectedPresetSummary));
        SavePresets();
    }

    public void DeleteBlurPreset(BlurPreset preset)
    {
        if (BlurPresets.Count <= 1) return;
        BlurPresets.Remove(preset);
        SelectedBlurPreset = BlurPresets[0];
        SavePresets();
    }

    public void SavePresets()
    {
        var config = new PresetsConfig
        {
            BlurPresets = new System.Collections.Generic.List<BlurPreset>(BlurPresets),
            CompressionPresets = new System.Collections.Generic.List<CompressionPreset>(CompressionPresets)
        };
        _presetManager.Save(_presetsFilePath, config);
    }

    public string GetPresetsFilePath() => _presetsFilePath;

    public void OnVideoLoaded(string filePath, TimeSpan duration)
    {
        LoadedVideoPath = filePath;
        _timelineManager.LoadVideo(duration);
        CurrentTime = TimeSpan.Zero;
        LastRenderedPath = string.Empty;
        RenderStatus = Loc.IsPortuguese ? "Vídeo pronto para edição." : "Video ready for editing.";
        RefreshTimelineProperties();
    }

    public void SetMarkerA(TimeSpan virtualTime)
    {
        _timelineManager.SetMarkerA(virtualTime);
        RefreshTimelineProperties();
    }

    public void SetMarkerB(TimeSpan virtualTime)
    {
        _timelineManager.SetMarkerB(virtualTime);
        RefreshTimelineProperties();
    }

    public void ClearSelection()
    {
        _timelineManager.ClearSelection();
        RefreshTimelineProperties();
    }

    public bool DeleteSelection(out TimeSpan cutPoint)
    {
        bool success = _timelineManager.DeleteSelection(out cutPoint);
        if (success)
        {
            CurrentTime = cutPoint;
            RefreshTimelineProperties();
        }
        return success;
    }

    public bool DeleteSelection() => DeleteSelection(out _);

    public bool Undo()
    {
        bool success = _timelineManager.Undo();
        if (success)
        {
            // Keep the playhead where it is (clamped) instead of jumping to 00:00
            var remaining = _timelineManager.RemainingDuration;
            if (CurrentTime > remaining) CurrentTime = remaining;
            RefreshTimelineProperties();
        }
        return success;
    }

    public void SeekToPercent(double percent)
    {
        if (_timelineManager.RemainingDuration.TotalMilliseconds > 0)
        {
            var clamped = Math.Clamp(percent, 0, 100);
            var targetMs = (clamped / 100.0) * _timelineManager.RemainingDuration.TotalMilliseconds;
            CurrentTime = TimeSpan.FromMilliseconds(targetMs);
        }
    }

    public async Task StartRenderAsync()
    {
        if (IsRendering || !HasVideoLoaded || SelectedBlurPreset == null || SelectedCompressionPreset == null)
        {
            return;
        }

        IsRendering = true;
        RenderProgress = 0;
        RenderPercentText = "0%";
        RenderElapsedText = "00:00";
        RenderStageTitle = Loc.IsPortuguese ? "Iniciando renderização..." : "Starting render...";
        RenderDetailText = string.Empty;
        RenderStatus = RenderStageTitle;
        LastRenderedPath = string.Empty;
        LastErrorDetails = string.Empty;
        ErrorSummary = string.Empty;
        LastLogPath = null;
        OnPropertyChanged(nameof(HasError));
        _renderCts = new CancellationTokenSource();

        _renderStopwatch = Stopwatch.StartNew();
        _elapsedTimer?.Stop();
        _elapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _elapsedTimer.Tick += (_, _) =>
        {
            if (_renderStopwatch != null)
            {
                var el = _renderStopwatch.Elapsed;
                RenderElapsedText = $"{(int)el.TotalMinutes:00}:{el.Seconds:00}";
            }
        };
        _elapsedTimer.Start();

        try
        {
            if (!_isEnvInitialized || string.IsNullOrEmpty(_currentEnv.BlurCliPath))
            {
                _currentEnv = await Task.Run(() => _envDetector.Detect());
                _isEnvInitialized = true;
            }

            bool requiresBlurCli = SelectedBlurPreset.Enabled && SelectedBlurPreset.BlurAmount > 0;
            if (requiresBlurCli && (string.IsNullOrEmpty(_currentEnv.BlurCliPath) || !File.Exists(_currentEnv.BlurCliPath)))
            {
                RenderStageTitle = Loc.IsPortuguese
                    ? "Motor blur-cli.exe não encontrado"
                    : "blur-cli.exe engine not found";
                RenderDetailText = Loc.IsPortuguese
                    ? "Instale o motor de blur pelo banner acima."
                    : "Install the blur engine via the top banner.";
                RenderStatus = RenderStageTitle;
                IsRendering = false;
                OnPropertyChanged(nameof(IsEngineMissing));
                OnPropertyChanged(nameof(ShowEngineBanner));
                return;
            }

            var env = _currentEnv;
            var request = new RenderRequest(
                LoadedVideoPath,
                _timelineManager.Segments.ToList(),
                SelectedBlurPreset,
                SelectedCompressionPreset,
                MixAudioTracks
            );

            var progress = new Progress<RenderProgress>(p =>
            {
                RenderProgress = p.Percentage;
                RenderPercentText = $"{p.Percentage:0}%";
                RenderStageTitle = p.StageName;
                if (!string.IsNullOrWhiteSpace(p.DetailMessage))
                {
                    RenderDetailText = p.DetailMessage;
                }
                RenderStatus = $"{p.StageName} ({p.Percentage:0}%) - {p.DetailMessage}";
            });

            var outputPath = await _pipelineService.ExecuteAsync(request, env, progress, _renderCts.Token);
            LastRenderedPath = outputPath;
            RenderProgress = 100;
            RenderPercentText = "100%";
            RenderStageTitle = Loc.IsPortuguese ? "Renderização concluída!" : "Render completed!";
            RenderDetailText = Path.GetFileName(outputPath);
            RenderStatus = Loc.RenderCompleted(Path.GetFileName(outputPath));
        }
        catch (OperationCanceledException)
        {
            RenderStageTitle = Loc.RenderCancelled;
            RenderDetailText = string.Empty;
            RenderPercentText = string.Empty;
            RenderStatus = Loc.RenderCancelled;
            RenderProgress = 0;
        }
        catch (ProcessExecutionException pex)
        {
            LastLogPath = pex.LogFilePath;
            LastErrorDetails = pex.ToString();

            var exeName = Path.GetFileName(pex.Executable);
            var lastLines = pex.RecentOutput
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .TakeLast(2)
                .ToList();
            var detailHint = lastLines.Count > 0 ? string.Join(" | ", lastLines) : $"Exit code {pex.ExitCode}";

            ErrorSummary = Loc.IsPortuguese
                ? $"{exeName} (código {pex.ExitCode}): {detailHint}"
                : $"{exeName} (code {pex.ExitCode}): {detailHint}";
            RenderStageTitle = Loc.IsPortuguese
                ? $"Falha no {exeName} (código {pex.ExitCode})"
                : $"Failed in {exeName} (code {pex.ExitCode})";
            RenderDetailText = Loc.IsPortuguese ? "Clique em 'Ver Detalhes' abaixo." : "Click 'View Details' below.";
            RenderPercentText = string.Empty;
            RenderStatus = $"{RenderStageTitle}. {RenderDetailText}";
        }
        catch (Exception ex)
        {
            LastErrorDetails = ex.ToString();
            ErrorSummary = ex.Message;
            RenderStageTitle = Loc.IsPortuguese ? "Erro na renderização" : "Render error";
            RenderDetailText = ex.Message;
            RenderPercentText = string.Empty;
            RenderStatus = Loc.RenderError(ex.Message);
        }
        finally
        {
            _elapsedTimer?.Stop();
            _elapsedTimer = null;
            _renderStopwatch?.Stop();
            IsRendering = false;
            _renderCts?.Dispose();
            _renderCts = null;
        }
    }

    public void CopyErrorDetails()
    {
        if (HasError)
        {
            try
            {
                System.Windows.Clipboard.SetText(LastErrorDetails);
            }
            catch
            {
                // Ignore clipboard locking issues
            }
        }
    }

    public void OpenErrorLogFile()
    {
        try
        {
            var logPath = LastLogPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VELOCE",
                "logs",
                "last_render_error.log"
            );

            if (File.Exists(logPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = logPath,
                    UseShellExecute = true
                });
            }
            else
            {
                var logDir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(logDir) && Directory.Exists(logDir))
                {
                    Process.Start("explorer.exe", logDir);
                }
            }
        }
        catch
        {
            // Ignore open errors
        }
    }

    public void CancelRender()
    {
        try
        {
            _renderCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Render already completed/disposed
        }
    }

    public void OpenOutputFolder()
    {
        if (HasCompletedRender)
        {
            try
            {
                Process.Start("explorer.exe", $"/select,\"{LastRenderedPath}\"");
            }
            catch
            {
                var dir = Path.GetDirectoryName(LastRenderedPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Process.Start("explorer.exe", dir);
                }
            }
        }
    }

    public void RefreshTimelineProperties()
    {
        OnPropertyChanged(nameof(CurrentTimeText));
        OnPropertyChanged(nameof(MarkerAText));
        OnPropertyChanged(nameof(MarkerBText));
        OnPropertyChanged(nameof(SelectionDurationText));
        OnPropertyChanged(nameof(PlayheadPercent));
        OnPropertyChanged(nameof(MarkerAPercent));
        OnPropertyChanged(nameof(MarkerBPercent));
        OnPropertyChanged(nameof(SelectionLeftPercent));
        OnPropertyChanged(nameof(SelectionWidthPercent));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(HasActiveSelection));
        OnPropertyChanged(nameof(CutCount));
        OnPropertyChanged(nameof(SeamCount));
        OnPropertyChanged(nameof(OriginalDurationText));
        OnPropertyChanged(nameof(RemainingDurationText));
        OnPropertyChanged(nameof(DurationDiffText));
        OnPropertyChanged(nameof(CutSummaryText));
    }

    private static string FormatTime(TimeSpan ts)
    {
        return $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}.{ts.Milliseconds:000}";
    }

    protected void OnPropertyChanged([CallerMemberName] string? propName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }
}
