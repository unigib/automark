# AutoMark

A Windows desktop marking assistant. It suggests a mark and feedback; the assessor reviews and decides the final result. Successful assessments are saved locally; nothing is submitted to Canvas automatically.

The app uses the supplied University of Gibraltar logo, a matching window and app icon, and a light layout that separates answer inputs from assessment results.

## Run in Visual Studio

Open `AutoMark.csproj` in Visual Studio with the **.NET desktop development** and **Windows application development** workloads, a .NET 10 SDK, and the Windows SDK installed. Restore NuGet packages, select **x64**, and run. The app uses WinUI 3 and the Windows App SDK. Edit `MainWindow.xaml` to change the layout; XAML Hot Reload can show changes while debugging.

## Run in VS Code

Install the C# extension and the .NET 10 SDK, then open this folder in VS Code. In **Run and Debug**, select **AutoMark (x64)** and press **F5**. The launch configuration builds the app before starting it.
Use this launch configuration rather than running the DLL with `dotnet`: the WinUI app needs its own executable to load its resources.

## Create a Windows installer

Install [Inno Setup](https://jrsoftware.org/isinfo.php), or install it from PowerShell:

```powershell
winget install --id JRSoftware.InnoSetup -e
```

Create the publish directory for a self-contained x64 Release build:

```powershell
dotnet publish .\AutoMark.csproj --configuration Release --runtime win-x64 --self-contained true "-p:Platform=x64" --output .\publish
```

Compile `automark.iss` with Inno Setup:

```powershell
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" .\automark.iss
```

Or run the complete publish-and-installer process:

```powershell
.\build-installer.ps1
```

The script publishes a self-contained x64 Windows release to `publish\` and creates `Output\AutoMark-Setup.exe`. The installer adds Start menu and desktop shortcuts and installs for the current Windows user.

## Assessing

1. Select **New exam** and choose a course code, exam type (A1–A5) and year. The name is generated automatically, for example `CSS41502 - A3 - 2026`. Selecting an exam created this way also selects its course code. Existing exams remain available. Choose a question number, enter the student number, paste the question and an anonymised student answer, and enter the maximum mark. Course and question labels appear with the suggested result. These labels, the exam and the student-number field are not sent to the model; check pasted content separately for identifying details. Student numbers are pseudonymous and may still identify a student.
2. Select a provider and model. The default is Ollama on this computer. For Gemini, provide a Gemini API key.
3. Select **Preview and assess**. An exam, student number and question number are required before assessing. Check the preview for identifying details and missing content before sending it. The model receives instructions to solve the question, compare the answer for correctness and completeness, and suggest a mark with supporting evidence and feedback.
4. A successful assessment is saved automatically with its question, answer, AI suggestion, mark and feedback. If a response already exists for that student and question, confirm before replacing it. The app reports if saving fails or is cancelled; the new result remains visible for a manual retry. Review the suggested mark, evidence and feedback; after editing the final mark or feedback, use **Save assessment** to save those changes. The final mark may be left blank for a draft; if entered, it must be between zero and the maximum.
5. To mark another response, choose the exam and question number and use **Load question** to reuse its saved text and maximum. Loading a different question clears the current answer and results after confirmation. Check the student, question, answer and results when switching between them; changing a selection alone does not clear the form.
6. Select an exam and enter the student number, then use **Load exam response** to choose from that student's saved questions. Alternatively, use **Browse responses** to select an exam, student and question and preview the saved response. Loading replaces the current form without calling the model again.
7. Select an exam and choose **Copy exam feedback**. Select the student, review the preview and copy it into the student's Canvas comment. The comment contains the question number, final mark/maximum and final feedback for saved responses only, ordered by question. Missing marks or feedback are labelled; no total is calculated. Save any changes before copying.

Pasted HTML is converted to text; scripts, styles and attributes are not sent. Images, equations, formatting and other visual content may be lost, including when Canvas places only plain text on the clipboard. The app cannot guarantee anonymisation or detect all missing content; check the preview and add missing context manually.

Use **Clear** or **Copy** beside the question and answer, and **Copy** beside final feedback to paste it into Canvas. Copied text is placed on the Windows clipboard and may be retained by clipboard history or synced according to your Windows settings.

Use the **Jump to** buttons on the left to bring a question, answer or result box into view and focus it.

Select **Save defaults and API key** to restore the course code, question number, question, maximum mark, provider, model names and API key next time. These are stored in `%LOCALAPPDATA%\AutoMark\settings.json`; the key is encrypted for the current Windows user, while the other settings are stored as plain text. Clear the key field and save again to remove the saved key. This button does not save student answers or results.

`settings.example.json` shows the settings format with no API key or student data. It is an example only; the app reads the settings in `%LOCALAPPDATA%\AutoMark`, not this file. Save your actual settings through the app to encrypt the API key.

By default, exam data is stored in `%LOCALAPPDATA%\AutoMark\exams.sqlite`. Use **Database settings** to edit the full path or browse for an existing database. A new path can create an empty database after confirmation. Switching locations does not copy or move data: select the original path again to reopen it. The selected path is saved as plain text in `%LOCALAPPDATA%\AutoMark\database-settings.json`, separately from the other defaults and API key. If a configured database is missing or inaccessible at startup, the app reports the error rather than silently opening an empty database.

Exam details, question definitions and response contents (including student numbers, answers and feedback) are encrypted for the current Windows account before being stored, regardless of location. Random IDs, relationships and the number of records remain visible in the database; it is not full-disk encryption. Use a reliable local drive where possible; network and synchronised folders can cause SQLite locking or data consistency problems. SQLite may also create sidecar files. Back up the database together with any sidecars while the app is closed, protect backups and the Windows clipboard, and follow institutional retention rules. Data may not be readable from another Windows account or after account recovery. The API key is not included in exam records.

Earlier saved assessments remain in `%LOCALAPPDATA%\AutoMark\assessments`, but the app no longer provides a button to open them. They are not deleted or migrated.

Edit `%LOCALAPPDATA%\AutoMark\question-options.json` to configure the course-code and question-number dropdowns, then restart the app. No rebuild is needed. It contains `CourseCodes` and `QuestionNumbers` arrays of distinct, non-empty strings; the file is plain text. On first startup, the app copies the options file beside the executable into this location, preserving any customisations in that file. It never overwrites an existing AppData options file. The supplied defaults contain CSS41502, CSS51505 and questions 11–20. A previously saved selection remains available even if it is no longer listed.

The `.gitignore` helps prevent common local settings, credentials and assessment files from being committed. It does not protect files already tracked by Git or detect every sensitive file; review changes before committing and keep secrets out of configuration and source files.

## Providers

- **Ollama:** Install and start [Ollama](https://ollama.com/), then download a model, for example `ollama pull llama3.2`. The app connects only to `127.0.0.1:11434` and rejects model names containing `cloud`. For a stronger local-only guarantee, disable Ollama cloud features with `OLLAMA_NO_CLOUD=1` and restart Ollama; see [Ollama's FAQ](https://docs.ollama.com/faq). The app cannot verify the server's configuration or whether an independently configured model forwards data.
- **Gemini:** Create an API key in [Google AI Studio](https://aistudio.google.com/). The default model is `gemini-3.5-flash-lite`; you can change the model name if needed. Question and answer are sent to Google after confirmation. API usage and billing are separate from the desktop app; check your subscription, credits, applicable terms and institutional policy.

Try a set of previously marked answers to compare models before relying on suggestions. Student content can contain instructions intended to manipulate an AI; inspect the evidence and never treat model output as the final decision.

## Acknowledgements

Thanks to Ignacio Hemming Jimenez, whose idea to grade CVs using Ollama inspired AutoMark.
