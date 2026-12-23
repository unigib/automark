using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoMark;

public record QuestionOptions(
    [property: JsonRequired] string[] CourseCodes,
    [property: JsonRequired] string[] QuestionNumbers)
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoMark", "question-options.json");

    public static async Task<QuestionOptions> LoadAsync(string path)
    {
        return Parse(await File.ReadAllTextAsync(path));
    }

    public static async Task<QuestionOptions> LoadOrInitializeAsync(string path, string initialPath)
    {
        try { return await LoadAsync(path); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }

        string json = await File.ReadAllTextAsync(initialPath);
        var options = Parse(json);
        string directory = Path.GetDirectoryName(path) ?? throw new ArgumentException("The options path must have a directory.");
        Directory.CreateDirectory(directory);
        string temporaryPath = Path.Combine(directory, $".question-options-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporaryPath, json);
            try { File.Move(temporaryPath, path); }
            catch (IOException) when (File.Exists(path)) { return await LoadAsync(path); }
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
        return options;
    }

    private static QuestionOptions Parse(string json)
    {
        var options = JsonSerializer.Deserialize<QuestionOptions>(json);
        if (options is null || !Valid(options.CourseCodes) || !Valid(options.QuestionNumbers))
            throw new InvalidDataException("CourseCodes and QuestionNumbers must be arrays of distinct, non-empty strings without leading or trailing spaces.");
        return options;
    }

    private static bool Valid(string[]? values) =>
        values is not null &&
        values.All(value => !string.IsNullOrWhiteSpace(value) && value == value.Trim()) &&
        values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == values.Length;
}
