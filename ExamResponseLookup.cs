using System.Globalization;

namespace AutoMark;

public static class ExamResponseLookup
{
    public static IReadOnlyList<string> Students(IEnumerable<SavedAssessment> responses) =>
        responses.Select(response => response.StudentNumber.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(number => number, StringComparer.OrdinalIgnoreCase).ToArray();

    public static IReadOnlyList<SavedAssessment> ForStudent(IEnumerable<SavedAssessment> responses, string studentNumber)
    {
        if (string.IsNullOrWhiteSpace(studentNumber))
            throw new ArgumentException("Enter a student number.", nameof(studentNumber));
        return responses
            .Where(response => string.Equals(response.StudentNumber.Trim(), studentNumber.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(response => NumberPrefix(response.QuestionNumber))
            .ThenBy(response => response.QuestionNumber, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static int NumberPrefix(string number)
    {
        string prefix = new(number.Trim().TakeWhile(char.IsAsciiDigit).ToArray());
        return int.TryParse(prefix, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : int.MaxValue;
    }
}
