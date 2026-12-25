# Exceler Code Guide

A map of the code for someone who is about to change it. It explains how the pieces fit together, where each responsibility lives, why a few non-obvious decisions were made, and how to extend the program. For what the program does from a user's point of view, see the *User Guide*.

**Contents**

1. [At a glance](#1-at-a-glance)
2. [Repository layout](#2-repository-layout)
3. [Architecture](#3-architecture)
4. [Key concepts](#4-key-concepts)
5. [How the main things happen](#5-how-the-main-things-happen)
6. [The model: `GridModel`](#6-the-model-gridmodel)
7. [The formula engine](#7-the-formula-engine)
8. [Analytic functions](#8-analytic-functions)
9. [Custom functions and the shared library](#9-custom-functions-and-the-shared-library)
10. [Help for the user: catalog, signature help, error messages](#10-help-for-the-user-catalog-signature-help-error-messages)
11. [Persistence](#11-persistence)
12. [The UI layer](#12-the-ui-layer)
13. [Design decisions](#13-design-decisions)
14. [Extending the program](#14-extending-the-program)
15. [Tests](#15-tests)
16. [Conventions and gotchas](#16-conventions-and-gotchas)
17. [Known gaps](#17-known-gaps)

---

## 1. At a glance

| | |
|---|---|
| **What it is** | A Windows desktop editor for SQLite databases, with spreadsheet-style formulas |
| **Language / UI** | C#, Windows Forms, owner-drawn grid |
| **Projects** | `Exceler` (the window, `net10.0-windows`), `Exceler.Core` (model, formulas and data, plain `net10.0`), and the tests |
| **Settings** | Nullable reference types on, implicit usings on |
| **NuGet packages** | `CsToml` 1.8.6 (TOML parsing), `System.Data.SQLite.Core` 1.0.119 (SQLite) |
| **Namespace** | `Exceler` for every file |
| **Size** | About 9,900 lines in the app, of which about 3,500 are the formula engine |
| **Entry point** | `Program.cs` → `new MainForm()` |

Three ideas explain most of the design:

1. **A cell stores what the user typed.** A cell whose text starts with a single `=` is a formula; everything else is plain text. Nothing is re-encoded when saving or loading, so the SQLite file and the Text view hold exactly the typed text.
2. **The model has no UI and no storage code.** `GridModel` is plain data plus the formula engine. The grid control, the SQLite store and the TOML serializer all talk to it through a small API.
3. **Results are computed on demand and cached.** Formulas are parsed once per distinct text, evaluated per row when a row is first needed, and re-evaluated when something they could depend on changes.

---

## 2. Repository layout

Elsewhere in this guide, paths that start with `Model/` or `Data/` are in `Exceler.Core/`; other paths are in `Exceler/`.

```
Exceler/                          the application project: everything with a user interface
├── Program.cs                     entry point
├── MainForm.cs                    the window: menu, tabs,   status bar, file lifecycle        (~1,060 lines)
├── MainForm.Menu.cs               the menu bar
├── GridEditor.cs                  owner-drawn grid control: painting, selection, editing, tips (~1,575)
├── GridEditor.Selection.cs        its block of selected cells: selecting, and what is done to it
├── SheetTabBar.cs                 the table tabs along the bottom                               (~770)
├── SqlQueryDialog.cs              "Query with SQL" window                                          (~420)
├── InputDialog.cs                 small prompt dialog with validation
├── GridEditor.Rename.cs           renaming a column in its header
├── GridEditor.Bar.cs              what the formula bar needs of the grid
├── MainForm.FormulaBar.cs         the formula bar, and its link about the column's formula
├── MainForm.Find.cs               Ctrl+F and Ctrl+H in both views
├── MainForm.Order.cs              the order bar: choosing a table's order, asking for it, arranging before a save
├── OrderDialog.cs                 choosing one table's order; SaveOrdersDialog lists the tables without one
├── MainForm.Rows.cs               inserting rows, and editing a row as text
├── RowTextDialog.cs               the one-row text editor
├── CellTextDialog.cs              one cell in a window, for a long text or formula
├── ColumnContextMenuEventArgs.cs  event data for the grid's right-click menu
│
└── UI/
    ├── Theme.cs                   colours and the monospace font
    ├── AiRequestBar.cs            the request box, Ask AI and Copy Prompt, shared by the AI windows
    ├── FindBar.cs                 the line above the table tabs that Ctrl+F opens
    ├── FormulaBar.cs              the line above the column headers with what the current cell holds
    ├── OrderBar.cs                the line above the grid about the table's order
    ├── ValidationBanner.cs        the red banner over a table that fails its validations
    └── FormulasPanel.cs           the collapsible panel of values, functions and validations
                                   (with ../DefinitionDialog.cs, ../MainForm.Formulas.cs, ../MainForm.Values.cs)

Exceler.Core/                     the library project: no Windows Forms, so the tests can use it
├── Exceler.Core.csproj            holds the NuGet packages; shows its internals to the app and the tests
│
├── Model/                         no UI, no storage: unit-testable
│   ├── GridModel.cs               the table: cells, columns, caches, events                     (~880)
│   ├── GridModel.Validation.cs    validations and checking them
│   ├── GridModel.ValidationGuess.cs  suggesting one from names and data
│   ├── GridModel.Values.cs        named values: evaluation, loops, editing
│   ├── TableOrder.cs              record: the order declared for a table
│   ├── GridModel.TableOrder.cs    keeping rows in that order, numbering them, giving it to the formulas
│   ├── GridModel.OrderGuess.cs    guessing it from the rows as entered
│   ├── GridModel.Pick.cs          what a cell clicked on is called in the formula being typed (Qty, LAG(Qty), ...)
│   ├── GridModel.Sources.cs       which cells of other rows a formula reads, and what to call a row
│   ├── OrderStatus.cs             what the order bar says and offers
│   ├── SortKey.cs                 what a cell counts as when ordering; month and weekday names
│   ├── GridModel.RowOrder.cs      which columns may build on themselves; what goes by table order
│   ├── Finder.cs                  what Ctrl+F finds in a table or in text, and what Ctrl+H may change
│   ├── GridColumn.cs              record: header + width + format
│   │   ├── ColumnFormat.cs            how a column is shown, and how typed dates are read
│   ├── TextWrap.cs                the lines of the formula bar, and finding a place in them
│   ├── TextLines.cs               line counting / newline normalising helpers
│   ├── CellChangedEventArgs.cs
│   ├── StructureChangedEventArgs.cs
│   ├── TOMLHeredoc.cs             the escape-free TOML value syntax ("HeredocToml")             (~370)
│   └── Formulas/                  the formula engine
│       ├── FormulaSyntax.cs       what makes text a formula; names; the BY and ORDER BY keyword rules
│       ├── FormulaLexer.cs        text -> tokens
│       ├── CaseWords.cs           which tokens are the words of a CASE
│       ├── FormulaNode.cs         the syntax tree (records)
│       ├── FormulaParser.cs       tokens -> tree; also function definitions
│       ├── FormulaValue.cs        the value type (blank / number / text / error) and error codes
│       ├── FormulaEvaluator.cs    tree -> value
│       ├── SqlStatement.cs        a query made by SQL(...), and the answers to them
│       ├── BuiltIns.cs               the registry, and the first 28 ordinary functions
│       ├── BuiltIns.Logic / .Numbers / .Text / .Dates .cs    33 more core functions, by theme
│       ├── FormulaDates.cs           Excel-style date serial numbers
│       ├── FormulaFormat.cs          the formatting behind TEXT(value, format)
│       ├── Analytics.cs           the 22 analytic functions and their algorithms                (~530)
│       ├── FunctionTable.cs       a table's custom functions, validated as a set
│       ├── FormulaEngine.cs       parse cache + function table
│       ├── FormulaRewriter.cs     rewrites column names inside formula text (rename)
│       ├── FunctionCatalog.cs     documentation for every function; "did you mean"
│       └── FormulaHelp.cs         signature help: which call is the caret in; where a picked cell can go
│
└── Data/                          reading and writing: files, SQL, external sources, AI
    ├── GridTomlSerializer.cs      Text view <-> GridModel, using CsToml
    ├── SqliteTableStore.cs        load / save / snapshot a set of tables as a SQLite file       (~370)
    ├── SqlExecution.cs            answers the SQL() queries, step by step
    ├── RowOrders.cs               puts the rows of all tables in order (after loading, a pull, AI edits)
    ├── TableEntry.cs              record: table name + GridModel
    ├── FunctionLibrary.cs         the shared "Library" table: rows -> functions for every table
    └── SampleTables.cs            the example tables, and the 71-function sample library

Execeler.Tests/                   the test project (the folder name is misspelled)
├── Exceler.Tests.csproj           refers to Exceler.Core; compiles every .cs file in the folder
├── FormulaTests.cs                Main, which runs every test class; engine, catalog, help, samples, model
└── ...Tests.cs                    one class per area, such as SqlTests and PersistenceTests
```

---

## 3. Architecture

```
                         ┌───────────────────────────────────────────────┐
   UI layer              │ MainForm                                      │
   (Windows Forms)       │   ├─ GridEditor      (grid control)           │
                         │   ├─ SheetTabBar     (table tabs)             │
                         │   ├─ TextBox         (Text view)              │
                         │   └─ SqlQueryDialog, InputDialog              │
                         └───────────┬───────────────────────┬───────────┘
                                     │ GetCell / SetCell     │ Serialize / Deserialize
                                     │ events                │ Load / Save / Snapshot
                         ┌───────────▼───────────┐   ┌───────▼───────────────────────┐
   Model layer           │ GridModel             │◄──┤ GridTomlSerializer (CsToml)   │
   (no UI, no I/O)       │  cells, columns, caches│   │ SqliteTableStore (SQLite)     │
                         │  ┌─────────────────┐  │   └───────────────────────────────┘
                         │  │ Formula engine  │  │        Persistence layer
                         │  │ parse · evaluate│  │
                         │  │ analytics · fns │  │
                         │  └─────────────────┘  │
                         └───────────────────────┘
```

**Dependencies point downwards.** The model knows nothing about Windows Forms, SQLite or TOML. The persistence classes know the model. The UI knows everything. The compiler enforces the line between the UI and the rest: the model and persistence layers are the `Exceler.Core` project, which has no Windows Forms and can't refer to the app. The line between model and persistence is a convention, as both are in that project. This is why everything below the UI can be tested in a plain console project.

---

## 4. Key concepts

| Concept | Meaning |
|---|---|
| **Document** | One SQLite database file. `MainForm` holds its path (`_currentFilePath`) and a dirty flag. |
| **Table / sheet** | One table in the database, one tab at the bottom, one `GridModel`. Held as the `Tag` of its tab. |
| **Source** | The text a cell holds, exactly as typed. `GridModel.GetSource` / `SetCell`. This is what is saved. |
| **Display** | What the cell shows: the source of a literal (minus the escaping `=` of `==`), or a formula's result. `GridModel.GetCell`. |
| **Formula** | A source starting with a single `=`. `==text` is the literal `=text`. See `FormulaSyntax`. |
| **Column formula** | `GridColumn.Formula`. A cell stored as blank follows it (`GetEffectiveSource`) if the row has any content; it is never copied into cells. `GridColumn.Default`, by contrast, is evaluated once into a row that gets its first content (`ApplyDefaults`, called by the editor and AI edits). See `Model/GridModel.ColumnRules.cs`. |
| **Name and link columns** | `Name` is reserved as a row's title. A link column (`ColumnFormat.Link(table)`) stores a row ID and displays that row's Name; tables are found by `GridModel.TableName`, set in `FunctionLibrary.Apply`. A backlinks column stores nothing and lists the rows linking here (`Model/GridModel.Backlinks.cs`). Multi-links and mutual columns, and editing a link from either end (`PlanLinks`, which returns writes across tables so one undo step covers them), are in `Model/GridModel.LinkLists.cs`. See also `Model/GridModel.Links.cs` and `LinkPicker.cs`. |
| **Row-local reference** | Inside a formula, a column name means *this row's* value in that column. |
| **Analytic function** | A function that looks down a column (`RUNNING_SUM`, `LAG`, `RANK`...). Computed once per call site for the whole table. |
| **Table order** | What decides which row comes first: `GridModel.RowOrder`, a `TableOrder` naming columns, chosen by the user. The rows are really kept in it, so row numbers, the Text view, SQL and exports agree. Null until chosen. |
| **Custom function** | A user-defined function belonging to one table: `price, cost => (price - cost) / price`. |
| **Getting data in and restructuring** | `DelimitedText` parses pasted blocks and CSV; `GridModel.PasteBlock` writes a block and notifies once (`GridModel.Replay` is its undo and redo); `Data/CsvImport.cs` builds a table; `GridModel.ExtractInto` turns a column into a linked table; `AddLinkSummary` writes `CountByID` / `SumByID` column formulas. The window side is `MainForm.Relational.cs`: changes to tables or columns go through `RunReversibly` (see Undo/redo in the grid section). |
| **Library** | A table named `Library` whose rows (`Function`, `Definition`) define functions shared by every table. An ordinary table, not a special store. |
| **Validation** | A named formula in one table that must be true (see below). |
| **Value** | A named formula belonging to one table rather than a row: `Subtotal = COLUMN_SUM(Amount)` (see below). |
| **Two views** | The *Grid* and the *Text* (TOML) view show the same table; `MainForm` keeps them in sync. |

---

## 5. How the main things happen

### Startup

`Program.Main` passes the first command-line argument to the `MainForm` constructor, which builds the menu, tabs and status bar. With a path, `TryOpenFile` → `LoadDatabaseFile` → `SqliteTableStore.Load` (or `TomlArchiveStore.Load`) → `SetTables`, which attaches each model and creates the tabs. Each file opened or saved is noted by `RecentFiles` (`%APPDATA%\Exceler\recent.txt`), which fills **File → Open Recent** (`MainForm.Recent.cs`). With no path, or if that file cannot be opened, `NewDocument` shows a blank untitled file.

### Editing a cell

```
key press                         GridEditor.OnKeyPress / OnKeyDown
  → BeginEdit                     _text = GetSource(cell)  (a formula is edited as typed)
  → ReplaceRange / SetCaret       → AfterCaretMoved → raises EditTextChanged
                                       └→ MainForm.UpdateStatus
                                            └→ FormulaHelp.Describe(EditText, EditCaret, functions)
                                            └→ ShowHelp  (signature in the status bar)
Enter / Tab / click elsewhere     GridEditor.CommitEdit → ApplyEdit(row, col, text)
  → push CellEdit on _undo        (old and new *source*)
  → _looseRow = row               (the row may now belong elsewhere)
  → GridModel.SetCell(row, col, text)
        updates formula counts, drops the row's cached results,
        bumps the generation (see §6), raises CellChanged
  → GridEditor.Model_CellChanged  RefreshRowHeight(row); Invalidate()
  → MainForm.OnModelCellChanged   MarkDirty(); UpdateStatus(); AskForOrder if the formula needs one
leaving the row                   GridEditor.SelectCell → SettleRow → GridModel.PlaceOf / MoveRow
paint                             GridEditor.OnPaint → GridModel.GetCell → (re)evaluates the row if needed
```

### Showing a formula cell

`GetCell(row, col)` → source is a formula → `ResultsFor(row)` returns the row's cached results, or evaluates the row: a `RowScope` is reset to that row and `Cell(c)` is called for each formula cell → `FormulaEngine.GetFormula(source)` (parse cache) → `FormulaEvaluator.Eval(tree)`. References call back into the scope (`Resolve` → `Cell`), which detects cycles. Function calls go to `BuiltIns`, to the analytic path (§8), or to the table's custom functions (§9).

### Saving

`SaveDocument` → `CommitActiveViewToModel` (finishes a cell edit, or applies edited Text-view text) → `WriteCurrentDocument` → `PutTablesInOrder` (asks for the orders nobody has chosen, arranges the rest) → `SqliteTableStore.Save(path, CollectTables(), overwriteTarget)`.

* **Save As to a new name**, or a file that doesn't exist yet: write a complete new database to a temporary file in the same folder, then move it over the target. A failed save never leaves a half-written file.
* **Save to the current file**: rewrite each open table in place, in one transaction. Tables that were deleted or renamed are dropped first. `MainForm._tablesInFile` holds the names last read from or saved to the file, so a table that another program has added since is left alone. A rename that only changes capitals is done with `ALTER TABLE`, as SQLite sees the same name. `CreateSavedSnapshot` applies the same rule.

### The Text view

Switching to *Text* commits any cell edit and fills the text box with `GridTomlSerializer.Serialize(model)`. Typing sets `_textDirty`. Leaving the view (to Grid, to another table, or by saving, adding a column, running SQL...) goes through `SyncTextToModelIfDirty`, which calls `GridTomlSerializer.Deserialize(text, previousModel)`, swaps the new model into the tab's `Tag`, re-attaches events, and gives the grid the new model. A parse failure shows a message and keeps the user in the Text view. Column widths are carried over from the previous model by header name.

### Query with SQL

`OpenSqlDialog` → `SqliteTableStore.CreateSavedSnapshot(currentFilePath, CollectTables())` → an in-memory SQLite connection holding (a copy of the saved file, if any) plus the open tables as `ValueDatabase.Fill` writes them (formulas replaced by results, all-number columns typed `INTEGER` or `REAL`). `SqlQueryDialog` runs statements against that connection only. Nothing flows back.

**AI in the windows.** `UI/AiRequestBar.cs` is the one request box, **Ask AI**, **Copy Prompt**, sample-values box, notice and status that Query with SQL, External Source and Suggest validations all use. A new AI feature should use it, call the built-in service *AI* and the pasted route *your own assistant*, and leave sample values off unless asked.

**Ask AI in Query with SQL** (`Data/SqlAssistant.cs`) posts `DataDictionary.Build` and the question to an OpenAI-compatible endpoint without a key, and puts the reply in the editor unrun. Sample values are left out unless the box is checked. The address and model come from `SqlAssistantSettings` (defaults, or `%APPDATA%\Exceler\ai.json`), never from the open database, so that someone else's file can't redirect the data.

**Suggest validations** (`Data/ValidationAssistant.cs`, `SuggestValidationsDialog.cs`) is a conversation over the same `SqlAssistant.ChatAsync`. The reply is JSON holding the whole list; each validation is tried on a copy of the workbook, unusable ones are sent back (at most twice), and only ticked validations reach the model.

**Reports** (`Data/Reports.cs`, `ReportsDialog.cs`, `MainForm.Reports.cs`) are the rows of an ordinary table named `Reports`, so they need no storage of their own. `Reports.Split` cuts a script into titled statements and `Reports.Run` runs them in order on a fresh snapshot, with `ATTACH` and `DETACH` refused. **Export for Reporting** is `ValueDatabase.Export`: the same tables written to a file.

---

### Run SQL

`SQL()` is an ordinary function that never runs anything while calculating. `FormulaEvaluator.EvalSql` builds a `SqlStatement` and hands it to an `ISqlHost` (the row scope), which asks `TableLinks.Sql` (`SqlResults`): either the stored answer comes back as a normal value, or the query is noted as waiting and the result is `#SQL?`. To the evaluator that is an error value; what is shown asks `GridModel.IsWaiting` (or `ValueResult.Waiting`) first, so that it is gray and not counted with the errors. Answers are keyed by step, text and typed parameter values, live only in memory, and are cleared when another document is loaded. `STEP` is parsed like `BY`, only inside `SQL(` (`FormulaSyntax.IsStepKeyword`).

`SqlExecution.Run` writes nothing to the models:

1. Clear the answers and calculate everything, which collects the waiting queries.
2. Load the **calculated values** into a `:memory:` database (`ValueDatabase.Fill`: all-numeric columns are `INTEGER` or `REAL`), with an authorizer that allows only reading.
3. Run the waiting queries of the lowest step, store their answers, and repeat from 1 until none are waiting. Queries that depend on other answers appear in a later round.

---

### Pull an external table

`ExternalSource` (`Model/ExternalSource.cs`) holds a table's `[external]` settings; `GridModel.External` carries it, the Text view reads and writes it, and `table_meta` stores that same TOML in section `external`. `MainForm.External.cs` resolves each source, and runs `ExternalPull.RunAsync` (fetch all at once, `Apply` each table as it arrives, after any it links to) on a copy of the workbook, off the UI thread, behind the modal `PullDialog`.

`ExternalPull.Apply` changes nothing. It copies the workbook (`AiEdits.Copy`), reads the text into fields and rows (`Data/FeedReader.cs`), merges into a clone of the table by key, sorts, gives out IDs, then compares validation failures before and after. The window puts the returned models in place through `RunReversibly`, so Ctrl+Z works.

To add a format, add it to `ExternalSource.Formats` and give `FeedTransform.Body` or `FeedReader` a way to read it. JSON and XML become rows only through the source's query (`transform`), which `Data/FeedTransform.cs` runs in an in-memory SQLite database that may only read; CSV (parsed by `Model/DelimitedText.cs`, as file import does) and TOML are rows already. `ExternalPull.Preview` gives `ExternalSourceDialog` its preview.

---

## 6. The model: `GridModel`

`Model/GridModel.cs`. Public, sealed, UI-free.

### Data

| Field | Holds |
|---|---|
| `_columns` | `GridColumn(Header, Width)` records |
| `_rows` | `List<List<string>>`: the **source** of every cell |
| `_rowHeights`, `_rowLines` | user-set row heights; cached line counts for rows *without* formulas |
| `_formulaCounts`, `_columnFormulaCounts` | formula cells per row / per column (kept up to date on every change) |
| `_results` | per row: a `RowResult` (computed cells, whether the row used analytics, the generation, its line count), or `null` |
| `_engine` | `FormulaEngine`: parse cache + the table's function table |
| `_vectors`, `_computing`, `_cycles`, `_refusedOffsets` | cached analytic results, and the bookkeeping that detects analytic cycles |
| `_generation` | a counter bumped by anything that can change an analytic result |
| `_exactNames`, `_foldedNames` | column-name lookup (exact first, then ignoring case), rebuilt on column changes |

### API at a glance

| | |
|---|---|
| Structure | `AddColumn`, `InsertColumn`, `RemoveColumn`, `RenameColumn`, `AddRow`, `InsertRow`, `SetColumnWidth`, `SetRowHeight`, `BeginUpdate` / `EndUpdate` |
| Cells | `GetCell` (display), `GetSource`, `SetCell`, `IsFormula`, `GetCellError`, `GetFormulaCount`, `CountFormulasReferencing` |
| Layout | `GetRowLines`, `GetRowHeight` |
| Functions | `FunctionDefinitions` (the table's own, saved with it), `SetFunctionDefinitions(...)` → list of problems; `SetSharedFunctionDefinitions(...)` (the library's, not saved with the table); `EffectiveFunctionDefinitions` (both, for help) |
| Events | `CellChanged(Row, Column)`, `StructureChanged(ColumnsChanged, FirstChangedRow, ColumnSchemaChanged)` |

`BeginUpdate`/`EndUpdate` batches structure notifications; always use them when loading many rows.

### Caching and invalidation

| Change | What is dropped |
|---|---|
| `SetCell` | That row's cached results; `Touch()` |
| `AddRow` | `Touch()` |
| `InsertColumn`, `RemoveColumn`, `RenameColumn` | Every row's results; `Touch()` |
| `SetFunctionDefinitions` | Every row's results; the evaluation scope; `Touch()` |

`Touch()` bumps `_generation` and clears `_vectors`. A cached row remembers whether it **used analytics** and the generation it was computed in; it is valid if it used none, or if the generation still matches. So an edit invalidates, lazily, exactly the rows that could have been affected by other rows, and rows that only read their own cells stay cached. Row-local rows are never re-evaluated because of an edit elsewhere.

`RowScope` (a private nested class) evaluates one row at a time. It is reused (`Reset(row)`) to avoid allocating per row, and implements both `IReferenceResolver` (column names) and `IAnalyticHost` (analytic lookups). It also does the **same-row cycle detection**: each cell is *unvisited / in progress / done*; reaching an in-progress cell produces `#CYCLE!` with the path (`A -> B -> A`).

### Row heights

Rows without formulas keep their line count eagerly (`_rowLines`). A row with formulas measures itself when it is evaluated (`ResultsFor(row).Lines`), because its height depends on results. `GetRowLines` picks the right source. Consequence: when an edit changes another row's *multi-line analytic result*, that row's height catches up at the next relayout rather than instantly. Operations that can change heights anywhere (`RemoveColumn`, rename, function changes) report "first changed row = 0" when formulas exist.

### Renaming a column

`RenameColumn` rewrites formulas **before** changing the header (names must be resolved against the old headers), using `FormulaRewriter`, which works on token positions so the user's spacing is preserved. It raises `StructureChanged` with `ColumnSchemaChanged` only if some formula text actually changed (that is what clears the grid's undo history).

---

### Validations

`GridModel.Validation.cs`. `SetValidationDefinitions` keeps every validation as written and returns only syntax problems (the Text view reports those; loading ignores them). `GetValidationReport()` evaluates each validation with a `RowScope` on every row holding something other than its ID, and caches the report against `_generation`, so the UI can ask on every status update and repaint. A validation that only reaches columns through whole-column totals (`IsWholeTable`) is evaluated once and marks no rows. An unknown name makes the validation *cannot be checked*. Because validations depend on functions without any cell holding a formula, function changes recalculate when `DependsOnFunctions`, not just when there are formula cells. `RenameColumn` rewrites them.

**Suggesting them** (`GridModel.ValidationGuess.cs`). `SuggestValidation()` gives the one to ask about next, or null. A guess needs both the name of the column and its data to agree, and at least 20 filled rows; a few exceptions are allowed and shown, since they may be mistakes, and such guesses go first. The rows are found by running the suggested formula itself, so the bar and the banner can't disagree. That is the slow part, so it is done only for the guess about to be shown. The number of answers a table is asked for is limited to the natural logarithm of its filled cells. A no is `GridColumn.Declined`, written as `declined` with the column's other settings, so it follows the column through renaming, copying and saving. `OrderStatus` adds the question to the bar only when it has nothing left to say about the order.

The UI reads the report in three places: `ValidationBanner` (from `MainForm.UpdateStatus`), the red row headers in `GridEditor.OnPaint`, and `MainForm.ConfirmSaveDespiteFailures` before a save.

---

### Named values

`GridModel.Values.cs`. `EvaluateValue(name)` parses the formula like a cell's and evaluates it in a `ValueScope`, which has no current row: a name is another value (a column is an error), and the only analytic calls accepted are whole-column totals without `BY`. So the "columns only inside totals" rule is enforced by evaluation itself. `LookupByID` and `SQL()` go through the same host methods as cells; `CalculateAll` evaluates every value so that `SqlExecution` sees their waiting queries.

In a `RowScope`, a name that is not a column is looked up as a value, and the row is then marked like one that used an analytic function, so it is recalculated when other rows change. Results are cached in `_valueCache`, which is cleared wherever the analytic vectors are (`Touch`, `SyncLookups`). `_valueStack` detects loops, and every member of a loop is given `#CYCLE!` whichever was asked first.

## 7. The formula engine

`Model/Formulas/`. Everything here is `internal`.

### Pipeline

```
source text ──► FormulaLexer ──► tokens ──► FormulaParser ──► FormulaNode tree ──► FormulaEvaluator ──► FormulaValue
 "=Qty*[Unit price]"            (spans kept)                  (ParsedFormula)       (+ IReferenceResolver,   (number/text/
                                                                                       IAnalyticHost,         blank/error)
                                                                                       FunctionTable)
```

### Syntax

```
expression  = or [ "?" expression ":" expression ]   becomes IF(c, a, b)
or          = and { "OR" and }                  becomes OR(a, b)
and         = comparison { "AND" comparison }   becomes AND(a, b)
comparison  = concat  { ("=" | "<>" | "!=" | "<" | "<=" | ">" | ">=") concat }
concat      = additive { "||" additive }
additive    = term { ("+" | "-") term }
term        = power { ("*" | "/") power }
power       = unary [ "^" power ]               right-associative; unary binds tighter (so -2^2 = 4)
unary       = ("-" | "+") unary | primary
primary     = number | "text" | name | [bracketed name] | call | lookup | case | "(" expression ")"
case        = "CASE" [ expression ] { "WHEN" expression "THEN" expression } [ "ELSE" expression ] "END"
                                              becomes IFS(...), or SWITCH(...) with a value; at least one WHEN
lookup      = ("LookupByID" | "SumByID") "(" expression ")" "." (name | [bracketed name])
call        = ident "(" [ args ] [ "BY" expression ] [ "ORDER" "BY" key { "," key } ] ")"
key         = expression [ "ASC" | "DESC" ]
```

* What a token **is** depends only on how it is written, never on which columns exist: a letter/underscore start is a name (or a function if `(` follows), `[...]` is always a name, quotes are text, digits are numbers. A typo can therefore never silently become a literal; it becomes `#NAME?`.
* `BY` is a keyword only inside a call, directly after an argument or first in the list with a key after it. Everywhere else it is a column name. `FormulaSyntax.IsByKeyword` implements this and is shared by the parser and the rewriter so they cannot disagree. `FormulaHelp` has its own tolerant version (it must work on half-typed text).
* `ORDER` is a keyword only before `BY`, after a complete argument or `BY` key, or first in a call without arguments; `ASC`/`DESC` only at the end of an order key. So `RUNNING_SUM(Order BY Region)` still means a column called Order. See `IsOrderKeyword` and `IsDirectionKeyword`, also shared with the rewriter. (`FormulaSyntax.IsOperatorKeyword`, shared with the rewriter); elsewhere they are column names.
* `CASE`, `WHEN`, `THEN`, `ELSE` and `END` are told from columns of those names by `CaseWords.Mark`, once, at the end of tokenizing. They get token kinds of their own, so nothing after the lexer has to ask. `WHEN` to `END` are words only after a complete value inside a `CASE`, where a column can't stand; `CASE` only where a value can start and another follows, which used to be a syntax error, so no older formula changed its meaning. `QuoteColumnName` always brackets a column called Case. There is no node for it: the parser makes an `IFS` or `SWITCH` call, which don't nest, with a blank for a missing `ELSE`. `FormulaHelp.ReadCaseWord` is the tolerant version for half-typed text.
* `LookupByID(id).Column` parses to a `LookupNode`. `Model/TableLinks.cs` holds the tables that can see each other (`MainForm.RefreshLibrary` keeps it current), indexes rows by ID, carries a version number bumped by every change so that rows which looked elsewhere are recalculated, detects cycles, and rewrites `.Column` names on rename.
* Depth is capped (`FormulaParser.MaxDepth` = 128, tracked per node as `FormulaNode.Depth`) so evaluation can't blow the stack, however hostile the formula.
* Parse errors don't throw out of the parser's API: `ParseCell` returns a `ParsedFormula` holding either a tree or an error message with a position. `ParsedFormula` also lists the distinct names it references and every call it contains.

### Values and rules (`FormulaValue`)

A value is **blank, number, text or error**; an error carries a code (`#PARSE!`, `#NAME?`, `#VALUE!`, `#DIV/0!`, `#NUM!`, `#CYCLE!`) and a human explanation (`Detail`).

* A literal cell's text becomes a number if it parses as one (invariant culture, finite), else text. The original text is kept, so `007` passes through unchanged.
* Arithmetic: blank = 0; numeric text counts; other text → `#VALUE!` naming the value; an error operand is returned as is (errors spread).
* Comparisons: numbers (and blanks) compare numerically; if either side is text, both compare as text ignoring case. They produce 1 or 0. There is no boolean type.
* Numbers display with `G15`; `-0` shows as `0`; infinities and NaN become `#NUM!`.

### Evaluation

`FormulaEvaluator.Eval(node)` is a switch over node types. `EvalCall` resolves a name in this order: **analytic** → **built-in** → **custom**; anything else is `#NAME?` with a "did you mean". Built-ins receive their arguments *unevaluated* (`BuiltInImpl(FormulaEvaluator ev, IReadOnlyList<FormulaNode> args)`) so they choose what to evaluate: `IF` evaluates only the branch it takes, and `IFERROR` evaluates its fallback only on error. The evaluator exposes `TryNumber` / `TryText` helpers that evaluate and coerce an argument, handing back the error to return on failure.

### `FormulaEngine`

Owns the parse cache (keyed by exact source text, capped at 50,000 entries, so thousands of identical cells parse once) and the current `FunctionTable`. It creates evaluators. Because `ParsedFormula` objects are shared by every identical cell, a call node in a cached tree is a stable identity for *a call site*, which the analytic cache relies on.

---

### Core functions, dates and TEXT

`BuiltIns` is a `partial` class: the registry and the first 28 functions are in `BuiltIns.cs`, and the 34 added ones are grouped by theme in `BuiltIns.Logic.cs` (IFS, SWITCH, CHOOSE, ISTEXT), `.Numbers.cs` (ROUNDUP/DOWN, EXP, LN, SIN, COS, ATAN2, COUNT, COUNTA, PRODUCT, MEDIAN, STDEV, VAR), `.Text.cs` (FIND, SUBSTITUTE, REPT, PROPER, EXACT, CHAR, CODE, TEXT, TEXTJOIN, URLENCODE) and `.Dates.cs` (DATE, DATEVALUE, YEAR, MONTH, DAY, WEEKDAY, TODAY). Rounding in a direction goes through `decimal`, so `ROUNDUP(2.3, 1)` is 2.3 and not 2.4.

* **Dates** are Excel serial numbers (days since 1899-12-30, from 1900-03-01 on). `FormulaDates.TryRead` accepts a number or ISO text (the arithmetic and comparison operators read ISO text the same way; functions that total a column don't); `DATE` normalises months and days that overflow (day 0 is the end of the previous month) and counts years 0-1899 from 1900, as Excel does.
* **`TEXT`** is `FormulaFormat.Text`: sections split on `;`, a number format with one block of digit places (`0 # , .`, `%`, quoted and escaped literals), or a date format (`yyyy mm dd hh ss AM/PM`, where `m` is minutes next to hours or seconds). Numbers use decimal rounding; values beyond decimal range keep 15 significant digits.
* `FormulaErrors.NotAvailable` (`#N/A`) is used by `IFS` and `SWITCH`.

### Safety limits

Because custom functions can be nested and can take expressions (section 9), the evaluator has two guards, both thread-static and shared by every evaluator on the thread (evaluators nest, for example inside an analytic function): at most 250 nested evaluations, and at most 200,000 node evaluations per top-level evaluation (`FormulaEvaluator.BeginWork()` is called when a cell, or an expression fed to an analytic function, begins). Either limit gives an ordinary `#VALUE!` with an explanation. They exist because a lazily-evaluated argument is evaluated on top of the current stack: a pathological definition once overflowed the stack, which would have killed the process.

## 8. Analytic functions

`Analytics.cs`, plus `GridModel.GetAnalyticVector`.

**Problem.** `RUNNING_SUM(Amount)` at row *r* depends on rows 0..*r*. Evaluating it per cell would be O(n²), and a table-wide dependency graph at cell level would be heavy.

**Solution.** An analytic call is evaluated **once for the whole table** into an `AnalyticVector` (one result per row), the first time any row asks for it. Every cell with the same call site then just reads its row from the vector.

```
cell formula  =RUNNING_SUM(Amount BY Region)
   RowScope.Lookup(call, function)
      └─ GridModel.GetAnalyticVector(call, function, ownerColumn)
            ├─ InTableOrder: no ORDER BY of its own? → the same call with the declared order
            ├─ cached in _vectors?  → return
            ├─ already in progress? → cycle: return a uniform #CYCLE! vector (and mark the outer computation)
            ├─ LAG/LEAD with ORDER BY → RefusalOf(call), then AnalyticCompute.Prepare: an OffsetVector
            └─ AnalyticCompute.Run(function, call, rowCount, evaluateAt)
                  evaluateAt(expr, row) = scratch RowScope.Reset(row); Evaluate(expr)
```

`AnalyticCompute.Run`:

1. `CheckArguments` validates the argument count and that LAG/LEAD offsets, MOVING windows and RANK orders are **literal** numbers (they shape one shared calculation). A problem becomes a uniform `#VALUE!` vector with a usage message.
2. `BuildGroups` splits rows into partitions by evaluating the `BY` expression per row and keying equal values together (numbers by value, text upper-cased, blank together). Rows whose key is an error get that error and belong to no group. With `ORDER BY`, `Arrange` first sorts the rows, and the groups are filled in that sequence, so the algorithms below don't know about ordering.
3. The argument expression is evaluated for every row; `Prepare` classifies each value as blank / usable / error, and for numeric aggregates turns non-numeric text into an error.
4. Per group, the algorithm for the function kind runs in **O(m)** (or O(m log m) for `RANK`):
   * running and column aggregates accumulate; the first error sticks;
   * moving windows slide: sums by adding the entering and removing the leaving value, min/max with a monotonic queue;
   * `RANK` sorts the numbers and binary-searches (competition ranking: 1, 2, 2, 4).
5. Sums use a compensated sum (`Sliding`, Neumaier's variant of Kahan summation), so adding and removing large and small values stays exact enough for 15-digit display.

**Defaults when there is nothing to aggregate:** sum and count show 0; average, min and max show blank.

**Cycles.** Acyclicity of analytic dependencies is **column-level**: a call whose argument (directly or through other formulas) depends on the call itself yields `#CYCLE!` for every row of that call. The marker is `_computing`, the calls being computed, plus `_cycles`, which lets the *outer* computation turn its whole vector into the cycle error.

**Recurrences** (`LAG(Balance ORDER BY Date) + Amount` in Balance) are the exception. `OffsetVector` evaluates the argument row by row in the stated order, only as far as asked, so on each row everything before it is known. It always goes forward instead of recursing from a row to the one before, so the nesting doesn't grow with the table. Whether a loop qualifies is decided **from the formulas, before calculating**: `GridModel.RefusalOf` builds the graph of columns, named values and analytic calls, finds its strongly connected parts, and accepts one only if every call in it is a `LAG` (or every one a `LEAD`) with the same `ORDER BY`, a non-zero offset, and keys outside the loop. Finding out during evaluation made results depend on which cell was asked for first. The rule is stricter than it has to be: it looks at columns, not at which rows really hold the formulas.

**Table order.** Formulas normally have no `ORDER BY`. `GridModel.InTableOrder` turns such a call into one with the order declared for the table (and its `Separate` columns as `BY`, if the call has none), so everything above applies unchanged; the new node is cached, because a node identifies a call site. The order is thus taken from the data on every calculation, never from where the rows are stored. While no order is declared, calls go by the stored rows and recurrences are refused. `FunctionsInTableOrder` lists the functions affected; the order bar gets an orange mark for them, and `ExternalPull.OrderWarning` has a pull confirmed when it reorders existing rows.

**Scale (measured):** 50,000 rows with six analytic columns load in ~35 ms, lay out in ~0.4 s, and an edit plus repaint costs ~0.2 s. Every edit discards all vectors, so cost grows with rows × analytic call sites.

**Inside custom functions:** `RowScope` is the only analytic host, so a custom function that uses an analytic function is not called but expanded into the caller's formula (see section 9).

---

## 9. Custom functions and the shared library

### Defining and validating

`FunctionTable.Build(definitions, problems)` builds a table's callable functions from `(name, definition)` pairs. It checks each name (identifier, not built-in or analytic, unique ignoring case), parses `params => body`, checks bodies (only parameters may be referenced, never columns; calls must exist with the right argument count; `BY` only on analytic calls), finds recursion by depth-first search over the call graph, and finally marks `UsesAnalytics`. Invalid functions **stay in the table** with an `Error`, so their text survives a save, and calling one gives `#NAME?` with the reason. `GridModel.SetFunctionDefinitions` keeps *all* definitions as given and returns the problem list: the TOML path throws it at the user (they are editing), the SQLite path ignores it (loading must never fail because of a function).

### Two ways to call

* **By value** (the default). The arguments are evaluated in the caller's scope, then the body is evaluated with a `ParameterScope` and a fresh evaluator (call depth + 1, capped at 32).
* **By expansion**, for a function whose body uses an analytic function, directly or through another custom function (`CustomFunction.UsesAnalytics`). `COLUMN_SUM(x)` must evaluate `x` for every row, so `x` has to be the argument *expression*, not one row's value. `FunctionTable.Expand(call, function)` substitutes the argument trees for the parameters (`Substitute` rebuilds only the parts containing a parameter and shares the rest), and the result is evaluated in the caller's scope. The expansion is **cached per call site** (by node identity), which matters: an analytic result is cached by the identity of its call node, so a fresh tree per cell would recompute the whole column per cell. The cache lives in the `FunctionTable`, which is replaced whenever functions change, so it invalidates itself. Expansions deeper than 200 levels or larger than 20,000 nodes are refused (`too complex`), and the guards in section 7 stop anything nested at run time.

Arguments of an expanded function are evaluated lazily and once per use, which is cheap for ordinary expressions and is why the guards exist.

### The shared library

`Data/FunctionLibrary.cs`. A table named `Library` (`FunctionLibrary.TableName`, matched ignoring case and surrounding spaces) with columns `Function` and `Definition` defines functions for every table. It is an **ordinary table**: nothing about it is special in storage, in the Text view, or in the grid, which is why no new persistence was needed.

* `FunctionLibrary.Read(model)` turns rows that have both a name and a definition into `(name, definition)` pairs (reading *source* text, so a definition is never evaluated).
* `FunctionLibrary.Apply(tables)` reads the library table, if there is one, and gives the result to every table (the library table included, so its own examples work) through `GridModel.SetSharedFunctionDefinitions`, which rebuilds that table's function table (own definitions first, then shared ones they don't override) and recalculates only if the shared set actually changed.
* `MainForm.RefreshLibrary()` calls `Apply(CollectTables())` after anything that can change the answer: loading or creating a document, creating or deleting a table, a rename (deferred with `BeginInvoke`, because the tab takes its new name after the rename handler returns), the Text view replacing a model, and any cell change in the library table itself (`IsLibraryModel`).
* Shared definitions are not part of a table: they are not in its `FunctionDefinitions`, its `[functions]` section or `table_meta`. Only the table's own functions are saved with it. Problems in a shared definition are not reported to the table that borrows it; they surface where the function is called.

## 10. Help for the user: catalog, signature help, error messages

### `FunctionCatalog`

One `FunctionInfo` per built-in and analytic function: category, parameters (`ParameterInfo(Name, Optional, Repeats)`), whether it accepts `BY`, a summary and a working example. `FormatSignature` builds the usage line (`LAG(expr [, n] [, default] [BY key])`) split into *before / active / after* so a UI can emphasise the argument being typed.

The catalog is the single source for: the status-bar signature help, error-message usage lines, the sample **Function reference** table, and the user guide's function tables. **Tests keep it honest** (§15): every function in code has an entry and vice versa, argument counts agree with the code, and *every example is executed*.

Habits from spreadsheets get their own messages: `GridModel.DescribeUnknownColumn` for an address (`A1`), `FormulaParser.Unexpected` for a range (`A1:A3`), and `FormulaHelp.DescribeLoneColumn` for `SUM(Qty)`, which is not an error but gives one row's value.

`Suggest` / `DidYouMean` use edit distance (a few edits for longer names; a prefix match; nothing for names under 3 letters) and feed the `Unknown function` and `Unknown column` messages.

### `FormulaHelp`

`FindCall(text, caret)` is a deliberately forgiving scanner (not the parser, which would reject half-typed text). It tracks parentheses, skips text and `[bracketed names]`, counts commas per call frame, notices `BY`, and returns the **innermost function call around the caret** and the argument index. `Describe` turns that into a `SignatureHelp(Before, Active, After, Summary)` for built-in, analytic or custom functions, or for a `CASE` that has no `END` yet if that is further in, or a "not a function, did you mean" message for an unknown name.

### Error messages

Messages are written to teach: argument-count errors end with `Usage: ...`; unknown names get suggestions; a function written without parentheses is told how to call it. The detail string rides along on the `FormulaValue` and is stored per cell as `CellResult.Error`, which the status bar and hover tips display.

---

## 11. Persistence

### SQLite: `Data/SqliteTableStore.cs`

| Method | Purpose |
|---|---|
| `Load(path)` / `Load(connection)` | Read every table into a `GridModel` (all values as text), plus each table's custom functions from the metadata table |
| `Save(path, tables, overwriteTarget)` | Write tables (see §5 for the two modes) |
| `CreateSavedSnapshot(path, tables)` | In-memory copy for SQL: a backup of the existing file, then the open tables' calculated values (`ValueDatabase.Fill`) |
| `OpenConnection(path, readOnly)` | Shared connection factory |

* **Cells are saved as source** (`WriteMode.Source`), so a formula is stored as `=Qty * [Unit price]` in a `TEXT` column. **Snapshots use `WriteMode.Values`** (computed results), because SQL over formula text would be meaningless.
* **Metadata table `table_meta`**, deliberately generic (not branded):

  ```sql
  CREATE TABLE table_meta (table_name TEXT NOT NULL, section TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL,
                           PRIMARY KEY (table_name, section, key)) WITHOUT ROWID
  ```

  The sections are `columns` (key = column name, value = the inline table used in the Text view), `functions`, `values` and `validations` (key = name, value = formula text). Section `row_order` (key = `config`) holds the declared order of the rows as its `[order]` text. Section `order` (key = `position`) holds the tab order, written only when it differs from the order of the tables in the database, which updating a file in place can't change. It is created **only when there is one of these to store**, so ordinary files stay clean. `GetMetaTableState` classifies an existing table of that name as *Missing / Ours / Foreign* by checking its column names; a foreign table with the same name is treated as an ordinary sheet and never touched (and saving custom functions then fails with an explanatory `InvalidOperationException`, which `MainForm` shows). Saving rewrites only the written tables' rows and removes rows of tables that no longer exist.
* The metadata table is hidden from the sheet list on load, but only when it is "ours".
* **Other programs' databases.** A file written from scratch gets `PRAGMA application_id` `0x584C5253`. `IsExcelerFile` accepts that mark or the `.xlrs` / `.xlrz` extension; for anything else `MainForm.Foreign.cs` warns on open and asks before saving in place. Saving in place never adds the mark.
* Loading is **lenient**: a broken function definition is kept as written and never prevents the file from opening.
* **ID column** (`Model/RowIds.cs`): `RowIds.Ensure` adds a last column `ID` if there is none and fills blank cells with random version 4 GUIDs from `RandomNumberGenerator`. `MainForm` calls it before a save and after applying edited text (`RefreshTextViewInPlace` then shows the new IDs without moving the caret from its row); loading, opening the Text view and SQL snapshots don't. When the appended ID column is all the stored table lacks, `Save` uses `ALTER TABLE ... ADD COLUMN` rather than recreating the table.

### TOML: `Data/GridTomlSerializer.cs` + `Model/TOMLHeredoc.cs`

* **Column formats are display and entry only.** `GridModel.GetDisplay` is for the grid; `GetCell` (formulas, SQL, saving, export) stays unformatted. `GridModel.ShowsNumber` decides what is drawn on the right: what formulas take as a number, and dates in a date column. `ColumnFormat.ToStored` runs only where the user types or pastes into the grid. Nothing is validated.
* **Writing** is hand-rolled: optional `[columns]`, `[order]`, `[functions]`, `[values]` and `[validations]` tables, then one `[[rows]]` block per row, one `header = value` line per cell, each written by `HeredocToml.AppendKeyValue`.
* **`HeredocToml`** writes the plainest value form that needs **no escape sequences** (`"..."`, then `'...'`, then a `<<EOT ... EOT` block). That block is *not* real TOML, so `ExpandHeredocs` rewrites them to ordinary strings before the text reaches the parser.
* **Reading** registers a private `GridModelTomlFormatter` with CsToml. It discovers columns from the keys used in the rows, reads `[functions]` (as a table node, or an inline table), applies functions *before* adding rows, then adds the rows. Formula text is just a string value. A bad `[functions]` entry throws `FormatException`; a bad *formula* does not (the cell shows an error).
* `FormatErrorMessage` turns CsToml's exceptions into a user message with line numbers.

| Text | SQLite |
|---|---|
| `[[rows]]` blocks | table rows |
| `header = value` | a `TEXT` column named `header` |
| `[functions]` | rows of `table_meta` with `section = 'functions'` |
| `[order]` | the row of `table_meta` with `section = 'row_order'` |
| formula `=Qty * 2` | the string `=Qty * 2` |

### AI export and edits: `Data/WorkbookExport.cs` + `Data/AiEdits.cs`

* **Export** is one text: `Data/AiGuide.cs` (language and formats; the function list comes from `FunctionCatalog`), then each table as its Text view under a `#=== table: name ===` line, with errors, `SQL()` answers, values and failing validations as comments, then the request. Unused rows at the bottom of a sheet are left out.
* `AiTopics` marks the optional parts of the guide (the check boxes in `AiWizardDialog`); `AiGuide.Build` names what it left out.
* **Import** reads `[[edit]]` entries (TOML, heredocs allowed) and applies them to clones (`GridModel.Clone`, in `Model/GridModel.Editing.cs`) that have their own `TableLinks`. Any bad edit rejects the batch. It then runs the queries on copies of before and after, and reports the errors that are new.
* `MainForm.Ai.cs` and `AiWizardDialog.cs` are the UI. The wizard (request, reply, review) uses `AiRequestBar` for **Ask AI** and **Copy Prompt**, keeps the conversation with the built-in service for follow-ups, and confirms before the workbook is first sent. The checked result's tables replace the open ones.
* The operations are listed in `AiGuide`; keep it in step with `AiEdits`.
* `[external]` is exported with `ExternalSource.RedactedSource()`, never the raw source. `set_external` changes only the settings it is given, and a source sent back in its redacted form keeps the real one.

---

## 12. The UI layer

### `MainForm`

The coordinator. It owns the menu bar, a `TabControl` for the *Grid / Text* views, the `SheetTabBar`, the status bar, and the file lifecycle (`_currentFilePath`, `_isDirty`, `_textDirty`). Notable pieces:

* `CurrentModel` is the selected table tab's `Tag`. Models are attached to `MainForm` through `AttachModel` / `DetachModel` (subscribing `CellChanged` to mark the document dirty and refresh the status).
* `CommitActiveViewToModel`, `TryCommitAndGetActiveModel` and `SyncTextToModelIfDirty` make sure whichever view is active is flushed to the model before operations that need it (save, add column, run SQL).
* Column commands (`PromptAndInsertColumn`, `RenameColumn`, `PromptColumnSettings`, `DeleteColumn`) validate names, then call the model inside `RunReversibly`. `DeleteColumn` warns about formulas that refer to the column.
* **The order of a table** (`MainForm.Order.cs`). `UpdateOrderBar` shows `OrderStatus.Of(model)` in the `OrderBar` above the grid: a row of `OrderPart`s (labels, columns with an arrow, notes, links), kept short because it is always in sight; sentences go in the tip. `AskForOrder` opens the `OrderDialog` once per table when a formula that goes by the rows is entered; `PutTablesInOrder` asks for the rest before a save. Once the order is settled the same bar suggests validations (see [Validations](#validations)). Another program's own file, saved in place, is left alone. Declaring goes through `RunReversibly`.
* **Status bar.** `UpdateStatusText` sets the position and hint (for a formula cell, its error or the rows it reads; the formula is in the formula bar). `UpdateStatus` additionally asks `FormulaHelp.Describe` while a cell is being edited and shows the result with `ShowHelp`: three adjacent labels (before / **active** / after) because one label can't mix fonts. The hint is a `HintLabel`, which cuts off the end of a long one and shows it whole in a tip.

### `GridEditor`

A custom control that draws everything itself, so it can handle large tables, multi-line cells and per-cell colours. Sections (they are marked with banner comments in the file):

* **Layout and scrolling.** Column left-edges and row tops are precomputed arrays (`_colLeft`, `_rowTop`); `RecalcColumns` / `RecalcRows(first)` refresh them from the model. Row heights come from `GetRowLines`, up to `MaxAutoLines`, unless set by the user.
* **Painting.** Only visible rows and columns are drawn. Formula cells use `Theme.FormulaText`, error cells `Theme.ErrorText`; a column with formulas gets an `ƒ` in its header (`GetFormulaCount`).
* **Several cells** (`GridEditor.Selection.cs`). A block around the current cell, as two corners in *positions* on the screen, so a sorted or filtered table never has a hidden row in it. The current cell stays the one that is typed into. `SelectCell` lets go of the block, and so does anything that changes how many rows show, their order, or the columns; `MoveTo(keepBlock)` is how Enter and Tab stay inside. What is done to it takes a list of table rows and is in `Model/GridModel.Block.cs` (`ClearCells`, `FillCells`, `Summarize`, `RemoveRows` / `RestoreRows`). `SelectionChanged` updates only the status text.
* **The current cell and editing.** One current cell. The *in-cell editor* is also hand-drawn: `_text`, `_caret`, `_anchor`, scrolling inside the cell, multi-line support. `AfterCaretMoved()` is the single place all text and caret changes funnel through; it raises `EditTextChanged`.
* **The formula bar** (`UI/FormulaBar.cs`, `GridEditor.Bar.cs`) is a second view of this editing, not an editor: it paints `EditText`, the selection and the caret, and passes clicks on (`EditInBar`, `PlaceCaret`). It never takes the focus, because the grid commits when it loses it, and so every key, picking cells and undo work without code of their own. `_editingInBar` only says where the caret is drawn, and that Up and Down go by the bar's lines (`StepInBar`).
* **A cell in a window** (`CellTextDialog`, `MainForm.EditCellInWindow`). Opening a window takes the focus, which would commit the edit, so `SetEditAside` keeps it as a `Draft` first. OK goes through `SetCurrentCell`, like typing; Cancel goes on with the draft (`ResumeEdit`).
* **Source cells.** The cells that the selected formula reads in other rows are outlined (`GridModel.SourcesOf`). The rows come from the vectors the results came from (`AnalyticVector.SourceOf`), so the outline can't disagree with the value. This, the "Calculated by / Shown by" of the order bar and the blue row numbers exist because the grid may show the rows in another order than formulas go through them.
* **New tables** have columns `Column1` to `Column10`, not letters, which would suggest addresses. `ExternalPull.IsPlaceholder` recognises them (and the `A` to `J` of older files) so that a first pull can replace them.
* **Picking cells.** While a formula is typed, a click (`TryPick`) or an arrow key (`PickNeighbour`) writes a cell's name. `FormulaHelp.FindPick` says whether a name can go at the caret, and `GridModel.PickFor` what to write, counting rows as `LAG` does in the declared order. `_picked` remembers the text written, so that the next pick replaces it; any other change of text or caret ends that.
* **Undo/redo.** Two stacks of `Step`s: cell changes within one row (holding **source** text), changes to a block (`Pasted`: a paste, clear or fill, replayed by `GridModel.Replay`, which notifies once, not per cell; `Area` is selected again), an inserted row, deleted rows, or rows moved to their places. A `Chained` step is undone and redone along with the one before it. Each step knows its table, and undoing one of another table shows that table first (`ShowTable`). An ID column appended by `RowIds.Ensure` leaves the steps alone; any other column-schema change clears them.
* **Undoing everything else** (`MainForm.Undo.cs`, `Model/ChangeHistory.cs`). A change to columns, tables, values, functions, validations or sources goes through `RunReversibly(label, change)`. It first keeps a `Snapshot`: clones of all tables, plus the grid's steps so far, pointed at the clones. The grid starts afresh, so its steps are always the ones since the last such change. Ctrl+Z empties them first, then returns to the snapshot and hands its steps back; Ctrl+Y does the reverse. **A change that goes neither through the grid nor through `RunReversibly` is passed over by Ctrl+Z and lost.** At most 20 snapshots are kept.
* **Keeping rows in order.** A changed row is `_looseRow` until the user leaves it, so that it isn't pulled away while being filled in; `SettleRow` then moves it. Whatever changes many rows calls `ArrangeRows`. Undoing leaves rows where they were, and the order bar offers to put them right.
* **Clipboard.** `CopyCell` puts the *display* on the clipboard for other programs, and remembers the *source* together with the clipboard's change counter (`GetClipboardSequenceNumber`). `CopyBlock` does the same for several cells, which other programs get from `DelimitedText.Write`. `Paste` uses what it remembers only if nothing else was copied since, so pasting a formula into another cell of the grid keeps it a formula.
* **Hover tips.** A timer (about 450 ms) plus a `ToolTip`: over a formula cell it shows formula and result (or the error); over a header with formulas, how many cells are formulas.
* **Find** (`MainForm.Find.cs`, `UI/FindBar.cs`). `Model/Finder.cs` does the searching. It gives sorted lists of *places*, numbers in the order things are gone through: position × columns + column in a table, the character in text. So `Finder.Step` serves both views. `UpdateStatus` calls `RefreshFind`, which costs nothing while the bar is closed; results are kept per table until `GridModel.ShownStamp` changes. The grid asks `Finder.Matches` for each cell it paints (`GridEditor.Highlighted`) rather than looking in the list.
* **Replace.** `Finder.Replaced` gives a cell's new text, or null if the text was not typed there; `Finder.ComesFrom` names what it comes from instead. `GridModel.ReplaceIn` changes many cells and notifies once, and the grid records it as one `Pasted` step. What was left alone is counted after replacing, because results of formulas follow the change. In the Text view it uses `TextBox.Paste`, which Ctrl+Z can take back.
* **Renaming in the header** (`GridEditor.Rename.cs`). A `TextBox` over the header, finished by `CommitEdit` like a cell, so that saving can't miss it. The first click of a double-click has already sorted; `HeaderClickTakenBack` puts back the view kept from before it, so that a single click need not wait.
* **Alt.** Windows goes to the menu bar when Alt is let go after a key it was not told of, so the grid swallows that key-up if it handled a key with Alt (`_altUsed`).
* **Sorting and filtering.** `GridModel.View` (`Model/RowView.cs`) says which rows are shown and in what order; `InsertRow`, `RemoveRow` and column changes keep it in step. In the grid, row numbers passed around (`_curRow`, hit tests, `CellRect`, undo steps) are always *table* rows; `_rowTop` and the painting loop work in *positions*, converted with `PositionOf` / `RowShownAt`. A click on a header raises `HeaderClicked`, and `RowView.ClickSort` decides what comes next (up, down, off); it leaves the current cell at its place on the screen (`ChangeView` with `stay`), where the menu commands keep it on its row. The commands are in `MainForm.View.cs`, the value picker in `FilterDialog.cs`. Text is ordered by `Model/NaturalText.cs` ("Year 2" before "Year 10"), which `ExternalPull` uses too; comparisons inside formulas don't.
* **Events** the owner uses: `CurrentCellChanged`, `SelectionChanged`, `EditingChanged`, `EditTextChanged`, `ColumnContextMenuRequested`.

### `SheetTabBar`

An owner-drawn, Excel-style tab strip: select, add (`+`), inline rename (double-click), drag to reorder, scroll buttons (repeating while held), a list of all tables when they overflow, context menu (which is where a table is deleted). It raises `NewTabRequested`, `DeleteTabRequested`, `TabsReordered`, `TabRenameRequested` (cancellable) and `TabSelecting` (cancellable, which `MainForm` uses to refuse leaving a Text view with invalid text). Each tab is a `SheetTabItem(Name, Tag)`. A tab's width depends only on its name, so selecting never moves its neighbours. `MainForm` handles Ctrl+Page Up / Down, and deletes through `RunReversibly` so Ctrl+Z restores the table.

### Dialogs

* `InputDialog.ShowPrompt(owner, title, prompt, initial, validate)` – a prompt with a validation callback that shows the message inline.
* `SqlQueryDialog` – editor, run button, a results `TabControl`, and a *Tables* tab. Its starter text is a **data dictionary** of the snapshot (tables and columns; `Data/DataDictionary.cs`) written as SQL comments. The rows above the editor (`AiRequestBar`) ask `SqlAssistant` for a query or copy the prompt.

### `Theme`

Colours and the monospace font.

---

## 13. Design decisions

| Decision | Why |
|---|---|
| **Formulas live in the cell text** (`=...`, `==` to escape), not in side tables | One string per cell means SQLite and TOML needed no schema, rows have no identity to track, mixed columns work, and other tools see the formula text. The cost: existing text starting with `=` is read as a formula (nothing is rewritten until saved). |
| **References are by column name, same row** | Fill-down is a copy and paste (no relative-address shifting), renaming is a text rewrite, and the dependency graph is tiny. |
| **Lenient evaluation** (errors shown in cells, never blocking) | Typing can't be trapped by a dialog; load never fails because of one bad formula; errors carry explanations and spread to dependents. |
| **Lexical rules, no lookups** | A name is a column and a call is a function purely by how it's written, so typos fail loudly instead of becoming text. |
| **Analytic results as per-call vectors** | Linear time for running totals and ranks; shared by all identical formulas. |
| **Column-level acyclicity for analytics** | Keeps ordering simple and fast. `LAG`/`LEAD` recurrences are the one exception, and need no cell-level graph because the order of the rows is known from the data. |
| **The user declares the order of a table** | SQLite promises none without `ORDER BY`, and spreadsheet users don't expect to write it in formulas. Declared once, it is in the data, serves every formula, and shows when it is ambiguous. It is guessed from the rows and asked for when needed, at the latest on saving, but never blocks typing. |
| **Generation counter for invalidation** | Any change can alter any analytic result; a counter plus a per-row "used analytics" flag invalidates precisely and lazily, with O(1) work per edit. |
| **Parse cache by source text** | Thousands of identical formulas parse once, and the shared tree identifies a call site. |
| **Escape-free TOML dialect** | Users edit this text; backslash escapes are hostile. Heredocs for the rare awkward value. |
| **Generic `table_meta`, created only when needed** | No branding, no clutter in plain files, room for other per-table sections later. |
| **Values-mode snapshot for SQL** | SQL over formula text would be meaningless; results are what people want to query. |
| **Atomic new-file saves** | Write to a temp file, then move, so a crash can't leave a broken database. |
| **Model free of UI and I/O** | Fast, deterministic unit tests of the part with the most logic. |
| **A small core and a library in plain sight** | Code holds only what cannot be written with other functions (a test suite can't tell you a library function is wrong; its definition is right there). The rest of what a spreadsheet user expects lives in the sample `Library` table, doubles as worked examples, and can be edited without a build. |
| **Functions that use analytics are expanded, not called** | Analytic functions need an argument as an expression to evaluate on every row; values can't give them that. Everything else keeps the cheaper, eager call-by-value. |
| **The library is an ordinary table** | No new storage, no new editor, and no migration: it is saved, shown and edited like any other data. |
| **Run-time evaluation guards** | Static checks can't see the cost of nested lazy expansions; limits on depth and work turn the worst case into an explanation instead of a crash. |

---

## 14. Extending the program

### Core or library?

Put a function in **code** only if it cannot be written with the functions that exist (a new kind of value or operation: `TEXT`, `FIND`, `DATE`, `IFS`, `MEDIAN`, an analytic aggregate). If it can be, add it to `SampleTables.LibraryFunctions` instead: a name, a definition, an example and its expected result. A test evaluates every library example, so a wrong definition fails the build. Examples: `Clamp` is `MIN(MAX(...))`, `EoMonth` is `DATE(... , 0)`, `SumIf` is `COLUMN_SUM(IF(...))`.

### Add a built-in function

1. In `BuiltIns.cs`, register it in the static constructor: `Add("NAME", minArgs, maxArgs, impl)`. Implement `impl` as a method or lambda taking `(FormulaEvaluator ev, IReadOnlyList<FormulaNode> args)`; use `ev.TryNumber(...)` / `ev.TryText(...)` and `FormulaValue.FromNumber` / `FromText` / `Error`. Use `-1` for "any number of arguments".
2. In `FunctionCatalog.cs`, add a matching entry: category, parameters (`P`, `Opt`, `Many`), a one-line summary and an example.
3. Run the tests. They fail if the catalog and code disagree, or if the example doesn't evaluate. Add a few result checks to `FormulaTests`.

The sample *Function reference* table and the status-bar help pick the function up automatically.

### Add an analytic function

1. Add it in `AnalyticFunctions`' static constructor (`Add("NAME", AnalyticKind.X, min, max)`); for a new family add an `AnalyticKind` and a `case` in `AnalyticCompute.Run` that fills `result` per partition from `values` / `Prepared`.
2. If it takes a number that shapes the calculation, validate it as a literal in `CheckArguments`.
3. If its answer doesn't depend on the order of the rows, say so in `AnalyticFunction.FollowsOrder`, which makes it refuse `ORDER BY`.

### Add a section to the Text view (and the database)

For something like `[settings]`, mirror what `[functions]` does: read it in `GridModelTomlFormatter.Deserialize`, write it in `Serialize`; for storage, add rows to `table_meta` with a new `section` value in `SqliteTableStore.WriteMeta` and read them in `Load`.

### Add a column-menu command

`MainForm.Grid_ColumnContextMenuRequested` builds the menu; add a `ToolStripMenuItem` that calls a model method inside `RunReversibly(label, ...)`, which also refreshes the window and makes it undoable.

### Add a menu command

Add an `Item` to the right menu in `CreateMenu` (`MainForm.Menu.cs`), passing an `enabled` test if it does not always apply. A shortcut is shown there but handled in `ProcessCmdKey` or the grid. There is no toolbar; the one button on the menu bar is **Run SQL**, enabled in `UpdateStatus` while `GridModel.UsesSql` is true of some table.

### Ideas that fit the existing structure

* **Insert Function (ƒx) menu / functions dialog**: read `FunctionCatalog.All`; insert `NAME(` into the editor.
* **Recipes menu** ("Add running total..."): write a formula string into every row with `SetCell`.
* **Autocomplete / syntax colouring** in the cell editor: `FormulaHelp.FindCall` already finds the call context; the editor is owner-drawn, so it needs a popup and a colourising `DrawText`.
* **A custom-functions editor** replacing hand-edited `[functions]`: call `SetFunctionDefinitions` and show the returned problems.

---

## 15. Tests

`Execeler.Tests/` is a console project (no test framework needed) that refers to `Exceler.Core`, and sees its internals. It doesn't need the app to be built. A new test file is compiled without being listed in the project, but its class runs only once `FormulaTests.Main` calls it. From the `Execeler.Tests` folder:

```
dotnet run
```

It prints failures with expected/actual values and a total (and exit code 1 if any fail). It covers:

| Area | Examples |
|---|---|
| Basics | arithmetic and precedence, mixed formula/literal columns, `==` escape, blanks, number display |
| Errors | every error code, messages and positions, nesting limits, propagation |
| Cycles | row-local loops with their paths; analytic cycles |
| Functions | every built-in's behaviour and edge cases |
| Rename / structure | formula rewriting (including `BY`), insert/remove column, name resolution |
| Suggested validations | when one is asked about and when not, the limit, that a no is kept |
| Custom functions | validity rules, recursion, arity, evaluation, redefining |
| Analytics | each function, partitions, blanks and errors, invalidation after edits and new rows, 50,000-row performance |
| Catalog | code and catalog agree, usage lines, **every example is run**, did-you-mean |
| Signature help | which call and argument the caret is in, emphasised piece, custom and unknown functions |
| Sample tables | no unintended error cells, spot-checked results |
| Core additions | every new function's edge cases, `TEXT` number and date formats, date rollover, laziness of `IFS`/`SWITCH`/`CHOOSE` |
| Macro-style functions | PctOfTotal, SumIf, AvgIf (a function built on two others), literals passed through, redefinition, cycles, run-away nesting refused quickly |
| CASE | both forms, mistakes, columns called like its words, renaming, inside analytic functions, help and picking, 2,000 random ones against nested `IF`s |
| Picking cells | where a pick can go, and that what it writes calculates to the cell picked, which is also the one outlined afterwards (random tables and orders) |
| Table order | arranging, numbering, formulas following it (400 random tables give the same results however they are stored), guessing, the bar's texts, saving, pulls and AI edits |
| Library | every sample library entry is valid, every example gives its stated result, and sharing: borrow, override, edit, add, break, remove |

**Not covered by the repository's tests:** the Windows Forms code in `Exceler`. Logic that is worth testing belongs in `Exceler.Core`.

---

## 16. Conventions and gotchas

* **Line endings:** files use CRLF; `TOMLHeredoc.cs` and the `.csproj` also start with a BOM. Keep them.
* **Everything is in namespace `Exceler`**; most formula types are `internal`, the UI and `GridModel` are `public`.
* **The model is not thread-safe.** Everything runs on the UI thread, and the model reuses a scope object for row evaluation (`_evalScope`).
* **Source vs display.** Anything that edits, undoes, copies between cells, or saves must use `GetSource`; anything that draws, measures or exports values uses `GetCell`. Mixing them up is the easiest way to break formulas.
* **Don't evaluate in loops that hold stale assumptions.** `GetCell` may evaluate a row (and, if needed, compute analytic vectors). Calling it for every cell right after every edit is fine; calling `SetCell` while iterating over results is not.
* **`StructureChanged` semantics:** `FirstChangedRow` tells the grid where to re-measure rows from; `ColumnsChanged` re-measures columns; `ColumnSchemaChanged` also cancels an edit and clears undo.
* **Keep `FunctionCatalog` and the code in step**; the tests enforce it.
* **A `.csproj` quirk to avoid:** XML comments cannot contain `--`.

---

## 17. Known gaps

Behaviours and limits to be aware of (several are deliberate trade-offs):

* **Sort and filter are not saved**, and are lost when a table's model is replaced (Text view edits, pulls, AI edits). Rows are inserted one at a time (`GridEditor.InsertRow`, `MainForm.Rows.cs`), and only one block can be selected.
* **A year can start in another month only for columns of month names**, not month numbers, and an order can't mix ascending and descending columns. Local dates typed as text into a column without a date format sort as text.
* **Recurrences work only through `LAG`/`LEAD`** in a known order (the table's, or `ORDER BY`), one direction and one order per loop (see [section 8](#8-analytic-functions)). A loop that also goes through `LookupByID` gives `#CYCLE!`.
* **Row heights of other rows can lag** one relayout behind a change to a multi-line analytic result.
* **A table with no rows has an empty Text view**, because columns are discovered from rows.
* **`TableHasData` (delete-table confirmation) looks at displayed values**, so a table holding only formulas that show blanks wouldn't ask for confirmation. `ColumnHasData` uses source.
* **The `[[TableName]]` fallback in `GridModelTomlFormatter.Deserialize` doesn't work**: it returns an empty table (this predates the formula work).
* **Functions have no editor.** A table's own are edited as text; the shared ones are rows of the `Library` table.
* **Lazy argument evaluation.** An argument of a function that uses analytics is evaluated once per use, and deeply nested definitions are cut off by the run-time guards.
* **No lookups across rows or tables** (no ranges, `VLOOKUP`, `INDEX`/`MATCH`), and no volatile functions except `TODAY()`, which is evaluated when its row is calculated.
* **Dates** start on 1 March 1900; `TEXT` handles one block of digit places and no scientific formats.
* **The `Library` name and its two column names are conventions** (constants in `FunctionLibrary`).
* **Column widths and row heights aren't persisted.**
* **`BY` as the first argument of a call is a keyword** when a key follows; a column literally named `BY` must be written `[BY]` there.
* **Everything is held in memory**; very large databases cost proportional RAM.
