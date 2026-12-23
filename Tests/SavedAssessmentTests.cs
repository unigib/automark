using System.Text;
using AutoMark;
using Xunit;

public class SavedAssessmentTests
{
    private static Task<byte[]> FakeProtect(string text) =>
        Task.FromResult(Encoding.UTF8.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes(text))));

    private static Task<string> FakeUnprotect(byte[] bytes) =>
        Task.FromResult(Encoding.UTF8.GetString(Convert.FromBase64String(Encoding.UTF8.GetString(bytes))));

    [Fact]
    public async Task SavesMultipleCompleteAssessmentsAndReportsCorruptEntries()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-history-{Guid.NewGuid():N}");
        try
        {
            var empty = await AssessmentHistoryStore.LoadAsync(directory, FakeUnprotect);
            Assert.Empty(empty.Assessments);
            Assert.Empty(empty.Errors);

            var first = new SavedAssessment(DateTimeOffset.Parse("2026-01-01T10:00:00+00:00"), "CSS41502", "11",
                "Question", "10", "Student answer", 1, "local", "gemini", "AI result", "8", "Final feedback", "S123");
            var second = first with { SavedAt = first.SavedAt.AddMinutes(1), Answer = "Another answer", FinalMark = "9", StudentNumber = "S456" };
            await AssessmentHistoryStore.SaveAsync(directory, first, FakeProtect);
            await AssessmentHistoryStore.SaveAsync(directory, second, FakeProtect);
            var files = Directory.GetFiles(directory, "*.assessment");
            Assert.Equal(2, files.Length);
            Assert.DoesNotContain("Student answer", await File.ReadAllTextAsync(files[0]));
            Assert.All(files, file => Assert.DoesNotContain("S123", Path.GetFileName(file)));
            await File.WriteAllTextAsync(Path.Combine(directory, "corrupt.assessment"), "not base64");

            var history = await AssessmentHistoryStore.LoadAsync(directory, FakeUnprotect);
            Assert.Equal(new[] { second, first }, history.Assessments);
            Assert.Single(history.Errors);
            Assert.Contains("corrupt.assessment", history.Errors[0]);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
                Directory.Delete(directory);
            }
        }
    }

    [Fact]
    public async Task ProtectionFailureDoesNotCreateAnAssessment()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-history-{Guid.NewGuid():N}");
        var assessment = new SavedAssessment(DateTimeOffset.Now, "", "", "", "", "", 0, "", "", "", "", "", "S123");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AssessmentHistoryStore.SaveAsync(directory, assessment, _ => throw new InvalidOperationException("Protection failed.")));
        Assert.False(Directory.Exists(directory));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task StudentNumberIsRequiredForNewAssessments(string studentNumber)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-history-{Guid.NewGuid():N}");
        var assessment = new SavedAssessment(DateTimeOffset.Now, "", "", "", "", "", 0, "", "", "", "", "", studentNumber);
        await Assert.ThrowsAsync<ArgumentException>(() => AssessmentHistoryStore.SaveAsync(directory, assessment, FakeProtect));
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task EarlierAssessmentsWithoutStudentNumbersCanBeLoaded()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-history-{Guid.NewGuid():N}");
        string path = Path.Combine(directory, "legacy.assessment");
        try
        {
            Directory.CreateDirectory(directory);
            string json = """{"SavedAt":"2026-01-01T10:00:00+00:00","CourseCode":"CSS41502","QuestionNumber":"11","Question":"Q","Maximum":"10","Answer":"A","Provider":0,"OllamaModel":"local","GeminiModel":"gemini","Suggestion":"Result","FinalMark":"8","FinalFeedback":"Feedback"}""";
            await File.WriteAllBytesAsync(path, await FakeProtect(json));
            var history = await AssessmentHistoryStore.LoadAsync(directory, FakeUnprotect);
            Assert.Empty(history.Errors);
            Assert.Equal("", Assert.Single(history.Assessments).StudentNumber);
        }
        finally
        {
            File.Delete(path);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }
}
