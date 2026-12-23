using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AutoMark;

public record Exam(
    [property: JsonRequired] string Id,
    [property: JsonRequired] string Type,
    [property: JsonRequired] int Year,
    [property: JsonRequired] string Name,
    string CourseCode = "");

public record ExamQuestion(
    [property: JsonRequired] string Number,
    [property: JsonRequired] string Text,
    [property: JsonRequired] string Maximum);

public sealed class QuestionConflictException : InvalidOperationException
{
    public QuestionConflictException() : base("This question already has different text or a different maximum mark in this exam.") { }
}

public sealed class ResponseConflictException(SavedAssessment existing) : InvalidOperationException(
    "A saved response already exists for this student and question.")
{
    public SavedAssessment Existing { get; } = existing;
}

public sealed class ExamStore(string path, Func<string, Task<byte[]>> protect, Func<byte[], Task<string>> unprotect)
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoMark", "exams.sqlite");

    private SqliteConnection Open()
    {
        string directory = Path.GetDirectoryName(path) ?? throw new ArgumentException("The database path must have a directory.");
        Directory.CreateDirectory(directory);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Pooling = false, ForeignKeys = true, DefaultTimeout = 10
        }.ToString());
        try
        {
            connection.Open();
            using var transaction = connection.BeginTransaction(deferred: false);
            using var versionCommand = connection.CreateCommand();
            versionCommand.Transaction = transaction;
            versionCommand.CommandText = "PRAGMA user_version;";
            long version = (long)versionCommand.ExecuteScalar()!;
            if (version == 0)
            {
                using var inspect = connection.CreateCommand();
                inspect.Transaction = transaction;
                inspect.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%';";
                if ((long)inspect.ExecuteScalar()! != 0)
                    throw new InvalidDataException("The selected file is not an AutoMark exam database.");
                using var create = connection.CreateCommand();
                create.Transaction = transaction;
                create.CommandText = """
                    CREATE TABLE exams (id TEXT PRIMARY KEY, payload BLOB NOT NULL);
                    CREATE TABLE questions (id TEXT PRIMARY KEY, exam_id TEXT NOT NULL REFERENCES exams(id), payload BLOB NOT NULL);
                    CREATE TABLE responses (id TEXT PRIMARY KEY, question_id TEXT NOT NULL REFERENCES questions(id), payload BLOB NOT NULL);
                    CREATE INDEX questions_exam ON questions(exam_id);
                    CREATE INDEX responses_question ON responses(question_id);
                    PRAGMA user_version = 1;
                    """;
                create.ExecuteNonQuery();
            }
            else if (version != 1)
                throw new InvalidDataException($"Unsupported exam database version: {version}.");
            else
            {
                try
                {
                    foreach (string sql in new[] {
                        "SELECT id, payload FROM exams LIMIT 0;",
                        "SELECT id, exam_id, payload FROM questions LIMIT 0;",
                        "SELECT id, question_id, payload FROM responses LIMIT 0;"
                    })
                    {
                        using var check = connection.CreateCommand();
                        check.Transaction = transaction;
                        check.CommandText = sql;
                        using var reader = check.ExecuteReader();
                    }
                }
                catch (SqliteException ex)
                {
                    throw new InvalidDataException("The selected file is not an AutoMark exam database.", ex);
                }
            }
            transaction.Commit();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private async Task<T> ReadPayloadAsync<T>(byte[] payload)
    {
        var value = JsonSerializer.Deserialize<T>(await unprotect(payload));
        return value ?? throw new InvalidDataException("An exam database entry is empty.");
    }

    private static void ValidateExam(Exam exam)
    {
        if (string.IsNullOrWhiteSpace(exam.Id) || string.IsNullOrWhiteSpace(exam.Type) ||
            string.IsNullOrWhiteSpace(exam.Name) || exam.CourseCode is null || exam.Year is < 1000 or > 9999)
            throw new InvalidDataException("An exam entry is invalid.");
    }

    private static void ValidateQuestion(ExamQuestion question)
    {
        if (string.IsNullOrWhiteSpace(question.Number) || string.IsNullOrWhiteSpace(question.Text) ||
            string.IsNullOrWhiteSpace(question.Maximum))
            throw new InvalidDataException("An exam question is invalid.");
    }

    private static bool Same(string left, string right) =>
        string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task<List<Exam>> ReadExamsAsync(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id, payload FROM exams;";
        using var reader = command.ExecuteReader();
        var exams = new List<Exam>();
        while (reader.Read())
        {
            var exam = await ReadPayloadAsync<Exam>((byte[])reader["payload"]);
            ValidateExam(exam);
            if (exam.Id != reader.GetString(0)) throw new InvalidDataException("An exam identifier does not match its encrypted data.");
            exams.Add(exam);
        }
        return exams;
    }

    public async Task<IReadOnlyList<Exam>> ListExamsAsync()
    {
        using var connection = Open();
        return (await ReadExamsAsync(connection)).OrderByDescending(e => e.Year)
            .ThenBy(e => e.Type, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task<Exam> CreateCourseExamAsync(string courseCode, string type, int year)
    {
        courseCode = courseCode.Trim();
        type = type.Trim().ToUpperInvariant();
        if (courseCode.Length == 0) throw new ArgumentException("Select a course code.");
        if (type is not ("A1" or "A2" or "A3" or "A4" or "A5"))
            throw new ArgumentException("Select an exam type from A1 to A5.");
        string name = $"{courseCode} - {type} - {year.ToString(CultureInfo.InvariantCulture)}";
        return CreateExamAsync(type, year, name, courseCode);
    }

    public async Task<Exam> CreateExamAsync(string type, int year, string name, string courseCode = "")
    {
        var exam = new Exam(Guid.NewGuid().ToString("N"), type.Trim(), year, name.Trim(), courseCode.Trim());
        ValidateExam(exam);
        byte[] payload = await protect(JsonSerializer.Serialize(exam));
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var exams = await ReadExamsAsync(connection, transaction);
        if (exams.Any(e => e.Year == exam.Year && Same(e.Type, exam.Type) && Same(e.Name, exam.Name)))
            throw new InvalidOperationException("An exam with this type, year and name already exists.");
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT INTO exams(id, payload) VALUES ($id, $payload);";
        insert.Parameters.AddWithValue("$id", exam.Id);
        insert.Parameters.Add("$payload", SqliteType.Blob).Value = payload;
        insert.ExecuteNonQuery();
        transaction.Commit();
        return exam;
    }

    private async Task<List<(string Id, ExamQuestion Question)>> ReadQuestionsAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string examId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id, payload FROM questions WHERE exam_id = $exam;";
        command.Parameters.AddWithValue("$exam", examId);
        using var reader = command.ExecuteReader();
        var questions = new List<(string, ExamQuestion)>();
        while (reader.Read())
        {
            var question = await ReadPayloadAsync<ExamQuestion>((byte[])reader["payload"]);
            ValidateQuestion(question);
            questions.Add((reader.GetString(0), question));
        }
        return questions;
    }

    private async Task<List<(string Id, SavedAssessment Assessment)>> ReadResponsesAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string examId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT responses.id, responses.payload FROM responses
            JOIN questions ON questions.id = responses.question_id
            WHERE questions.exam_id = $exam;
            """;
        command.Parameters.AddWithValue("$exam", examId);
        using var reader = command.ExecuteReader();
        var responses = new List<(string, SavedAssessment)>();
        while (reader.Read())
        {
            var assessment = AssessmentHistoryStore.ParseAssessment(await unprotect((byte[])reader["payload"]));
            if (string.IsNullOrWhiteSpace(assessment.StudentNumber) || string.IsNullOrWhiteSpace(assessment.QuestionNumber))
                throw new InvalidDataException("An exam response is missing its student or question number.");
            responses.Add((reader.GetString(0), assessment));
        }
        return responses;
    }

    private static void RequireExam(SqliteConnection connection, SqliteTransaction? transaction, string examId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM exams WHERE id = $id;";
        command.Parameters.AddWithValue("$id", examId);
        if ((long)command.ExecuteScalar()! != 1) throw new InvalidOperationException("Select an existing exam.");
    }

    public async Task<ExamQuestion?> GetQuestionAsync(string examId, string number)
    {
        using var connection = Open();
        RequireExam(connection, null, examId);
        var matches = (await ReadQuestionsAsync(connection, null, examId)).Where(q => Same(q.Question.Number, number)).ToArray();
        if (matches.Length > 1) throw new InvalidDataException("The exam contains duplicate question numbers.");
        return matches.Length == 0 ? null : matches[0].Question;
    }

    public async Task<IReadOnlyList<SavedAssessment>> ListResponsesAsync(string examId)
    {
        using var connection = Open();
        RequireExam(connection, null, examId);
        return (await ReadResponsesAsync(connection, null, examId)).Select(r => r.Assessment)
            .OrderByDescending(a => a.SavedAt).ToArray();
    }

    public async Task SaveResponseAsync(string examId, SavedAssessment assessment, bool replaceQuestion = false,
        bool replaceResponse = true, SavedAssessment? expectedResponse = null)
    {
        if (string.IsNullOrWhiteSpace(assessment.StudentNumber))
            throw new ArgumentException("Enter a student number before saving an assessment.");
        var question = new ExamQuestion(assessment.QuestionNumber.Trim(), assessment.Question, assessment.Maximum);
        ValidateQuestion(question);
        byte[] questionPayload = await protect(JsonSerializer.Serialize(question));
        byte[] responsePayload = await protect(JsonSerializer.Serialize(assessment));
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        RequireExam(connection, transaction, examId);
        var questions = (await ReadQuestionsAsync(connection, transaction, examId)).Where(q => Same(q.Question.Number, question.Number)).ToArray();
        if (questions.Length > 1) throw new InvalidDataException("The exam contains duplicate question numbers.");
        string questionId;
        if (questions.Length == 0)
        {
            questionId = Guid.NewGuid().ToString("N");
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO questions(id, exam_id, payload) VALUES ($id, $exam, $payload);";
            insert.Parameters.AddWithValue("$id", questionId);
            insert.Parameters.AddWithValue("$exam", examId);
            insert.Parameters.Add("$payload", SqliteType.Blob).Value = questionPayload;
            insert.ExecuteNonQuery();
        }
        else
        {
            questionId = questions[0].Id;
            var previous = questions[0].Question;
            if (previous.Text != question.Text || previous.Maximum != question.Maximum)
            {
                if (!replaceQuestion) throw new QuestionConflictException();
                using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = "UPDATE questions SET payload = $payload WHERE id = $id;";
                update.Parameters.AddWithValue("$id", questionId);
                update.Parameters.Add("$payload", SqliteType.Blob).Value = questionPayload;
                update.ExecuteNonQuery();
            }
        }
        var responses = (await ReadResponsesAsync(connection, transaction, examId))
            .Where(r => Same(r.Assessment.QuestionNumber, question.Number) && Same(r.Assessment.StudentNumber, assessment.StudentNumber))
            .ToArray();
        if (responses.Length > 1) throw new InvalidDataException("The exam contains duplicate responses for this student and question.");
        if (responses.Length == 1 && (!replaceResponse || (expectedResponse is not null && responses[0].Assessment != expectedResponse)))
            throw new ResponseConflictException(responses[0].Assessment);
        using var save = connection.CreateCommand();
        save.Transaction = transaction;
        save.CommandText = responses.Length == 0
            ? "INSERT INTO responses(id, question_id, payload) VALUES ($id, $question, $payload);"
            : "UPDATE responses SET payload = $payload WHERE id = $id;";
        save.Parameters.AddWithValue("$id", responses.Length == 0 ? Guid.NewGuid().ToString("N") : responses[0].Id);
        if (responses.Length == 0) save.Parameters.AddWithValue("$question", questionId);
        save.Parameters.Add("$payload", SqliteType.Blob).Value = responsePayload;
        save.ExecuteNonQuery();
        transaction.Commit();
    }
}
