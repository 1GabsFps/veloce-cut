using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Veloce.Core.Models;

namespace Veloce.Core.Services;

public class EnvironmentDetectorService
{
    public EnvironmentPaths Detect(string? customBlurCliPath = null, string? settingsFilePath = null)
    {
        var settings = SettingsManager.Load(settingsFilePath);
        string settingsBlurCli = !string.IsNullOrEmpty(customBlurCliPath) ? customBlurCliPath : settings.BlurCliPath;

        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var veloceDir = Path.Combine(localAppData, "VELOCE");
        var legacyDir = Path.Combine(localAppData, "QuickBlur");
        string localAppDir = Directory.Exists(veloceDir) || !Directory.Exists(legacyDir) ? veloceDir : legacyDir;

        string blurCli = FindBlurCliPath(baseDir, localAppDir, settingsBlurCli);
        string? blurDir = !string.IsNullOrEmpty(blurCli) ? Path.GetDirectoryName(blurCli) : null;

        string ffmpeg = FindFfmpegPath(baseDir, localAppDir, blurDir, settings.FfmpegPath);
        string ffprobe = FindFfprobePath(baseDir, localAppDir, blurDir, ffmpeg, settings.FfprobePath);

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string blurConfigDir = Path.Combine(appData, "blur");

        GpuVendor gpu;
        string? blurCfgContent = null;
        string blurCfgPath = Path.Combine(blurConfigDir, "blur.cfg");
        string dotBlurCfgPath = Path.Combine(blurConfigDir, ".blur-config.cfg");
        if (File.Exists(blurCfgPath))
        {
            blurCfgContent = File.ReadAllText(blurCfgPath);
        }
        else if (File.Exists(dotBlurCfgPath))
        {
            blurCfgContent = File.ReadAllText(dotBlurCfgPath);
        }

        if (!string.IsNullOrEmpty(blurCfgContent))
        {
            gpu = ParseGpuVendorFromBlurCfg(blurCfgContent);
        }
        else
        {
            gpu = DetectSystemGpuVendor();
        }

        return new EnvironmentPaths(
            blurCli,
            ffmpeg,
            ffprobe,
            Directory.Exists(blurConfigDir) ? blurConfigDir : null,
            gpu
        );
    }

