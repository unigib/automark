using System.Text;

namespace AutoMark;

public static class CanvasFeedback
{
    public static string Format(IEnumerable<SavedAssessment> assessments, string studentNumber)
    {
        var responses = ExamResponseLookup.ForStudent(assessments, studentNumber);
        if (responses.Count == 0) throw new InvalidOperationException("No saved responses were found for this student.");

        var result = new StringBuilder();
        foreach (var response in responses)
        {
            if (result.Length > 0) result.AppendLine().AppendLine();
            string mark = string.IsNullOrWhiteSpace(response.FinalMark)
                ? "Not marked"
                : $"{response.FinalMark.Trim()} / {response.Maximum.Trim()}";
            result.Append($"Question {response.QuestionNumber}: {mark}").AppendLine();
            result.Append(string.IsNullOrWhiteSpace(response.FinalFeedback)
                ? "No final feedback entered."
                : response.FinalFeedback.Trim());
        }
        return result.ToString();
    }
}
