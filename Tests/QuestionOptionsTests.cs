using System.Text.Json;
using AutoMark;
using Xunit;

public class QuestionOptionsTests
{
    [Fact]
    public async Task InitialisesFromExistingOptionsAndKeepsLocalChanges()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-options-{Guid.NewGuid():N}");
        string source = Path.Combine(directory, "source.json");
        string local = Path.Combine(directory, "local", "question-options.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(source, """{"CourseCodes":["CUSTOM"],"QuestionNumbers":["7"]}""");
            var initial = await QuestionOptions.LoadOrInitializeAsync(local, source);
            Assert.Equal(new[] { "CUSTOM" }, initial.CourseCodes);
            Assert.Equal(new[] { "7" }, initial.QuestionNumbers);
            Assert.True(File.Exists(local));

            await File.WriteAllTextAsync(local, """{"CourseCodes":["LOCAL"],"QuestionNumbers":["8"]}""");
            File.Delete(source);
            var reopened = await QuestionOptions.LoadOrInitializeAsync(local, source);
            Assert.Equal(new[] { "LOCAL" }, reopened.CourseCodes);
            Assert.Equal(new[] { "8" }, reopened.QuestionNumbers);
        }
        finally
        {
            if (File.Exists(source)) File.Delete(source);
            if (File.Exists(local)) File.Delete(local);
            string localDirectory = Path.GetDirectoryName(local)!;
            if (Directory.Exists(localDirectory)) Directory.Delete(localDirectory);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task InvalidLocalOptionsAreReportedWithoutBeingReplaced()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-options-{Guid.NewGuid():N}");
        string source = Path.Combine(directory, "source.json");
        string local = Path.Combine(directory, "question-options.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(source, """{"CourseCodes":["VALID"],"QuestionNumbers":["1"]}""");
            await File.WriteAllTextAsync(local, """{"CourseCodes":[""],"QuestionNumbers":["1"]}""");
            await Assert.ThrowsAsync<InvalidDataException>(() => QuestionOptions.LoadOrInitializeAsync(local, source));
            Assert.Contains("\"\"", await File.ReadAllTextAsync(local));
        }
        finally
        {
            if (File.Exists(source)) File.Delete(source);
            if (File.Exists(local)) File.Delete(local);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task InvalidInitialOptionsAreNotCopied()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-options-{Guid.NewGuid():N}");
        string source = Path.Combine(directory, "source.json");
        string local = Path.Combine(directory, "local", "question-options.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(source, "{}");
            await Assert.ThrowsAsync<JsonException>(() => QuestionOptions.LoadOrInitializeAsync(local, source));
            Assert.False(File.Exists(local));
        }
        finally
        {
            if (File.Exists(source)) File.Delete(source);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task ConfiguredDefaultsContainRequestedChoices()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "question-options.json"));
        var options = await QuestionOptions.LoadAsync(path);
        Assert.Equal(new[] { "CSS41502", "CSS51505" }, options.CourseCodes);
        Assert.Equal(Enumerable.Range(11, 10).Select(n => n.ToString()), options.QuestionNumbers);
    }

    [Theory]
    [InlineData("""{"CourseCodes":["CSC1","CSC2"],"QuestionNumbers":["1a","22"]}""", true)]
    [InlineData("""{"CourseCodes":["CSC1","csc1"],"QuestionNumbers":["1"]}""", false)]
    [InlineData("""{"CourseCodes":[""],"QuestionNumbers":["1"]}""", false)]
    [InlineData("""{"CourseCodes":["CSC1"],"QuestionNumbers":[1]}""", false)]
    [InlineData("""{"CourseCodes":["CSC1"]}""", false)]
    public async Task LoadsCustomOptionsOrReportsInvalidConfiguration(string json, bool valid)
    {
        string path = Path.Combine(Path.GetTempPath(), $"automark-options-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, json);
            if (valid)
            {
                var options = await QuestionOptions.LoadAsync(path);
                Assert.Equal(new[] { "CSC1", "CSC2" }, options.CourseCodes);
                Assert.Equal(new[] { "1a", "22" }, options.QuestionNumbers);
            }
            else
            {
                var error = await Record.ExceptionAsync(() => QuestionOptions.LoadAsync(path));
                Assert.True(error is JsonException or InvalidDataException);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