    public string FindBlurCliPath(string? baseDir = null, string? localAppDir = null, string? customSettingsPath = null)
    {
        // 1. Local portable folder next to executable: ./engine/blur-cli.exe (or nested inside ./engine)
        if (!string.IsNullOrEmpty(baseDir))
        {
            var portable = Path.Combine(baseDir, "engine", "blur-cli.exe");
            if (File.Exists(portable)) return portable;

            var portableNested = FindInEngineRecursive(baseDir, "blur-cli.exe");
            if (!string.IsNullOrEmpty(portableNested)) return portableNested;
        }

        // 2. App data directory: %LOCALAPPDATA%\VELOCE\engine\blur-cli.exe (or nested inside engine)
        if (!string.IsNullOrEmpty(localAppDir))
        {
            var localApp = Path.Combine(localAppDir, "engine", "blur-cli.exe");
            if (File.Exists(localApp)) return localApp;

            var localNested = FindInEngineRecursive(localAppDir, "blur-cli.exe");
            if (!string.IsNullOrEmpty(localNested)) return localNested;
        }

        // 3. Saved configuration path in settings.json
        if (!string.IsNullOrEmpty(customSettingsPath) && File.Exists(customSettingsPath))
        {
            return customSettingsPath;
        }

        // 4. Default system candidates (Program Files, %LOCALAPPDATA%\blur, fixed drives)
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var systemCandidates = new List<string>
        {
            Path.Combine(programFiles, "blur", "blur-cli.exe"),
            Path.Combine(localAppData, "blur", "blur-cli.exe")
        };

        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.IsReady && drive.DriveType == DriveType.Fixed)
                {
                    systemCandidates.Add(Path.Combine(drive.RootDirectory.FullName, "blur", "blur-cli.exe"));
                }
            }
        }
        catch
        {
            // Ignore drive enumeration errors
        }

        foreach (var path in systemCandidates)
        {
            if (File.Exists(path)) return path;
        }

        // 5. PATH environment variable
        var inPath = FindExecutableInPath("blur-cli.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;

        return string.Empty;
    }

    public string FindFfmpegPath(string? baseDir = null, string? localAppDir = null, string? blurDir = null, string? customSettingsPath = null)
    {
        // 1. Portable: ./engine/lib/ffmpeg/ffmpeg.exe (or nested inside ./engine)
        if (!string.IsNullOrEmpty(baseDir))
        {
            var portable = Path.Combine(baseDir, "engine", "lib", "ffmpeg", "ffmpeg.exe");
            if (File.Exists(portable)) return portable;

            var portableNested = FindInEngineRecursive(baseDir, "ffmpeg.exe");
            if (!string.IsNullOrEmpty(portableNested)) return portableNested;
        }

        // 2. LocalAppData: %LOCALAPPDATA%\VELOCE\engine\lib\ffmpeg\ffmpeg.exe (or nested inside engine)
        if (!string.IsNullOrEmpty(localAppDir))
        {
            var localApp = Path.Combine(localAppDir, "engine", "lib", "ffmpeg", "ffmpeg.exe");
            if (File.Exists(localApp)) return localApp;

            var localNested = FindInEngineRecursive(localAppDir, "ffmpeg.exe");
            if (!string.IsNullOrEmpty(localNested)) return localNested;
        }

        // 3. Next to detected blur-cli.exe: {blurDir}\lib\ffmpeg\ffmpeg.exe
        if (!string.IsNullOrEmpty(blurDir))
        {
            var bundled = Path.Combine(blurDir, "lib", "ffmpeg", "ffmpeg.exe");
            if (File.Exists(bundled)) return bundled;
        }

        // 4. Settings
        if (!string.IsNullOrEmpty(customSettingsPath) && File.Exists(customSettingsPath))
        {
            return customSettingsPath;
        }

        // 5. PATH
        var inPath = FindExecutableInPath("ffmpeg.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;

        return "ffmpeg.exe";
    }

    public string FindFfprobePath(string? baseDir = null, string? localAppDir = null, string? blurDir = null, string? ffmpegPath = null, string? customSettingsPath = null)
    {
        // 1. Portable: ./engine/lib/ffmpeg/ffprobe.exe (or nested inside ./engine)
        if (!string.IsNullOrEmpty(baseDir))
        {
            var portable = Path.Combine(baseDir, "engine", "lib", "ffmpeg", "ffprobe.exe");
            if (File.Exists(portable)) return portable;

            var portableNested = FindInEngineRecursive(baseDir, "ffprobe.exe");
            if (!string.IsNullOrEmpty(portableNested)) return portableNested;
        }

        // 2. LocalAppData: %LOCALAPPDATA%\VELOCE\engine\lib\ffmpeg\ffprobe.exe (or nested inside engine)
        if (!string.IsNullOrEmpty(localAppDir))
        {
            var localApp = Path.Combine(localAppDir, "engine", "lib", "ffmpeg", "ffprobe.exe");
            if (File.Exists(localApp)) return localApp;

            var localNested = FindInEngineRecursive(localAppDir, "ffprobe.exe");
            if (!string.IsNullOrEmpty(localNested)) return localNested;
        }

        // 3. Next to blurDir: {blurDir}\lib\ffmpeg\ffprobe.exe
        if (!string.IsNullOrEmpty(blurDir))
        {
            var bundled = Path.Combine(blurDir, "lib", "ffmpeg", "ffprobe.exe");
            if (File.Exists(bundled)) return bundled;
        }

        // 4. Beside ffmpegPath
        if (!string.IsNullOrEmpty(ffmpegPath))
        {
            var ffmpegDir = Path.GetDirectoryName(ffmpegPath);
            if (!string.IsNullOrEmpty(ffmpegDir))
            {
                var probeBeside = Path.Combine(ffmpegDir, "ffprobe.exe");
                if (File.Exists(probeBeside)) return probeBeside;
            }
        }

        // 5. Settings
        if (!string.IsNullOrEmpty(customSettingsPath) && File.Exists(customSettingsPath))
        {
            return customSettingsPath;
        }

        // 6. PATH
        var inPath = FindExecutableInPath("ffprobe.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;

        return "ffprobe.exe";
    }

    public static (TimeSpan Duration, double Fps) ParseFfprobeOutput(string durationOutput, string fpsOutput)
    {
        double durationSec = 0;
        if (double.TryParse(durationOutput.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSec))
        {
            durationSec = parsedSec;
        }

        double fps = 60.0;
        var fpsTrimmed = fpsOutput.Trim();
        if (fpsTrimmed.Contains('/'))
        {
            var parts = fpsTrimmed.Split('/');
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var num) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var den) &&
                den > 0)
            {
                fps = num / den;
            }
        }
        else if (double.TryParse(fpsTrimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var directFps))
        {
            fps = directFps;
        }

        return (TimeSpan.FromSeconds(durationSec), fps > 0 ? fps : 60.0);
    }

    public (TimeSpan Duration, double Fps) ProbeVideoMetadata(string ffprobePath, string videoPath)
    {
        if (string.IsNullOrEmpty(ffprobePath) || !File.Exists(videoPath))
        {
            return (TimeSpan.Zero, 60.0);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffprobePath,
                Arguments = $"-v error -show_entries format=duration -select_streams v:0 -show_entries stream=avg_frame_rate,r_frame_rate -of default=noprint_wrappers=1 \"{videoPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return (TimeSpan.Zero, 60.0);

            var errTask = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(3000))
            {
                try { process.Kill(true); } catch { }
                return (TimeSpan.Zero, 60.0);
            }

            try { errTask.Wait(1000); } catch { }

            string durStr = "0";
            string avgFpsStr = "";
            string rFpsStr = "";
            foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (rawLine.StartsWith("duration=", StringComparison.OrdinalIgnoreCase))
                    durStr = rawLine.Substring("duration=".Length);
                else if (rawLine.StartsWith("avg_frame_rate=", StringComparison.OrdinalIgnoreCase))
                    avgFpsStr = rawLine.Substring("avg_frame_rate=".Length);
                else if (rawLine.StartsWith("r_frame_rate=", StringComparison.OrdinalIgnoreCase))
                    rFpsStr = rawLine.Substring("r_frame_rate=".Length);
            }

            var avgParsed = !string.IsNullOrEmpty(avgFpsStr) ? ParseFfprobeOutput(durStr, avgFpsStr) : (Duration: TimeSpan.Zero, Fps: 0d);
            if (avgParsed.Fps > 0 && avgParsed.Fps <= 1000 && !string.Equals(avgFpsStr, "0/0", StringComparison.Ordinal))
            {
                return avgParsed;
            }

            return ParseFfprobeOutput(durStr, string.IsNullOrEmpty(rFpsStr) ? "60/1" : rFpsStr);
        }
        catch
        {
            return (TimeSpan.Zero, 60.0);
        }
    }

    public GpuVendor ParseGpuVendorFromBlurCfg(string blurCfgContent)
    {
        var lines = blurCfgContent.Replace("\r\n", "\n").Split('\n');
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("gpu type", StringComparison.OrdinalIgnoreCase))
            {
                var parts = trimmed.Split(':');
                if (parts.Length > 1)
                {
                    var val = parts[1].Trim().ToLowerInvariant();
                    if (val.Contains("nvidia")) return GpuVendor.Nvidia;
                    if (val.Contains("amd")) return GpuVendor.Amd;
                    if (val.Contains("intel")) return GpuVendor.Intel;
                    if (val.Contains("cpu")) return GpuVendor.Cpu;
                }
            }
        }
        return DetectSystemGpuVendor();
    }

    private static GpuVendor DetectSystemGpuVendor()
    {
        if (File.Exists(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe")))
        {
            return GpuVendor.Nvidia;
        }
        return GpuVendor.Cpu;
    }

    private static string? FindInEngineRecursive(string rootDir, string exeName)
    {
        var engineDir = Path.Combine(rootDir, "engine");
        if (!Directory.Exists(engineDir)) return null;

        try
        {
            var matches = Directory.GetFiles(engineDir, exeName, SearchOption.AllDirectories);
            return matches.Length > 0 ? matches[0] : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? FindExecutableInPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return null;

        var dirs = pathEnv.Split(Path.PathSeparator);
        foreach (var dir in dirs)
        {
            try
            {
                var full = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(full)) return full;
            }
            catch
            {
                // Ignore invalid PATH entries
            }
        }
        return null;
    }
}
