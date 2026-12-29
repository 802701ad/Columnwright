# Storage

Part of the [Columnwright Code Guide](../CodeGuide.md), whose section numbers go on here. Paths that start with `Model/` or `Data/` are in `Columnwright.Core/`; others are in `Columnwright/`.

## 11. Persistence

### SQLite: `Data/Storage/SqliteTableStore.cs`

| Method | Purpose |
|---|---|
| `Load(path)` / `Load(connection)` | Read every table into a `GridModel` (all values as text), plus each table's custom functions from the metadata table |
| `Save(path, tables, overwriteTarget)` | Write tables (see §5 for the two modes, and for the check before updating in place) |
| `CreateSavedSnapshot(path, tables)` | In-memory copy for SQL: a backup of the existing file, then the open tables' calculated values (`ValueDatabase.Fill`) |
| `OpenConnection(path, readOnly)` | Shared connection factory |

* **Cells are saved as source** (`WriteMode.Source`), so a formula is stored as `=Qty * [Unit price]` in a `TEXT` column. **Snapshots use `WriteMode.Values`** (computed results), because SQL over formula text would be meaningless.
* **Metadata table `table_meta`**, deliberately generic (not branded):

  ```sql
  CREATE TABLE table_meta (table_name TEXT NOT NULL, section TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL,
                           PRIMARY KEY (table_name, section, key)) WITHOUT ROWID
  ```

  The sections are `columns` (key = column name, value = the inline table used in the Text view), `functions`, `values` and `validations` (key = name, value = formula text), and `charts` (key = name, value = the chart's inline table from the Text view). Section `row_order` (key = `config`) holds the declared order of the rows as its `[order]` text. Section `order` (key = `position`) holds the tab order, written only when it differs from the order of the tables in the database, which updating a file in place can't change. It is created **only when there is one of these to store**, so ordinary files stay clean. `GetMetaTableState` classifies an existing table of that name as *Missing / Ours / Foreign* by checking its column names; a foreign table with the same name is treated as an ordinary sheet and never touched (and saving custom functions or other settings then fails with an explanatory `InvalidOperationException`, which `MainForm` shows; column widths alone are left out quietly). Saving rewrites only the written tables' rows and removes rows of tables that no longer exist.
* The metadata table is hidden from the sheet list on load, but only when it is "ours".
* **Other programs' databases.** A file written from scratch gets `PRAGMA application_id` `0x584C5253`. `IsColumnwrightFile` accepts that mark (`XLRS`, from the old extension) or one of the extensions in `FileTypes`: `.clrs` / `.clrz`, or the older `.xlrs` / `.xlrz`; for anything else `MainForm.Foreign.cs` warns on open and asks before saving in place. Saving in place never adds the mark. `LoadTable` selects `+"column"` rather than `*`, because `System.Data.SQLite` converts a value to the declared type of its column, which changes dates and large numbers and can fail.
* Loading is **lenient**: a broken function definition is kept as written and never prevents the file from opening.
* **ID column** (`Model/RowIds.cs`): `RowIds.Ensure` adds a last column `ID` if there is none and fills blank cells with random version 4 GUIDs from `RandomNumberGenerator`. `MainForm` calls it before a save and after applying edited text (`RefreshTextViewInPlace` then shows the new IDs without moving the caret from its row); loading, opening the Text view and SQL snapshots don't. When the appended ID column is all the stored table lacks, `Save` uses `ALTER TABLE ... ADD COLUMN` rather than recreating the table.

### TOML: `Data/Storage/GridTomlSerializer.cs` + `Model/TOMLHeredoc.cs`

* **Column formats are display and entry only.** `GridModel.GetDisplay` is for the grid; `GetCell` (formulas, SQL, saving, export) stays unformatted. `GridModel.ShowsNumber` decides what is drawn on the right: what formulas take as a number, and dates in a date column. `ColumnFormat.ToStored` runs only where the user types or pastes into the grid. Nothing is validated.
* **Writing** is hand-rolled: optional `[columns]`, `[order]`, `[functions]`, `[values]`, `[validations]` and `[charts]` tables, then one `[[rows]]` block per row, one `header = value` line per cell, each written by `HeredocToml.AppendKeyValue`.
* **`HeredocToml`** writes the plainest value form that needs **no escape sequences** (`"..."`, then `'...'`, then a `<<EOT ... EOT` block). That block is *not* real TOML, so `ExpandHeredocs` rewrites them to ordinary strings before the text reaches the parser.
* **Reading** registers a private `GridModelTomlFormatter` with CsToml. It discovers columns from the keys used in the rows; without rows, or if a column is given as `{}`, `[columns]` is the list of them, which is how `Serialize` writes a table that has no rows. It reads `[functions]` (as a table node, or an inline table), applies functions *before* adding rows, then adds the rows. Formula text is just a string value. A bad `[functions]` entry throws `FormatException`; a bad *formula* does not (the cell shows an error).
* `FormatErrorMessage` turns CsToml's exceptions into a user message with line numbers.

| Text | SQLite |
|---|---|
| `[[rows]]` blocks | table rows |
| `header = value` | a `TEXT` column named `header` |
| `[functions]` | rows of `table_meta` with `section = 'functions'` |
| `[order]` | the row of `table_meta` with `section = 'row_order'` |
| `[charts]` | rows of `table_meta` with `section = 'charts'` |
| formula `=Qty * 2` | the string `=Qty * 2` |

### The archive: `Data/Storage/TomlArchiveStore.cs`

A `.clrz` file is a zip archive of text, for people who want to read or compare their files. It holds:

* `global.toml`: a version number and one `[[tables]]` entry (`name`, `file`) per table, in the order of the tabs;
* `tables/<name>.toml` for each table: exactly its Text view (`GridTomlSerializer.Serialize`), so there is no second format to keep up. Characters that a file name can't have become `_`, and a number is added if two names then agree.

Loading reads the `Library` table first, as the others may use its functions, and is lenient about bad definitions, like loading a database. The archive holds what the Text view holds and no more.

### AI export and edits: `Data/Ai/WorkbookExport.cs` + `Data/Ai/AiEdits.cs`

* **Export** is one text: `Data/Ai/AiGuide.cs` (language and formats; the function list comes from `FunctionCatalog`), then each table as its Text view under a `#=== table: name ===` line, with errors, `SQL()` answers, values and failing validations as comments, then the request. Unused rows at the bottom of a sheet are left out.
* `AiTopics` marks the optional parts of the guide (the check boxes in `AiWizardDialog`); `AiGuide.Build` names what it left out.
* **Import** reads `[[edit]]` entries (TOML, heredocs allowed) and applies them to clones (`GridModel.Clone`, in `Model/GridModel/GridModel.Editing.cs`) that have their own `TableLinks`. Any bad edit rejects the batch. It then runs the queries on copies of before and after, and reports the errors that are new.
* `MainForm.Ai.cs` and `AiWizardDialog.cs` are the UI. The wizard (request, reply, review) uses `AiRequestBar` for **Ask AI** and **Copy Prompt**, keeps the conversation with the built-in service for follow-ups, and confirms before the workbook is first sent. The checked result's tables replace the open ones.
* The operations are listed in `AiGuide`; keep it in step with `AiEdits`.
* `[external]` is exported with `ExternalSource.RedactedSource()`, never the raw source. `set_external` changes only the settings it is given, and a source sent back in its redacted form keeps the real one.
