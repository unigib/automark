using System.Text.Json;
using AutoMark;
using Xunit;

public class QuestionOptionsTests
{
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
