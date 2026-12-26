# Result Sheet Generator

ASP.NET Core **MVC** (.NET 10) + **SQLite** (EF Core, code first) + ASP.NET Core Identity + Gemini. The Excel export uses its own small writer (ClosedXML only reads files attached to the assistant).

A teacher describes a course once (template), then enters students and marks by typing, pasting, attaching a list or **speaking**. The Department sheet, OBE sheet and an Excel workbook with live formulas are generated.

## Set up (once)

1. **SQLite.** The default connection string in `appsettings.json` uses a database file:
   ```
   Data Source=resultsheets.db
   ```
   Keep a different database path out of git with user-secrets:
   `dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<your string>"`

2. **Create the tables (code first).**
   ```
   dotnet tool install --global dotnet-ef
   dotnet ef migrations add InitialCreate
   dotnet ef database update
   ```
   (If you skip this, the app creates the tables from the model on first start.) After changing a class in `Entities/`, run `dotnet ef migrations add <Name>`; the app applies pending migrations at startup.

3. **Gemini (assistant + voice cleanup).** Get a free key at https://aistudio.google.com/app/apikey, then:
   ```
   dotnet user-secrets set "Gemini:ApiKey" "<your key>"
   ```
   The model is `Gemini:Model` (default `gemini-flash-latest`). If Google retires a name or your key has no free quota for it, set another Flash model from https://ai.google.dev/gemini-api/docs/models. The key stays on the server; the browser never sees it.

4. **Google sign-in (optional).** In Google Cloud Console create an *OAuth client ID* (Web application) and add the redirect URI `https://localhost:7080/signin-google`. Then:
   ```
   dotnet user-secrets set "Authentication:Google:ClientId" "<id>"
   dotnet user-secrets set "Authentication:Google:ClientSecret" "<secret>"
   ```
   Without these the "Continue with Google" button explains that it is not set up; email and password still work.

5. **Run:** `dotnet run` and open https://localhost:7080 (the microphone needs https or localhost).

## What changed in this version

| Area | Now |
|---|---|
| Storage | SQLite through EF Core. Entities in `Entities/`, `AppDbContext` in `Data/`. JSON files and `App_Data` are gone (old JSON data is not imported). |
| Accounts | Sign up, log in, log out, Google login. Everything is scoped to the signed-in teacher. Lockout after 5 wrong passwords. |
| Marks weighting | A section's items can add up to more or less than its marks; they are weighted automatically (four 10-mark quizzes in a 10-mark section count 2.5 each). Applied in `Calculator`, the preview and the Excel formulas (Input sheet: *Marks distribution* table and *Scale factor* row). OBE percentages are unaffected. |
| Assistant | Minimisable sidebar on the result page. Gemini returns operations (add/update/remove student, set/clear marks, sort); the grid shows them in yellow and the teacher accepts or undoes (undo works for several steps back). Chat history is stored per sheet, and the assistant is told what it did and what you accepted or undid. Accepts pasted lists and CSV/XLSX/TXT/PDF/photo attachments. |
| Voice | Mic -> speech to text (browser engine, free and live; or Gemini for browsers without it such as Firefox) -> Gemini tidies the transcript -> you edit and confirm -> Gemini returns the operations -> applied with Accept / Undo. |
| Errors | Toasts for results and problems, dialogs for confirmations, JSON errors with plain-language messages and a list of what to fix, friendly 404/500/database pages, unsaved-change warning, save queue so rapid edits never overlap. |

## Labs

- A course template can switch on **This course has a lab**: create a new lab template or pick an existing one, then edit it on the **Lab** tab. Lab templates can also be created on their own.
- Lab marks: lab tasks (60), open ended lab / project (15), final lab (25). Each lab task and final item belongs to a lab CLO; open ended marks are split equally between the lab CLOs.
- Course total = theory x (100 - lab share) + lab x lab share (default 25%).
- Existing result sheets keep their old shape. To add a lab to a course, edit its template and start a new sheet.

## Excel layout

`Resources/` holds the styles, theme, logo and layout taken from the department's workbook (no student data).
`Services/ExcelExporter.cs` lays out the sheets; `Services/XlsxWriter.cs` writes the file.
Type ", Faisalabad Campus" at the end of the University field to print the campus on its own line.

## Updating a deployed server

1. Stop the app and copy the database file somewhere safe.
2. Deploy the new code and build as usual. Keep your existing database, settings and secrets.
3. Start the app. `Data/SchemaUpgrade.cs` adds the three new columns to the `Templates` table and keeps every row.

## Structure

| Folder | Purpose |
|---|---|
| `Entities/` | Database model (code first): users, templates, CLOs, items, grade bands, result sheets, students, marks, chat messages |
| `Data/` | `AppDbContext`, `TemplateStore`, `ResultStore` (all queries filter by the signed-in user), `Mapping` |
| `Models/` | Shapes sent to and from the browser, view models |
| `Services/` | `Calculator`, `ExcelExporter`, `GeminiService`, `AiAssistant`, `TemplateValidator`, error mapping |
| `Controllers/` | MVC pages, `Account`, `Error`, and the JSON APIs (`api/templates`, `api/results`, `api/ai`) |
| `wwwroot/js/` | `common.js` (api, toasts, dialogs), `template-editor.js`, `result-editor.js`, `assistant.js` |

## Rules implemented

- Total = Internal + Mid + End, where each section's raw marks are scaled to the section's marks; rounded half-up; grade from the rounded total.
- OBE per CLO, per type: % = sum of marks / sum of max over non-blank items; Weighted Total = ROUND(sum of % x weight / 100); achieved at or above the threshold.
- PLO = ROUND(average of the Weighted Totals of the CLOs mapped to it).

## Known limits

- No password reset or email confirmation (needs an email service).
- Template edits do not affect existing result sheets (they keep their own copy).
- Browser speech recognition needs an internet connection and works in Chrome, Edge and Safari; use the Gemini engine elsewhere.
- Gemini's free tier has rate limits; the app says so when one is hit.
