using System.Text;
using AutoMark;
using Microsoft.Data.Sqlite;
using Xunit;

public class ExamStoreTests
{
    private static Task<byte[]> Protect(string text) =>
        Task.FromResult(Encoding.UTF8.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes(text))));

    private static Task<string> Unprotect(byte[] bytes) =>
        Task.FromResult(Encoding.UTF8.GetString(Convert.FromBase64String(Encoding.UTF8.GetString(bytes))));

    private static SavedAssessment Response(string student, string question, string mark = "7") =>
        new(DateTimeOffset.Parse("2026-01-01T10:00:00+00:00"), "CSS41502", question, $"Question {question} text",
            "10", $"Answer from {student}", 1, "local", "gemini", "AI result", mark, $"Feedback for {student}", student);

    [Fact]
    public async Task CourseExamNameIsGeneratedAndExistingExamsRemainReadable()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        try
        {
            string path = Path.Combine(directory, "exams.sqlite");
            var store = new ExamStore(path, Protect, Unprotect);
            var legacy = await store.CreateExamAsync("A4", 2025, "Earlier exam");
            using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE exams SET payload = $payload WHERE id = $id";
                command.Parameters.AddWithValue("$id", legacy.Id);
                command.Parameters.Add("$payload", SqliteType.Blob).Value = await Protect(
                    $"{{\"Id\":\"{legacy.Id}\",\"Type\":\"A4\",\"Year\":2025,\"Name\":\"Earlier exam\"}}");
                command.ExecuteNonQuery();
            }
            var exam = await store.CreateCourseExamAsync(" CSS41502 ", "a3", 2026);
            Assert.Equal("CSS41502 - A3 - 2026", exam.Name);
            Assert.Equal("CSS41502", exam.CourseCode);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.CreateCourseExamAsync("css41502", "A3", 2026));
            await Assert.ThrowsAsync<ArgumentException>(() => store.CreateCourseExamAsync("", "A3", 2026));
            await Assert.ThrowsAsync<ArgumentException>(() => store.CreateCourseExamAsync("CSS41502", "A6", 2026));
            await store.CreateCourseExamAsync("CSS51505", "A3", 2026);
            foreach (string type in new[] { "A1", "A2", "A4", "A5" })
                Assert.Equal($"CSS41502 - {type} - 2026", (await store.CreateCourseExamAsync("CSS41502", type, 2026)).Name);
            var reopened = await new ExamStore(path, Protect, Unprotect).ListExamsAsync();
            Assert.Equal("", Assert.Single(reopened, e => e.Id == legacy.Id).CourseCode);
            Assert.Equal(exam, Assert.Single(reopened, e => e.Id == exam.Id));
            Assert.Equal(7, reopened.Count);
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
    public async Task ExamResponsesAreScopedUpdatedAndStoredAsProtectedPayloads()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        string path = Path.Combine(directory, "exams.sqlite");
        try
        {
            var store = new ExamStore(path, Protect, Unprotect);
            Assert.Empty(await store.ListExamsAsync());
            var first = await store.CreateExamAsync("A3", 2026, "Computing exam");
            var other = await store.CreateExamAsync("A4", 2026, "Computing exam");
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.CreateExamAsync(" a3 ", 2026, "COMPUTING EXAM"));
            await store.SaveResponseAsync(first.Id, Response("S123", "11"));
            await store.SaveResponseAsync(first.Id, Response("S456", "11"));
            await store.SaveResponseAsync(first.Id, Response("S123", "12"));
            await store.SaveResponseAsync(other.Id, Response("S123", "11", "5"));
            await store.SaveResponseAsync(first.Id, Response("s123", "11", "9"));

            var reopened = new ExamStore(path, Protect, Unprotect);
            Assert.Equal(2, (await reopened.ListExamsAsync()).Count);
            var saved = await reopened.ListResponsesAsync(first.Id);
            Assert.Equal(3, saved.Count);
            Assert.Equal("9", Assert.Single(saved, r => r.StudentNumber == "s123" && r.QuestionNumber == "11").FinalMark);
            Assert.Equal("5", Assert.Single(await reopened.ListResponsesAsync(other.Id)).FinalMark);
            Assert.Equal("Question 11 text", (await reopened.GetQuestionAsync(first.Id, "11"))!.Text);
            Assert.Null(await reopened.GetQuestionAsync(first.Id, "20"));
            string raw = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(path));
            Assert.DoesNotContain("S123", raw);
            Assert.DoesNotContain("Answer from", raw);
            Assert.DoesNotContain("Computing exam", raw);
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
    public async Task SwitchingDatabasesKeepsTheirExamsSeparate()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        try
        {
            string firstPath = Path.Combine(directory, "first.sqlite");
            string secondPath = Path.Combine(directory, "second.sqlite");
            var first = new ExamStore(firstPath, Protect, Unprotect);
            var exam = await first.CreateCourseExamAsync("CSS41502", "A1", 2026);
            await first.SaveResponseAsync(exam.Id, Response("S1", "11"));
            var second = new ExamStore(secondPath, Protect, Unprotect);
            Assert.Empty(await second.ListExamsAsync());
            Assert.Single(await new ExamStore(firstPath, Protect, Unprotect).ListResponsesAsync(exam.Id));
            Assert.Empty(await new ExamStore(secondPath, Protect, Unprotect).ListExamsAsync());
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

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task UnrelatedSqliteDatabaseIsNotModified(int version)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "other.sqlite");
        try
        {
            using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE unrelated (value TEXT); INSERT INTO unrelated VALUES ('keep');";
                command.ExecuteNonQuery();
                command.CommandText = $"PRAGMA user_version = {version};";
                command.ExecuteNonQuery();
                command.CommandText = "PRAGMA user_version;";
                Assert.Equal((long)version, command.ExecuteScalar());
            }
            var store = new ExamStore(path, Protect, Unprotect);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ListExamsAsync());
            using var check = new SqliteConnection($"Data Source={path};Pooling=False");
            check.Open();
            using var verify = check.CreateCommand();
            verify.CommandText = "SELECT value FROM unrelated;";
            Assert.Equal("keep", verify.ExecuteScalar());
            verify.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE name = 'exams';";
            Assert.Equal(0L, verify.ExecuteScalar());
            verify.CommandText = "PRAGMA user_version;";
            Assert.Equal((long)version, verify.ExecuteScalar());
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
    public async Task ChangedQuestionRequiresConfirmationAndPreservesEarlierResponses()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        try
        {
            var store = new ExamStore(Path.Combine(directory, "exams.sqlite"), Protect, Unprotect);
            var exam = await store.CreateExamAsync("A3", 2026, "Exam");
            var original = Response("S1", "11");
            await store.SaveResponseAsync(exam.Id, original);
            var changed = Response("S2", "11") with { Question = "Corrected question", Maximum = "15" };
            await Assert.ThrowsAsync<QuestionConflictException>(() => store.SaveResponseAsync(exam.Id, changed));
            Assert.Equal(original, Assert.Single(await store.ListResponsesAsync(exam.Id)));
            Assert.Equal(original.Question, (await store.GetQuestionAsync(exam.Id, "11"))!.Text);
            await store.SaveResponseAsync(exam.Id, changed, replaceQuestion: true);
            Assert.Equal("Corrected question", (await store.GetQuestionAsync(exam.Id, "11"))!.Text);
            Assert.Contains(original, await store.ListResponsesAsync(exam.Id));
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
    public async Task AutomaticSaveRequiresConfirmationAndDoesNotOverwriteNewerChanges()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        try
        {
            var store = new ExamStore(Path.Combine(directory, "exams.sqlite"), Protect, Unprotect);
            var exam = await store.CreateExamAsync("A3", 2026, "Exam");
            var original = Response("S1", "11", "7");
            var revised = Response("s1", "11", "9") with { Question = "Changed question" };
            await store.SaveResponseAsync(exam.Id, original);
            var conflict = await Assert.ThrowsAsync<ResponseConflictException>(() =>
                store.SaveResponseAsync(exam.Id, revised, replaceQuestion: true, replaceResponse: false));
            Assert.Equal(original, conflict.Existing);
            Assert.Equal(original.Question, (await store.GetQuestionAsync(exam.Id, "11"))!.Text);
            Assert.Equal(original, Assert.Single(await store.ListResponsesAsync(exam.Id)));

            var newer = original with { FinalFeedback = "Updated elsewhere" };
            await store.SaveResponseAsync(exam.Id, newer);
            var changed = await Assert.ThrowsAsync<ResponseConflictException>(() =>
                store.SaveResponseAsync(exam.Id, revised, replaceQuestion: true, expectedResponse: conflict.Existing));
            Assert.Equal(newer, changed.Existing);
            Assert.Equal(original.Question, (await store.GetQuestionAsync(exam.Id, "11"))!.Text);
            await store.SaveResponseAsync(exam.Id, revised, replaceQuestion: true, expectedResponse: changed.Existing);
            Assert.Equal(revised, Assert.Single(await store.ListResponsesAsync(exam.Id)));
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
    public async Task ConcurrentAutomaticSavesRequireConfirmationForTheSecondResponse()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        try
        {
            string path = Path.Combine(directory, "exams.sqlite");
            var store = new ExamStore(path, Protect, Unprotect);
            var exam = await store.CreateExamAsync("A3", 2026, "Exam");
            using var start = new ManualResetEventSlim();
            var saves = new[] { "6", "8" }.Select(mark => Task.Run(async () => {
                start.Wait();
                try
                {
                    await new ExamStore(path, Protect, Unprotect).SaveResponseAsync(exam.Id, Response("S1", "11", mark), replaceResponse: false);
                    return true;
                }
                catch (ResponseConflictException) { return false; }
            })).ToArray();
            start.Set();
            Assert.Single(await Task.WhenAll(saves), saved => saved);
            Assert.Single(await store.ListResponsesAsync(exam.Id));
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
    public async Task InvalidInputAndFailedWritesDoNotLeavePartialQuestions()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        try
        {
            string path = Path.Combine(directory, "exams.sqlite");
            var store = new ExamStore(path, Protect, Unprotect);
            var exam = await store.CreateExamAsync("A3", 2026, "Exam");
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveResponseAsync(exam.Id, Response("", "11")));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveResponseAsync(exam.Id, Response("S1", "")));
            await store.SaveResponseAsync(exam.Id, Response("S1", "11"));
            async Task<string> FailOnResponse(byte[] bytes)
            {
                string text = await Unprotect(bytes);
                if (text.Contains("Feedback for S1", StringComparison.Ordinal))
                    throw new InvalidOperationException("Simulated decryption failure");
                return text;
            }
            var failing = new ExamStore(path, Protect, FailOnResponse);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.SaveResponseAsync(exam.Id, Response("S1", "12")));
            Assert.Null(await store.GetQuestionAsync(exam.Id, "12"));
            Assert.Single(await store.ListResponsesAsync(exam.Id));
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
    public async Task ConcurrentSavesForSameStudentAndQuestionDoNotDuplicateResponses()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"automark-exams-{Guid.NewGuid():N}");
        try
        {
            string path = Path.Combine(directory, "exams.sqlite");
            var store = new ExamStore(path, Protect, Unprotect);
            var exam = await store.CreateExamAsync("A3", 2026, "Exam");
            using var start = new ManualResetEventSlim();
            var saves = new[] { "6", "8" }.Select(mark => Task.Run(async () => {
                start.Wait();
                await new ExamStore(path, Protect, Unprotect).SaveResponseAsync(exam.Id, Response("S1", "11", mark));
            })).ToArray();
            start.Set();
            await Task.WhenAll(saves);
            Assert.Single(await store.ListResponsesAsync(exam.Id));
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
    public void CanvasCommentIncludesOnlySelectedStudentInQuestionOrder()
    {
        var responses = new[] {
            Response("S1", "10", "9") with { FinalFeedback = "Ten" },
            Response("S2", "1") with { FinalFeedback = "Other student" },
            Response("S1", "2") with { FinalFeedback = "Two" },
            Response("S1", "2a") with { FinalMark = "", FinalFeedback = "" }
        };
        string comment = CanvasFeedback.Format(responses, "s1");
        Assert.Equal($"Question 2: 7 / 10{Environment.NewLine}Two{Environment.NewLine}{Environment.NewLine}" +
                     $"Question 2a: Not marked{Environment.NewLine}No final feedback entered.{Environment.NewLine}{Environment.NewLine}" +
                     $"Question 10: 9 / 10{Environment.NewLine}Ten", comment);
        Assert.DoesNotContain("Other student", comment);
        Assert.Throws<InvalidOperationException>(() => CanvasFeedback.Format(responses, "missing"));
    }

    [Fact]
    public void BrowseFiltersExactStudentAndListsTheirQuestions()
    {
        var responses = new[] {
            Response("S1", "10"), Response("s1", "2a"), Response(" S1 ", "2"),
            Response("S10", "1"), Response("S2", "11")
        };
        Assert.Equal(new[] { "S1", "S10", "S2" }, ExamResponseLookup.Students(responses));
        Assert.Equal(new[] { "2", "2a", "10" },
            ExamResponseLookup.ForStudent(responses, " s1 ").Select(response => response.QuestionNumber));
        Assert.Empty(ExamResponseLookup.ForStudent(responses, "missing"));
        Assert.Throws<ArgumentException>(() => ExamResponseLookup.ForStudent(responses, "  "));
    }
}
