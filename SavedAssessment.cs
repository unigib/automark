using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoMark;

public record SavedAssessment(
    [property: JsonRequired] DateTimeOffset SavedAt,
    [property: JsonRequired] string CourseCode,
    [property: JsonRequired] string QuestionNumber,
    [property: JsonRequired] string Question,
    [property: JsonRequired] string Maximum,
    [property: JsonRequired] string Answer,
    [property: JsonRequired] int Provider,
    [property: JsonRequired] string OllamaModel,
    [property: JsonRequired] string GeminiModel,
    [property: JsonRequired] string Suggestion,
    [property: JsonRequired] string FinalMark,
    [property: JsonRequired] string FinalFeedback,
    string StudentNumber = "");

public record AssessmentHistory(IReadOnlyList<SavedAssessment> Assessments, IReadOnlyList<string> Errors);

public static class AssessmentHistoryStore
{
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoMark", "assessments");

    public static async Task SaveAsync(string directory, SavedAssessment assessment, Func<string, Task<byte[]>> protect)
    {
        if (string.IsNullOrWhiteSpace(assessment.StudentNumber))
            throw new ArgumentException("Enter a student number before saving an assessment.");
        byte[] encrypted = await protect(JsonSerializer.Serialize(assessment));
        Directory.CreateDirectory(directory);
        string id = Guid.NewGuid().ToString("N");
        string temporaryPath = Path.Combine(directory, $".{id}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, encrypted);
            File.Move(temporaryPath, Path.Combine(directory, $"{id}.assessment"));
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public static async Task<AssessmentHistory> LoadAsync(string directory, Func<byte[], Task<string>> unprotect)
    {
        string[] paths;
        try { paths = Directory.GetFiles(directory, "*.assessment"); }
        catch (DirectoryNotFoundException) { return new AssessmentHistory([], []); }

        var assessments = new List<SavedAssessment>();
        var errors = new List<string>();
        foreach (string path in paths)
        {
            try
            {
                string json = await unprotect(await File.ReadAllBytesAsync(path));
                var assessment = ParseAssessment(json);
                assessments.Add(assessment);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or ArgumentException or COMException or CryptographicException)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        return new AssessmentHistory(assessments.OrderByDescending(a => a.SavedAt).ToArray(), errors);
    }

    internal static SavedAssessment ParseAssessment(string json)
    {
        var assessment = JsonSerializer.Deserialize<SavedAssessment>(json);
        if (assessment is null || assessment.CourseCode is null || assessment.QuestionNumber is null ||
            assessment.Question is null || assessment.Maximum is null || assessment.Answer is null ||
            assessment.OllamaModel is null || assessment.GeminiModel is null || assessment.Suggestion is null ||
            assessment.FinalMark is null || assessment.FinalFeedback is null || assessment.StudentNumber is null ||
            assessment.Provider is < 0 or > 1)
            throw new InvalidDataException("The saved assessment is invalid.");
        return assessment;
    }
}
