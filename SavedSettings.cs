using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoMark;

public record SavedSettings(
    [property: JsonRequired] string Question,
    [property: JsonRequired] string Maximum,
    [property: JsonRequired] int Provider,
    [property: JsonRequired] string OllamaModel,
    [property: JsonRequired] string GeminiModel,
    [property: JsonRequired] string ProtectedApiKey,
    string CourseCode = "",
    string QuestionNumber = "");

public static class SettingsStore
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoMark", "settings.json");

    public static async Task<SavedSettings?> LoadAsync(string path)
    {
        string json;
        try
        {
            json = await File.ReadAllTextAsync(path);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        var settings = JsonSerializer.Deserialize<SavedSettings>(json);
        if (settings is null || settings.Question is null || settings.Maximum is null ||
            settings.OllamaModel is null || settings.GeminiModel is null || settings.ProtectedApiKey is null ||
            settings.CourseCode is null || settings.QuestionNumber is null ||
            settings.Provider is < 0 or > 1)
            throw new InvalidDataException("The saved settings are invalid.");
        return settings;
    }

    public static async Task SaveAsync(string path, SavedSettings settings)
    {
        string directory = Path.GetDirectoryName(path) ?? throw new ArgumentException("The settings path must have a directory.");
        Directory.CreateDirectory(directory);
        string temporaryPath = Path.Combine(directory, $".settings-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(settings));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
