using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;

namespace AutoMark;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Root.Loaded += LoadSettings;
    }

    private async void LoadSettings(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= LoadSettings;
        SetFormEnabled(false);
        try
        {
            var options = await QuestionOptions.LoadAsync(Path.Combine(AppContext.BaseDirectory, "question-options.json"));
            SetOptions(CourseCodeBox, options.CourseCodes, "");
            SetOptions(QuestionNumberBox, options.QuestionNumbers, "");
            var settings = await SettingsStore.LoadAsync(SettingsStore.DefaultPath);
            if (settings is null) return;
            string key = "";
            if (settings.ProtectedApiKey.Length > 0)
            {
                var protectedBytes = CryptographicBuffer.DecodeFromBase64String(settings.ProtectedApiKey);
                var plaintext = await new DataProtectionProvider().UnprotectAsync(protectedBytes);
                key = CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, plaintext);
            }
            SetOptions(CourseCodeBox, options.CourseCodes, settings.CourseCode);
            SetOptions(QuestionNumberBox, options.QuestionNumbers, settings.QuestionNumber);
            QuestionBox.Text = settings.Question;
            MaximumBox.Text = settings.Maximum;
            OllamaModelBox.Text = settings.OllamaModel;
            GeminiModelBox.Text = settings.GeminiModel;
            ProviderBox.SelectedIndex = settings.Provider;
            ApiKeyBox.Password = key;
            StatusText.Text = "Saved question and settings restored.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or ArgumentException or COMException or CryptographicException)
        {
            SaveSettingsButton.IsEnabled = false;
            StatusText.Text = $"Could not load question options or saved settings: {ex.Message} Fix the problem and restart before saving.";
        }
        finally
        {
            SetFormEnabled(true);
        }
    }

    private void SetFormEnabled(bool enabled)
    {
        ConfigurationScroll.IsEnabled = enabled;
        InputScroll.IsEnabled = enabled;
    }

    private static void SetOptions(ComboBox box, IEnumerable<string> options, string selected)
    {
        box.Items.Clear();
        box.Items.Add(new ComboBoxItem { Content = "(none)", Tag = "" });
        foreach (string option in options)
            box.Items.Add(new ComboBoxItem { Content = option, Tag = option });
        if (selected.Length > 0 && !options.Contains(selected, StringComparer.Ordinal))
            box.Items.Add(new ComboBoxItem { Content = selected, Tag = selected });
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(item => item.Tag is string value && value == selected);
    }

    private static string SelectedOption(ComboBox box) =>
        box.SelectedItem is ComboBoxItem item && item.Tag is string value ? value : "";

    private static void SelectOption(ComboBox box, string value)
    {
        var item = box.Items.Cast<ComboBoxItem>().FirstOrDefault(option => option.Tag is string tag && tag == value);
        if (item is null)
        {
            item = new ComboBoxItem { Content = value.Length == 0 ? "(none)" : value, Tag = value };
            box.Items.Add(item);
        }
        box.SelectedItem = item;
    }

    private static async Task<byte[]> ProtectTextAsync(string text)
    {
        var plaintext = CryptographicBuffer.ConvertStringToBinary(text, BinaryStringEncoding.Utf8);
        var protectedBytes = await new DataProtectionProvider("LOCAL=user").ProtectAsync(plaintext);
        CryptographicBuffer.CopyToByteArray(protectedBytes, out byte[] bytes);
        return bytes;
    }

    private static async Task<string> UnprotectTextAsync(byte[] bytes)
    {
        var protectedBytes = CryptographicBuffer.CreateFromByteArray(bytes);
        var plaintext = await new DataProtectionProvider().UnprotectAsync(protectedBytes);
        return CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, plaintext);
    }

    private async void SaveAssessmentClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var assessment = new SavedAssessment(DateTimeOffset.Now, SelectedOption(CourseCodeBox),
                SelectedOption(QuestionNumberBox), QuestionBox.Text, MaximumBox.Text, AnswerBox.Text,
                ProviderBox.SelectedIndex, OllamaModelBox.Text, GeminiModelBox.Text, SuggestionBox.Text,
                FinalMarkBox.Text, FinalFeedbackBox.Text);
            await AssessmentHistoryStore.SaveAsync(AssessmentHistoryStore.DefaultDirectory, assessment, ProtectTextAsync);
            HistoryStatusText.Text = "Assessment saved to encrypted local history.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or COMException or CryptographicException or InvalidOperationException)
        {
            HistoryStatusText.Text = $"Could not save assessment: {ex.Message}";
        }
        finally
        {
            SetFormEnabled(true);
        }
    }

    private async void LoadAssessmentClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var history = await AssessmentHistoryStore.LoadAsync(AssessmentHistoryStore.DefaultDirectory, UnprotectTextAsync);
            if (history.Assessments.Count == 0)
            {
                HistoryStatusText.Text = history.Errors.Count == 0 ? "No saved assessments found." :
                    $"Could not read saved assessments:\n{string.Join("\n", history.Errors)}";
                return;
            }

            var list = new ListView { Height = 300, SelectionMode = ListViewSelectionMode.Single };
            foreach (var assessment in history.Assessments)
            {
                string course = assessment.CourseCode.Length > 0 ? assessment.CourseCode : "No course";
                string question = assessment.QuestionNumber.Length > 0 ? assessment.QuestionNumber : "not specified";
                string mark = assessment.FinalMark.Length > 0 ? assessment.FinalMark : "not set";
                list.Items.Add(new ListViewItem {
                    Content = $"{assessment.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff}  |  {course}  |  Question {question}  |  Mark {mark}",
                    Tag = assessment
                });
            }
            list.SelectedIndex = 0;
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock { Text = "Loading replaces the current form. Select a saved assessment:", TextWrapping = TextWrapping.Wrap });
            if (history.Errors.Count > 0)
                content.Children.Add(new TextBlock { Text = $"Some assessments could not be read:\n{string.Join("\n", history.Errors)}", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(list);
            var dialog = new ContentDialog {
                XamlRoot = Root.XamlRoot, Title = "Load assessment", Content = content,
                PrimaryButtonText = "Load", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (list.SelectedItem is not ListViewItem { Tag: SavedAssessment selected })
                throw new InvalidOperationException("Select an assessment to load.");

            SelectOption(CourseCodeBox, selected.CourseCode);
            SelectOption(QuestionNumberBox, selected.QuestionNumber);
            QuestionBox.Text = selected.Question;
            MaximumBox.Text = selected.Maximum;
            AnswerBox.Text = selected.Answer;
            ProviderBox.SelectedIndex = selected.Provider;
            OllamaModelBox.Text = selected.OllamaModel;
            GeminiModelBox.Text = selected.GeminiModel;
            SuggestionBox.Text = selected.Suggestion;
            FinalMarkBox.Text = selected.FinalMark;
            FinalFeedbackBox.Text = selected.FinalFeedback;
            HistoryStatusText.Text = "Saved assessment loaded. No AI request was made.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or ArgumentException or COMException or CryptographicException or InvalidOperationException)
        {
            HistoryStatusText.Text = $"Could not load assessment: {ex.Message}";
        }
        finally
        {
            SetFormEnabled(true);
        }
    }

    private async void SaveSettingsClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            string protectedKey = "";
            if (!string.IsNullOrEmpty(ApiKeyBox.Password))
            {
                var plaintext = CryptographicBuffer.ConvertStringToBinary(ApiKeyBox.Password, BinaryStringEncoding.Utf8);
                var protectedBytes = await new DataProtectionProvider("LOCAL=user").ProtectAsync(plaintext);
                protectedKey = CryptographicBuffer.EncodeToBase64String(protectedBytes);
            }
            var settings = new SavedSettings(QuestionBox.Text, MaximumBox.Text, ProviderBox.SelectedIndex,
                OllamaModelBox.Text, GeminiModelBox.Text, protectedKey, SelectedOption(CourseCodeBox), SelectedOption(QuestionNumberBox));
            await SettingsStore.SaveAsync(SettingsStore.DefaultPath, settings);
            StatusText.Text = "Question and settings saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or COMException or CryptographicException)
        {
            StatusText.Text = $"Could not save settings: {ex.Message}";
        }
        finally
        {
            SetFormEnabled(true);
        }
    }

    private void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (OllamaSettings is null || GeminiSettings is null) return;
        bool local = ProviderBox.SelectedIndex == 0;
        OllamaSettings.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        GeminiSettings.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void AssessClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            string courseCode = SelectedOption(CourseCodeBox);
            string questionNumber = SelectedOption(QuestionNumberBox);
            string question = Assessment.CleanText(QuestionBox.Text, out bool questionVisuals);
            string answer = Assessment.CleanText(AnswerBox.Text, out bool answerVisuals);
            if (string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answer))
                throw new ArgumentException("Enter a question and an anonymised answer.");
            if (!decimal.TryParse(MaximumBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal maximum) || maximum <= 0)
                throw new ArgumentException("Enter a maximum mark greater than zero.");
            bool local = ProviderBox.SelectedIndex == 0;
            string model = (local ? OllamaModelBox.Text : GeminiModelBox.Text).Trim();
            string key = ApiKeyBox.Password;
            Assessment.ValidateModel(model, local);
            if (!local && string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Enter a Gemini API key.");

            var input = new AssessmentInput(question, answer, maximum);
            string warning = questionVisuals || answerVisuals
                ? "WARNING: Images or other visual content were omitted from the pasted HTML. Add the missing information as text before assessing.\n\n"
                : "";
            if (warning.Length > 0)
                throw new ArgumentException(warning.Trim());

            var preview = new TextBox {
                IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 400,
                Text = $"Provider: {(local ? "Ollama on this computer" : "Gemini / Google cloud")}\nModel: {model}\n\n" +
                       "Check for identifying details and missing images, equations or formatting. The following content and assessment instructions will be sent:\n\n" +
                       Assessment.Preview(input)
            };
            ScrollViewer.SetVerticalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
            var dialog = new ContentDialog {
                XamlRoot = Root.XamlRoot, Title = "Review before sending",
                Content = preview, PrimaryButtonText = "Assess", CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            SetFormEnabled(false);
            SuggestionBox.Text = "";
            FinalMarkBox.Text = "";
            FinalFeedbackBox.Text = "";
            StatusText.Text = $"Waiting for {model}...";
            var result = await Assessment.RunAsync(input, model, local, key);
            var summary = new StringBuilder();
            if (courseCode.Length > 0) summary.AppendLine($"Course: {courseCode}");
            if (questionNumber.Length > 0) summary.AppendLine($"Question: {questionNumber}");
            summary.AppendLine($"Suggested mark: {result.Mark.ToString(CultureInfo.CurrentCulture)} / {maximum.ToString(CultureInfo.CurrentCulture)}");
            summary.AppendLine().AppendLine($"Evidence: {result.Evidence}");
            summary.AppendLine().AppendLine($"Feedback: {result.Feedback}");
            SuggestionBox.Text = summary.ToString().Trim();
            FinalMarkBox.Text = result.Mark.ToString(CultureInfo.CurrentCulture);
            FinalFeedbackBox.Text = result.Feedback;
            StatusText.Text = "Suggestion ready. Review and amend the final mark and feedback.";
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            StatusText.Text = $"Assessment not completed: {ex.Message}";
        }
        finally
        {
            SetFormEnabled(true);
        }
    }
}
