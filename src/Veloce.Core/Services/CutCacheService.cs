using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Veloce.Core.Models;

namespace Veloce.Core.Services;

public class CutCacheService
{
    private readonly string _cacheDirectory;
    private readonly long _maxCacheSizeBytes;
    private const long MaxCacheSizeBytes = 5L * 1024 * 1024 * 1024; // 5 GB
    private static readonly TimeSpan MaxCacheAge = TimeSpan.FromHours(24);

    public CutCacheService(string? customCacheDirectory = null)
        : this(customCacheDirectory, MaxCacheSizeBytes)
    {
    }

    public CutCacheService(string? customCacheDirectory, long maxCacheSizeBytes)
    {
        _cacheDirectory = !string.IsNullOrEmpty(customCacheDirectory)
            ? customCacheDirectory
            : Path.Combine(Path.GetTempPath(), "VELOCE", "cache", "cuts");
        _maxCacheSizeBytes = maxCacheSizeBytes > 0 ? maxCacheSizeBytes : MaxCacheSizeBytes;

        Directory.CreateDirectory(_cacheDirectory);
    }

    public string ComputeKey(
        string inputVideoPath,
        long fileLength,
        DateTime lastWriteTimeUtc,
        IReadOnlyList<TimeRange> segments,
        int audioStreamCount,
        bool mixAudioTracks,
        GpuVendor gpu)
    {
        var sb = new StringBuilder();
        sb.Append("v3|");
        sb.Append(inputVideoPath.Trim().ToLowerInvariant()).Append('|');
        sb.Append(fileLength).Append('|');
        sb.Append(lastWriteTimeUtc.Ticks).Append('|');
        sb.Append(audioStreamCount).Append('|');
        sb.Append(mixAudioTracks).Append('|');
        sb.Append(gpu).Append('|');

        foreach (var seg in segments)
        {
            sb.Append(seg.Start.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture))
              .Append('-')
              .Append(seg.End.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture))
              .Append(';');
        }

        using var sha = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var hash = sha.ComputeHash(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public bool TryGetCachedCut(string cacheKey, out string? cachedFilePath)
    {
        cachedFilePath = null;
        if (string.IsNullOrWhiteSpace(cacheKey)) return false;

        var targetFile = Path.Combine(_cacheDirectory, $"{cacheKey}.mp4");
        if (File.Exists(targetFile))
        {
            var info = new FileInfo(targetFile);
            if (info.Length > 0)
            {
                try { File.SetLastWriteTimeUtc(targetFile, DateTime.UtcNow); } catch { }
                cachedFilePath = targetFile;
                return true;
            }
        }

        return false;
    }

    public void SaveToCache(string cacheKey, string cutFilePath)
    {
        if (string.IsNullOrWhiteSpace(cacheKey) || !File.Exists(cutFilePath)) return;

        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            var targetFile = Path.Combine(_cacheDirectory, $"{cacheKey}.mp4");

            // Copy to cache atomically
            var tempTarget = targetFile + $".tmp_{Guid.NewGuid():N}";
            File.Copy(cutFilePath, tempTarget, overwrite: true);
            File.Move(tempTarget, targetFile, overwrite: true);

            // Clean up old entries in background
            PruneCache();
        }
        catch
        {
            // Cache save is best effort; don't break rendering on failure
        }
    }

    private void PruneCache()
    {
        try
        {
            if (!Directory.Exists(_cacheDirectory)) return;

            var dir = new DirectoryInfo(_cacheDirectory);
            var now = DateTime.UtcNow;

            // Clean up orphaned .tmp_* files older than 1 hour
            foreach (var tmp in dir.GetFiles("*.tmp_*"))
            {
                if (now - tmp.LastWriteTimeUtc > TimeSpan.FromHours(1))
                {
                    try { tmp.Delete(); } catch { }
                }
            }

            var files = dir.GetFiles("*.mp4");
            long totalBytes = 0;
            var remainingFiles = new List<FileInfo>();

            foreach (var file in files)
            {
                // Delete if older than 24 hours
                if (now - file.LastWriteTimeUtc > MaxCacheAge)
                {
                    try
                    {
                        file.Delete();
                        continue;
                    }
                    catch
                    {
                    }
                }

                totalBytes += file.Length;
                remainingFiles.Add(file);
            }

            // If still over max cache size, delete oldest files first
            if (totalBytes > _maxCacheSizeBytes)
            {
                remainingFiles.Sort((a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                foreach (var file in remainingFiles)
                {
                    if (totalBytes <= _maxCacheSizeBytes) break;
                    try
                    {
                        long len = file.Length;
                        file.Delete();
                        totalBytes -= len;
                    }
                    catch { }
                }
            }
        }
        catch
        {
            // Best effort
        }
    }
}
