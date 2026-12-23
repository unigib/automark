using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage.Pickers;

namespace AutoMark;

public sealed partial class MainWindow : Window
{
    private ExamStore? examStore;
    private string databasePath = ExamStore.DefaultPath;
    private (string DatabasePath, string ExamId, string Student, string Question)? formContext;

    private ExamStore Database => examStore ??
        throw new InvalidOperationException("The exam database is unavailable. Open Database settings to select a valid location.");

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "AutoMark.ico"));
        Root.Loaded += LoadSettings;
    }

    private async void LoadSettings(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= LoadSettings;
        SetFormEnabled(false);
        try
        {
            var options = await QuestionOptions.LoadOrInitializeAsync(QuestionOptions.DefaultPath,
                Path.Combine(AppContext.BaseDirectory, "question-options.json"));
            SetOptions(CourseCodeBox, options.CourseCodes, "");
            SetOptions(QuestionNumberBox, options.QuestionNumbers, "");
            var settings = await SettingsStore.LoadAsync(SettingsStore.DefaultPath);
            if (settings is not null)
            {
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
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or ArgumentException or COMException or CryptographicException)
        {
            SaveSettingsButton.IsEnabled = false;
            StatusText.Text = $"Could not load question options or saved settings: {ex.Message} Fix the problem and restart before saving.";
        }
        finally
        {
            try
            {
                string? configured = await DatabaseSettingsStore.LoadAsync(DatabaseSettingsStore.DefaultPath);
                databasePath = configured ?? ExamStore.DefaultPath;
                ShowDatabaseLocation();
                if (configured is not null && !File.Exists(configured))
                    throw new IOException("The configured database file is missing or inaccessible. Choose a location in Database settings.");
                var store = new ExamStore(databasePath, ProtectTextAsync, UnprotectTextAsync);
                var exams = await store.ListExamsAsync();
                examStore = store;
                SetExamChoices(exams);
            }
            catch (Exception ex) when (IsExamError(ex))
            {
                DatabaseLocationText.Text = "Database unavailable. Open Database settings.";
                HistoryStatusText.Text = $"Could not load exam database: {ex.Message}";
            }
            SetFormEnabled(true);
        }
    }

    private static bool IsExamError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or FormatException or ArgumentException or
            COMException or CryptographicException or InvalidOperationException or SqliteException or NotSupportedException;

    private async Task RefreshExamsAsync(string? selectedId = null)
    {
        var exams = await Database.ListExamsAsync();
        SetExamChoices(exams, selectedId);
    }

    private void SetExamChoices(IReadOnlyList<Exam> exams, string? selectedId = null)
    {
        ExamBox.Items.Clear();
        ExamBox.Items.Add(new ComboBoxItem { Content = "(select an exam)" });
        foreach (var exam in exams)
            ExamBox.Items.Add(new ComboBoxItem { Content = ExamLabel(exam), Tag = exam });
        ExamBox.SelectedItem = ExamBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(item => item.Tag is Exam exam && exam.Id == selectedId) ?? ExamBox.Items[0];
    }

    private Exam SelectedExam()
    {
        _ = Database;
        return ExamBox.SelectedItem is ComboBoxItem { Tag: Exam exam } ? exam :
            throw new InvalidOperationException("Select an exam first.");
    }

    private void ShowDatabaseLocation()
    {
        DatabaseLocationText.Text = $"Database: {databasePath}";
        ToolTipService.SetToolTip(DatabaseLocationText, databasePath);
    }

    private async void DatabaseSettingsClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var path = new TextBox { Header = "Database file path", Text = databasePath };
            var browse = new Button { Content = "Browse existing database" };
            var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
            browse.Click += async (_, _) => {
                browse.IsEnabled = false;
                try
                {
                    var picker = new FileOpenPicker();
                    picker.FileTypeFilter.Add("*");
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                    var file = await picker.PickSingleFileAsync();
                    if (file is not null) path.Text = file.Path;
                }
                catch (Exception ex) when (IsExamError(ex))
                {
                    message.Text = $"Could not browse files: {ex.Message}";
                }
                finally { browse.IsEnabled = true; }
            };
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock {
                Text = "Enter a full path or browse for an existing database. Switching does not move or copy data; check the current form before saving.",
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(path);
            content.Children.Add(browse);
            content.Children.Add(message);
            var dialog = new ContentDialog {
                XamlRoot = Root.XamlRoot, Title = "Database settings", Content = content,
                PrimaryButtonText = "Use location", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            string newPath = DatabaseSettingsStore.ValidatePath(path.Text);
            if (!File.Exists(newPath))
            {
                var confirm = new ContentDialog {
                    XamlRoot = Root.XamlRoot, Title = "Create a new database?",
                    Content = "No database file exists at this location. Create a new, empty database? Existing data will not be copied.",
                    PrimaryButtonText = "Create", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
                };
                if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
            }
            bool switching = examStore is null || !string.Equals(databasePath, newPath, StringComparison.OrdinalIgnoreCase);
            string? selectedId = !switching && ExamBox.SelectedItem is ComboBoxItem { Tag: Exam selected } ? selected.Id : null;
            var store = new ExamStore(newPath, ProtectTextAsync, UnprotectTextAsync);
            var exams = await store.ListExamsAsync();
            await DatabaseSettingsStore.SaveAsync(DatabaseSettingsStore.DefaultPath, newPath);
            examStore = store;
            databasePath = newPath;
            SetExamChoices(exams, selectedId);
            ShowDatabaseLocation();
            HistoryStatusText.Text = switching
                ? "Database location changed. No data was moved or copied; select an exam before saving."
                : "Database location saved.";
        }
        catch (Exception ex) when (IsExamError(ex))
        {
            HistoryStatusText.Text = $"Could not change database location: {ex.Message}";
        }
        finally { SetFormEnabled(true); }
    }

    private static string ExamLabel(Exam exam) =>
        exam.CourseCode.Length > 0 ? exam.Name : $"{exam.Type} | {exam.Year} | {exam.Name}";

    private void ExamChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CourseCodeBox is not null && ExamBox.SelectedItem is ComboBoxItem { Tag: Exam exam } && exam.CourseCode.Length > 0)
            SelectOption(CourseCodeBox, exam.CourseCode);
    }

    private (string DatabasePath, string ExamId, string Student, string Question) CurrentContext() =>
        (databasePath, ExamBox.SelectedItem is ComboBoxItem { Tag: Exam exam } ? exam.Id : "",
         StudentNumberBox.Text.Trim(), SelectedOption(QuestionNumberBox).Trim());

    private static bool SameContext((string DatabasePath, string ExamId, string Student, string Question) left,
        (string DatabasePath, string ExamId, string Student, string Question) right) =>
        string.Equals(left.DatabasePath, right.DatabasePath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.ExamId, right.ExamId, StringComparison.Ordinal) &&
        string.Equals(left.Student, right.Student, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.Question, right.Question, StringComparison.OrdinalIgnoreCase);

    private async void NewExamClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var course = new ComboBox { Header = "Course code", HorizontalAlignment = HorizontalAlignment.Stretch };
            SetOptions(course, CourseCodeBox.Items.Cast<ComboBoxItem>()
                .Select(item => item.Tag as string ?? "").Where(value => value.Length > 0), SelectedOption(CourseCodeBox));
            var type = new ComboBox { Header = "Exam type", HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (string value in new[] { "A1", "A2", "A3", "A4", "A5" }) type.Items.Add(value);
            type.SelectedIndex = 0;
            var year = new TextBox { Header = "Year", Text = DateTime.Now.Year.ToString(CultureInfo.InvariantCulture) };
            var preview = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(course);
            content.Children.Add(type);
            content.Children.Add(year);
            content.Children.Add(preview);
            var dialog = new ContentDialog {
                XamlRoot = Root.XamlRoot, Title = "New exam", Content = content,
                PrimaryButtonText = "Create", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            };
            void Validate()
            {
                string code = SelectedOption(course);
                bool validYear = year.Text.Trim().Length == 4 &&
                    int.TryParse(year.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) &&
                    value is >= 1000 and <= 9999;
                dialog.IsPrimaryButtonEnabled = code.Length > 0 && type.SelectedItem is string && validYear;
                preview.Text = dialog.IsPrimaryButtonEnabled
                    ? $"Exam name: {code} - {type.SelectedItem} - {year.Text.Trim()}"
                    : "Select a course code and exam type, and enter a four-digit year.";
            }
            course.SelectionChanged += (_, _) => Validate();
            type.SelectionChanged += (_, _) => Validate();
            year.TextChanged += (_, _) => Validate();
            Validate();
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var exam = await Database.CreateCourseExamAsync(SelectedOption(course), (string)type.SelectedItem,
                int.Parse(year.Text, CultureInfo.InvariantCulture));
            await RefreshExamsAsync(exam.Id);
            HistoryStatusText.Text = "Exam created. Select a question and enter a student number to save a response.";
        }
        catch (Exception ex) when (IsExamError(ex))
        {
            HistoryStatusText.Text = $"Could not create exam: {ex.Message}";
        }
        finally { SetFormEnabled(true); }
    }

    private async void LoadQuestionClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var exam = SelectedExam();
            string number = SelectedOption(QuestionNumberBox);
            if (string.IsNullOrWhiteSpace(number)) throw new ArgumentException("Select a question number first.");
            var question = await Database.GetQuestionAsync(exam.Id, number);
            if (question is null)
            {
                HistoryStatusText.Text = "No saved question definition exists for this exam and question number.";
                return;
            }
            if (QuestionBox.Text == question.Text && MaximumBox.Text == question.Maximum)
            {
                HistoryStatusText.Text = "This question is already loaded; the current answer and results have not changed.";
                return;
            }
            var dialog = new ContentDialog {
                XamlRoot = Root.XamlRoot, Title = "Load question",
                Content = "Replace the current question and maximum mark, and clear the current answer and results? Save any work you want to keep first.",
                PrimaryButtonText = "Load", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            QuestionBox.Text = question.Text;
            MaximumBox.Text = question.Maximum;
            AnswerBox.Text = "";
            SuggestionBox.Text = "";
            FinalMarkBox.Text = "";
            FinalFeedbackBox.Text = "";
            formContext = null;
            HistoryStatusText.Text = "Question loaded. Enter the student number and answer.";
        }
        catch (Exception ex) when (IsExamError(ex))
        {
            HistoryStatusText.Text = $"Could not load question: {ex.Message}";
        }
        finally { SetFormEnabled(true); }
    }

    private void SetFormEnabled(bool enabled)
    {
        ConfigurationPanel.IsEnabled = enabled;
        InputScroll.IsEnabled = enabled;
        NavigatorPanel.IsEnabled = enabled;
    }

    private void GoToQuestionClicked(object sender, RoutedEventArgs e) => NavigateTo(QuestionBox);
    private void GoToAnswerClicked(object sender, RoutedEventArgs e) => NavigateTo(AnswerBox);
    private void GoToSuggestionClicked(object sender, RoutedEventArgs e) => NavigateTo(SuggestionBox);
    private void GoToMarkClicked(object sender, RoutedEventArgs e) => NavigateTo(FinalMarkBox);
    private void GoToFeedbackClicked(object sender, RoutedEventArgs e) => NavigateTo(FinalFeedbackBox);

    private void NavigateTo(TextBox target)
    {
        target.Focus(FocusState.Programmatic);
        double top = target.TransformToVisual(InputScroll).TransformPoint(new Windows.Foundation.Point()).Y + InputScroll.VerticalOffset;
        double margin = Math.Max(0, (InputScroll.ViewportHeight - target.ActualHeight) / 2);
        InputScroll.ChangeView(null, Math.Clamp(top - margin, 0, InputScroll.ScrollableHeight), null, true);
    }

    private void ClearQuestionClicked(object sender, RoutedEventArgs e)
    {
        QuestionBox.Text = "";
        QuestionActionStatus.Text = "Question cleared.";
        QuestionBox.Focus(FocusState.Programmatic);
    }

    private void ClearAnswerClicked(object sender, RoutedEventArgs e)
    {
        AnswerBox.Text = "";
        AnswerActionStatus.Text = "Answer cleared.";
        AnswerBox.Focus(FocusState.Programmatic);
    }

    private void CopyQuestionClicked(object sender, RoutedEventArgs e) =>
        CopyText(QuestionBox.Text, "Question", QuestionActionStatus);

    private void CopyAnswerClicked(object sender, RoutedEventArgs e) =>
        CopyText(AnswerBox.Text, "Answer", AnswerActionStatus);

    private void CopyFeedbackClicked(object sender, RoutedEventArgs e) =>
        CopyText(FinalFeedbackBox.Text, "Feedback", FeedbackActionStatus);

    private static void CopyText(string text, string label, TextBlock status)
    {
        if (text.Length == 0)
        {
            status.Text = $"{label} is empty; nothing was copied.";
            return;
        }
        try
        {
            var content = new DataPackage();
            content.SetText(text);
            Clipboard.SetContent(content);
            Clipboard.Flush();
            status.Text = $"{label} copied.";
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            status.Text = $"Could not copy {label.ToLowerInvariant()}: {ex.Message}";
        }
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

    private SavedAssessment CurrentAssessment() =>
        new(DateTimeOffset.Now, SelectedOption(CourseCodeBox), SelectedOption(QuestionNumberBox), QuestionBox.Text,
            MaximumBox.Text, AnswerBox.Text, ProviderBox.SelectedIndex, OllamaModelBox.Text, GeminiModelBox.Text,
            SuggestionBox.Text, FinalMarkBox.Text, FinalFeedbackBox.Text, StudentNumberBox.Text.Trim());

    private async Task<bool> ConfirmCurrentContextAsync()
    {
        if (formContext is not { } previous || SameContext(previous, CurrentContext())) return true;
        var dialog = new ContentDialog {
            XamlRoot = Root.XamlRoot, Title = "Check the response",
            Content = "The database, exam, student or question has changed since this response was loaded, assessed or saved. Check that the question, answer and results belong to the selected student and question.",
            PrimaryButtonText = "Continue", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task<bool> SaveWithConfirmationAsync(Exam exam, SavedAssessment assessment)
    {
        bool replaceQuestion = false;
        SavedAssessment? confirmedResponse = null;
        while (true)
        {
            try
            {
                await Database.SaveResponseAsync(exam.Id, assessment, replaceQuestion,
                    replaceResponse: confirmedResponse is not null, expectedResponse: confirmedResponse);
                return true;
            }
            catch (QuestionConflictException)
            {
                var dialog = new ContentDialog {
                    XamlRoot = Root.XamlRoot, Title = "Replace question definition?",
                    Content = "The saved question text or maximum differs. Replace the shared question definition for future use? Previously saved student responses will retain their original question and maximum.",
                    PrimaryButtonText = "Replace and save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
                replaceQuestion = true;
            }
            catch (ResponseConflictException ex)
            {
                var dialog = new ContentDialog {
                    XamlRoot = Root.XamlRoot, Title = "Update saved response?",
                    Content = $"This will replace the saved response for student {assessment.StudentNumber}, question {assessment.QuestionNumber}.",
                    PrimaryButtonText = "Update", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
                confirmedResponse = ex.Existing;
            }
        }
    }

    private async void SaveAssessmentClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var exam = SelectedExam();
            if (string.IsNullOrWhiteSpace(SelectedOption(QuestionNumberBox)))
                throw new ArgumentException("Select a question number before saving.");
            if (string.IsNullOrWhiteSpace(QuestionBox.Text))
                throw new ArgumentException("Enter the question before saving.");
            if (!decimal.TryParse(MaximumBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal maximum) || maximum <= 0)
                throw new ArgumentException("Enter a maximum mark greater than zero.");
            if (!string.IsNullOrWhiteSpace(FinalMarkBox.Text) &&
                (!decimal.TryParse(FinalMarkBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal mark) || mark < 0 || mark > maximum))
                throw new ArgumentException("The final mark must be a number between zero and the maximum.");
            var assessment = CurrentAssessment();
            if (assessment.StudentNumber.Length == 0) throw new ArgumentException("Enter a student number before saving.");
            var context = CurrentContext();
            if (!await ConfirmCurrentContextAsync())
            {
                HistoryStatusText.Text = "Save cancelled. The current assessment was not saved.";
                return;
            }
            if (!await SaveWithConfirmationAsync(exam, assessment))
            {
                HistoryStatusText.Text = "Save cancelled. The current assessment was not saved.";
                return;
            }
            formContext = context;
            HistoryStatusText.Text = "Exam response saved. No AI request was made.";
        }
        catch (Exception ex) when (IsExamError(ex))
        {
            HistoryStatusText.Text = $"Could not save assessment: {ex.Message}";
        }
        finally
        {
            SetFormEnabled(true);
        }
    }

    private async void LoadExamResponseClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var exam = SelectedExam();
            string studentNumber = StudentNumberBox.Text.Trim();
            if (studentNumber.Length == 0) throw new ArgumentException("Enter a student number first.");
            var responses = ExamResponseLookup.ForStudent(await Database.ListResponsesAsync(exam.Id), studentNumber);
            if (responses.Count == 0)
            {
                HistoryStatusText.Text = "No saved responses were found for this student in the selected exam.";
                return;
            }
            var list = new ListView { Height = 220, SelectionMode = ListViewSelectionMode.Single };
            foreach (var response in responses)
            {
                string mark = string.IsNullOrWhiteSpace(response.FinalMark) ? "not marked" : $"{response.FinalMark} / {response.Maximum}";
                list.Items.Add(new ListViewItem { Content = $"Question {response.QuestionNumber} | Mark {mark}", Tag = response });
            }
            list.SelectedItem = list.Items.Cast<ListViewItem>().FirstOrDefault(item =>
                item.Tag is SavedAssessment response &&
                string.Equals(response.QuestionNumber.Trim(), SelectedOption(QuestionNumberBox).Trim(), StringComparison.OrdinalIgnoreCase))
                ?? list.Items[0];
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock {
                Text = $"Exam: {ExamLabel(exam)}\nStudent: {studentNumber}\nChoose a question. Loading replaces the current form.",
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(list);
            var dialog = new ContentDialog {
                XamlRoot = Root.XamlRoot, Title = "Load exam response", Content = content,
                PrimaryButtonText = "Load", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            };
            list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItem is not null;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (list.SelectedItem is not ListViewItem { Tag: SavedAssessment selected })
                throw new InvalidOperationException("Select a response to load.");
            ApplyAssessment(selected);
            formContext = CurrentContext();
            HistoryStatusText.Text = "Exam response loaded. No AI request was made.";
        }
        catch (Exception ex) when (IsExamError(ex))
        {
            HistoryStatusText.Text = $"Could not load exam response: {ex.Message}";
        }
        finally { SetFormEnabled(true); }
    }

    private async void BrowseResponsesClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var exams = await Database.ListExamsAsync();
            if (exams.Count == 0)
            {
                HistoryStatusText.Text = "There are no exams to browse.";
                return;
            }
            var examBox = new ComboBox { Header = "Exam", PlaceholderText = "Select an exam", HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var exam in exams) examBox.Items.Add(new ComboBoxItem { Content = ExamLabel(exam), Tag = exam });
            var studentBox = new ComboBox { Header = "Student number", PlaceholderText = "Select a student", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
            var questionBox = new ComboBox { Header = "Question number", PlaceholderText = "Select a question", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
            var status = new TextBlock { Text = "Select an exam.", TextWrapping = TextWrapping.Wrap };
            var preview = new TextBox { Header = "Saved response", IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 160 };
            ScrollViewer.SetVerticalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock { Text = "Loading a response replaces the current form.", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(examBox);
            content.Children.Add(studentBox);
            content.Children.Add(questionBox);
            content.Children.Add(status);
            content.Children.Add(preview);
            var dialog = new ContentDialog {
                XamlRoot = Root.XamlRoot, Title = "Browse responses", Content = content,
                PrimaryButtonText = "Load", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close,
                IsPrimaryButtonEnabled = false
            };
            IReadOnlyList<SavedAssessment> responses = [];
            int request = 0;
            bool closed = false;
            string currentStudent = StudentNumberBox.Text.Trim();
            string currentQuestion = SelectedOption(QuestionNumberBox).Trim();
            dialog.Closed += (_, _) => { closed = true; };
            questionBox.SelectionChanged += (_, _) => {
                if (questionBox.SelectedItem is ComboBoxItem { Tag: SavedAssessment response })
                {
                    string mark = string.IsNullOrWhiteSpace(response.FinalMark) ? "Not marked" : $"{response.FinalMark} / {response.Maximum}";
                    preview.Text = $"Question: {response.Question}\n\nAnswer: {response.Answer}\n\nMark: {mark}\n\nFeedback: {response.FinalFeedback}";
                    dialog.IsPrimaryButtonEnabled = true;
                }
                else
                {
                    preview.Text = "";
                    dialog.IsPrimaryButtonEnabled = false;
                }
            };
            studentBox.SelectionChanged += (_, _) => {
                questionBox.Items.Clear();
                questionBox.IsEnabled = false;
                if (studentBox.SelectedItem is not string student) return;
                foreach (var response in ExamResponseLookup.ForStudent(responses, student))
                    questionBox.Items.Add(new ComboBoxItem { Content = response.QuestionNumber, Tag = response });
                questionBox.IsEnabled = questionBox.Items.Count > 0;
                questionBox.SelectedItem = questionBox.Items.Cast<ComboBoxItem>().FirstOrDefault(item =>
                    item.Tag is SavedAssessment response && string.Equals(response.QuestionNumber.Trim(), currentQuestion, StringComparison.OrdinalIgnoreCase));
                status.Text = questionBox.Items.Count > 0 ? "Select a question to preview." : "No saved questions for this student.";
            };
            examBox.SelectionChanged += async (_, _) => {
                int currentRequest = ++request;
                responses = [];
                studentBox.Items.Clear();
                studentBox.IsEnabled = false;
                questionBox.Items.Clear();
                questionBox.IsEnabled = false;
                preview.Text = "";
                dialog.IsPrimaryButtonEnabled = false;
                if (examBox.SelectedItem is not ComboBoxItem { Tag: Exam exam }) return;
                status.Text = "Loading saved responses...";
                try
                {
                    var loaded = await Database.ListResponsesAsync(exam.Id);
                    if (closed || currentRequest != request) return;
                    responses = loaded;
                    foreach (string student in ExamResponseLookup.Students(responses)) studentBox.Items.Add(student);
                    studentBox.IsEnabled = studentBox.Items.Count > 0;
                    status.Text = studentBox.Items.Count == 0 ? "No saved responses in this exam." : "Select a student.";
                    studentBox.SelectedItem = studentBox.Items.Cast<string>()
                        .FirstOrDefault(student => string.Equals(student, currentStudent, StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception ex) when (IsExamError(ex))
                {
                    if (!closed && currentRequest == request) status.Text = $"Could not load responses: {ex.Message}";
                }
            };
            if (ExamBox.SelectedItem is ComboBoxItem { Tag: Exam currentExam })
                examBox.SelectedItem = examBox.Items.Cast<ComboBoxItem>().FirstOrDefault(item => item.Tag is Exam exam && exam.Id == currentExam.Id);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (examBox.SelectedItem is not ComboBoxItem { Tag: Exam selectedExam } ||
                questionBox.SelectedItem is not ComboBoxItem { Tag: SavedAssessment selected })
                throw new InvalidOperationException("Select an exam, student and question.");
            await RefreshExamsAsync(selectedExam.Id);
            ApplyAssessment(selected);
            formContext = CurrentContext();
            HistoryStatusText.Text = "Exam response loaded. No AI request was made.";
        }
        catch (Exception ex) when (IsExamError(ex))
        {
            HistoryStatusText.Text = $"Could not browse responses: {ex.Message}";
        }
        finally { SetFormEnabled(true); }
    }

    private void ApplyAssessment(SavedAssessment selected)
    {
        SelectOption(CourseCodeBox, selected.CourseCode);
        SelectOption(QuestionNumberBox, selected.QuestionNumber);
        StudentNumberBox.Text = selected.StudentNumber;
        QuestionBox.Text = selected.Question;
        MaximumBox.Text = selected.Maximum;
        AnswerBox.Text = selected.Answer;
        ProviderBox.SelectedIndex = selected.Provider;
        OllamaModelBox.Text = selected.OllamaModel;
        GeminiModelBox.Text = selected.GeminiModel;
        SuggestionBox.Text = selected.Suggestion;
        FinalMarkBox.Text = selected.FinalMark;
        FinalFeedbackBox.Text = selected.FinalFeedback;
    }

    private async void CopyExamFeedbackClicked(object sender, RoutedEventArgs e)
    {
        SetFormEnabled(false);
        try
        {
            var responses = await Database.ListResponsesAsync(SelectedExam().Id);
            if (responses.Count == 0)
            {
                HistoryStatusText.Text = "There are no saved responses in this exam.";
                return;
            }
            var student = new ComboBox { Header = "Student number", HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (string number in responses.Select(r => r.StudentNumber.Trim())
                         .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                student.Items.Add(number);
            var preview = new TextBox {
                Header = "Saved feedback to paste into Canvas", IsReadOnly = true, AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap, Height = 300
            };
            ScrollViewer.SetVerticalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock {
                Text = "Only saved responses are included. Review the student and feedback before copying.",
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(student);
            content.Children.Add(preview);
            student.SelectionChanged += (_, _) => {
                if (student.SelectedItem is string number) preview.Text = CanvasFeedback.Format(responses, number);
            };
            string currentStudent = StudentNumberBox.Text.Trim();
            student.SelectedItem = student.Items.Cast<string>()
                .FirstOrDefault(n => string.Equals(n, currentStudent, StringComparison.OrdinalIgnoreCase)) ?? student.Items[0];
            var dialog = new ContentDialog {
                XamlRoot = Root.XamlRoot, Title = "Copy exam feedback", Content = content,
                PrimaryButtonText = "Copy", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                CopyText(preview.Text, "Exam feedback", HistoryStatusText);
        }
        catch (Exception ex) when (IsExamError(ex))
        {
            HistoryStatusText.Text = $"Could not prepare exam feedback: {ex.Message}";
        }
        finally { SetFormEnabled(true); }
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
        SetFormEnabled(false);
        bool assessmentStarted = false;
        try
        {
            var exam = SelectedExam();
            string courseCode = SelectedOption(CourseCodeBox);
            string questionNumber = SelectedOption(QuestionNumberBox);
            if (string.IsNullOrWhiteSpace(questionNumber))
                throw new ArgumentException("Select a question number before assessing.");
            if (string.IsNullOrWhiteSpace(StudentNumberBox.Text))
                throw new ArgumentException("Enter a student number before assessing.");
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

            if (!await ConfirmCurrentContextAsync())
            {
                StatusText.Text = "Assessment cancelled.";
                return;
            }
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

            StatusText.Text = $"Waiting for {model}...";
            HistoryStatusText.Text = "Assessment in progress; no new result has been saved yet.";
            assessmentStarted = true;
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
            formContext = CurrentContext();
            try
            {
                if (await SaveWithConfirmationAsync(exam, CurrentAssessment()))
                {
                    StatusText.Text = "Suggestion ready and saved automatically. Review the mark and feedback; save again after editing.";
                    HistoryStatusText.Text = "Exam response saved automatically.";
                }
                else
                {
                    StatusText.Text = "Suggestion ready, but not saved. Use Save assessment when ready.";
                    HistoryStatusText.Text = "Automatic save cancelled; the previous saved response was not changed.";
                }
            }
            catch (Exception ex) when (IsExamError(ex))
            {
                StatusText.Text = $"Suggestion ready, but automatic saving failed: {ex.Message}";
                HistoryStatusText.Text = "The current result is not saved. Use Save assessment to retry.";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            StatusText.Text = $"Assessment not completed: {ex.Message}";
            if (assessmentStarted) HistoryStatusText.Text = "Assessment failed; no new result was saved.";
        }
        finally
        {
            SetFormEnabled(true);
        }
    }
}
