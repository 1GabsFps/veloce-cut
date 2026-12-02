using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Veloce.Core.Exceptions;
using Veloce.Core.Models;

namespace Veloce.Core.Services;

public record RenderProgress(string StageName, double Percentage, string DetailMessage);

public record RenderRequest(
    string InputVideoPath,
    IReadOnlyList<TimeRange> Segments,
    BlurPreset BlurPreset,
    CompressionPreset CompressionPreset,
    bool MixAudioTracks
);

public class RenderPipelineService
{
    private readonly PresetManager _presetManager;
    private readonly FfmpegCommandBuilder _commandBuilder;
    private readonly CutCacheService _cutCacheService;

    private static readonly Regex FfmpegTimeRegex = new(@"time=(\d+):(\d{2}):(\d{2}\.\d+)", RegexOptions.Compiled);
    private static readonly Regex FfmpegSpeedRegex = new(@"speed=\s*([\d\.]+x)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex VsPercentRegex = new(@"\[(\d+(?:\.\d+)?)%\]", RegexOptions.Compiled);
    private static readonly Regex BlurCliPercentRegex = new(@"(\d+(?:\.\d+)?)%\s+complete(?:\s*\(([^)]+)\))?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public RenderPipelineService(
        PresetManager presetManager,
        FfmpegCommandBuilder commandBuilder,
        CutCacheService? cutCacheService = null)
    {
        _presetManager = presetManager;
        _commandBuilder = commandBuilder;
        _cutCacheService = cutCacheService ?? new CutCacheService();
    }

    public static double? TryParseProgressPercent(string logLine, TimeSpan totalDuration)
    {
        if (string.IsNullOrWhiteSpace(logLine)) return null;

        // Try blur-cli percentage: "45.1% complete (55/122, 5.52 fps)"
        var blurMatch = BlurCliPercentRegex.Match(logLine);
        if (blurMatch.Success && double.TryParse(blurMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var blurVal))
        {
            return Math.Clamp(blurVal, 0, 100);
        }

        // Try VapourSynth percentage: [50%] or [50.5%]
        var vsMatch = VsPercentRegex.Match(logLine);
        if (vsMatch.Success && double.TryParse(vsMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var vsVal))
        {
            return Math.Clamp(vsVal, 0, 100);
        }

        // Try FFmpeg time: time=00:00:05.00
        var ffMatch = FfmpegTimeRegex.Match(logLine);
        if (ffMatch.Success && totalDuration > TimeSpan.Zero)
        {
            int hours = int.Parse(ffMatch.Groups[1].Value, CultureInfo.InvariantCulture);
            int minutes = int.Parse(ffMatch.Groups[2].Value, CultureInfo.InvariantCulture);
            double seconds = double.Parse(ffMatch.Groups[3].Value, CultureInfo.InvariantCulture);

            var currentTime = TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds);
            var pct = (currentTime.TotalSeconds / totalDuration.TotalSeconds) * 100.0;
            return Math.Clamp(pct, 0, 100);
        }

        return null;
    }

    internal static string FormatProgressDetail(string logLine)
    {
        if (string.IsNullOrWhiteSpace(logLine)) return string.Empty;

        var blurMatch = BlurCliPercentRegex.Match(logLine);
        if (blurMatch.Success && blurMatch.Groups[2].Success)
        {
            var inner = blurMatch.Groups[2].Value.Trim();
            return $"{inner.Replace(", ", " · ")}";
        }

        var ffTime = FfmpegTimeRegex.Match(logLine);
        if (ffTime.Success)
        {
            var timeText = $"{ffTime.Groups[1].Value}:{ffTime.Groups[2].Value}:{ffTime.Groups[3].Value}";
            var speedMatch = FfmpegSpeedRegex.Match(logLine);
            return speedMatch.Success
                ? $"{timeText} · {speedMatch.Groups[1].Value}"
                : timeText;
        }

        return logLine.Trim();
    }

    private static double SnapCfrFps(double rawFps)
    {
        if (rawFps <= 0 || double.IsNaN(rawFps) || double.IsInfinity(rawFps)) return 60.0;
        double[] common = { 24, 25, 30, 50, 60, 100, 120, 144, 165, 240 };
        foreach (var c in common)
        {
            if (Math.Abs(rawFps - c) <= 1.5) return c;
        }
        return Math.Round(rawFps, 2);
    }

