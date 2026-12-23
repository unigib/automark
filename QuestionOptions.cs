using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoMark;

public record QuestionOptions(
    [property: JsonRequired] string[] CourseCodes,
    [property: JsonRequired] string[] QuestionNumbers)
{
    public static async Task<QuestionOptions> LoadAsync(string path)
    {
        var options = JsonSerializer.Deserialize<QuestionOptions>(await File.ReadAllTextAsync(path));
        if (options is null || !Valid(options.CourseCodes) || !Valid(options.QuestionNumbers))
            throw new InvalidDataException("CourseCodes and QuestionNumbers must be arrays of distinct, non-empty strings without leading or trailing spaces.");
        return options;
    }

    private static bool Valid(string[]? values) =>
        values is not null &&
        values.All(value => !string.IsNullOrWhiteSpace(value) && value == value.Trim()) &&
        values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == values.Length;
}
