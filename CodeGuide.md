# Columnwright Code Guide

A map of the code for someone who is about to change it. It explains how the pieces fit together, where each responsibility lives, why a few non-obvious decisions were made, and how to extend the program. For what the program does from a user's point of view, see the *User Guide*.

**Contents**

1. [At a glance](#1-at-a-glance)
2. [Repository layout](#2-repository-layout)
3. [Architecture](#3-architecture)
4. [Key concepts](#4-key-concepts)
5. [How the main things happen](#5-how-the-main-things-happen)
6. [The model: `GridModel`](#6-the-model-gridmodel)
7. [The formula engine](docs/Formulas.md#7-the-formula-engine)
8. [Analytic functions](docs/Formulas.md#8-analytic-functions)
9. [Custom functions and the shared library](docs/Formulas.md#9-custom-functions-and-the-shared-library)
10. [Help for the user: catalog, signature help, error messages](docs/Formulas.md#10-help-for-the-user-catalog-signature-help-error-messages)
11. [Persistence](docs/Storage.md#11-persistence)
12. [The UI layer](docs/UserInterface.md#12-the-ui-layer)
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
| **Projects** | `Columnwright` (the window) and `Columnwright.Core` (model and data), on three libraries that know nothing of them: `Columnwright.Controls` (grid and tab bar), `Columnwright.Grid` (what a grid and its data say to each other) and `Columnwright.Formulas` (the formula engine); and the tests |
| **Settings** | Nullable reference types on, implicit usings on |
| **NuGet packages** | `CsToml` 1.8.6 (TOML parsing), `System.Data.SQLite.Core` 1.0.119 (SQLite) |
| **Namespace** | `Columnwright` for every file |
| **Entry point** | `Program.cs` → `new MainForm()` |

Three ideas explain most of the design:

1. **A cell stores what the user typed.** A cell whose text starts with a single `=` is a formula; everything else is plain text. Nothing is re-encoded when saving or loading, so the SQLite file and the Text view hold exactly the typed text.
2. **The model has no UI and no storage code.** `GridModel` is plain data plus the formula engine. The grid control, the SQLite store and the TOML serializer all talk to it through a small API.
3. **Results are computed on demand and cached.** Formulas are parsed once per distinct text, evaluated per row when a row is first needed, and re-evaluated when something they could depend on changes.

---

## 2. Repository layout

In the text of this guide, paths that start with `Model/` or `Data/` are in `Columnwright.Core/`; other paths that don't name a project are in `Columnwright/`. Every source file is listed here, which a test checks.

### `Columnwright/`: the application, everything with a user interface

```
Program.cs                         entry point
Columnwright.ico                   the program's icon; its small sizes are drawn to whole pixels, not shrunk
Columnwright.svg                   the same icon as a drawing, to edit or to use on a web page

MainForm/                          the window; one class in many files
  MainForm.cs                      construction, shortcuts, tabs and views, asking about files, status bar
  MainForm.Menu.cs                 the menu bar
  MainForm.Recent.cs               File > Open Recent
  MainForm.Recovery.cs             a copy of the unsaved work, in case the program stops, and offering it
  MainForm.Foreign.cs              warnings about databases that Columnwright didn't create
  MainForm.Undo.cs                 undo of whatever the grid can't take back: columns, tables, formulas
  MainForm.Rows.cs                 adding rows, a row as a form or text, a cell in a window
  MainForm.View.cs                 sorting and filtering
  MainForm.Find.cs                 Ctrl+F and Ctrl+H in both views
  MainForm.Order.cs                the order bar: choosing a table's order, asking for it, arranging before a save
  MainForm.FormulaBar.cs           the formula bar, and its link about the column's formula
  MainForm.Formulas.cs             the panel on the right: functions and validations
  MainForm.Values.cs               the panel's values, and "Total this column"
  MainForm.Relational.cs           pasting and importing tables, a column into a linked table, summaries of linked rows
  MainForm.External.cs             pulling tables from a file or URL
  MainForm.Reports.cs              saved reports, and the export for other report writers
  MainForm.Charts.cs               charts of tables: new, open, save, delete, and going to a row
  MainForm.Ai.cs                   the AI wizard, and applying its edits

Grid/
  TableGrid.cs                     the grid control as the window uses it: showing tables, and what only tables have

UI/                                other controls of the window
  Theme.cs                         colours and the monospace font, for the window
  TabMarks.cs                      the icons on the Library and Reports tabs
  FormulaBar.cs                    the line above the column headers with what the current cell holds
  OrderBar.cs                      the line above the grid about the table's order
  FindBar.cs                       the line above the table tabs that Ctrl+F opens
  FormulasPanel.cs                 the collapsible panel of values, functions, validations and the external source
  ValidationBanner.cs              the red banner over a table that fails its validations
  HintLabel.cs                     the hint in the status bar
  AiRequestBar.cs                  the request box, Ask AI and Copy Prompt, shared by the AI windows
  ReadingsList.cs                  asks how incoming dates and amounts are written, shared by importing and External Source
  ChartView.cs                     draws a chart, with tips, and clicks on its bars and points
  ChartFrame.cs                    a chart with the controls for its axes beside them, shared by the chart windows
  ResultPage.cs                    the tab of one query result: its rows, under its chart if it has one

Dialogs/                           they ask, and the caller applies the answer
  InputDialog.cs                   small prompt with validation
  ColumnDialog.cs                  everything about a column: name, format, formula, default
  FilterDialog.cs                  which of a column's values to show
  OrderDialog.cs                   choosing one table's order; SaveOrdersDialog lists the tables without one
  MakeTableDialog.cs               making a linked table from a column
  DefinitionDialog.cs              the name and formula of a value, function or validation
  CellTextDialog.cs                one cell in a window, for a long text or formula
  RowDialog.cs                     one row as a form
  RowTextDialog.cs                 one row as text
  SqlQueryDialog.cs                "Query with SQL"
  ReportsDialog.cs                 running and exporting saved reports
  ChartWindow.cs                   one chart of a table: its settings, the picture, the rows behind a bar
  ResultChartDialog.cs             the chart of a query's or report's result
  ImportDialog.cs                  which sheet to import, and how its dates and amounts are written
  ExternalSourceDialog.cs          setting up where a table is pulled from
  PullDialog.cs                    progress and results of a pull
  AiWizardDialog.cs                request, reply and review of AI edits to the workbook
  SuggestValidationsDialog.cs      talking over and picking suggested validations
  MarkdownDialog.cs                a window that shows a Markdown document
  UserGuideDialog.cs               shows the embedded UserGuide.md in one
  AboutDialog.cs                   Help > About: the version
```

### `Columnwright.Core/`: the library, without Windows Forms, so that the tests can use it

```
Model/                             no UI, no storage
  GridModel/                       a table; one class in many files
    GridModel.cs                   cells, columns, caches, evaluation, events
    GridModel.Formulas.cs          every place a formula can be: renaming in them, and counting uses
    GridModel.Editing.cs           cloning a table, batches of edits, filling down
    GridModel.Block.cs             clearing, filling and adding up a block; removing and restoring rows
    GridModel.Paste.cs             pasting a block, and replaying a change
    GridModel.ColumnRules.cs       column formulas and defaults
    GridModel.Widths.cs            how wide the columns are: chosen, or fitted to what they hold
    GridModel.Definitions.cs       changing one function or validation at a time
    GridModel.Values.cs            named values: evaluation, loops, editing
    GridModel.Validation.cs        validations and checking them
    GridModel.ValidationGuess.cs   suggesting one from names and data
    GridModel.TableOrder.cs        keeping rows in the declared order, numbering them, giving it to the formulas, an example of what it means
    GridModel.OrderGuess.cs        guessing the order from the rows as entered, or proposing columns
    GridModel.RowOrder.cs          which columns may build on themselves; what goes by table order
    GridModel.Pick.cs              what a cell clicked on is called in the formula being typed
    GridModel.Sources.cs           which cells of other rows a formula reads
    GridModel.Links.cs             the Name column, and links to rows of other tables
    GridModel.LinkLists.cs         cells with several links, and editing a link from either end
    GridModel.Backlinks.cs         columns that list the rows linking here
    GridModel.Extract.cs           turning a column into a linked table
    GridModel.External.cs          what a pulled table needs of the model
    GridModel.Sql.cs               whether anything here calls SQL()
    GridModel.Charts.cs            a table's charts: keeping them, their numbers, and suggesting one
  GridColumn.cs                    record: header, format, formula, default, chosen width
  ColumnFormat.cs                  how a column is shown, and how typed dates are read
  ColumnReading.cs                 how incoming dates and amounts are written: guessing it, and converting them
  TableLinks.cs                    the tables that can see each other; finding rows by ID
  RowIds.cs                        the ID column
  RowView.cs                       which rows the grid shows, in what order
  TableOrder.cs                    record: the order declared for a table
  OrderStatus.cs                   what the order bar says and offers
  Finder.cs                        what Ctrl+F finds and Ctrl+H may change
  ExternalSource.cs                record: the [external] settings
  ChangeHistory.cs                 states to go back to and forward again, for undo
  EditHistory.cs                   the steps taken in the grid, and undoing and redoing them
  MarkdownHtml.cs                  Markdown -> an HTML page
  TextWrap.cs                      the lines of the formula bar, and finding a place in them
  TOMLHeredoc.cs                   the escape-free TOML value syntax (class HeredocToml)
  CellChangedEventArgs.cs          event data
  StructureChangedEventArgs.cs     event data
  Charts/                          charts, apart from any screen
    ChartDefinition.cs             record: what a chart draws
    ChartData.cs                   rows -> categories and series: totals, dates, sorting, "Other"
    ChartLayout.cs                 data -> rectangles, lines, dots and text
    ChartSvg.cs                    the same shapes as SVG, for reports

Grid/                              a table as the data of the grid
  TableGridSource.cs               what cells look like, and writing them
  TableGridSource.Rows.cs          rows, blocks, pasting, the table's order, and undo
  TableGridSource.Typing.cs        entering a cell: links, naming cells in formulas, tips

Data/                              reading and writing
  Workbook/                        the tables of a document as a whole
    Document.cs                    what is open: the tables, their file, unsaved changes, undo
    TableEntry.cs                  record: table name + GridModel
    FunctionLibrary.cs             the shared "Library" table: rows -> functions for every table
    RowOrders.cs                   puts the rows of all tables in order (after loading, a pull, AI edits)
    SampleTables.cs                the example tables, and the sample library
  Storage/                         files
    SqliteTableStore.cs            a set of tables as a SQLite file, and snapshots for SQL
    TomlArchiveStore.cs            a set of tables as a .clrz archive
    GridTomlSerializer.cs          Text view <-> GridModel, using CsToml
    AppFolder.cs                   where the program keeps its own files, moved from the folder of its old name
    FileTypes.cs                   the extensions of our own files, and the ones they used to have
    FileFingerprint.cs             whether a file is still the one that was read
    WorkSlot.cs                    a place for unfinished work, held by a lock file while someone is on it
    FileReplacement.cs             writing a file beside its place, to the disk, and then putting it there
    RecentFiles.cs                 the list of recently used files
    RecoveryCopy.cs                one window's copy of unsaved work: writing it, and finding those left behind
  Sql/                             queries over calculated values
    ValueDatabase.cs               writes what the tables show into a database
    SqlExecution.cs                answers the SQL() queries, step by step
    Reports.cs                     saved queries: running them, and CSV and HTML of the results
    ReportCharts.cs                the "-- chart:" line of a report
    DataDictionary.cs              tables and columns as SQL comments
    SqliteRules.cs                 quoting names, and connections that may only read
  External/                        data from elsewhere
    IncomingData.cs                decoding text from elsewhere, and saying what arrived
    ExternalPull.cs                fetching sources, and merging them into copies of the tables
    FeedReader.cs                  JSON, XML, TOML or CSV -> fields and rows (a Feed)
    FeedTransform.cs               the source's own query over what was fetched
    Exchange.cs                    what a pull asked for and got, for looking into problems
    CsvImport.cs                   a table from the rows of a CSV file, a sheet or a pasted block
    XlsxReader.cs                  the sheets of an Excel workbook -> rows
    CsvExport.cs                   a table's calculated values as CSV
  Ai/                              everything sent to or read from AI
    AiClient.cs                    an OpenAI-compatible service: its settings, and sending a conversation
    AiDefaults.cs                  Columnwright's own service and where its settings are
    SqlAssistant.cs                asks for a query
    ValidationAssistant.cs         asks for validations
    TransformAssistant.cs          asks for the query of an external source
    WorkbookExport.cs              the workbook as one text
    AiGuide.cs                     what the AI is told about formulas and edits
    AiEdits.cs                     reads a reply's edits, and applies them to a copy
```

### `Columnwright.Controls/`: the grid and the tab bar, for any program

```
GridEditor.cs                      state, events and the public API; answering changes in the source
GridEditor.Layout.cs               where rows and columns are, scrolling, hit tests
GridEditor.Painting.cs             drawing the cells, headers and in-cell editor
GridEditor.Keyboard.cs             what the keys do
GridEditor.Mouse.cs                what the mouse does: selecting, resizing, filling
GridEditor.Editing.cs              beginning an edit, keeping up with its text, writing it to the source
GridEditor.Selection.cs            the block of selected cells, and what is done to it
GridEditor.Clipboard.cs            copying and pasting
GridEditor.Undo.cs                 following undo and redo: going to the cells that changed
GridEditor.Picking.cs              clicking on cells to name them in what is being typed
GridEditor.Links.cs                cells chosen from a list, and drawing what is chosen as chips
GridEditor.Hover.cs                hover tips
GridEditor.Rename.cs               renaming a column in its header
GridEditor.Bar.cs                  for a second view of the edit, such as a formula bar
LinkPicker.cs                      the list that drops down from a cell that is chosen from one
ColumnContextMenuEventArgs.cs      event data for the right-click menu
SheetTabBar.cs                     tabs along the bottom
GridStyle.cs                       the colours and the monospace font
```

### `Columnwright.Grid/`: what a grid and its data say to each other, without Windows Forms

```
GridSource.cs                      the data behind a grid: five members to write, and the rest to override
GridTypes.cs                       the small records and events that pass between the two
MemoryGridSource.cs                a grid of texts in memory, the simplest source
EditBuffer.cs                      the text of a cell being edited: caret, selection, words and lines
TextLines.cs                       line counting and newline helpers
DelimitedText.cs                   rows and cells from pasted text or CSV, and back
```

### `Columnwright.Formulas/`: the formula engine, for any program

```
FormulaSyntax.cs                   what makes text a formula; names; which words are keywords where
FormulaLexer.cs                    text -> tokens
CaseWords.cs                       which tokens are the words of a CASE
FormulaNode.cs                     the syntax tree (records)
FormulaParser.cs                   tokens -> tree; also function definitions
FormulaValue.cs                    the value type (blank / number / text / error) and error codes
FormulaEvaluator.cs                tree -> value, and the interfaces of the program that uses it
FormulaEngine.cs                   parse cache + function table
FormulaRewriter.cs                 renames columns inside formula text
BuiltIns.cs                        the registry, and the most common functions
BuiltIns.Logic.cs                  IFS, SWITCH, CHOOSE...
BuiltIns.Numbers.cs                rounding, trigonometry, statistics
BuiltIns.Text.cs                   finding, replacing, TEXT, TEXTJOIN...
BuiltIns.Dates.cs                  DATE, YEAR, TODAY...
FormulaDates.cs                    Excel-style date serial numbers
FormulaFormat.cs                   the formatting behind TEXT(value, format)
Analytics.cs                       the analytic functions and their algorithms
FunctionTable.cs                   a table's custom functions, validated as a set
SqlStatement.cs                    a query made by SQL(...), and the answers to them
FunctionCatalog.cs                 documentation for every function; "did you mean"
FormulaHelp.cs                     which call is the caret in; where a picked cell can go
SortKey.cs                         what a value counts as when ordering; month and weekday names
NaturalText.cs                     "Year 2" before "Year 10"
IdList.cs                          several IDs in one value
```

### `Columnwright.Tests/`: the tests

`FormulaTests.cs` has `Main`, which runs every test class, and the tests of the engine and the model. The others have one class per area, such as `SqlTests` and `PersistenceTests`.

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

**Dependencies point downwards.** The model knows nothing about Windows Forms, SQLite or TOML. The persistence classes know the model. The UI knows everything. The compiler enforces the line between the UI and the rest: the model and persistence layers are the `Columnwright.Core` project, which has no Windows Forms and can't refer to the app. Below both are the libraries, which know nothing of Columnwright's tables: the formula engine, and the grid. The grid control draws and takes input, and asks a `GridSource` for everything else; `TableGridSource` in Core answers for a `GridModel`. The line between model and persistence is a convention, as both are in that project. This is why everything below the UI can be tested in a plain console project.

---

## 4. Key concepts

| Concept | Meaning |
|---|---|
| **Document** | One file: a SQLite database, or a `.clrz` archive of TOML files. A `Document` (`Data/Workbook/Document.cs`) holds its tables, path, dirty flag and undo history. `MainForm._document` is the one in the window; opening, creating or closing replaces it. |
| **Table / sheet** | One table in the database, one tab at the bottom, one `GridModel`. `Document.Tables` lists them; each is also the `Tag` of its tab, so that the window can tell which is which. |
| **Source** | The text a cell holds, exactly as typed. `GridModel.GetSource` / `SetCell`. This is what is saved. |
| **Display** | What the cell shows: the source of a literal (minus the escaping `=` of `==`), or a formula's result. `GridModel.GetCell`. |
| **Formula** | A source starting with a single `=`. `==text` is the literal `=text`. See `FormulaSyntax`. |
| **Column formula** | `GridColumn.Formula`. A cell stored as blank follows it (`GetEffectiveSource`) if the row has any content; it is never copied into cells. `GridColumn.Default`, by contrast, is evaluated once into a row that gets its first content (`ApplyDefaults`, called by the editor and AI edits). See `Model/GridModel/GridModel.ColumnRules.cs`. |
| **Name and link columns** | `Name` is reserved as a row's title. A link column (`ColumnFormat.Link(table)`) stores a row ID and displays that row's Name; tables are found by `GridModel.TableName`, set in `FunctionLibrary.Apply`. A backlinks column stores nothing and lists the rows linking here (`Model/GridModel/GridModel.Backlinks.cs`). Multi-links and mutual columns, and editing a link from either end (`PlanLinks`, which returns writes across tables so one undo step covers them), are in `Model/GridModel/GridModel.LinkLists.cs`. See also `Model/GridModel/GridModel.Links.cs` and `LinkPicker.cs`. |
| **Row-local reference** | Inside a formula, a column name means *this row's* value in that column. |
| **Analytic function** | A function that looks down a column (`RUNNING_SUM`, `LAG`, `RANK`...). Computed once per call site for the whole table. |
| **Table order** | What decides which row comes first: `GridModel.RowOrder`, a `TableOrder` naming columns, chosen by the user. The rows are really kept in it, so row numbers, the Text view, SQL and exports agree. Null until chosen. |
| **Custom function** | A user-defined function belonging to one table: `price, cost => (price - cost) / price`. |
| **Getting data in and restructuring** | `DelimitedText` parses pasted blocks and CSV; `GridModel.PasteBlock` writes a block and notifies once (`GridModel.Replay` is its undo and redo); `Data/External/CsvImport.cs` builds a table, from CSV or from what `XlsxReader` reads; `Model/ColumnReading.cs` guesses how dates and amounts are written, and `ImportDialog` asks when there is something to convert or several sheets; `GridModel.ExtractInto` turns a column into a linked table; `AddLinkSummary` writes `CountByID` / `SumByID` column formulas. The window side is `MainForm.Relational.cs`: changes to tables or columns go through `RunReversibly` (see Undo/redo in the grid section). |
| **Library** | A table named `Library` whose rows (`Function`, `Definition`) define functions shared by every table. An ordinary table, not a special store. |
| **Validation** | A named formula in one table that must be true (see below). |
| **Value** | A named formula belonging to one table rather than a row: `Subtotal = COLUMN_SUM(Amount)` (see below). |
| **Two views** | The *Grid* and the *Text* (TOML) view show the same table; `MainForm` keeps them in sync. |

---

## 5. How the main things happen

### Startup

`Program.Main` passes the first command-line argument to the `MainForm` constructor, which builds the menu, tabs and status bar. With a path, `TryOpenFile` → `Document.Open` → `SqliteTableStore.Load` (or `TomlArchiveStore.Load`), then `ShowDocument`, which creates the tabs. Each file opened or saved is noted by `RecentFiles` (`%APPDATA%\Columnwright\recent.txt`), which fills **File → Open Recent** (`MainForm.Recent.cs`). With no path, or if that file cannot be opened, `NewDocument` shows a blank untitled file.

### Editing a cell

```
key press                         GridEditor.OnKeyPress / OnKeyDown
  → BeginEdit                     _edit.Start(GetEditText(cell))      (a formula is edited as typed)
  → ChangeText / SetCaret         EditBuffer changes → AfterCaretMoved → raises EditTextChanged
                                       └→ MainForm.UpdateStatus
                                            └→ FormulaHelp.Describe(EditText, EditCaret, functions)
                                            └→ ShowHelp  (signature in the status bar)
Enter / Tab / click elsewhere     GridEditor.CommitEdit → TableGridSource.Write(row, col, text)
  → EditHistory.Record            (old and new *source*)
  → _looseRow = row               (the row may now belong elsewhere)
  → GridModel.SetCell(row, col, text)
        updates formula counts, drops the row's cached results,
        bumps the generation (see §6), raises CellChanged
  → GridEditor.Source_CellChanged RefreshRowHeight(row); Invalidate()
  → Document.OnCellChanged        refreshes the library if it is in it; MarkDirty(); raises CellChanged
leaving the row                   GridEditor.SelectCell → SettleRow → GridModel.PlaceOf / MoveRow
paint                             GridEditor.OnPaint → GridModel.GetCell → (re)evaluates the row if needed
```

### Showing a formula cell

`GetCell(row, col)` → source is a formula → `ResultsFor(row)` returns the row's cached results, or evaluates the row: a `RowScope` is reset to that row and `Cell(c)` is called for each formula cell → `FormulaEngine.GetFormula(source)` (parse cache) → `FormulaEvaluator.Eval(tree)`. References call back into the scope (`Resolve` → `Cell`), which detects cycles. Function calls go to `BuiltIns`, to the analytic path (§8), or to the table's custom functions (§9).

### Saving

`SaveDocument` → `CommitActiveViewToModel` (finishes a cell edit, or applies edited Text-view text) → `WriteDocument` → `PutTablesInOrder` (asks for the orders nobody has chosen, arranges the rest) → `Document.Save(path)` → `SqliteTableStore.Save`. The window does the asking; the document knows its own file from any other, and is unchanged if the save fails.

Another window or program may have saved the file in the meantime. `Document` keeps a hash of the contents as last read or saved (`FileFingerprint`), and `WriteDocument` compares it first, before any other question. `Document.Save` compares again when nobody else can write any more (inside the SQLite transaction, or right before an archive is replaced), and throws `FileChangedException`. Either way `SaveChangedFile` asks: save a copy, overwrite or cancel. What a program keeps in a write-ahead log (`-wal`) beside a database is not seen.

* **Save As to a new name**, or a file that doesn't exist yet: write a complete new database to a temporary file in the same folder, then move it over the target. A failed save never leaves a half-written file.
* **Save to the current file**: rewrite each open table in place, in one transaction. Tables that were deleted or renamed are dropped first. `Document._tablesInFile` holds the names last read from or saved to the file, so a table that another program has added since is left alone. A rename that only changes capitals is done with `ALTER TABLE`, as SQLite sees the same name. `CreateSavedSnapshot` applies the same rule.
* **A `.clrz` archive** is always written whole, by `TomlArchiveStore.Save`, through a temporary file in the same folder. `Document.IsArchive` goes by the extension, which `FileTypes` knows, old and new.

### Unsaved work, if the program stops

Every two seconds `MainForm.KeepRecoveryCopy` looks for changes that the last copy doesn't have (`Document.Changes` counts them, and a cell being typed counts too). If there are any it clones the tables, which is all the window has to wait for, and `RecoveryCopy.Write` writes them in the background as a `.clrz` archive in `%LOCALAPPDATA%\Columnwright\Recovery`. Copies are at least 10 seconds apart, and fifty times as long as the cloning took: about 0.15 seconds for 300,000 rows of eight columns. An entry `recovery.json` (`RecoveryState`) holds what a table doesn't: the document's own file and its fingerprint, and Text-view text that isn't applied yet.

The window holds a `.lock` file open beside its copy. The system lets go of it however the program ends, so a copy that can be locked is one nobody is working on. `OfferRecovery` asks about those when a window opens. `Document.Recover` keeps the fingerprint, so **Save** still notices that the file has changed since. A copy that would take the place of other work opens in a window of its own (`Columnwright --recover <id>`).

`DiscardRecovery` deletes the copy once the document is saved, replaced or closed. A write still under way then sees that its turn is over and leaves nothing.

### The Text view

Switching to *Text* commits any cell edit and fills the text box with `GridTomlSerializer.Serialize(model)`. Typing sets `_textDirty`. Leaving the view (to Grid, to another table, or by saving, adding a column, running SQL...) goes through `SyncTextToModelIfDirty`, which calls `GridTomlSerializer.Deserialize(text, previousModel)`, puts the new model in place with `Document.Replace`, and gives it to the tab and the grid. A parse failure shows a message and keeps the user in the Text view. Chosen column widths are in the text; fitted ones are carried over from the previous model by header name (`KeepFittedWidths`).

### Query with SQL

`OpenSqlDialog` → `Document.CreateSqlSnapshot` → `SqliteTableStore.CreateSavedSnapshot` → an in-memory SQLite connection holding (a copy of the saved file, if any) plus the open tables as `ValueDatabase.Fill` writes them (formulas replaced by results, all-number columns typed `INTEGER` or `REAL`). `SqlQueryDialog` runs statements against that connection only. Nothing flows back.

**AI in the windows.** `UI/AiRequestBar.cs` is the one request box, **Ask AI**, **Copy Prompt**, sample-values box, notice and status that Query with SQL, External Source and Suggest validations all use. A new AI feature should use it, call the built-in service *AI* and the pasted route *your own assistant*, and leave sample values off unless asked.

**The service** (`Data/Ai/AiClient.cs`) is an OpenAI-compatible endpoint that needs no key. `AiClient.ChatAsync` sends a conversation and gives the reply or the reason there is none; what to say is up to the assistants that call it. The address and model come from `AiSettings` (defaults, or `%APPDATA%\Columnwright\ai.json`), never from the open database, so that someone else's file can't redirect the data.

**Ask AI in Query with SQL** (`Data/Ai/SqlAssistant.cs`) sends `DataDictionary.Build` and the question, and puts the reply in the editor unrun. Sample values are left out unless the box is checked.

**Suggest validations** (`Data/Ai/ValidationAssistant.cs`, `SuggestValidationsDialog.cs`) is a longer conversation with the same service. The reply is JSON holding the whole list; each validation is tried on a copy of the workbook, unusable ones are sent back (at most twice), and only ticked validations reach the model.

**Reports** (`Data/Sql/Reports.cs`, `ReportsDialog.cs`, `MainForm.Reports.cs`) are the rows of an ordinary table named `Reports`, so they need no storage of their own. `Reports.Split` cuts a script into titled statements and `Reports.Run` runs them in order on a fresh snapshot, with `ATTACH` and `DETACH` refused. **Export for Reporting** is `ValueDatabase.Export`: the same tables written to a file. **This Table as CSV** is `CsvExport.Build`: every row of one table, results only.

A result's chart is stored only as the `-- chart:` line in its statement, which `ReportCharts` reads (`Parse`), writes (`Write`) and puts in a script (`Put`). **Chart...** in Query with SQL and in Reports opens `ResultChartDialog` and applies the line it gives. Both windows run a script statement by statement through `Reports.Split`, so that each result tab knows which statement to put its line above.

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

`ExternalPull.Apply` changes nothing. It copies the workbook (`AiEdits.Copy`), reads the text into fields and rows (`Data/External/FeedReader.cs`), merges into a clone of the table by key, sorts, gives out IDs, then compares validation failures before and after. The window puts the returned models in place through `RunReversibly`, so Ctrl+Z works.

To add a format, add it to `ExternalSource.Formats` and give `FeedTransform.Body` or `FeedReader` a way to read it. JSON and XML become rows only through the source's query (`transform`), which `Data/External/FeedTransform.cs` runs in an in-memory SQLite database that may only read; CSV (parsed by `Model/DelimitedText.cs`, as file import does) and TOML are rows already. `ExternalPull.FetchAsync` turns the chosen sheet of an `xlsx` source into CSV text, so everything after it deals with text only. `ExternalPull.Preview` gives `ExternalSourceDialog` its preview.

`Feed.Converted` applies the source's `convert` list, after the query and before the merge, so keys are compared as they are stored. `ColumnReading.Guess` never settles an ambiguous date: its `Suggested` is null, and `ReadingsList` makes the user choose.

---

## 6. The model: `GridModel`

`Model/GridModel/GridModel.cs`. Public, sealed, UI-free.

### Data

| Field | Holds |
|---|---|
| `_columns` | `GridColumn` records |
| `_fittedWidths` | the width of each column while none is chosen, in characters; 0 = not fitted yet |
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
| Structure | `AddColumn`, `InsertColumn`, `RemoveColumn`, `RenameColumn`, `AddRow`, `InsertRow`, `SetColumnWidth`, `FitColumn`, `SetRowHeight`, `BeginUpdate` / `EndUpdate` |
| Cells | `GetCell` (display), `GetSource`, `SetCell`, `IsFormula`, `GetCellError`, `GetFormulaCount`, `CountFormulasReferencing` |
| Layout | `GetColumnWidth`, `GetRowLines`, `GetRowHeight` |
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

### Column widths

`GridModel.Widths.cs`. The model counts in characters and lines of text; only `GridEditor.Layout.cs` turns them into pixels, so a file looks right with another font, screen or user interface. `GridColumn.Width` is a width the user chose, saved as `width` with the column's other settings. Without one, `GetColumnWidth` fits the column to its header and first 1,000 rows when it is first asked, and then keeps to that, so that columns don't move while cells are filled in. Choosing a width doesn't make the document dirty. It is no rule either (`HasRules`): a placeholder column stays one, an AI isn't told, and a file that can't hold settings is saved without it.

### Row heights

Rows without formulas keep their line count eagerly (`_rowLines`). A row with formulas measures itself when it is evaluated (`ResultsFor(row).Lines`), because its height depends on results. `GetRowLines` picks the right source. Consequence: when an edit changes another row's *multi-line analytic result*, that row's height catches up at the next relayout rather than instantly. Operations that can change heights anywhere (`RemoveColumn`, rename, function changes) report "first changed row = 0" when formulas exist.

### Renaming a column

`RenameColumn` rewrites formulas **before** changing the header (names must be resolved against the old headers), using `FormulaRewriter`, which works on token positions so the user's spacing is preserved. It raises `StructureChanged` with `ColumnSchemaChanged` only if the text of a cell or of a column's rule actually changed (that is what clears the grid's undo history).

`TableLinks.RewriteLookups` does the same for `LookupByID(...).Column` in every table. The ID says which table is read; one that leads nowhere counts as reading the renamed column only if no other table has a column of that name.

### Every formula of a table

A formula can be in a cell, a column's formula or default, a value, a validation or a function. `GridModel.Formulas()` (`GridModel.Formulas.cs`) lists them all as `FormulaSite`s. Renaming a column or a value, and the counts that warn before something is deleted (`CountUsesOf`, `CountReferencesToValue`, `CountCallsTo`), all go through it. Anything new that has to reach every formula should too. To add a place, add a `FormulaPlace` and its case in `FormulasIn` and `ReplaceFormulas`.

---

### Validations

`GridModel.Validation.cs`. `SetValidationDefinitions` keeps every validation as written and returns only syntax problems (the Text view reports those; loading ignores them). `GetValidationReport()` evaluates each validation with a `RowScope` on every row holding something other than its ID, and caches the report against `_generation`, so the UI can ask on every status update and repaint. A validation that only reaches columns through whole-column totals (`IsWholeTable`) is evaluated once and marks no rows. An unknown name makes the validation *cannot be checked*. Because validations depend on functions without any cell holding a formula, function changes recalculate when `DependsOnFunctions`, not just when there are formula cells. `RenameColumn` rewrites them.

**Suggesting them** (`GridModel.ValidationGuess.cs`). `SuggestValidation()` gives the one to ask about next, or null. A guess needs both the name of the column and its data to agree, and at least 20 filled rows; a few exceptions are allowed and shown, since they may be mistakes, and such guesses go first. The rows are found by running the suggested formula itself, so the bar and the banner can't disagree. That is the slow part, so it is done only for the guess about to be shown. The number of answers a table is asked for is limited to the natural logarithm of its filled cells. A no is `GridColumn.Declined`, written as `declined` with the column's other settings, so it follows the column through renaming, copying and saving. `OrderStatus` adds the question to the bar only when it has nothing left to say about the order.

The UI reads the report in three places: `ValidationBanner` (from `MainForm.UpdateStatus`), the red row headers in `GridEditor.OnPaint`, and `MainForm.ConfirmSaveDespiteFailures` before a save.

---

### Named values

`GridModel.Values.cs`. `EvaluateValue(name)` parses the formula like a cell's and evaluates it in a `ValueScope`, which has no current row: a name is another value (a column is an error), and the only analytic calls accepted are whole-column totals without `BY`. So the "columns only inside totals" rule is enforced by evaluation itself. `LookupByID` and `SQL()` go through the same host methods as cells; `CalculateAll` evaluates every value so that `SqlExecution` sees their waiting queries.

In a `RowScope`, a name that is not a column is looked up as a value, and the row is then marked like one that used an analytic function, so it is recalculated when other rows change. Results are cached in `_valueCache`, which is cleared wherever the analytic vectors are (`Touch`, `SyncLookups`). `_valueStack` detects loops, and every member of a loop is given `#CYCLE!` whichever was asked first.

---

## 7 to 12. Formulas, storage and the user interface

These sections are in files of their own:

* [docs/Formulas.md](docs/Formulas.md): 7 to 10, the formula engine, analytic functions, custom functions and the help for the user
* [docs/Storage.md](docs/Storage.md): 11, SQLite, the TOML text, the archive, and the AI export
* [docs/UserInterface.md](docs/UserInterface.md): 12, the window, the grid and the dialogs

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
| **The user declares the order of a table** | SQLite promises none without `ORDER BY`, and spreadsheet users don't expect to write it in formulas. Declared once, it is in the data, serves every formula, and shows when it is ambiguous. It is guessed from the rows and asked for when needed, at the latest on saving, but never blocks typing. Where the rows show none, columns are proposed; a column of row numbers is the last resort, and saving never moves rows on a mere guess. |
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

### Make a release

1. Set `<Version>` in `Columnwright/Columnwright.csproj` and rewrite `ReleaseNotes.md`, which becomes the text of the release. Commit and push.
2. Tag that commit with `v` and the same version, and push the tag:

```
git tag v0.1.0-beta.1
git push origin v0.1.0-beta.1
```

GitHub then runs `.github/workflows/release.yml`: it stops if the tag and the version differ or a test fails, and otherwise publishes a release with `Columnwright.exe` and its SHA-256 checksum. A version with a hyphen is marked as a pre-release. If the tag has a release already, because it was moved to another commit and pushed with `--force`, that release gets the new files and text; do this only while nobody has downloaded it. The `.exe` contains .NET and the native SQLite library, so nothing needs installing. To build the same thing here:

```
dotnet publish Columnwright/Columnwright.csproj -c Release -r win-x64 -p:DebugType=embedded -o artifacts/release
```

### Ideas that fit the existing structure

* **Insert Function (ƒx) menu / functions dialog**: read `FunctionCatalog.All`; insert `NAME(` into the editor.
* **Recipes menu** ("Add running total..."): write a formula string into every row with `SetCell`.
* **Autocomplete / syntax colouring** in the cell editor: `FormulaHelp.FindCall` already finds the call context; the editor is owner-drawn, so it needs a popup and a colourising `DrawText`.

---

## 15. Tests

`Columnwright.Tests/` is a console project (no test framework needed) that refers to `Columnwright.Core`, and sees its internals and the libraries'. It doesn't need the app to be built. A new test file is compiled without being listed in the project, but its class runs only once it is in the list of groups in `FormulaTests.cs`. `GuideTests` fails when a source file is missing from the [layout](#2-repository-layout) in this guide, or is listed there but gone. From the `Columnwright.Tests` folder:

```
dotnet run
dotnet run -- order sql
```

The second runs only the groups with one of those words in their name. Either prints failures with expected/actual values and a total (and exit code 1 if any fail). An exception ends the group it happens in and counts as a failure; the other groups still run. It covers:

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

**Not covered by the repository's tests:** the Windows Forms code in `Columnwright` and `Columnwright.Controls`. Logic that is worth testing belongs in `Columnwright.Core`.

---

## 16. Conventions and gotchas

* **Line endings** are CRLF in every checkout (`.gitattributes`, `.editorconfig`). Some files start with a BOM and some don't; it makes no difference.
* **Everything is in namespace `Columnwright`**, whatever its folder; what the libraries offer and `GridModel` are `public`. Visual Studio may suggest a namespace named for the folder in a new file: change it. (In the folders `MainForm` and `GridModel` it would clash with the class.)
* **The model is not thread-safe**, as it reuses a scope object for row evaluation (`_evalScope`). The open tables are used on the UI thread only. Work in the background, such as a pull, gets a copy of the workbook.
* **Source vs display.** Anything that edits, undoes, copies between cells, or saves must use `GetSource`; anything that draws, measures or exports values uses `GetCell`. Mixing them up is the easiest way to break formulas.
* **Don't evaluate in loops that hold stale assumptions.** `GetCell` may evaluate a row (and, if needed, compute analytic vectors). Calling it for every cell right after every edit is fine; calling `SetCell` while iterating over results is not.
* **`StructureChanged` semantics:** `FirstChangedRow` tells the grid where to re-measure rows from; `ColumnsChanged` re-measures columns; `ColumnSchemaChanged` also cancels an edit and clears undo.
* **Keep `FunctionCatalog` and the code in step**; the tests enforce it.
* **A `.csproj` quirk to avoid:** XML comments cannot contain `--`.

---

## 17. Known gaps

Behaviours and limits to be aware of (several are deliberate trade-offs):

* **Sort and filter are not saved**, and are lost when a table's model is replaced (Text view edits, pulls, AI edits). Rows are inserted one at a time (`TableGridSource.InsertRow`, `MainForm.Rows.cs`), and only one block can be selected.
* **A year can start in another month only for columns of month names**, not month numbers, and an order can't mix ascending and descending columns. Local dates typed as text into a column without a date format sort as text.
* **Recurrences work only through `LAG`/`LEAD`** in a known order (the table's, or `ORDER BY`), one direction and one order per loop (see [section 8](docs/Formulas.md#8-analytic-functions)). A loop that also goes through `LookupByID` gives `#CYCLE!`.
* **Row heights of other rows can lag** one relayout behind a change to a multi-line analytic result.
* **`TableHasData` (delete-table confirmation) looks at displayed values**, so a table holding only formulas that show blanks wouldn't ask for confirmation. `ColumnHasData` uses source.
* **The `[[TableName]]` fallback in `GridModelTomlFormatter.Deserialize` doesn't work**: it returns an empty table (this predates the formula work).
* **Lazy argument evaluation.** An argument of a function that uses analytics is evaluated once per use, and deeply nested definitions are cut off by the run-time guards.
* **No ranges, `VLOOKUP` or `INDEX`/`MATCH`.** Other tables are reached by ID (`LookupByID`, `SumByID`) or with `SQL()`. There are no volatile functions except `TODAY()`, which is evaluated when its row is calculated.
* **Dates** start on 1 March 1900; `TEXT` handles one block of digit places and no scientific formats.
* **The `Library` name and its two column names are conventions** (constants in `FunctionLibrary`).
* **Row heights aren't persisted**, and closing a file after changing nothing but column widths loses those without asking.
* **`BY` as the first argument of a call is a keyword** when a key follows; a column literally named `BY` must be written `[BY]` there.
* **Everything is held in memory**; very large databases cost proportional RAM.