    public async Task<int> ProbeAudioStreamCountAsync(string ffprobePath, string videoPath, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ffprobePath) || !File.Exists(ffprobePath))
        {
            return 1; // Default assumption
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffprobePath,
                Arguments = $"-v error -select_streams a -show_entries stream=index -of csv=p=0 \"{videoPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return 1;

            var errTask = process.StandardError.ReadToEndAsync(ct);
            var output = await process.StandardOutput.ReadToEndAsync(ct);
            await errTask;
            await process.WaitForExitAsync(ct);

            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return lines.Length;
        }
        catch
        {
            return 1;
        }
    }

    public async Task<(long? NbFrames, double? DurationSeconds)> ProbeVideoIntegrityAsync(
        string ffprobePath,
        string videoPath,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ffprobePath) || !File.Exists(ffprobePath) || !File.Exists(videoPath))
        {
            return (null, null);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffprobePath,
                Arguments = $"-v error -select_streams v:0 -show_entries stream=nb_frames,duration -of default=noprint_wrappers=1 \"{videoPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return (null, null);

            var errTask = process.StandardError.ReadToEndAsync(ct);
            var output = await process.StandardOutput.ReadToEndAsync(ct);
            await errTask;
            await process.WaitForExitAsync(ct);

            long? nbFrames = null;
            double? durationSec = null;
            foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (rawLine.StartsWith("nb_frames=", StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(rawLine.Substring("nb_frames=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var frames))
                {
                    nbFrames = frames;
                }
                else if (rawLine.StartsWith("duration=", StringComparison.OrdinalIgnoreCase) &&
                         double.TryParse(rawLine.Substring("duration=".Length), NumberStyles.Float, CultureInfo.InvariantCulture, out var dur))
                {
                    durationSec = dur;
                }
            }

            return (nbFrames, durationSec);
        }
        catch
        {
            return (null, null);
        }
    }

    public async Task<string> ExecuteAsync(
        RenderRequest request,
        EnvironmentPaths env,
        IProgress<RenderProgress>? progress,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.InputVideoPath) || !File.Exists(request.InputVideoPath))
        {
            throw new FileNotFoundException(
                $"Vídeo de entrada não encontrado em: {request.InputVideoPath}",
                request.InputVideoPath);
        }

        var segments = (request.Segments ?? Array.Empty<TimeRange>()).ToList();
        if (segments.Count == 0)
        {
            throw new ArgumentException("A lista de segmentos não pode estar vazia.", nameof(request));
        }

        var totalCutDuration = TimeSpan.FromTicks(segments.Sum(s => s.Duration.Ticks));
        if (totalCutDuration <= TimeSpan.Zero)
        {
            totalCutDuration = TimeSpan.FromSeconds(30);
        }

        bool applyBlur = request.BlurPreset.Enabled && request.BlurPreset.BlurAmount > 0;
        bool compressionEnabled = request.CompressionPreset.Enabled &&
            (request.CompressionPreset.TargetHeight > 0 || request.CompressionPreset.TargetFps > 0 || request.CompressionPreset.Cq > 0);

        var workDir = Path.Combine(Path.GetTempPath(), "VELOCE", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);

        try
        {
            var loc = LocalizationService.Instance;

            // Probe audio streams & source FPS for CFR normalization
            progress?.Report(new RenderProgress(loc.ProbingAudio, 2, loc.IsPortuguese ? "Inspecionando faixas de áudio e FPS" : "Inspecting audio streams and FPS"));
            int audioCount = await ProbeAudioStreamCountAsync(env.FfprobePath, request.InputVideoPath, ct);
            var (_, rawFps) = await Task.Run(() => new EnvironmentDetectorService().ProbeVideoMetadata(env.FfprobePath, request.InputVideoPath), ct);
            double cfrFps = SnapCfrFps(rawFps);

            var finalOutput = _commandBuilder.ResolveNonCollidingOutputPath(
                request.InputVideoPath,
                applyBlur ? "_blur" : "_cut");

            // Fast single-pass path when Blur is OFF and Compression is ON
            if (!applyBlur && compressionEnabled)
            {
                progress?.Report(new RenderProgress(
                    loc.TrimmingSegments,
                    5,
                    loc.IsPortuguese ? "Cortando e comprimindo em passada única..." : "Trimming and compressing in a single pass..."));

                var singlePassArgs = _commandBuilder.BuildTrimAndConcatArgs(
                    request.InputVideoPath,
                    segments,
                    audioCount,
                    request.MixAudioTracks,
                    env.Gpu,
                    finalOutput,
                    cfrFps,
                    request.CompressionPreset
                );

                double lastSinglePct = 5.0;
                var singleLock = new object();
                void ReportSinglePass(string line)
                {
                    var pct = TryParseProgressPercent(line, totalCutDuration);
                    double mappedPct;
                    lock (singleLock)
                    {
                        if (pct.HasValue)
                        {
                            lastSinglePct = 5.0 + (pct.Value * 0.93);
                        }
                        mappedPct = lastSinglePct;
                    }
                    progress?.Report(new RenderProgress(loc.TrimmingSegments, mappedPct, FormatProgressDetail(line)));
                }

                try
                {
                    await RunProcessAsync(env.FfmpegPath, singlePassArgs, workDir, ReportSinglePass, ct);
                }
                catch (ProcessExecutionException) when (env.Gpu != GpuVendor.Cpu && !ct.IsCancellationRequested)
                {
                    lock (singleLock)
                    {
                        lastSinglePct = 5.0;
                    }
                    progress?.Report(new RenderProgress(
                        loc.TrimmingSegments,
                        5,
                        loc.IsPortuguese ? "GPU falhou, tentando novamente via CPU..." : "GPU encoding failed, retrying with CPU..."));

                    var cpuSingleArgs = _commandBuilder.BuildTrimAndConcatArgs(
                        request.InputVideoPath,
                        segments,
                        audioCount,
                        request.MixAudioTracks,
                        GpuVendor.Cpu,
                        finalOutput,
                        cfrFps,
                        request.CompressionPreset
                    );

                    await RunProcessAsync(env.FfmpegPath, cpuSingleArgs, workDir, ReportSinglePass, ct);
                }

                progress?.Report(new RenderProgress(loc.IsPortuguese ? "Concluído!" : "Completed!", 100, Path.GetFileName(finalOutput)));
                return finalOutput;
            }

            // Step 1: Trim and concat via FFmpeg (with Cut Cache & CFR normalization)
            var cutTempFile = Path.Combine(workDir, "cut_temp.mp4");
            string activeCutFile;

            var fileInfo = new FileInfo(request.InputVideoPath);
            var cacheKey = _cutCacheService.ComputeKey(
                request.InputVideoPath,
                fileInfo.Exists ? fileInfo.Length : 0,
                fileInfo.Exists ? fileInfo.LastWriteTimeUtc : DateTime.UnixEpoch,
                segments,
                audioCount,
                request.MixAudioTracks,
                env.Gpu
            );

            double stage1Min = applyBlur ? 3.0 : 5.0;
            double stage1Max = applyBlur ? 14.0 : 95.0;

            if (_cutCacheService.TryGetCachedCut(cacheKey, out var cachedFile) && !string.IsNullOrEmpty(cachedFile))
            {
                progress?.Report(new RenderProgress(
                    loc.TrimmingSegments,
                    stage1Max,
                    loc.IsPortuguese ? "Reutilizando corte intermediário do cache..." : "Reusing cached cut from cache..."
                ));
                activeCutFile = cachedFile!;
            }
            else
            {
                progress?.Report(new RenderProgress(
                    loc.TrimmingSegments,
                    stage1Min,
                    loc.IsPortuguese ? "Extraindo trechos da timeline" : "Extracting timeline segments"));

                var trimArgs = _commandBuilder.BuildTrimAndConcatArgs(
                    request.InputVideoPath,
                    segments,
                    audioCount,
                    request.MixAudioTracks,
                    env.Gpu,
                    cutTempFile,
                    cfrFps
                );

                double lastStage1Pct = stage1Min;
                var stage1Lock = new object();
                void ReportStage1(string line)
                {
                    var pct = TryParseProgressPercent(line, totalCutDuration);
                    double mappedPct;
                    lock (stage1Lock)
                    {
                        if (pct.HasValue)
                        {
                            lastStage1Pct = stage1Min + (pct.Value / 100.0) * (stage1Max - stage1Min);
                        }
                        mappedPct = lastStage1Pct;
                    }
                    progress?.Report(new RenderProgress(loc.TrimmingSegments, mappedPct, FormatProgressDetail(line)));
                }

                try
                {
                    await RunProcessAsync(env.FfmpegPath, trimArgs, workDir, ReportStage1, ct);
                }
                catch (ProcessExecutionException) when (env.Gpu != GpuVendor.Cpu && !ct.IsCancellationRequested)
                {
                    lock (stage1Lock)
                    {
                        lastStage1Pct = stage1Min;
                    }
                    progress?.Report(new RenderProgress(
                        loc.TrimmingSegments,
                        stage1Min,
                        loc.IsPortuguese ? "GPU falhou, tentando novamente via CPU..." : "GPU encoding failed, retrying with CPU..."
                    ));

                    var cpuTrimArgs = _commandBuilder.BuildTrimAndConcatArgs(
                        request.InputVideoPath,
                        segments,
                        audioCount,
                        request.MixAudioTracks,
                        GpuVendor.Cpu,
                        cutTempFile,
                        cfrFps
                    );

                    await RunProcessAsync(env.FfmpegPath, cpuTrimArgs, workDir, ReportStage1, ct);
                }

                ct.ThrowIfCancellationRequested();

                // Store in cache for subsequent renders with same cuts
                _cutCacheService.SaveToCache(cacheKey, cutTempFile);
                activeCutFile = cutTempFile;
            }

            ct.ThrowIfCancellationRequested();

            // Step 2: Tekno Blur CLI (or Skip if Blur is disabled)
            string activeBlurFile;

            if (applyBlur)
            {
                if (string.IsNullOrEmpty(env.BlurCliPath) || !File.Exists(env.BlurCliPath))
                {
                    throw new FileNotFoundException($"blur-cli.exe não foi encontrado em: {env.BlurCliPath}");
                }

                var effectiveBlurPreset = (compressionEnabled && request.CompressionPreset.TargetFps > 0 && request.BlurPreset.OutputFps > request.CompressionPreset.TargetFps)
                    ? new BlurPreset
                    {
                        Id = request.BlurPreset.Id,
                        Name = request.BlurPreset.Name,
                        Enabled = request.BlurPreset.Enabled,
                        BlurAmount = request.BlurPreset.BlurAmount,
                        OutputFps = request.CompressionPreset.TargetFps,
                        BlurWeighting = request.BlurPreset.BlurWeighting,
                        BlurGamma = request.BlurPreset.BlurGamma,
                        Interpolate = request.BlurPreset.Interpolate,
                        InterpolatedFps = request.BlurPreset.InterpolatedFps,
                        InterpolationMethod = request.BlurPreset.InterpolationMethod,
                        RifeModel = request.BlurPreset.RifeModel,
                        Quality = request.BlurPreset.Quality
                    }
                    : request.BlurPreset;

                var blurTempFile = Path.Combine(workDir, "blur_temp.mp4");
                var cfgTempFile = Path.Combine(workDir, "run.cfg");

                string? existingTemplate = null;
                if (!string.IsNullOrEmpty(env.BlurConfigDir))
                {
                    var userCfgPath = Path.Combine(env.BlurConfigDir, ".blur-config.cfg");
                    if (File.Exists(userCfgPath))
                    {
                        existingTemplate = await File.ReadAllTextAsync(userCfgPath, ct);
                    }
                }

                async Task RunBlurPassAsync(bool cpuFallback)
                {
                    var cfgContent = _presetManager.GenerateTeknoBlurCfg(effectiveBlurPreset, existingTemplate, env.Gpu, cpuFallback);
                    await File.WriteAllTextAsync(cfgTempFile, cfgContent, ct);

                    if (File.Exists(blurTempFile))
                    {
                        try { File.Delete(blurTempFile); } catch { }
                    }

                    progress?.Report(new RenderProgress(
                        loc.ApplyingBlur,
                        15,
                        cpuFallback
                            ? (loc.IsPortuguese ? "GPU/SVP falhou no blur-cli, tentando novamente em modo seguro (CPU)..." : "GPU/SVP failed in blur-cli, retrying in safe CPU mode...")
                            : (loc.IsPortuguese ? "Iniciando blur-cli..." : "Starting blur-cli...")));

                    var blurArgs = $"-i \"{activeCutFile}\" -o \"{blurTempFile}\" -c \"{cfgTempFile}\" -v";

                    double lastStage2Pct = 15.0;
                    var stage2Lock = new object();
                    await RunProcessAsync(env.BlurCliPath, blurArgs, workDir, line =>
                    {
                        var pct = TryParseProgressPercent(line, totalCutDuration);
                        double mappedPct;
                        lock (stage2Lock)
                        {
                            if (pct.HasValue)
                            {
                                lastStage2Pct = 15.0 + (pct.Value * 0.65);
                            }
                            mappedPct = lastStage2Pct;
                        }
                        progress?.Report(new RenderProgress(loc.ApplyingBlur, mappedPct, FormatProgressDetail(line)));
                    }, ct);

                    if (!File.Exists(blurTempFile) || new FileInfo(blurTempFile).Length == 0)
                    {
                        throw new ProcessExecutionException(
                            env.BlurCliPath,
                            -1,
                            blurArgs,
                            workDir,
                            new[] { "[VELOCE] O blur-cli terminou sem gerar o arquivo de saída." },
                            null);
                    }

                    var (blurFrames, blurDuration) = await ProbeVideoIntegrityAsync(env.FfprobePath, blurTempFile, ct);
                    bool invalidFrames = totalCutDuration.TotalSeconds >= 0.25 && blurFrames.HasValue && blurFrames.Value <= 1;
                    bool invalidDuration = totalCutDuration.TotalSeconds > 1.5 && blurDuration.HasValue && blurDuration.Value < totalCutDuration.TotalSeconds * 0.25;

                    if (invalidFrames || invalidDuration)
                    {
                        throw new ProcessExecutionException(
                            env.BlurCliPath,
                            -1,
                            blurArgs,
                            workDir,
                            new[]
                            {
                                $"[VELOCE] O blur-cli gerou um vídeo truncado/inválido ({blurFrames ?? 0} frame(s), {blurDuration ?? 0:F2}s vs esperado {totalCutDuration.TotalSeconds:F2}s).",
                                "Dica: tente outro preset de Motion Blur ou desative a aceleração GPU/SVP em %APPDATA%\\blur\\.blur-config.cfg."
                            },
                            null);
                    }
                }

                try
                {
                    await RunBlurPassAsync(cpuFallback: false);
                }
                catch (ProcessExecutionException) when (env.Gpu != GpuVendor.Cpu && !ct.IsCancellationRequested)
                {
                    await RunBlurPassAsync(cpuFallback: true);
                }

                activeBlurFile = blurTempFile;
            }
            else
            {
                progress?.Report(new RenderProgress(
                    loc.ApplyingBlur,
                    95,
                    loc.IsPortuguese ? "Blur desativado — mantendo vídeo cortado" : "Blur disabled — keeping cut video"
                ));
                activeBlurFile = activeCutFile;
            }

            ct.ThrowIfCancellationRequested();

            // Step 3: Compression / Finalization
            if (compressionEnabled)
            {
                progress?.Report(new RenderProgress(loc.CompressingFinal, 82, loc.IsPortuguese ? "Otimizando resolução e taxa de bits" : "Optimizing resolution and bitrate"));
                var compArgs = _commandBuilder.BuildCompressionArgs(activeBlurFile, request.CompressionPreset, env.Gpu, finalOutput);

                double lastStage3Pct = 82.0;
                var stage3Lock = new object();
                void ReportStage3(string line)
                {
                    var pct = TryParseProgressPercent(line, totalCutDuration);
                    double mappedPct;
                    lock (stage3Lock)
                    {
                        if (pct.HasValue)
                        {
                            lastStage3Pct = 82.0 + (pct.Value * 0.16);
                        }
                        mappedPct = lastStage3Pct;
                    }
                    progress?.Report(new RenderProgress(loc.CompressingFinal, mappedPct, FormatProgressDetail(line)));
                }

                try
                {
                    await RunProcessAsync(env.FfmpegPath, compArgs, workDir, ReportStage3, ct);
                }
                catch (ProcessExecutionException) when (env.Gpu != GpuVendor.Cpu && !ct.IsCancellationRequested)
                {
                    lock (stage3Lock)
                    {
                        lastStage3Pct = 82.0;
                    }
                    progress?.Report(new RenderProgress(
                        loc.CompressingFinal,
                        82,
                        loc.IsPortuguese ? "GPU falhou na compressão, tentando novamente via CPU..." : "GPU compression failed, retrying with CPU..."
                    ));

                    var cpuCompArgs = _commandBuilder.BuildCompressionArgs(activeBlurFile, request.CompressionPreset, GpuVendor.Cpu, finalOutput);
                    await RunProcessAsync(env.FfmpegPath, cpuCompArgs, workDir, ReportStage3, ct);
                }
            }
            else
            {
                progress?.Report(new RenderProgress(loc.Finalizing, 95, loc.IsPortuguese ? "Salvando arquivo final" : "Saving final file"));
                var fullWorkDir = Path.GetFullPath(workDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                  + Path.DirectorySeparatorChar;
                var fullActiveBlurFile = Path.GetFullPath(activeBlurFile);

                if (fullActiveBlurFile.StartsWith(fullWorkDir, StringComparison.OrdinalIgnoreCase))
                {
                    File.Move(activeBlurFile, finalOutput, overwrite: true);
                }
                else
                {
                    File.Copy(activeBlurFile, finalOutput, overwrite: true);
                }
            }

            progress?.Report(new RenderProgress(loc.IsPortuguese ? "Concluído!" : "Completed!", 100, Path.GetFileName(finalOutput)));
            return finalOutput;
        }
        finally
        {
            // Clean up temporary workspace directory
            try
            {
                if (Directory.Exists(workDir))
                {
                    Directory.Delete(workDir, recursive: true);
                }
            }
            catch
            {
                try
                {
                    await Task.Delay(150);
                    if (Directory.Exists(workDir))
                    {
                        Directory.Delete(workDir, recursive: true);
                    }
                }
                catch
                {
                    // Best effort cleanup
                }
            }
        }
    }

    private static async Task RunProcessAsync(
        string executable,
        string arguments,
        string workingDirectory,
        Action<string>? onOutputLine,
        CancellationToken ct)
    {
        var recentOutput = new ConcurrentQueue<string>();
        const int MaxRecentLines = 60;

        void EnqueueLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            recentOutput.Enqueue(line);
            while (recentOutput.Count > MaxRecentLines)
            {
                recentOutput.TryDequeue(out _);
            }
            onOutputLine?.Invoke(line);
        }

        var psi = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };

        var stdoutDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null)
                stdoutDone.TrySetResult(true);
            else
                EnqueueLine(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null)
                stderrDone.TrySetResult(true);
            else
                EnqueueLine(e.Data);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var reg = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore kill errors
            }
        });

        await process.WaitForExitAsync(ct);

        try
        {
            await Task.WhenAll(stdoutDone.Task, stderrDone.Task).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Best effort wait for remaining buffered output
        }

        if (process.ExitCode != 0 && !ct.IsCancellationRequested)
        {
            var outputLines = recentOutput.ToArray();
            string? logPath = null;

            try
            {
                var logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "VELOCE",
                    "logs"
                );
                Directory.CreateDirectory(logDir);
                logPath = Path.Combine(logDir, "last_render_error.log");

                var logContent = new StringBuilder();
                logContent.AppendLine("=== VELOCE RENDER PROCESS ERROR LOG ===");
                logContent.AppendLine($"Data/Hora: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                logContent.AppendLine($"Executável: {executable}");
                logContent.AppendLine($"Argumentos: {arguments}");
                logContent.AppendLine($"Diretório de Trabalho: {workingDirectory}");
                logContent.AppendLine($"Código de Saída: {process.ExitCode}");
                logContent.AppendLine("=== SAÍDA DO PROCESSO ===");
                foreach (var l in outputLines)
                {
                    logContent.AppendLine(l);
                }
                logContent.AppendLine("=== FIM DO LOG ===");

                File.WriteAllText(logPath, logContent.ToString());
            }
            catch
            {
                // Best effort log writing
            }

            throw new ProcessExecutionException(
                executable,
                process.ExitCode,
                arguments,
                workingDirectory,
                outputLines,
                logPath
            );
        }
    }
}
