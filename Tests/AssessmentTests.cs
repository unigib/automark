using System.Net;
using System.Text;
using System.Text.Json;
using AutoMark;
using Xunit;

public class AssessmentTests
{
    private static readonly AssessmentInput Input = new("What is 2 + 2?", "4", 2);
    private const string ValidResult = """{"mark":2,"evidence":"The answer is 4, which is correct.","feedback":"Correct"}""";

    [Fact]
    public void HtmlConversionRemovesScriptsAndAttributesAndFlagsVisuals()
    {
        string text = Assessment.CleanText("<p data-student='Secret'>Hello <b>world</b></p><script>hidden</script><img src='private.png'>", out bool visuals);
        Assert.True(visuals);
        Assert.Contains("Hello world", text);
        Assert.DoesNotContain("hidden", text);
        Assert.DoesNotContain("Secret", text);
        Assert.DoesNotContain("private.png", text);
    }

    [Fact]
    public void PlainTextIsPreserved()
    {
        Assert.Equal("2 < 3\n4 > 3", Assessment.CleanText(" 2 < 3\n4 > 3 ", out bool visuals));
        Assert.False(visuals);
    }

    [Theory]
    [InlineData("llama3.2:cloud")]
    [InlineData("model-cloud")]
    [InlineData("../bad")]
    public void LocalModeRejectsCloudOrInvalidModels(string model) =>
        Assert.Throws<ArgumentException>(() => Assessment.ValidateModel(model, true));

    [Fact]
    public async Task OllamaRequestUsesLoopbackAndReturnsValidatedResult()
    {
        var handler = new FakeHandler(req =>
        {
            Assert.Equal("http://127.0.0.1:11434/api/chat", req.RequestUri!.ToString());
            string content = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            using var requestJson = JsonDocument.Parse(content);
            string prompt = requestJson.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
            Assert.Contains("What is 2 + 2?", prompt);
            Assert.Contains("STUDENT ANSWER:\n4", prompt);
            Assert.DoesNotContain("RUBRIC", prompt);
            Assert.False(requestJson.RootElement.GetProperty("stream").GetBoolean());
            return JsonResponse(JsonSerializer.Serialize(new { message = new { content = ValidResult } }));
        });
        var result = await Assessment.RunAsync(Input, "llama3.2", true, "", new HttpClient(handler));
        Assert.Equal(2, result.Mark);
        Assert.Contains("answer is 4", result.Evidence);
    }

    [Fact]
    public async Task GeminiRequestSendsKeyAsHeaderAndExtractsResult()
    {
        var handler = new FakeHandler(req =>
        {
            Assert.Equal("generativelanguage.googleapis.com", req.RequestUri!.Host);
            Assert.Equal("/v1beta/models/gemini-3.5-flash-lite:generateContent", req.RequestUri.AbsolutePath);
            Assert.Equal("test-key", Assert.Single(req.Headers.GetValues("x-goog-api-key")));
            Assert.DoesNotContain("test-key", req.RequestUri.ToString());
            using var requestJson = JsonDocument.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            var schema = requestJson.RootElement.GetProperty("generationConfig").GetProperty("responseSchema");
            Assert.False(schema.GetProperty("properties").GetProperty("feedback").TryGetProperty("minLength", out _));
            Assert.True(schema.GetProperty("properties").TryGetProperty("evidence", out _));
            Assert.False(schema.GetProperty("properties").TryGetProperty("criteria", out _));
            Assert.DoesNotContain("rubric", requestJson.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString()!, StringComparison.OrdinalIgnoreCase);
            return JsonResponse(JsonSerializer.Serialize(new { candidates = new[] { new { content = new { parts = new[] { new { text = ValidResult } } } } } }));
        });
        var result = await Assessment.RunAsync(Input, "gemini-3.5-flash-lite", false, "test-key", new HttpClient(handler));
        Assert.Equal(2, result.Mark);
    }

    [Theory]
    [InlineData("""{"mark":2,"feedback":"Correct"}""")]
    [InlineData("""{"mark":3,"evidence":"Correct","feedback":"Correct"}""")]
    [InlineData("""{"mark":2,"evidence":"","feedback":"Correct"}""")]
    public async Task InvalidResultsAreRejected(string result)
    {
        var handler = new FakeHandler(_ => JsonResponse(JsonSerializer.Serialize(new { message = new { content = result } })));
        var exception = await Record.ExceptionAsync(() => Assessment.RunAsync(Input, "llama3.2", true, "", new HttpClient(handler)));
        Assert.True(exception is JsonException or InvalidOperationException);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK) {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
