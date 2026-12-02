using System;
using System.IO;
using System.Text.Json;
using Veloce.Core.Models;

namespace Veloce.Core.Services;

public static class SettingsManager
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string GetDefaultSettingsFilePath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "VELOCE", "settings.json");
    }

    public static UserSettings Load(string? filePath = null)
    {
        var targetPath = filePath ?? GetDefaultSettingsFilePath();

        if (!File.Exists(targetPath) && filePath == null)
        {
            var legacyPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QuickBlur",
                "settings.json");
            if (File.Exists(legacyPath))
            {
                targetPath = legacyPath;
            }
        }

        if (!File.Exists(targetPath))
        {
            return new UserSettings();
        }

        try
        {
            var json = File.ReadAllText(targetPath);
            return JsonSerializer.Deserialize<UserSettings>(json, JsonOptions) ?? new UserSettings();
        }
        catch
        {
            return new UserSettings();
        }
    }

    public static void Save(string? filePath, UserSettings settings)
    {
        filePath ??= GetDefaultSettingsFilePath();

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var tempFile = filePath + $".tmp_{Guid.NewGuid():N}";
        File.WriteAllText(tempFile, json);
        File.Move(tempFile, filePath, overwrite: true);
    }
}
