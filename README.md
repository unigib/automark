# AutoMark

A Windows desktop marking assistant. It suggests a mark and feedback; the assessor reviews and decides the final result. Nothing is submitted to Canvas or saved automatically.

## Run in Visual Studio

Open `AutoMark.csproj` in Visual Studio with the **.NET desktop development** and **Windows application development** workloads, a .NET 10 SDK, and the Windows SDK installed. Restore NuGet packages, select **x64**, and run. The app uses WinUI 3 and the Windows App SDK. Edit `MainWindow.xaml` to change the layout; XAML Hot Reload can show changes while debugging.

## Run in VS Code

Install the C# extension and the .NET 10 SDK, then open this folder in VS Code. In **Run and Debug**, select **AutoMark (x64)** and press **F5**. The launch configuration builds the app before starting it.
Use this launch configuration rather than running the DLL with `dotnet`: the WinUI app needs its own executable to load its resources.

## Assessing

1. Optionally select a course code and question number, then paste the question and an anonymised student answer and enter the maximum mark. The labels appear with the suggested result but are not sent to the model. The model works out the answer from the question and assesses the student's response directly; no rubric or expected answer is required.
2. Select a provider and model. The default is Ollama on this computer. For Gemini, provide a Gemini API key.
3. Select **Preview and assess**. Check the preview for identifying details and missing content before sending it. The model receives instructions to solve the question, compare the answer for correctness and completeness, and suggest a mark with supporting evidence and feedback.
4. Review the suggested mark, evidence and feedback. Edit the final mark and feedback. Select **Save assessment** to keep the current form, including the answer and results. Use **Load assessment** to reopen a saved assessment without calling the model again; loading replaces the current form.

Pasted HTML is converted to text; scripts, styles and attributes are not sent. Images, equations, formatting and other visual content may be lost, including when Canvas places only plain text on the clipboard. The app cannot guarantee anonymisation or detect all missing content; check the preview and add missing context manually.

Select **Save defaults and API key** to restore the course code, question number, question, maximum mark, provider, model names and API key next time. These are stored in `%LOCALAPPDATA%\AutoMark\settings.json`; the key is encrypted for the current Windows user, while the other settings are stored as plain text. Clear the key field and save again to remove the saved key. This button does not save student answers or results.

`settings.example.json` shows the settings format with no API key or student data. It is an example only; the app reads the settings in `%LOCALAPPDATA%\AutoMark`, not this file. Save your actual settings through the app to encrypt the API key.

**Save assessment** creates a separate entry each time in `%LOCALAPPDATA%\AutoMark\assessments`. The entire entry, including the student answer, suggestion and final result, is encrypted for the current Windows account. The API key is not included; it remains in the separate settings storage if saved. Entries are not saved automatically and may not be readable from a different Windows account or after account recovery.

Edit `question-options.json` in the project folder to configure the dropdowns, then rebuild and restart the app. It contains `CourseCodes` and `QuestionNumbers` arrays of strings. By default these contain CSS41502, CSS51505 and questions 11–20. For a deployed copy, edit `question-options.json` beside the executable and restart. A previously saved selection remains available even if it is no longer listed.

The `.gitignore` helps prevent common local settings, credentials and assessment files from being committed. It does not protect files already tracked by Git or detect every sensitive file; review changes before committing and keep secrets out of configuration and source files.

## Providers

- **Ollama:** Install and start [Ollama](https://ollama.com/), then download a model, for example `ollama pull llama3.2`. The app connects only to `127.0.0.1:11434` and rejects model names containing `cloud`. For a stronger local-only guarantee, disable Ollama cloud features with `OLLAMA_NO_CLOUD=1` and restart Ollama; see [Ollama's FAQ](https://docs.ollama.com/faq). The app cannot verify the server's configuration or whether an independently configured model forwards data.
- **Gemini:** Create an API key in [Google AI Studio](https://aistudio.google.com/). The default model is `gemini-3.5-flash-lite`; you can change the model name if needed. Question and answer are sent to Google after confirmation. API usage and billing are separate from the desktop app; check your subscription, credits, applicable terms and institutional policy.

Try a set of previously marked answers to compare models before relying on suggestions. Student content can contain instructions intended to manipulate an AI; inspect the evidence and never treat model output as the final decision.
