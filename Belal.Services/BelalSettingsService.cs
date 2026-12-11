using System.Text;
using System.Text.Json;
using Belal.Core;
using Belal.Models;

namespace Belal.Services;

/// <summary>
/// Loads and atomically persists BelalSettings as JSON under %AppData%\Belal\settings.json.
/// </summary>
public sealed class BelalSettingsService
{
    public const int MaxSettingsFileBytes = 64 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string SettingsFilePath { get; }
    public string SettingsDirectory { get; }

    public BelalSettingsService(string? customFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customFilePath))
        {
            SettingsFilePath = customFilePath;
            SettingsDirectory = Path.GetDirectoryName(customFilePath) ?? Environment.CurrentDirectory;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            SettingsDirectory = Path.Combine(appData, "Belal");
            SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");
        }
    }

    public BelalSettings Load()
    {
        try
        {
            var fileInfo = new FileInfo(SettingsFilePath);
            if (!fileInfo.Exists || fileInfo.Length > MaxSettingsFileBytes)
            {
                return Normalize(new BelalSettings());
            }

            string json;
            using (var fs = new FileStream(SettingsFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length > MaxSettingsFileBytes)
                {
                    return Normalize(new BelalSettings());
                }

                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                json = reader.ReadToEnd();
            }

            if (Encoding.UTF8.GetByteCount(json) > MaxSettingsFileBytes)
            {
                return Normalize(new BelalSettings());
            }

            BelalSettings? parsed = JsonSerializer.Deserialize<BelalSettings>(json, JsonOptions);
            BelalSettings result = Normalize(parsed ?? new BelalSettings());

            // Preserve explicit ReduceMotion=true from older settings files that lacked FollowSystemMotion.
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(nameof(BelalSettings.FollowSystemMotion), out _)
                && doc.RootElement.TryGetProperty(nameof(BelalSettings.ReduceMotion), out JsonElement rm)
                && rm.ValueKind == JsonValueKind.True)
            {
                result.FollowSystemMotion = false;
            }

            return result;
        }
        catch
        {
            return Normalize(new BelalSettings());
        }
    }

    public void Save(BelalSettings settings)
    {
        BelalSettings normalized = Normalize(settings);
        if (!string.IsNullOrEmpty(SettingsDirectory))
        {
            Directory.CreateDirectory(SettingsDirectory);
        }

        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        string tempPath = Path.Combine(SettingsDirectory, $"settings.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(json);
                writer.Flush();
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, SettingsFilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
            }

            throw;
        }
    }

    private static BelalSettings Normalize(BelalSettings settings)
    {
        settings.DefaultMode = CommandLineHelper.NormalizeMode(settings.DefaultMode);
        return settings;
    }
}
