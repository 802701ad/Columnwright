# The user interface

Part of the [Columnwright Code Guide](../CodeGuide.md), whose section numbers go on here. Paths that start with `Model/` or `Data/` are in `Columnwright.Core/`; others are in `Columnwright/`.

## 12. The UI layer

### `MainForm`

The coordinator. It owns the menu bar, a `TabControl` for the *Grid / Text* views, the `SheetTabBar`, and the status bar, and asks the user about files. What is open is in its `_document` (see below). Notable pieces:

* **The document** (`Data/Workbook/Document.cs`) holds everything about the open file that doesn't depend on how it is looked at, so it is tested without a window (`DocumentTests`). `ShowDocument` puts another one in the window. The tabs follow it: whatever adds, removes, renames, replaces or reorders a table does so in the document first, then in the tabs (`AddTable` does both). `CurrentModel` is the selected tab's `Tag`.
* `CommitActiveViewToModel`, `TryCommitAndGetActiveModel` and `SyncTextToModelIfDirty` make sure whichever view is active is flushed to the model before operations that need it (save, add column, run SQL).
* Column commands (`PromptAndInsertColumn`, `RenameColumn`, `PromptColumnSettings`, `DeleteColumn`) validate names, then call the model inside `RunReversibly`. `DeleteColumn` warns about formulas that refer to the column.
* **The order of a table** (`MainForm.Order.cs`). `UpdateOrderBar` shows `OrderStatus.Of(model)` in the `OrderBar` above the grid: a row of `OrderPart`s (labels, columns with an arrow, notes, links), kept short because it is always in sight; sentences go in the tip. `AskForOrder` opens the `OrderDialog` once per table when a formula that goes by the rows is entered; `PutTablesInOrder` asks for the rest before a save. Once the order is settled the same bar suggests validations (see [Validations](../CodeGuide.md#validations)). Another program's own file, saved in place, is left alone. Declaring goes through `RunReversibly`.
* **Status bar.** `UpdateStatusText` sets the position and hint (for a formula cell, its error or the rows it reads; the formula is in the formula bar). `UpdateStatus` additionally asks `FormulaHelp.Describe` while a cell is being edited and shows the result with `ShowHelp`: three adjacent labels (before / **active** / after) because one label can't mix fonts. The hint is a `HintLabel`, which cuts off the end of a long one and shows it whole in a tip.

### `GridEditor`

A custom control that draws everything itself, so it can handle large tables, multi-line cells and per-cell colours. It is one class in a file per subject: `GridEditor.cs` has the state and the public API, and the others are named for what they do (see [Repository layout](../CodeGuide.md#2-repository-layout)).

It is in `Columnwright.Controls`, which knows nothing of Columnwright's tables. Everything it shows and changes comes from a `GridSource` (`Columnwright.Grid`): a source writes `ColumnCount`, `RowCount`, `Header`, `GetText` and `Write`, and overrides more for what its data can do besides, such as inserting rows, sorting, undo, chips, pick lists and tips. It raises `CellChanged` and `StructureChanged`, and the grid follows. `MemoryGridSource` is the smallest one. `TableGridSource` (`Columnwright.Core/Grid/`) is the one for a `GridModel`, so that what an entry, a paste or an undo does to a table is there, without a window, and tested. The window uses `TableGrid`, a `GridEditor` with that source and the few things only tables have (`Model`, `ArrangeRows`, `TakeHistory`). Where this section names a model method, the grid reaches it through the source.

#### Layout and scrolling

Code: `GridEditor.Layout.cs`. Column left-edges and row tops are precomputed arrays (`_colLeft`, `_rowTop`); `RecalcColumns` / `RecalcRows(first)` refresh them from the source. Row heights come from `GetRowLines`, up to `MaxAutoLines`, unless set by the user.

#### Painting

Code: `GridEditor.Painting.cs`. Only visible rows and columns are drawn. `GetKind` says what colour a cell has, such as `GridStyle.FormulaText` or `ErrorText`; a column with formulas gets an `ƒ` in its header (`HasFormulaMark`).

#### Several cells

Code: `GridEditor.Selection.cs`. A block around the current cell, as two corners in *positions* on the screen, so a sorted or filtered table never has a hidden row in it. The current cell stays the one that is typed into. `SelectCell` lets go of the block, and so does anything that changes how many rows show, their order, or the columns; `MoveTo(keepBlock)` is how Enter and Tab stay inside. What is done to it takes a list of table rows and is in `Model/GridModel/GridModel.Block.cs` (`ClearCells`, `FillCells`, `Summarize`, `RemoveRows` / `RestoreRows`). `SelectionChanged` updates only the status text.

#### The current cell and editing

Code: `GridEditor.Editing.cs`, `Columnwright.Grid/EditBuffer.cs`. One current cell. The *in-cell editor* is also hand-drawn. `EditBuffer` (`_edit`) holds the text, caret and selection, and knows what typing, deleting and moving by character, word or line do to them; it has no UI, so it is tested. The grid turns keys and the mouse into calls to it, and scrolls and draws. After every such call comes `AfterCaretMoved()`, which scrolls to the caret and raises `EditTextChanged`; a change of the text goes through `ChangeText`, which does that and fits the row's height.

#### The formula bar

Code: `UI/FormulaBar.cs`, `GridEditor.Bar.cs`. The formula bar is a second view of this editing, not an editor: it paints `EditText`, the selection and the caret, and passes clicks on (`EditInBar`, `PlaceCaret`). It never takes the focus, because the grid commits when it loses it, and so every key, picking cells and undo work without code of their own. `_editingInBar` only says where the caret is drawn, and that Up and Down go by the bar's lines (`StepInBar`).

#### A cell in a window

Code: `CellTextDialog`, `MainForm.EditCellInWindow`. Opening a window takes the focus, which would commit the edit, so `SetEditAside` keeps it as a `Draft` first. OK goes through `SetCurrentCell`, like typing; Cancel goes on with the draft (`ResumeEdit`).

#### A row in a window

Code: `RowDialog`, `MainForm.EditRow`, `TableGridSource.EditRow`. The dialog hands back only the cells that were changed. Each is entered as `Write` enters a typed one (dates, names in link columns, changes to the other end of a link), and the steps are `Chained`, so that one Ctrl+Z takes back the row. `GridModel.HoldsLongText` decides which columns get a large box.

#### Source cells

The cells that the selected formula reads in other rows are outlined (`GridModel.SourcesOf`). The rows come from the vectors the results came from (`AnalyticVector.SourceOf`), so the outline can't disagree with the value. This, the "Calculated by / Shown by" of the order bar and the blue row numbers exist because the grid may show the rows in another order than formulas go through them.

#### New tables

New tables have columns `Column1` to `Column10`, not letters, which would suggest addresses. `ExternalPull.IsPlaceholder` recognises them (and the `A` to `J` of older files) so that a first pull can replace them.

#### Picking cells

Code: `GridEditor.Picking.cs`. While a formula is typed, a click (`TryPick`) or an arrow key (`PickNeighbour`) writes a cell's name. `FormulaHelp.FindPick` says whether a name can go at the caret, and `GridModel.PickFor` (both through the source) what to write, counting rows as `LAG` does in the declared order. `_picked` remembers the text written, so that the next pick replaces it; any other change of text or caret ends that.

#### Undo/redo

Code: `Model/EditHistory.cs`, `TableGridSource.Rows.cs`, `GridEditor.Undo.cs`. `EditHistory` holds two stacks of `EditStep`s and changes the tables when one is undone or redone; it has no UI, so it is tested. The source makes a change and records it (`Record`), and after an undo the grid goes to the cells that the `GridUndo` it gets back names. A step is one of: cell changes within one row (holding **source** text), changes to a block (`Pasted`: a paste, clear or fill, replayed by `GridModel.Replay`, which notifies once, not per cell; `Area` is selected again), an inserted row, deleted rows, cells changed through a link, maybe in another table (`Linked`), or rows moved to their places. A `Chained` step is undone and redone along with the one before it. Each step knows its table, and undoing one of another table shows that table first (`ShowTable`). An ID column appended by `RowIds.Ensure` leaves the steps alone; any other column-schema change clears them (`EditHistory.ColumnsChanged`).

#### Undoing everything else

Code: `MainForm.Undo.cs`, `Document.Change`, `Model/ChangeHistory.cs`. A change to columns, tables, values, functions, validations or sources goes through `RunReversibly(label, change)`. `Document.Change` first keeps a `Snapshot`: clones of all tables, plus a `ViewState` from the window with the selection and the grid's steps so far, pointed at the clones. The grid starts afresh, so its steps are always the ones since the last such change. Ctrl+Z empties them first, then returns to the snapshot and hands its steps back; Ctrl+Y does the reverse. **A change that goes neither through the grid nor through `RunReversibly` is passed over by Ctrl+Z and lost.** At most 20 snapshots are kept.

#### Keeping rows in order

A changed row is `TableGridSource._looseRow` until the user leaves it, so that it isn't pulled away while being filled in; `SettleRow` then moves it (`GridSource.Settle`). Whatever changes many rows calls `ArrangeRows`. Undoing leaves rows where they were, and the order bar offers to put them right.

#### Clipboard

Code: `GridEditor.Clipboard.cs`. `CopyCell` puts the *display* on the clipboard for other programs, and remembers the *source* together with the clipboard's change counter (`GetClipboardSequenceNumber`). `CopyBlock` does the same for several cells, which other programs get from `DelimitedText.Write`. `Paste` uses what it remembers only if nothing else was copied since, so pasting a formula into another cell of the grid keeps it a formula.

#### Hover tips

Code: `GridEditor.Hover.cs`, `TableGridSource.Typing.cs`. A timer (about 450 ms) plus a `ToolTip`, with the text from `GetTip`: over a formula cell it shows formula and result (or the error); over a header with formulas, how many cells are formulas.

#### Find

Code: `MainForm.Find.cs`, `UI/FindBar.cs`. `Model/Finder.cs` does the searching. It gives sorted lists of *places*, numbers in the order things are gone through: position × columns + column in a table, the character in text. So `Finder.Step` serves both views. `UpdateStatus` calls `RefreshFind`, which costs nothing while the bar is closed; results are kept per table until `GridModel.ShownStamp` changes. The grid asks `GridSource.Matches`, which is `Finder.Matches`, for each cell it paints (`GridEditor.Highlighted`) rather than looking in the list.

#### Replace

`Finder.Replaced` gives a cell's new text, or null if the text was not typed there; `Finder.ComesFrom` names what it comes from instead. `GridModel.ReplaceIn` changes many cells and notifies once, and the grid records it as one `Pasted` step. What was left alone is counted after replacing, because results of formulas follow the change. In the Text view it uses `TextBox.Paste`, which Ctrl+Z can take back.

#### Renaming in the header

Code: `GridEditor.Rename.cs`. A `TextBox` over the header, finished by `CommitEdit` like a cell, so that saving can't miss it. The first click of a double-click has already sorted; `HeaderClickTakenBack` puts back the view kept from before it, so that a single click need not wait.

#### Alt

Code: `GridEditor.Keyboard.cs`. Windows goes to the menu bar when Alt is let go after a key it was not told of, so the grid swallows that key-up if it handled a key with Alt (`_altUsed`).

#### Sorting and filtering

`GridModel.View` (`Model/RowView.cs`) says which rows are shown and in what order; `InsertRow`, `RemoveRow` and column changes keep it in step. In the grid, row numbers passed around (`_curRow`, hit tests, `CellRect`, undo steps) are always *table* rows; `_rowTop` and the painting loop work in *positions*, converted with `PositionOf` / `RowShownAt`. A click on a header raises `HeaderClicked`, and `RowView.ClickSort` decides what comes next (up, down, off); it leaves the current cell at its place on the screen (`TableGrid.ChangeView` with `stay`), where the menu commands keep it on its row. The commands are in `MainForm.View.cs`, the value picker in `FilterDialog.cs`. Text is ordered by `Model/NaturalText.cs` ("Year 2" before "Year 10"), which `ExternalPull` uses too; comparisons inside formulas don't.

#### Events

Events the owner uses: `CurrentCellChanged`, `SelectionChanged`, `EditingChanged`, `EditTextChanged`, `ColumnContextMenuRequested`.

### `SheetTabBar`

An owner-drawn, Excel-style tab strip: select, add (`+`), inline rename (double-click), drag to reorder, scroll buttons (repeating while held), a list of all tabs when they overflow, context menu (which is where a table is deleted). It is in `Columnwright.Controls`; the window says what a tab is called (`ItemName`) and which get an icon (`MarkOf`, `UI/TabMarks.cs`). It raises `NewTabRequested`, `DeleteTabRequested`, `TabsReordered`, `TabRenameRequested` (cancellable) and `TabSelecting` (cancellable, which `MainForm` uses to refuse leaving a Text view with invalid text). Each tab is a `SheetTabItem(Name, Tag)`. A tab's width depends only on its name, so selecting never moves its neighbours. `MainForm` handles Ctrl+Page Up / Down, and deletes through `RunReversibly` so Ctrl+Z restores the table.

### Dialogs

* `InputDialog.ShowPrompt(owner, title, prompt, initial, validate)` – a prompt with a validation callback that shows the message inline.
* `ChartWindow` (modeless; `MainForm.Charts.cs` opens it) - one chart of a table. It holds the chart being chosen and saves it only when asked, through `RunReversibly`. A timer finds the table again by model or name, since undo and the Text view replace models, and redraws when `ShownStamp` or the saved charts change. `ChartView` draws the shapes `ChartLayout` makes; `ChartSvg` writes the same ones into reports.
* `SqlQueryDialog` – editor, run button, a results `TabControl`, and a *Tables* tab. Its starter text is a **data dictionary** of the snapshot (tables and columns; `Data/Sql/DataDictionary.cs`) written as SQL comments. The rows above the editor (`AiRequestBar`) ask `SqlAssistant` for a query or copy the prompt.

### `Theme`

The window's colours and the monospace font. The values come from `GridStyle.Default` in `Columnwright.Controls`; a `GridStyle` with others can be given to the grid and the tab bar.
