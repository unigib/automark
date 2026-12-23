using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoMark;

public record DatabaseSettings([property: JsonRequired] string DatabasePath);

public static class DatabaseSettingsStore
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoMark", "database-settings.json");

    public static string ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path.Trim()))
            throw new ArgumentException("Enter a full database file path.");
        string fullPath = Path.GetFullPath(path.Trim());
        if (Path.EndsInDirectorySeparator(fullPath) || Directory.Exists(fullPath))
            throw new ArgumentException("Enter a database file path, not a folder.");
        return fullPath;
    }

    public static async Task<string?> LoadAsync(string path)
    {
        string json;
        try { json = await File.ReadAllTextAsync(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        var settings = JsonSerializer.Deserialize<DatabaseSettings>(json);
        if (settings?.DatabasePath is null) throw new InvalidDataException("The saved database location is invalid.");
        return ValidatePath(settings.DatabasePath);
    }

    public static async Task SaveAsync(string settingsPath, string databasePath)
    {
        string value = ValidatePath(databasePath);
        string directory = Path.GetDirectoryName(settingsPath) ?? throw new ArgumentException("The settings path must have a directory.");
        Directory.CreateDirectory(directory);
        string temporaryPath = Path.Combine(directory, $".database-settings-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(new DatabaseSettings(value)));
            File.Move(temporaryPath, settingsPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
