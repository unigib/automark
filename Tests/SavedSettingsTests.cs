using System.Text.Json;
using AutoMark;
using Xunit;

public class SavedSettingsTests
{
    [Fact]
    public async Task DatabaseLocationIsStoredSeparatelyAndCanBeChanged()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-settings-{Guid.NewGuid():N}");
        string path = Path.Combine(directory, "database-settings.json");
        try
        {
            Assert.Null(await DatabaseSettingsStore.LoadAsync(path));
            string first = Path.Combine(directory, "first.sqlite");
            string second = Path.Combine(directory, "second.sqlite");
            await DatabaseSettingsStore.SaveAsync(path, first);
            Assert.Equal(first, await DatabaseSettingsStore.LoadAsync(path));
            await DatabaseSettingsStore.SaveAsync(path, second);
            Assert.Equal(second, await DatabaseSettingsStore.LoadAsync(path));
            await Assert.ThrowsAsync<ArgumentException>(() => DatabaseSettingsStore.SaveAsync(path, "relative.sqlite"));
            Assert.Equal(second, await DatabaseSettingsStore.LoadAsync(path));
            await File.WriteAllTextAsync(path, """{"DatabasePath":null}""");
            await Assert.ThrowsAsync<InvalidDataException>(() => DatabaseSettingsStore.LoadAsync(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task SettingsRoundTripAndClearedKeyIsRemoved()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-test-{Guid.NewGuid():N}");
        string path = Path.Combine(directory, "settings.json");
        try
        {
            Assert.Null(await SettingsStore.LoadAsync(path));
            var settings = new SavedSettings("Question", "5", 1, "local-model", "gemini-model", "protected-key", "CS101", "1a");
            await SettingsStore.SaveAsync(path, settings);
            Assert.Equal(settings, await SettingsStore.LoadAsync(path));

            await SettingsStore.SaveAsync(path, settings with { ProtectedApiKey = "" });
            Assert.Equal("", (await SettingsStore.LoadAsync(path))!.ProtectedApiKey);
            Assert.DoesNotContain("protected-key", await File.ReadAllTextAsync(path));
        }
        finally
        {
            File.Delete(path);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task EarlierSettingsWithoutQuestionLabelsCanBeRestored()
    {
        string path = Path.Combine(Path.GetTempPath(), $"automark-test-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, """{"Question":"Q","Maximum":"1","Provider":0,"OllamaModel":"m","GeminiModel":"m","ProtectedApiKey":""}""");
            var settings = await SettingsStore.LoadAsync(path);
            Assert.NotNull(settings);
            Assert.Equal("", settings.CourseCode);
            Assert.Equal("", settings.QuestionNumber);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Question":"Q","Maximum":"1","Provider":2,"OllamaModel":"m","GeminiModel":"m","ProtectedApiKey":""}""")]
    public async Task InvalidSettingsAreReported(string json)
    {
        string path = Path.Combine(Path.GetTempPath(), $"automark-test-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, json);
            var error = await Record.ExceptionAsync(() => SettingsStore.LoadAsync(path));
            Assert.True(error is JsonException or InvalidDataException);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
