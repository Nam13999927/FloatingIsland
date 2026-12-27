using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.SystemFlyouts;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed record CustomBatteryDriverEntry(string FilePath, CustomBatteryDriverDefinition Definition);

public sealed record CustomBatteryDriverImportResult(
    bool Ok,
    CustomBatteryDriverEntry? Entry,
    string? Error,
    bool OverwroteExisting);

public sealed class CustomBatteryDriverStore
{
    public string DriversDirectory { get; }

    public CustomBatteryDriverStore(string? directoryPath = null)
    {
        DriversDirectory = Path.GetFullPath(directoryPath ?? GetDefaultDirectory());
    }

    public static string GetDefaultDirectory() =>
        Path.Combine(SettingsStore.GetDefaultAppDataDir(), "battery-drivers");

    public IReadOnlyList<CustomBatteryDriverEntry> ListDrivers()
    {
        if (!Directory.Exists(DriversDirectory))
            return Array.Empty<CustomBatteryDriverEntry>();

        string[] files;
        try
        {
            files = Directory.GetFiles(DriversDirectory, "*.json")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Take(CustomBatteryDriverValidator.MaxDriverFiles)
                .ToArray();
        }
        catch
        {
            return Array.Empty<CustomBatteryDriverEntry>();
        }

        var result = new List<CustomBatteryDriverEntry>(files.Length);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || info.Length <= 0 || info.Length > CustomBatteryDriverValidator.MaxFileBytes)
                    continue;
                var json = File.ReadAllText(file, Encoding.UTF8);
                if (!CustomBatteryDriverValidator.TryValidateJson(json, out var def, out _) || def is null)
                    continue;
                if (!seenIds.Add(def.Id))
                    continue;
                result.Add(new CustomBatteryDriverEntry(Path.GetFullPath(file), def));
            }
            catch
            {
                // Skip unreadable/corrupt file silently.
            }
        }

        return result;
    }

    public CustomBatteryDriverImportResult ImportFromFile(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return new CustomBatteryDriverImportResult(false, null, "Không tìm thấy file nguồn.", false);

        var info = new FileInfo(sourcePath);
        if (info.Length <= 0 || info.Length > CustomBatteryDriverValidator.MaxFileBytes)
            return new CustomBatteryDriverImportResult(false, null, $"File rỗng hoặc vượt quá {CustomBatteryDriverValidator.MaxFileBytes / 1024} KB.", false);

        string json;
        try
        {
            json = File.ReadAllText(sourcePath, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            return new CustomBatteryDriverImportResult(false, null, $"Không đọc được file: {ex.Message}", false);
        }

        if (!CustomBatteryDriverValidator.TryValidateJson(json, out var def, out var err) || def is null)
            return new CustomBatteryDriverImportResult(false, null, err ?? "File driver không hợp lệ.", false);

        Directory.CreateDirectory(DriversDirectory);
        var targetPath = Path.GetFullPath(Path.Combine(DriversDirectory, $"{def.Id}.json"));
        bool overwrote = File.Exists(targetPath);

        if (!overwrote && ListDrivers().Count >= CustomBatteryDriverValidator.MaxDriverFiles)
            return new CustomBatteryDriverImportResult(false, null, $"Đã đạt giới hạn {CustomBatteryDriverValidator.MaxDriverFiles} driver tùy chỉnh.", false);

        WriteFileAtomic(targetPath, json);
        return new CustomBatteryDriverImportResult(true, new CustomBatteryDriverEntry(targetPath, def), null, overwrote);
    }

    public bool SetEnabled(string filePath, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        try
        {
            var json = File.ReadAllText(filePath, Encoding.UTF8);
            var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow });
            if (node is not JsonObject obj)
                return false;

            obj["enabled"] = enabled;
            var updated = obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            WriteFileAtomic(filePath, updated);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool Delete(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        try
        {
            File.Delete(filePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public string CreateSampleFile()
    {
        Directory.CreateDirectory(DriversDirectory);
        var path = Path.GetFullPath(Path.Combine(DriversDirectory, "sample-compx-mouse.json"));
        WriteFileAtomic(path, CustomBatteryDriverValidator.CreateSampleRecipeJson());
        return path;
    }

    private static void WriteFileAtomic(string targetPath, string content)
    {
        var tmpPath = targetPath + ".tmp";
        File.WriteAllText(tmpPath, content, new UTF8Encoding(false));
        File.Move(tmpPath, targetPath, overwrite: true);
    }
}
