using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ComboBox = System.Windows.Controls.ComboBox;
using Veloce.App.Interop;
using Veloce.App.ViewModels;

namespace Veloce.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly IVideoPlayerService _playerService;
    private bool _isDraggingScrubber = false;

    public MainWindow()
    {
        InitializeComponent();
        WindowThemeHelper.EnableDarkTitleBar(this);

        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        _playerService = new MpvVideoPlayerService();

        Loaded += OnMainWindowLoaded;
        Closing += OnMainWindowClosing;

        _playerService.PositionChanged += OnPlayerPositionChanged;
        _playerService.MediaOpened += OnPlayerMediaOpened;
    }

    private void OnMainWindowLoaded(object sender, RoutedEventArgs e)
    {
        UpdateTimelineVisuals();

        // Defer native libmpv init, FFmpeg/VapourSynth detection, and CLI video loading
        // until after the first frame is rendered so the window appears immediately.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, async () =>
        {
            // 1. Pre-load libmpv DLL path off the UI thread, then initialize player host
            await System.Threading.Tasks.Task.Run(() => LibMpvInterop.IsMpvAvailable());

            IntPtr hwndHost = IntPtr.Zero;
            try
            {
                hwndHost = MpvHostPanel.Handle;
            }
            catch
            {
                // Fallback
            }

            _playerService.Initialize(FallbackMediaElement, hwndHost);

            if (_playerService.IsMpvActive)
            {
                HwndHostContainer.Visibility = Visibility.Visible;
                FallbackMediaElement.Visibility = Visibility.Collapsed;
            }
            else
            {
                HwndHostContainer.Visibility = Visibility.Collapsed;
                FallbackMediaElement.Visibility = Visibility.Visible;
            }

            // Allow Drag-and-Drop over WinForms MpvHostPanel & restore WPF keyboard focus on click
            MpvHostPanel.AllowDrop = true;
            MpvHostPanel.DragEnter += (_, de) =>
            {
                de.Effect = (!_viewModel.IsRendering && HasValidVideoDrop(de.Data))
                    ? System.Windows.Forms.DragDropEffects.Copy
                    : System.Windows.Forms.DragDropEffects.None;
            };
            MpvHostPanel.DragDrop += async (_, de) =>
            {
                if (_viewModel.IsRendering) return;
                var file = ExtractDroppedVideoFile(de.Data);
                if (!string.IsNullOrEmpty(file))
                {
                    await LoadVideoFileAsync(file);
                }
            };
            MpvHostPanel.MouseDown += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    Activate();
                    Focus();
                });
            };

            // 2. Detect FFmpeg / ffprobe / blur-cli / VapourSynth in background
            await _viewModel.InitializeEnvironmentAsync();

            // 3. Load CLI video argument (ffprobe metadata + player open) asynchronously
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && File.Exists(args[1]))
            {
                await LoadVideoFileAsync(args[1]);
            }
        });
    }

    private void OnPlayerPositionChanged(TimeSpan pos)
    {
        if (_isDraggingScrubber) return;

        void Update()
        {
            _viewModel.CurrentTime = pos;
            UpdateTimelineVisuals();
            SyncPlayPauseButton();
        }

        if (Dispatcher.CheckAccess()) Update();
        else Dispatcher.BeginInvoke(Update);
    }

    private void OnPlayerMediaOpened(TimeSpan duration)
    {
        void Update()
        {
            // Refine duration if ffprobe failed (fallback 60s) or initial duration differed before any cuts
            if (_viewModel.HasVideoLoaded
                && _viewModel.TimelineManager.CutCount == 0
                && duration > TimeSpan.Zero
                && Math.Abs((duration - _viewModel.TimelineManager.TotalOriginalDuration).TotalSeconds) > 0.5)
            {
                _viewModel.OnVideoLoaded(_viewModel.LoadedVideoPath, duration);
                UpdateTimelineVisuals();
            }
        }

        if (Dispatcher.CheckAccess()) Update();
        else Dispatcher.BeginInvoke(Update);
    }

    private static readonly string[] SupportedVideoExtensions =
    {
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".flv", ".ts", ".m4v"
    };

    private static bool IsSupportedVideoFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        var ext = Path.GetExtension(path);
        return Array.Exists(SupportedVideoExtensions, e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasValidVideoDrop(System.Windows.IDataObject? data)
    {
        if (data == null || !data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return false;
        var files = data.GetData(System.Windows.DataFormats.FileDrop) as string[];
        return files != null && files.Length > 0 && IsSupportedVideoFile(files[0]);
    }

    private static bool HasValidVideoDrop(System.Windows.Forms.IDataObject? data)
    {
        if (data == null || !data.GetDataPresent(System.Windows.Forms.DataFormats.FileDrop)) return false;
        var files = data.GetData(System.Windows.Forms.DataFormats.FileDrop) as string[];
        return files != null && files.Length > 0 && IsSupportedVideoFile(files[0]);
    }

    private static string? ExtractDroppedVideoFile(System.Windows.Forms.IDataObject? data)
    {
        if (data == null || !data.GetDataPresent(System.Windows.Forms.DataFormats.FileDrop)) return null;
        var files = data.GetData(System.Windows.Forms.DataFormats.FileDrop) as string[];
        return (files != null && files.Length > 0 && IsSupportedVideoFile(files[0])) ? files[0] : null;
    }

    private async System.Threading.Tasks.Task LoadVideoFileAsync(string path)
    {
        if (_viewModel.IsRendering || !File.Exists(path)) return;

        // 1. Probe video metadata off the UI thread using cached environment
        var env = _viewModel.CurrentEnv;
        var (duration, fps) = await System.Threading.Tasks.Task.Run(
            () => _viewModel.EnvDetector.ProbeVideoMetadata(env.FfprobePath, path));

        if (duration <= TimeSpan.Zero)
        {
            duration = TimeSpan.FromSeconds(60);
        }

        // 2. Unlock ViewModel immediately
        _viewModel.OnVideoLoaded(path, duration);

        // 3. Open in video player
        _playerService.Open(path, fps);
        SyncPlayPauseButton();

        UpdateTimelineVisuals();
    }

    private void OnToggleLanguageClicked(object sender, RoutedEventArgs e)
    {
        _viewModel.ToggleLanguage();
        SyncPlayPauseButton();
        UpdateTimelineVisuals();
    }

    private async void OnOpenVideoClicked(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsRendering) return;

        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = _viewModel.Loc.SelectVideoPrompt,
            Filter = _viewModel.Loc.IsPortuguese
                ? "Vídeos de Gameplay (*.mp4;*.mkv;*.mov;*.avi;*.webm)|*.mp4;*.mkv;*.mov;*.avi;*.webm|Todos os arquivos (*.*)|*.*"
                : "Gameplay Videos (*.mp4;*.mkv;*.mov;*.avi;*.webm)|*.mp4;*.mkv;*.mov;*.avi;*.webm|All files (*.*)|*.*"
        };

        if (ofd.ShowDialog() == true)
        {
            await LoadVideoFileAsync(ofd.FileName);
        }
    }

    private void OnWindowDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (!_viewModel.IsRendering && HasValidVideoDrop(e.Data))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void OnWindowDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (_viewModel.IsRendering) return;

        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            var files = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0 && IsSupportedVideoFile(files[0]))
            {
                await LoadVideoFileAsync(files[0]);
            }
        }
    }

    private DateTime _lastSeekTime = DateTime.MinValue;

    private static bool IsInputControlFocused(DependencyObject? source)
    {
        var current = source;
        while (current != null)
        {
            if (current is System.Windows.Controls.Primitives.TextBoxBase)
            {
                return true;
            }
            if (current is ComboBox cb && cb.IsDropDownOpen)
            {
                return true;
            }
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (IsInputControlFocused(e.OriginalSource as DependencyObject))
        {
            return;
        }
        // Ctrl + O: Open video (works even before a video is loaded)
        if (e.Key == Key.O && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (!_viewModel.IsRendering)
            {
                OnOpenVideoClicked(this, new RoutedEventArgs());
            }
            e.Handled = true;
            return;
        }

        if (!_viewModel.HasVideoLoaded) return;

        // Space: Play / Pause
        if (e.Key == Key.Space)
        {
            OnPlayPauseClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // Left / Right: Frame a Frame
        else if (e.Key == Key.Left)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                OnStepBack60SecClicked(this, new RoutedEventArgs());
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                OnStepBack1SecClicked(this, new RoutedEventArgs());
            }
            else
            {
                OnStepBackClicked(this, new RoutedEventArgs());
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Right)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                OnStepForward60SecClicked(this, new RoutedEventArgs());
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                OnStepForward1SecClicked(this, new RoutedEventArgs());
            }
            else
            {
                OnStepForwardClicked(this, new RoutedEventArgs());
            }
            e.Handled = true;
        }
        // Up / Down: Keyframes
        else if (e.Key == Key.Up)
        {
            OnNextKeyframeClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            OnPrevKeyframeClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // Home / End: Start / End of video
        else if (e.Key == Key.Home)
        {
            OnJumpToStartClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.End)
        {
            OnJumpToEndClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // PageDown / PageUp: -60s / +60s
        else if (e.Key == Key.PageDown)
        {
            OnStepBack60SecClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.PageUp)
        {
            OnStepForward60SecClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // Marker A: I, [, or A (when no modifier)
        else if ((e.Key == Key.I && Keyboard.Modifiers == ModifierKeys.None)
                 || e.Key == Key.OemOpenBrackets
                 || (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.None))
        {
            if (!_viewModel.CanEditTimeline) return;
            OnSetMarkerAClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // Marker B: O, ], or B (when no modifier)
        else if ((e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.None)
                 || e.Key == Key.OemCloseBrackets
                 || (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.None))
        {
            if (!_viewModel.CanEditTimeline) return;
            OnSetMarkerBClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // Reset selection: X
        else if (e.Key == Key.X && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!_viewModel.CanEditTimeline) return;
            OnClearSelectionClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // Delete: Remove Selection
        else if (e.Key == Key.Delete)
        {
            if (!_viewModel.CanEditTimeline) return;
            OnDeleteSelectionClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // Ctrl + Z: Undo
        else if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (!_viewModel.CanEditTimeline) return;
            OnUndoClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        // Ctrl + Enter: Render
        else if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (!_viewModel.CanEditTimeline) return;
            OnStartRenderClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void OnPlayPauseClicked(object sender, RoutedEventArgs e)
    {
        _playerService.PlayPause();
        SyncPlayPauseButton();
    }

    private void OnStepBackClicked(object sender, RoutedEventArgs e)
    {
        _playerService.StepFrame(-1);
    }

    private void OnStepForwardClicked(object sender, RoutedEventArgs e)
    {
        _playerService.StepFrame(1);
    }

    private void OnPrevKeyframeClicked(object sender, RoutedEventArgs e)
    {
        _playerService.StepKeyframe(-1);
    }

    private void OnNextKeyframeClicked(object sender, RoutedEventArgs e)
    {
        _playerService.StepKeyframe(1);
    }

    private void OnStepBack1SecClicked(object sender, RoutedEventArgs e)
    {
        _playerService.SeekRelative(-1.0);
    }

    private void OnStepForward1SecClicked(object sender, RoutedEventArgs e)
    {
        _playerService.SeekRelative(1.0);
    }

    private void OnStepBack60SecClicked(object sender, RoutedEventArgs e)
    {
        _playerService.SeekRelative(-60.0);
    }

    private void OnStepForward60SecClicked(object sender, RoutedEventArgs e)
    {
        _playerService.SeekRelative(60.0);
    }

    private void OnJumpToStartClicked(object sender, RoutedEventArgs e)
    {
        _playerService.Seek(TimeSpan.Zero, exact: true);
        _viewModel.CurrentTime = TimeSpan.Zero;
        UpdateTimelineVisuals();
    }

    private void OnJumpToEndClicked(object sender, RoutedEventArgs e)
    {
        var end = _viewModel.TimelineManager.RemainingDuration;
        _playerService.Seek(end, exact: true);
        _viewModel.CurrentTime = end;
        UpdateTimelineVisuals();
    }

    private void OnSetMarkerAClicked(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanEditTimeline) return;
        var pos = _playerService.IsPlaying ? _playerService.QueryExactPosition() : _viewModel.CurrentTime;
        _viewModel.CurrentTime = pos;
        _viewModel.SetMarkerA(pos);
        UpdateTimelineVisuals();
    }

    private void OnSetMarkerBClicked(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanEditTimeline) return;
        var pos = _playerService.IsPlaying ? _playerService.QueryExactPosition() : _viewModel.CurrentTime;
        _viewModel.CurrentTime = pos;
        _viewModel.SetMarkerB(pos);
        UpdateTimelineVisuals();
    }

    private void OnClearSelectionClicked(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanEditTimeline) return;
        _viewModel.ClearSelection();
        UpdateTimelineVisuals();
    }

    private void OnJumpToMarkerAClicked(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.HasActiveSelection) return;
        _playerService.Seek(_viewModel.TimelineManager.MarkerA, exact: true);
        _viewModel.CurrentTime = _viewModel.TimelineManager.MarkerA;
        UpdateTimelineVisuals();
    }

    private void OnJumpToMarkerBClicked(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.HasActiveSelection) return;
        _playerService.Seek(_viewModel.TimelineManager.MarkerB, exact: true);
        _viewModel.CurrentTime = _viewModel.TimelineManager.MarkerB;
        UpdateTimelineVisuals();
    }

    private void OnDeleteSelectionClicked(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanEditTimeline) return;
        bool deleted = _viewModel.DeleteSelection(out var cutPoint);
        if (deleted)
        {
            // ApplyEdl loads the new EDL with start=<cutPoint> atomically; no extra seek needed
            var edl = _viewModel.TimelineManager.BuildMpvEdlUri(_viewModel.LoadedVideoPath);
            _playerService.ApplyEdl(edl, cutPoint);
            SyncPlayPauseButton();
            UpdateTimelineVisuals();
        }
    }

    private void OnUndoClicked(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanEditTimeline) return;
        bool undone = _viewModel.Undo();
        if (undone)
        {
            var edl = _viewModel.TimelineManager.BuildMpvEdlUri(_viewModel.LoadedVideoPath);
            _playerService.ApplyEdl(edl, _viewModel.CurrentTime);
            SyncPlayPauseButton();
            UpdateTimelineVisuals();
        }
    }

    private void SyncPlayPauseButton()
    {
        var targetKind = _playerService.IsPlaying
            ? MahApps.Metro.IconPacks.PackIconLucideKind.Pause
            : MahApps.Metro.IconPacks.PackIconLucideKind.Play;
        var targetText = _playerService.IsPlaying ? _viewModel.Loc.Pause : _viewModel.Loc.Play;

        if (PlayPauseIcon.Kind != targetKind)
        {
            PlayPauseIcon.Kind = targetKind;
        }

        if (PlayPauseText.Text != targetText)
        {
            PlayPauseText.Text = targetText;
        }
    }

    private void OnTimelineTrackMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_viewModel.HasVideoLoaded) return;

        TimelineTrackBorder.CaptureMouse();
        _isDraggingScrubber = true;
        SeekFromMouse(e.GetPosition(TimelineCanvas).X, isFinal: false);
    }

    private void OnTimelineTrackMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        double x = e.GetPosition(TimelineCanvas).X;
        UpdateTimelineHover(x);

        if (_isDraggingScrubber)
        {
            SeekFromMouse(x, isFinal: false);
        }
    }

    private void OnTimelineTrackMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingScrubber)
        {
            _isDraggingScrubber = false;
            TimelineTrackBorder.ReleaseMouseCapture();
            SeekFromMouse(e.GetPosition(TimelineCanvas).X, isFinal: true);
        }
    }

    private void OnTimelineTrackMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HoverGuideLine.Visibility = Visibility.Collapsed;
        HoverTimeBadge.Visibility = Visibility.Collapsed;
    }

    private void OnTimelineTrackLostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isDraggingScrubber = false;
    }

    private void UpdateTimelineHover(double mouseX)
    {
        double width = TimelineCanvas.ActualWidth;
        var total = _viewModel.TimelineManager.RemainingDuration;
        if (!_viewModel.HasVideoLoaded || width <= 0 || total <= TimeSpan.Zero)
        {
            HoverGuideLine.Visibility = Visibility.Collapsed;
            HoverTimeBadge.Visibility = Visibility.Collapsed;
            return;
        }

        double clampedX = Math.Clamp(mouseX, 0, width);
        var hoverTime = TimeSpan.FromMilliseconds((clampedX / width) * total.TotalMilliseconds);

        HoverGuideLine.X1 = clampedX;
        HoverGuideLine.X2 = clampedX;
        HoverGuideLine.Visibility = Visibility.Visible;

        HoverTimeText.Text = $"{(int)hoverTime.TotalMinutes:00}:{hoverTime.Seconds:00}.{hoverTime.Milliseconds:000}";
        double badgeWidth = HoverTimeBadge.ActualWidth > 0 ? HoverTimeBadge.ActualWidth : 66;
        double badgeLeft = Math.Clamp(clampedX - (badgeWidth / 2.0), 2, Math.Max(2, width - badgeWidth - 2));
        Canvas.SetLeft(HoverTimeBadge, badgeLeft);
        HoverTimeBadge.Visibility = Visibility.Visible;
    }

    private void OnTimelineTrackSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateTimelineVisuals();
    }

    private void SeekFromMouse(double mouseX, bool isFinal)
    {
        double trackWidth = TimelineCanvas.ActualWidth;
        if (trackWidth <= 0) return;

        double percent = Math.Clamp(mouseX / trackWidth, 0.0, 1.0) * 100.0;
        _viewModel.SeekToPercent(percent);
        UpdateTimelineVisuals();

        if (isFinal)
        {
            _playerService.Seek(_viewModel.CurrentTime, exact: true);
        }
        else
        {
            var now = DateTime.UtcNow;
            if ((now - _lastSeekTime).TotalMilliseconds >= 35)
            {
                _lastSeekTime = now;
                _playerService.Seek(_viewModel.CurrentTime, exact: false);
            }
        }
    }

    private void UpdateTimelineVisuals()
    {
        double width = TimelineCanvas.ActualWidth;
        if (width <= 0) return;

        if (!_viewModel.HasVideoLoaded)
        {
            TrackProgressRect.Visibility = Visibility.Collapsed;
            SelectionHighlightBorder.Visibility = Visibility.Collapsed;
            PlayheadLine.Visibility = Visibility.Collapsed;
            PlayheadThumb.Visibility = Visibility.Collapsed;
            SeamMarkersCanvas.Children.Clear();
            return;
        }

        TrackProgressRect.Visibility = Visibility.Visible;
        SelectionHighlightBorder.Visibility = _viewModel.HasActiveSelection ? Visibility.Visible : Visibility.Collapsed;
        PlayheadLine.Visibility = Visibility.Visible;
        PlayheadThumb.Visibility = Visibility.Visible;

        // 1. Playhead position (2px vertical line traversing 36px + top marker)
        double playheadX = Math.Clamp(width * (_viewModel.PlayheadPercent / 100.0), 0, width);
        PlayheadLine.X1 = playheadX;
        PlayheadLine.X2 = playheadX;

        // Blue track progress
        TrackProgressRect.Width = Math.Max(0, playheadX);

        Canvas.SetLeft(PlayheadThumb, playheadX);

        // 2. Selection range highlight [A, B] (Translucent band with 3px side handles)
        double selLeft = width * (_viewModel.SelectionLeftPercent / 100.0);
        double selWidth = width * (_viewModel.SelectionWidthPercent / 100.0);

        Canvas.SetLeft(SelectionHighlightBorder, selLeft);
        SelectionHighlightBorder.Width = Math.Max(3, selWidth);

        // 3. Seam markers (amber ticks where previous cuts were joined)
        UpdateSeamMarkers(width);
    }

    private static readonly System.Windows.Media.Brush SeamBrush = CreateFrozenBrush(0xF5, 0x9E, 0x0B);

    private static System.Windows.Media.Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private int _lastSeamSignature = int.MinValue;

    private void UpdateSeamMarkers(double width)
    {
        var seams = _viewModel.TimelineManager.GetVirtualSeamPoints();
        var total = _viewModel.TimelineManager.RemainingDuration.TotalMilliseconds;

        // Only rebuild when seams or width change (UpdateTimelineVisuals runs ~30x/s)
        var signature = HashCode.Combine(seams.Count, (int)width, (long)total);
        foreach (var s in seams) signature = HashCode.Combine(signature, s.Ticks);
        if (signature == _lastSeamSignature) return;
        _lastSeamSignature = signature;

        SeamMarkersCanvas.Children.Clear();
        if (total <= 0) return;

        foreach (var seam in seams)
        {
            double x = Math.Clamp(width * (seam.TotalMilliseconds / total), 0, width);
            var hitArea = new Grid
            {
                Width = 8,
                Height = 36,
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                IsHitTestVisible = true,
                ToolTip = $"{_viewModel.Loc.SeamTooltipPrefix} {seam:mm\\:ss\\.fff}"
            };
            var tick = new System.Windows.Shapes.Rectangle
            {
                Width = 2,
                Height = 36,
                Fill = SeamBrush,
                Opacity = 0.85,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                IsHitTestVisible = false
            };
            hitArea.Children.Add(tick);

            var seamTarget = seam;
            hitArea.MouseLeftButtonDown += (_, args) =>
            {
                args.Handled = true;
                _viewModel.CurrentTime = seamTarget;
                _playerService.Seek(seamTarget, exact: true);
                UpdateTimelineVisuals();
            };

            Canvas.SetLeft(hitArea, x - 4);
            Canvas.SetTop(hitArea, 0);
            SeamMarkersCanvas.Children.Add(hitArea);
        }
    }

    private void OnEditPresetClicked(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedBlurPreset == null) return;

        var editor = new PresetEditorWindow(
            _viewModel.SelectedBlurPreset,
            _viewModel.GetPresetsFilePath(),
            canDelete: _viewModel.BlurPresets.Count > 1,
            onSave: (preset, isNew) => _viewModel.AddOrUpdateBlurPreset(preset, isNew),
            onDelete: (preset) => _viewModel.DeleteBlurPreset(preset)
        )
        {
            Owner = this
        };

        if (editor.ShowDialog() == true)
        {
            _viewModel.RefreshTimelineProperties();
        }
    }

    private void OnComboBoxPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ComboBox cb && cb.IsDropDownOpen)
        {
            if (cb.Template.FindName("DropDownScrollViewer", cb) is ScrollViewer sv)
            {
                if (e.Delta < 0)
                    sv.ScrollToVerticalOffset(sv.VerticalOffset + 38);
                else
                    sv.ScrollToVerticalOffset(sv.VerticalOffset - 38);
                e.Handled = true;
            }
        }
    }

    private async void OnStartRenderClicked(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanEditTimeline) return;
        _playerService.Pause();
        SyncPlayPauseButton();
        await _viewModel.StartRenderAsync();
    }

    private void OnCancelRenderClicked(object sender, RoutedEventArgs e)
    {
        _viewModel.CancelRender();
    }

    private void OnCopyErrorClicked(object sender, RoutedEventArgs e)
    {
        _viewModel.CopyErrorDetails();
        System.Windows.MessageBox.Show(this, _viewModel.Loc.CopiedToast, "VELOCE", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnViewErrorDetailsClicked(object sender, RoutedEventArgs e)
    {
        var win = new ErrorDetailsWindow(_viewModel.LastErrorDetails, _viewModel.LastLogPath)
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private async void OnBootstrapEngineClicked(object sender, RoutedEventArgs e)
    {
        await _viewModel.BootstrapEngineAsync();
    }

    private void OnOpenFolderClicked(object sender, RoutedEventArgs e)
    {
        _viewModel.OpenOutputFolder();
    }

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_viewModel.IsRendering)
        {
            var message = _viewModel.Loc.IsPortuguese
                ? "Uma renderização está em andamento.\n\nDeseja cancelar o processo e sair do VELOCE?"
                : "A render is currently in progress.\n\nDo you want to cancel the process and exit VELOCE?";
            var title = _viewModel.Loc.IsPortuguese
                ? "VELOCE - Confirmação de Saída"
                : "VELOCE - Exit Confirmation";
            var result = System.Windows.MessageBox.Show(
                message,
                title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.No)
            {
                e.Cancel = true;
                return;
            }

            _viewModel.CancelRender();
        }

        try
        {
            _playerService.Dispose();
        }
        catch
        {
            // Ignore disposal errors on shutdown
        }
    }
}
