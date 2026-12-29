# Columnwright User Guide

Columnwright is a table editor with spreadsheet-style formulas: Excel, and then some. Its files are SQLite databases, but it is [not a general database editor](#databases-made-by-other-programs). You open a file, edit its tables in a grid, and save them back. A column can mix plain values and formulas, formulas can look at other rows (running totals, previous value, ranking), and you can define your own functions, which can even take whole columns as arguments (`SumIf`, `PctOfTotal`). A shared **library** of 71 such functions comes with the sample tables, built entirely from the program's core functions.

This guide is organised by task. If you just want to see what it can do, start with [Quick start](#1-quick-start) and read the example sheets.

**Contents**

1. [Quick start](#1-quick-start)
2. [The window](#2-the-window)
3. [Files](#3-files)
4. [Tables (the tabs at the bottom)](#4-tables-the-tabs-at-the-bottom)
5. [Editing cells](#5-editing-cells)
6. [Columns](#6-columns)
7. [The Text view](#7-the-text-view)
8. [Formulas](#8-formulas)
9. [Function reference](#9-function-reference)
10. [Analytic functions: looking at other rows](#10-analytic-functions-looking-at-other-rows)
11. [Custom functions and the library](#11-custom-functions-and-the-library)
12. [Running SQL](#12-running-sql)
    - [External tables](#external-tables-pulling-from-a-file-or-a-url)
13. [Validations](#13-validations)
14. [Values: totals and other table-wide results](#14-values-totals-and-other-table-wide-results)
    - [Charts](#charts)
15. [Keyboard and mouse cheat sheet](#15-keyboard-and-mouse-cheat-sheet)
16. [Limits and things to know](#16-limits-and-things-to-know)
17. [Troubleshooting](#17-troubleshooting)

---

## 1. Quick start

Columnwright works like any other document program. It starts with a new, empty, untitled file; **Open** opens an existing one, and a file named on the command line (`Columnwright.exe budget.clrs`, or a file dropped on the program's icon) is opened at start.

For a tour, choose **File → New from Samples**. It makes a new, unsaved file with fourteen example tables, shown as tabs along the bottom of the window:

| Table | What it shows |
|---|---|
| **Formulas** | Calculated columns: Net, VAT, Gross, `IF`, text functions, `IFERROR`. Also a value typed over a formula, an error you can learn to read, and the `==` escape. The Notes column explains what to look at. |
| **Analytics** | Functions that look at other rows: running totals, previous value, change, share of total, rank, moving average, numbering within a group. |
| **Custom functions** | Three functions defined for that one table (`Margin`, `Tier`, `WithVat`) and used in its formulas. |
| **Library** | 71 ready-made functions (`Clamp`, `Contains`, `EoMonth`, `Pmt`, `SumIf`, `ZScore`...) shared by *every* table. Each is written out in plain sight, with an example and a live result. Add your own in the blank rows. |
| **Using the library** | The library at work on a small sales ledger: dates, shares of total, changes, z-scores, running shares, conditional totals. |
| **Invoice**, **Rates** | [Values](#14-values-totals-and-other-table-wide-results): totals, tax and constants in the panel on the right, a rate looked up from another table, a query, and a validation on the totals. |
| **Customers**, **Orders** | [Linked tables](#names-and-links-between-tables): each customer stored once, with a count and total of their orders. |
| **Stock**, **Sales**, **Reorders**, **Queries** | `SQL()` formulas, which show the answer to a query when you press F9 ([Running SQL](#12-running-sql)). The first three also have [validations](#13-validations): type `-1` into OnHand on **Stock** to see the red banner. |
| **Reports** | Two [saved reports](#saved-reports), run from **Data → Reports...**. |
| **Function reference** | Every built-in function with its usage, a description and a working example. |

**Take a two-minute tour:**

1. Open the **Formulas** tab. The blue cells are formulas; the black ones are plain values.
2. Click a blue cell. The formula bar above the grid shows its formula. Hover over one and a tip shows the formula and its result.
3. Press **F2** on a blue cell to edit it, or click in the formula bar. As you type inside a function's parentheses, the status bar shows how to call that function.
4. Open **Analytics** and click through the columns to see what each analytic function does.
5. Open **Library**, change a definition (say `Clamp`), then look at **Using the library**: every table that uses the function has changed.
6. Open the **Text** view (the second tab at the top) on **Custom functions** to see its `[functions]` section.
7. Open **Invoice** and press **F4** to see its values. Change a Qty and watch the totals follow.
8. Open **Stock** and press **F9** (Data → Run SQL). The gray `#SQL?` cells fill in with what the other tables say.

> The examples are only a starting point: change anything, and use **Save** to keep your copy. **New from Samples** always gives you a fresh one.

---

## 2. The window

```
┌────────────────────────────────────────────────────────────────────────────────────┐
│ File  Edit  Table  Row  Column  Data  View  Help     ▶ Run SQL (F9)                │  menu bar
├────────────────────────────────────────────────────────────────────────────────────┤
│ [ Grid ]  [ Text ]                                                                 │  view tabs
│ Order  ↑ Item   Change                                                             │  order bar
│ Net        =Qty * [Unit price]                                                     │  formula bar
│ ┌────┬──────────┬──────────┬─────────────┐                                         │
│ │    │ Item     │ Qty      │ Net       ƒ │                                         │  column headers (ƒ = has formulas)
│ ├────┼──────────┼──────────┼─────────────┤                                         │
│ │  1 │ Widget   │ 3        │ 29.97       │                                         │  the grid
│ │  2 │ Gadget   │ 12       │ 294         │                                         │
│ └────┴──────────┴──────────┴─────────────┘                                         │
├────────────────────────────────────────────────────────────────────────────────────┤
│ [Formulas] [Analytics] [Custom functions] [Function reference] [+]                 │  table tabs
├────────────────────────────────────────────────────────────────────────────────────┤
│ Row 1, Net                                                                         │  status bar
└────────────────────────────────────────────────────────────────────────────────────┘
```

- **Menu bar.** **File** (including *New from Samples*, *Import* and *Export*), **Edit** (undo, copy and paste, find and replace), **Table** (the table as a whole), **Row** and **Column** (the ones selected), **Data** (Run SQL, query with SQL) and **View** (Grid, Text).
- **Run SQL button.** At the end of the menu bar. It runs the `SQL()` formulas, as **F9** does, and is greyed out when the file has none.
- **View tabs (top): Grid and Text.** Two views of the *same* table: the grid, and a text version of it. See [The Text view](#7-the-text-view).
- **Order bar (above the grid).** Shows the columns that decide which row of the table comes first, or asks. Rest the pointer on it for a whole sentence. See [The order of the rows](#the-order-of-the-rows).
- **Formula bar (right above the grid).** The current cell's column and what the cell holds: the formula, where the cell shows its result. Click in it to edit. See [Editing in the formula bar](#editing-in-the-formula-bar).
- **Table tabs (bottom).** One tab per table in the file. See [Tables](#4-tables-the-tabs-at-the-bottom).
- **Window title.** The name of the open file, then "Columnwright". An asterisk (`*`) after the name means there are unsaved changes.
- **Status bar.** On the left, where you are (`Row 3, Net`). On the right, a hint; if it is too long for the window, rest the pointer on it to see all of it. When the selected cell shows an error, the hint explains it. With several cells selected, it shows their sum, average and count. While you type a formula, it shows how to call the function you're in (see [Seeing and understanding formulas](#seeing-and-understanding-formulas)).
- **Formulas panel (right).** The narrow strip opens four tabs: the table's totals and other [values](#14-values-totals-and-other-table-wide-results), your [functions](#11-custom-functions-and-the-library), its [validations](#13-validations), and its [external source](#external-tables-pulling-from-a-file-or-a-url), with **Pull** (**F4**).
- **Blue ƒ in a column header.** That column contains at least one formula.

---

## 3. Files

A Columnwright "file" is a SQLite database. Each **table** in the database is one sheet, shown as a tab. Every column is stored as text. Its extension is `.clrs`, or `.clrz` for a zip archive of text files. They used to be `.xlrs` and `.xlrz`: those files still open, and **Save** keeps their names. To change one to the new extension, use **Save As**.

### Databases made by other programs

**Columnwright is not a database editor.** It can open another program's SQLite database, but saving over it can change the data: empty (NULL) values become blank text, binary data becomes text, and every table gets an [ID column](#the-id-column). A table whose columns you change is rebuilt, losing its column types, indexes and constraints.

You see values as the database holds them, whatever the type of their column. Yes and no are often kept as 1 and 0, for example, and some programs keep a date as a number of seconds.

So when you open a file that Columnwright didn't create, it tells you and offers **Save a Copy...**, which leaves the original as it is. If you carry on without copying, **Save** asks again: **Save a Copy...**, **Overwrite Original** or **Cancel**.

Columnwright knows its own files by their extension, old or new, or by a mark it puts in new files. A file saved as `.db` or `.sqlite` by an earlier version has no mark and is treated as another program's; save a copy once and the copy is recognised.

| To do this | Use | Shortcut |
|---|---|---|
| Start a new, empty file | **New** | Ctrl+N |
| Open a file | **Open** (`.sqlite`, `.db`, `.sqlite3`, or any file) | Ctrl+O |
| Reopen a recent file | **File → Open Recent** (the last nine opened or saved) | |
| Save to the current file | **Save** | Ctrl+S |
| Save under another name | **Save As** | Ctrl+Shift+S |
| Close the file | **Close** | Ctrl+W |

- **New** creates one table called `Sheet1` with 10 empty columns (A to J) and 100 empty rows. It is not saved anywhere until you save it; the title shows `Untitled`.
- If you try to close, open another file, or quit with unsaved changes, Columnwright asks whether to save them.
- **If Columnwright or the computer stops** before you save, the next time you open Columnwright it offers your unsaved changes: **Recover**, **Not Now** (it asks again next time) or **Discard**. The last several seconds of work may be missing, or more in a very large file. Your own file is not touched until you save. The copy is kept on this computer, in `%LOCALAPPDATA%\Columnwright\Recovery`, and is deleted when you save or close.
- **Save** makes the file match what you have open; tables you deleted or renamed are gone from it too. A table that another program added to the file since you opened it is left alone.
- **If the file has changed since you opened it**, because it is open in another window, say, or another program saved it, **Save** tells you first: **Save a Copy...** keeps both versions, **Overwrite** replaces the other changes with yours, and **Cancel** saves nothing.
- **Save As** to a *different* name writes a brand-new file (and replaces it if it already exists, after asking).
- Formulas are saved **as you typed them** (for example `=Qty * [Unit price]`). Other programs that open the file will see that text, not the calculated result. See [Running SQL](#12-running-sql) for how to query the results.
- **Column widths** you choose are saved with the file. They are no reason for Columnwright to ask about unsaved changes, so if a width is all you changed, save before you close. Row heights are not saved.

### Bringing data in

**File → Import as New Table...** adds a CSV (or tab-separated) file or a sheet of an Excel workbook (`.xlsx`, `.xlsm`) as a new table. The first row gives the column names. Commas, semicolons and tabs are recognised. A value starting with `=` stays text and is not run as a formula. A column called `ID` is renamed `Source ID`, because another program's numbers would clash with [row IDs](#the-id-column).

**Dates and amounts.** If a column holds dates such as `3/4/2026` or amounts such as `$1,234.50`, a window shows what they would become. Where the file doesn't settle whether `3/4/2026` is in March or April, you choose; the answer goes for the file's other undecided dates too. Dates are then stored as `yyyy-mm-dd` and amounts as plain numbers, so that they sort and calculate, and the column is [shown](#column-formats-dates) as dates or money. A value that can't be read that way stays as it is. Choose **Leave as text** to change nothing.

**Excel workbooks.** Choose the sheet if there are several. You get the results of formulas, not the formulas, and none of the formatting or charts. A title line above the headings is left out. A workbook protected by a password, or in the old `.xls` format, has to be saved as an ordinary `.xlsx` first. Columnwright doesn't write Excel workbooks: export a CSV, which Excel opens.

To bring in cells from a spreadsheet, copy them there and either [paste them into the grid](#copy-cut-and-paste) or choose **Edit → Paste as New Table**, which takes the first row as the column names and asks about dates and amounts in the same way.

To read the same file again and again, set it up as an [external table](#external-tables-pulling-from-a-file-or-a-url) instead.

### Taking data out

**File → Export** has three choices:

- **This Table as CSV...** writes the table you are looking at, for a spreadsheet or another program: the results of formulas, not the formulas. Every row is written, also those a filter hides. Dates are written as `yyyy-mm-dd` and numbers without currency signs.
- **All Tables for Reporting (SQLite)...** writes a database for [other report writers](#other-report-writers-export-for-reporting).
- **All Tables for AI (Text)...** writes a file for [your own AI assistant](#working-with-an-ai-assistant).

### Working with an AI assistant

There are two ways to use AI, and they are named the same everywhere:

- **Ask AI** sends your request to the built-in AI service and brings the answer back into the window. It is in [Query with SQL](#looking-query-with-sql), in step 3 of [External Source](#external-tables-pulling-from-a-file-or-a-url) and in [Suggest Validations](#13-validations).
- **Copy Prompt** copies the same request for **your own assistant**: paste it into its chat, then bring the reply back.

Those three windows share one layout: a request box (**Enter** asks), **Ask AI**, **Copy Prompt** and **Include sample values**, which starts unchecked. The line below says what Ask AI sends and where. While it waits it counts the seconds, and Ask AI turns into **Stop**.

**The built-in service** is the free models of [Kilo Gateway](https://kilo.ai/docs/gateway), which need no account or key. **They may log what you send and use it to improve their services, so don't use Ask AI with personal or confidential data.** By using them you agree to [Kilo's terms](https://kilo.ai/terms), which require you to be at least 18, or the age of majority where you live if that is higher. Use without an account is tightly limited and may be refused for days; the message says how long. It may change or stop; Copy Prompt always works.

**Another service:** create `%APPDATA%\Columnwright\ai.json` containing `{"url": "...", "model": "..."}` for any OpenAI-compatible service that needs no key. It applies to every Ask AI button. The address must be `https`, or `http` for a model running on your own computer. Reopen the window after changing the file.

**The whole file** can be given to either one, to make changes you then look over and apply. Choose **Data → Ask AI...**; a window takes you through three steps.

1. **Request:** say what you want, then **Next** (Ctrl+Enter). The check boxes say which parts of the reference go with it; all start checked. Unchecking one saves a little space, and the AI is told it was left out so it can ask. Your rows are sent either way. Unchecking **External tables** also leaves out their current settings. The window shows how much will be sent; for a very large file you can send only the first 50 rows of each table (the Library is always whole).
2. **Reply:** choose **Ask AI**, which first asks you to confirm, because the built-in service gets your rows. Or choose **Copy Prompt**, paste it into your own assistant, copy the reply's code block, and choose **Paste Reply** (or **Load File...**).
3. **Review:** read the changes and any new problems, then **Apply**, or **Cancel** to leave the file as it is. If something is wrong, or the reply asked a question, type your answer and choose **Ask AI Again**, or **Copy Follow-up** to paste into the same chat.

If you close the window while your assistant works, open it again and choose **Review It**: a reply with changes on the clipboard is offered there.

After applying, use **Ask AI...** again for your next request: new rows now have IDs the AI hasn't seen.

To upload a file to your assistant instead of pasting, use **File → Export → All Tables for AI (Text)...**, type your request in the chat, and bring the reply back with **Paste Reply** or **Load File...**.

The built-in free models are limited in what they can read and write, so a large file or a long set of changes may be refused or cut off; your own assistant may manage it.
The export holds every table, with formulas as typed, formula errors, `SQL()` answers, values and failing validations, after a short reference to the formula language and the reply format. It includes all your data, so only send it to a service you trust with it. For a very large file you can choose to send the first 50 rows of each table (the Library is always whole).

- The edits can change several tables at once: cells, rows, columns, tables, functions, values and validations. If any one edit is wrong, none are applied.
- Nothing is saved until you save, and one **Ctrl+Z** takes all the applied edits back.
- The assistant can set up [external tables](#external-tables-pulling-from-a-file-or-a-url). Give it a short sample of the data. Read each `external` line in the list of changes before you apply; nothing is fetched until you pull. The export shows existing sources with likely keys replaced by `HIDDEN`: URL user names and passwords, query values, and long mixed letter-and-digit runs. A short key in a URL's path, or one kept in a Library function or a cell, is not hidden.
- The assistant can read links and set which rows a link cell points to. It can't create link columns; set those up in **Column Settings...**.
- Edits find rows by their [ID](#the-id-column). Save after exporting, so a file that didn't have IDs yet keeps the same ones.

### The ID column

Every table is given an `ID` column when you save it, edit it as text, or link to it. Only looking at the **Text** view adds nothing. It is added as the last column, and each row gets its own random GUID (such as `3f2b9c1e-7a4d-4e8b-9c0f-5d6a1b2e3c4f`), which is not sequential or predictable.

- If a table already has a column called `ID` (capitals don't matter), that column is used. Values in it are kept; only blank cells are filled.
- A row you add in the Text view can leave `ID` out; one is generated for it. If you copy a whole `[[rows]]` block, delete its `ID` line, or the copy keeps the same value.
- If you delete or rename the column, a new one with new values is added the next time the table is saved or edited as text.

---

## 4. Tables (the tabs at the bottom)

| To do this | Do this |
|---|---|
| Switch table | Click its tab, or press **Ctrl+Page Up** / **Ctrl+Page Down** for the one before or after |
| Move a table | Drag its tab along the strip and drop it where the blue line shows |
| Add a table | Click **+** (new tables are named `Sheet1`, `Sheet2`, ... and start with 100 rows and 10 columns, `Column1` to `Column10`. Rename a column as soon as you know what it holds: formulas read better, and follow the new name) |
| Rename a table | Double-click its tab, or right-click it and choose **Rename...** |
| Delete a table | Right-click its tab and choose **Delete**, or use **Table → Delete Table**. You are always asked to confirm. In the Grid view, **Ctrl+Z** brings the table back |
| Scroll many tabs | Click or hold the arrow buttons, or use the mouse wheel over the tab strip |
| Find one of many tabs | When the tabs don't all fit, click **☰** beside the arrows and pick from the list |

The **Library** tab is marked **fx** and the **Reports** tab with small bars. A name too long for its tab is cut short; point at the tab to read it all.

Table names cannot be empty, cannot be used twice (case is ignored), and cannot start with `sqlite_`, which SQLite reserves.

Each table has its own columns, its own formulas and, if it wants, its own [functions](#11-custom-functions-and-the-library). A table named **Library** is special: its functions are shared by every table.

### The order of the rows

Every table has an order that **you** choose: by Date, say, or by Year and then Month. "The previous row", running totals, exports and the saved file all go by it. The bar above the grid shows it:

| The bar | Meaning |
|---|---|
| Order ↑ Year ↑ Month | By Year, then by Month, going up |
| Order ↓ Date | By Date, the last rows shown first |
| Order per Account ↑ Date | By Date, starting over for each Account |
| Order ↑ Date? **Yes** **Other** | A suggestion: nothing is chosen yet |
| Order ↑ Item ↑ Price? **Yes** **Other**  3 rows would move | Also a suggestion, but the rows aren't in that order now |
| Order ↑ Date  Qty is 0 or more? **Yes** **No** **Other** | The order is settled, and there is a [validation](#13-validations) you may want |

**Choosing it.** Once a few rows are filled in, the bar suggests what they seem to go by, or if they are in no clear order, columns that would tell them apart; click **Yes** to agree. If rows would move, check first that the order they are in now isn't one you want to keep. For anything else, click **Other** or **Change** (or **Table → Row Order...**):

| Choice | Meaning |
|---|---|
| **Rows go by / then by** | The columns that decide. If one has the same value in several rows, add another: Year, then Month. Names of months and weekdays go in calendar order. |
| **As listed now** | The last resort, for an order that is only in your head, such as steps or priorities. It adds a column called **Row** (and is then called **The order I enter them in**), which Columnwright fills with 1, 2, 3... as you go. A row you insert between 3 and 4 gets 3.5; change a number to move its row. |
| **The year starts in** | For a column of month names, when your year starts in another month. |
| **What is the row before 2025 January?** | Whether the rows go straight on, or start over for each year, account and so on. When they start over, `LAG` finds nothing before the first row of each, and running totals begin again. |
| **Show the last rows first** | Puts the newest on top. Formulas still count from the oldest. |

Columnwright asks for the order when you enter a formula that needs it, such as `=LAG(Amount)`, and at the latest when you save: one window lists every table that has none, each with a suggestion. If that is only a guess and would move rows, you choose between it and **As listed now** before you can save, because the order they were in can't be had back later. The Library and Reports tables don't need one.

When formulas in the table look at other rows, the window also says what your choice means to them, with two of your own rows: "For 2025-03-05 Rent (row 3), the previous row is 2025-03-03 Groceries (row 2)." It changes as you change the columns. If that isn't the row you mean, the order isn't the one you want. Resting the mouse on a suggestion in the bar shows the same.

**Keeping it.** Fill in rows wherever you like. When you leave a row, it goes to its place, and the status bar says where; **Ctrl+Z** puts it back. Rows you paste, pull or edit as text go to their places too. The bar tells you when

- a formula depends on the order and you haven't chosen one;
- some rows are out of place, for example after filling a column (**Put in order** moves them);
- two rows have the same value in the columns that decide, or one of them is blank. Then nothing says which comes first. Correct it, or add a column to the order.

[Sorting](#sorting-and-filtering) the grid is something else: it changes what you see, not the table. The bar then shows both orders, as **Calculated by** and **Shown by** if formulas depend on the first, and the row numbers turn blue. **Clear sort** goes back to the table's, and **Keep this order** makes what you see the order of the table.

Files made before tables had an order open as they always did. The bar shows a suggestion or "Order not set", and you are asked the next time you save.

---

## 5. Editing cells

### Moving around

| Key | Moves to |
|---|---|
| Arrow keys | The neighbouring cell |
| Enter / Shift+Enter | Down / up |
| Tab / Shift+Tab | Next / previous cell, wrapping onto the next or previous row (passing over the column of [row numbers](#the-order-of-the-rows)) |
| Page Up / Page Down | A screenful up / down |
| Home / End | First / last column of the row |
| Ctrl+Home / Ctrl+End | First column of the first row / last column of the last row |
| Mouse wheel / Shift+wheel | Scroll vertically / sideways |

### Finding something

Press **Ctrl+F** (or **Edit → Find...**) and type. A bar opens above the table tabs, the first match from where you are is selected, and every other cell with the text turns yellow.

| To do this | Press |
|---|---|
| Go to the next / previous match | **Enter** / **Shift+Enter**, or **F3** / **Shift+F3** from anywhere |
| See the matches in another table | Click the underlined count, such as `3 in other tables` |
| Close the bar | **Esc** in its box |

- Find looks at **what the cells show**, so it finds the result of a formula and the name in a link cell. It also finds a value as stored: `1234.5` finds a cell that shows `$1,234.50`. Capitals don't matter.
- It goes along the rows as shown. Rows that a filter hides are not searched.
- The random IDs in the [ID column](#the-id-column) are found only by eight characters or more. Otherwise every short number would turn up in them.
- In the Text view, Find goes through the text of the selected table.

**Replacing.** Press **Ctrl+H** (or **Edit → Replace...**) for a second line, with the text to put in its place. Leave it blank to take the text out.

| To do this | Press |
|---|---|
| Replace the current match and go to the next | **Enter** in the second box, or **Replace** |
| Replace all of them, in the rows shown | **Ctrl+Alt+Enter**, or **Replace All**. One **Ctrl+Z** takes it back. |

- In the grid, Replace changes only **what was typed into a cell**. A formula's result, a linked row's name, an ID, a row number or a currency sign comes from somewhere else, so those cells stay, and the status bar counts them. Change the name in its own table, and every link shows it.
- Replace All works on the selected table. To go on in another, click the count of matches there.
- In the Text view it replaces anything in the text, formulas included.

### Selecting several cells

| To select | Do this |
|---|---|
| A block of cells | **Drag** over it, or **Shift+click** its far corner, or hold **Shift** with any key that moves |
| Whole rows | Click a **row number**; drag or Shift+click for more. **Shift+Space** selects the current row. |
| A whole column | **Ctrl+Space** (clicking its header sorts by it) |
| The whole table | **Ctrl+A**, or click the corner above the row numbers |

The cell you began at stays white: it is the one you type into. **Enter** and **Tab** then go round the selected cells. A click or an arrow key goes back to one cell.

Copy, cut, clear, paste, fill and **Delete Rows** work on everything selected, and one **Ctrl+Z** takes it back.

**What do these add up to?** The status bar shows the sum, average and count of the selected cells, so Ctrl+Space answers it for a column. The count is of cells that hold something. IDs, row numbers and dates are not added, and errors are counted apart, as are queries that have [not been run](#12-running-sql).

In a sorted or filtered table you select what you see. Rows that a filter hides are never part of it.

### Changing a cell

- **Type** to replace the cell's content, **F2** to edit it in place, or **double-click** it.
- **Enter** finishes and moves down. **Tab** finishes and moves right. **Esc** cancels the edit.
- **Alt+Enter** (or **Shift+Enter**) starts a new line inside the cell, so cells can hold several lines. The row grows to fit, up to 12 lines; after that `…` says that there is more. Drag the row's border to see more of it.
- **Ctrl+F2** opens the cell in a [window of its own](#writing-a-long-text), for a long text or formula.
- **Delete** or **Backspace** clears the selected cells (when you are not editing). In a selection of several, IDs and "rows that link here" lists stay as they are. A cell that follows its column's formula has nothing to clear, and the status bar says so.
- While editing, the usual text keys work: arrows, Home/End (start or end of the line), Ctrl+Home/End (start or end of the text), Ctrl+arrows (by word), Shift to select, Ctrl+A to select all, Ctrl+Backspace / Ctrl+Delete to delete a word.

### Editing in the formula bar

The formula bar has room for a formula that is longer than its cell. **Click** in it to put the caret there, drag to select, or double-click a word. It is the same edit as in the cell, so everything works the same way: **Enter**, **Tab** and **Esc**, and clicking cells to [use them in the formula](#picking-cells-instead-of-typing-names).

- **Ctrl+Shift+U**, or the arrow at its right end, makes it several lines tall. **Up** and **Down** then move between the lines.
- When a cell follows its **column's** formula, what you type changes that one cell only. **Change for the whole column** opens the column's settings instead. A cell that has its own value there offers **Use column formula**.
- A link cell shows its names. Clicking there opens the list to choose from, as in the cell.

### Writing a long text

**Ctrl+F2**, **Edit → Edit Cell in Window...**, or the same command on the cell's right-click menu opens the cell in a window with room for paragraphs. It works before you start typing or in the middle: what you have typed so far comes along.

- **Enter** starts a new line there, and long lines wrap. Make the window as large as you like; it stays that size until you close Columnwright.
- **Ctrl+Enter** or **OK** puts the text in the cell. One **Ctrl+Z** takes it back.
- **Esc** or **Cancel** leaves the cell as it was. If you were typing in it, you go on from there.
- Formulas can be spread over lines too, which suits a long [`CASE`](#choosing-with-case). The bottom of the window shows how to call the function you are in.

### Copy, cut and paste

Ctrl+C, Ctrl+X and Ctrl+V work on the selected cells (or on selected text while editing).

- Pasting into another program gives the **displayed** values (for a formula, its result), as a block that a spreadsheet understands.
- Pasting into another cell **of Columnwright** gives the cell's **formula or text as typed**. A formula copied to another row is still a formula, and because formulas refer to columns by name it works on that row too.
- **Pasting one cell into several** selected ones puts it in all of them.
- **Pasting a block** copied here or from a spreadsheet fills cells to the right and below the current one, adding rows and columns as needed. Each cell is read as if typed, so names in link columns are matched and dates in date columns converted. The `ID` column and "rows that link here" columns are left alone. One **Ctrl+Z** undoes the whole paste.

### Filling a column

The selection has a small square in its bottom-right corner, the **fill handle**.

| To do this | Do this |
|---|---|
| Copy the selected cells into those below or above them | **Drag** the handle down or up. It replaces whatever those cells hold. **Esc** during the drag cancels. |
| Copy the first selected row into the others (with one cell selected, the cell above into it) | **Ctrl+D** |
| Fill the gaps below, down to the last row with data | **Double-click** the handle. Only **blank** cells are filled, so values you typed over a formula are kept. |

A formula refers to columns by name, so each copy works on its own row. Filling copies exactly, over and over if several rows are selected; it does not continue a series such as 1, 2, 3. One **Ctrl+Z** undoes the whole fill. Rows that hold nothing but an `ID` don't count as data, and the `ID` column has no handle, because copying an ID would give two rows the same one.

### Undo and redo

**Ctrl+Z** takes back your latest change, whatever it was and whichever table it was in, then the one before it, and so on. **Ctrl+Y** does them again. Cells, rows, columns, tables, values, functions, validations, imports, pulls and AI edits are all covered, and saving does not clear the list.

If the change was in another table, Columnwright goes there to show you. Changes to columns, tables and formulas in the panel are kept for the last 20; cell edits before those go with them. In the [Text view](#7-the-text-view), Ctrl+Z works on the text; back in the grid, all you changed there is one step. Column widths, row heights, sorting and filtering are not steps of their own.

### Sizes

- Columns are fitted to their contents when a file opens, up to 40 characters wide.
- Drag the right edge of a **column header** to choose a width yourself; double-click it to fit all of the column's contents.
- Drag the bottom edge of a **row header** to set a row's height; double-click it to go back to automatic height.

### Rows

| To do this | Do this |
|---|---|
| Insert a row below the current one | **Ctrl+Enter** |
| Insert a row above the current one | **Ctrl+Shift+Enter** |
| Add a row (it goes to its [place](#the-order-of-the-rows) when you leave it) | **Tab** from the last cell of the last row, or **Row → Add Row at End** |
| Edit the whole current row | **Shift+F2**, or **Row → Edit Row...** |
| Edit the current row as text | **Row → Edit Row as Text...** |
| Write a new row as text | **Row → New Row as Text...** (inserted below the current row) |
| Delete the current row, or all the selected ones | **Ctrl+-**, or **Row → Delete Row** |

The same commands are on the right-click menu of a cell or a row number. **Ctrl+Z** takes an added row out again, or brings a deleted one back.

A new row starts blank. Columns with a [column formula](#column-formulas-and-default-values) calculate it as soon as you type something in it, and default values are filled in at the same moment. (In a column without either, a formula that other rows share with the current row is copied to the new one.)

**Editing a whole row** opens a window with a box for each column. A column that holds long text or text of several lines in any row gets a large box. A link column gets a list to choose from, or boxes to check if it takes several rows. Formulas are shown as typed; point at one to see its result. The `ID` can't be changed.

- **Ctrl+F2** opens the box you are in as a [larger window](#writing-a-long-text).
- **Shift+Enter** starts a new line. **Enter** does too in a large box, and in a small one goes to the next box.
- **Ctrl+Enter** or **OK** applies the changes, and **Esc** or **Cancel** discards them. One **Ctrl+Z** undoes the whole row.

**Editing a row as text** is handy for long formulas, cells of several lines and wide tables. The dialog shows one `column = value` entry per cell, written as in the [Text view](#7-the-text-view). Press **Ctrl+Enter** to apply, or **Esc** to cancel. Removing a line clears that cell (the `ID` is kept). One Ctrl+Z undoes the whole change.

**Deleting a row** asks for confirmation only if other rows [link to it](#names-and-links-between-tables). Ctrl+Z restores it. If other rows look it up by its `ID`, they show `#N/A` while it is gone. A table keeps one row, so deleting them all leaves a blank one. New tables start with 100 blank rows.

### Sorting and filtering

**Click a column header** to sort by it, click again for the other direction, and a third time to go back to the [table's order](#the-order-of-the-rows). **Shift+click** another header to add it, for the rows that are equal in the first. The column that the table itself goes by switches straight to the opposite direction and back. A column with nothing in it isn't sorted.

For the rest, right-click a column header or cell, or use the **Data** menu.

- **Sort Ascending / Descending** orders the rows by the column: numbers first, then text, with blank cells always last. Numbers inside text go by value, so `Year 2` comes before `Year 10`. The column sorted by before decides between equal values. **▲** or **▼** marks the column.
- **Filter...** shows only the rows with the values you leave checked, marked **▽**. The search box narrows the list to values containing what you type, or comparing with it: `>100`, `<=5`, `<>done`. **OK** keeps the checked values that are listed. Filters on several columns combine.
- **Clear Sort and Filters** shows the whole table again.

Sorting and filtering change only what you see. The rows stay where they are in the table, so row numbers go with their rows, running totals and other functions still follow the [table's order](#the-order-of-the-rows), and nothing changes in the saved file, the Text view or SQL. They are not saved with the file.

While the grid is sorted or filtered, the **row numbers are blue**. Each stays with its row, so 1, 4, 7, 3 means that you are looking at the rows out of their usual order. To see which row a formula such as `LAG` really reads, select it: [the cell is outlined](#seeing-and-understanding-formulas), wherever it is shown.

Editing a cell doesn't move or hide its row; choose **Reapply Sort and Filter** to do that. Rows you add stay visible. Filling a column and pasting a block go into the rows shown, in the order shown.

---

## 6. Columns

Right-click a column header (or any cell) for the column menu, or use the **Column** menu, which acts on the column of the selected cell.

| To do this | Use |
|---|---|
| Add a column at the end | **Column → Add Column...**, or right-click → **Add Column...** |
| Insert a column next to another | Right-click → **Insert Column Before...** / **Insert Column After...** |
| Rename a column | **Double-click its header** and type. **Enter** finishes, **Tab** goes on to the next column's name, **Esc** cancels |
| Change how a column works | Right-click → **Column Settings...** |
| Delete a column | **Column → Delete Column**, or right-click → **Delete Column "name"** |
| Return a cell to its column's formula | Right-click → **Use Column Formula**, or press Delete |

Column names must not be empty and must be unique within the table (capital letters don't count: `Qty` and `qty` are the same name). A table must keep at least one column.

**Formulas follow your changes:**

- **Renaming a column rewrites every formula that mentions it**, so nothing breaks. The rest of each formula is left exactly as you typed it.
- **Deleting a column that formulas use** asks you to confirm first and tells you how many formula cells refer to it. Those cells then show `#NAME?` until you fix them (or add a column with that name back). **Ctrl+Z** brings the column back.

### Column formats: dates

Under **Shown as** in **Column Settings...** you can make a column a date and choose how its dates are shown: **Short date** or **Long date** (both follow your Windows region settings), **ISO** (`2026-03-04`), or a **Custom** format such as `dd mmm yyyy`, using the codes of [TEXT](#formatting-with-text) (month and day names are English).

- **Dates are stored as `yyyy-mm-dd`.** Editing a cell, the Text view, saved files, formulas and SQL all see that form.
- **You can type or paste a local date** into the grid (such as `3/4/2026`, read by your region settings) and it is stored as ISO. Include the year. Anything not recognised is kept as typed.
- **A format never checks or changes existing cells.** Text that isn't an ISO date is shown as it is, so a local date that arrived through the Text view, a file or an AI edit can look like a formatted one. Edit the cell to see what it really holds.
- A formula in a date column that gives a number shows it as a date.
- The format doesn't change how formulas calculate. [Date arithmetic](#dates) such as `=Due + 30` works on any ISO date, formatted or not.

### Currency and custom function formats

**Shown as** also offers two more. Like dates, they change only the screen: formulas, SQL and saved files use the value itself.

- **Currency** shows a number with a symbol and a set number of decimals, using your Windows rules for separators and negatives. The symbol starts as your local one and is saved with the column, so amounts don't change currency on another computer. Typing or pasting `$1,234.50` stores `1234.50`.
- **Custom function** shows what a function makes of each value. It can be any function from the Library or the table's own `[functions]` that takes one value and doesn't look at other rows, such as `x => TEXT(x, "0.0") || " C"`. If the function is later removed, the plain value is shown.

In the Text view: `Price = { type = "currency", format = "$:2" }`, `Temp = { type = "function", format = "Celsius" }`.

### Column formulas and default values

**Column Settings...** also says what blank cells and new rows get:

| Choice | Example | What happens |
|---|---|---|
| **Stay blank** | | Nothing. |
| **Follow a formula** | `Qty * [Unit price]` | Every blank cell shows the formula's result. Change the formula and they all change. |
| **Start with a value** | `open`, `=TODAY()` | Copied into a row when you first type in it, and then an ordinary cell. Existing rows are not changed. |

- **A row with nothing in it** (apart from its ID) stays empty, even in a formula column.
- **Exceptions.** Typing into a formula column overrides the formula for that cell only. The cell is tinted and has a marked corner, and the header tip says how many there are. **Delete** or **Use Column Formula** makes it follow again. To force an empty cell, enter `=""`.
- **Adding a formula to a filled column** blanks the cells that already hold exactly that formula, so they follow it. Others are kept as exceptions unless you untick **Keep them as exceptions**.
- **Removing a formula** writes it into the cells that were following it, unless you untick that option.
- **In files,** a following cell is saved empty, so other programs reading the database see no value there. Query with SQL and `SQL()` see the results.

### Names and links between tables

**Name is a reserved column.** It is what a row is called wherever another table links to it, and it has a purple header marked with a diamond. Names don't have to be unique, and can be a column formula such as `First || " " || Last`.

To link a column to a table, open **Column Settings...**, set **Shown as** to **Link to a table**, and pick the table (only tables with a Name column are listed). Each cell then stores the linked row's ID and shows its Name, so renaming the row renames it everywhere.

- **Choosing:** start typing, press F2, or double-click the cell beside the chip. The list filters as you type, and shows a couple of other columns so that equal names can be told apart. **Enter** chooses, **Tab** chooses and moves on, **Esc** cancels.
- **Adding:** if nothing matches, choose **+ Add "..." to** the table to create the row without leaving the cell.
- **Pasting** a name links it only if exactly one row has that name.
- **Broken links** (no such row or table) are shown in red on a pink background. Deleting a row or table that others link to warns you first.
- **Formulas** see the ID: use `LookupByID(Customer).City` for the linked row's other columns. `Customer = "Acme"` would compare the ID, not the name.
- In the Text view: `Customer = { type = "link", table = "Customers" }`, and cells hold IDs.

#### Turning names you have typed into a table

If a column already holds names typed by hand (a `Customer` column with "Acme" in many rows), right-click it and choose **Make a Table from This Column...** (also in the **Column** menu).

- A list shows every spelling, how many rows use it, and the name it will get. Spellings that differ only in capitals are already one. Those that differ in punctuation or an ending such as "Ltd" or "Inc" are highlighted and given the same name; check them, and change any name to merge or separate rows.
- The new table has one row per name, the column becomes a link to it, and the new table lists the rows that link to each name.
- Naming a table that already has a **Name** column adds to it instead, matching the names it has.
- Formulas that compared the text (`Customer = "Acme"`) need changing, because the cells now hold IDs. The dialog says how many formulas use the column.
- **Ctrl+Z** takes it all back.

#### Counting and totalling linked rows

Right-click a column of linked rows ("rows that link here", or a link to several rows) and choose **Count Linked Rows**, or **Total Linked Rows** and the column to add up. Each adds a column with a formula that follows every change:

| Formula | Gives |
|---|---|
| `=CountByID(Orders)` | How many rows the list holds |
| `=SumByID(Orders).Amount` | The total of their Amount (blanks are skipped) |

#### Several rows in one cell

Set **Shown as** to **Link to several rows** for tags, children, members and the like. Linked rows are drawn as chips. The list stays open while you tick and untick, and **Esc** closes it.

- **Double-click a chip** to go to that row (this works for single links too), or right-click the cell and choose **Go to ...**. Double-click elsewhere in the cell, press F2 or start typing to change the list.
- **Tab** closes the list and moves on. **Ctrl+Z** undoes one tick or untick, including what it changed in other rows or tables.
- Pasted text is read as names separated by commas. Delete empties the cell.

#### The other end: rows that link here

When you set up a link, **Also list them on ...** (ticked by default) adds a column to the linked table listing the rows that point at each record, such as a customer's orders, or a person's parents when the link is Children. You can add one later: set **Shown as** to **Rows that link here** and pick the link.

- The column is marked with an arrow. You can change it from this end too, and the change is made on the other rows. Where those link to one row only, adding one here **moves** it; the list shows where it is now.
- It shows each linking row's Name, or if that table has no Name column, the first thing the row holds.

#### Same at both ends

For a link within one table that reads the same in both directions, such as friends or colleagues, tick **Same at both ends**. Adding Bob to Ann's friends shows Ann in Bob's, and removing it from either removes it from both. Nobody can be listed as their own friend.

The friendship is recorded on one of the two rows. So the Text view, the row text editor and a saved .clrz file show it once, while formulas and the grid see it on both.

#### Keeping links intact

- A table that others link to keeps its **Name** column: it can't be deleted or renamed while the links exist.
- Renaming a table, or a link column, keeps the links and lists that use it.
- Linking needs IDs, so the linked table gets its [ID column](#the-id-column) straight away.
- Copying a link cell into another program gives the names. The fill handle is not offered for lists that are worked out from other rows.

#### Links in the Text view and formulas

- `Friends = { type = "mutual", table = "People" }`, `Children = { type = "links", table = "People" }` and `Parents = { type = "backlinks", table = "People", column = "Children" }`.
- Formulas, `SQL()` and Query with SQL see the linked IDs separated by commas, so `Friends = ""` tests for none. `CountByID(list)` counts them and `SumByID(list).Column` totals a column of theirs; `LookupByID` takes one ID only.

---

## 7. The Text view

The **Text** tab at the top shows the selected table as text, in a TOML-style format. It is useful for adding rows, making sweeping edits, and for [defining custom functions](#11-custom-functions-and-the-library).

```toml
[functions]
Margin = "price, cost => (price - cost) / price"

[[rows]]
Item = "Widget"
Qty = "3"
'Unit price' = "9.99"
Net = "=Qty * [Unit price]"

[[rows]]
Item = "Gadget"
Qty = "12"
'Unit price' = "24.50"
Net = "=Qty * [Unit price]"
```

- Each `[[rows]]` block is one row. Each `name = "value"` line is one cell; the name is the column header. Names with spaces are written in single quotes (`'Unit price'`).
- **Formulas appear exactly as typed**, so a formula column is just text starting with `=`.
- The optional `[columns]` section holds [column formats](#column-formats-dates) and [column formulas and defaults](#column-formulas-and-default-values), one line each: `'Due date' = { type = "date", format = "short" }`, `Net = { formula = "Qty * [Unit price]" }`, `Status = { default = "open" }`. `declined = "unique"` records a [suggested validation](#13-validations) you said no to; remove it to be asked again. `width = 24` is a width you chose, in characters; remove it to have the column fitted to its contents. A following cell is written as `""`.
- The `[order]` section says [what the rows go by](#the-order-of-the-rows): `by = ["Year", "Month"]`, and where needed `separate = ["Account"]` (starting over for each), `first = "April"`, `shown = "last first"` and `numbered = true` (the last column of `by` is numbered as rows are entered). The rows are put in this order when you apply the text, so new ones can be written anywhere.
- The optional `[charts]` section holds the table's [charts](#charts).
- The optional `[functions]` section holds this table's custom functions, `[values]` its [named values](#14-values-totals-and-other-table-wide-results), and `[validations]` its [validations](#13-validations).
- Values with line breaks, or with both kinds of quote marks, are written as `<<EOT ... EOT` blocks so that nothing needs escaping. You can write these yourself:

  ```toml
  Notes = <<EOT
  first line
  second line
  EOT
  ```

- Columns are taken from the names used in the rows, in the order they first appear. A row that leaves a column out gets an empty cell there. Plain TOML numbers (`Qty = 3`) are accepted and read as text.
- A table with no rows has all its columns in `[columns]` instead, in their order: `Item = {}`, or with settings as above. You can write such a list yourself to create columns.

**Applying your edits.** Changes take effect when you switch back to the **Grid** tab, switch to another table, or save. If the text can't be read, a message explains what is wrong and you stay in the Text view so you can fix it. Mistakes *inside a formula* are not errors here; that cell just shows an error value in the grid.

---

## 8. Formulas

### The basics

A cell is a **formula** when what you type starts with a single `=`. Anything else is a plain value.

| You type | The cell is |
|---|---|
| `=Qty * [Unit price]` | a formula |
| `29.97` | a plain value (a number) |
| `hello` | a plain value (text) |
| `==Qty * 2` | the plain text `=Qty * 2` (a leading `==` means "a literal `=`") |

A formula refers to **other columns of the same row, by name**. So in the row for Widget, `Qty * [Unit price]` means that row's Qty times that row's Unit price. Write the same formula in every row of a column and you have a calculated column; a column can also mix formulas and plain values, as in the **Formulas** example sheet, where one row has a typed-in Net.

- **Column names:** write them as they are (`Qty`, `Net_total`). If a name contains a space or any other symbol, or starts with a digit, put it in square brackets: `[Unit price]`, `[2024]`. A `]` inside a bracketed name is written `]]`. Capital letters don't matter when matching names.
- **Numbers:** write them with a dot and no thousands separators: `1.23`, `1e3`.
- **Text:** write it in double quotes: `"large"`. A quote inside text is doubled: `"say ""hi"""`.
- **Blanks** count as 0 in arithmetic and as nothing in text. Text that looks like a number (`"5"`, or a cell containing `5`) works as a number in arithmetic.
- Numbers are shown with up to 15 significant digits, so `=0.1 + 0.2` shows `0.3`. A cell that just passes a value through shows it unchanged (`007` stays `007`).

### Coming from Excel

Formulas use the names of columns, not addresses of cells. There is no `A1` or `A1:A3`; a formula that has one shows an error that says what to write instead.

| In Excel | Here |
|---|---|
| `=A2*B2` | `=Qty * Price`, the same in every row |
| `=A1`, the cell one row up | `=LAG(Qty)` |
| `=SUM(A:A)`, the total of a column | `=COLUMN_SUM(Qty)` |
| `=SUM(A2:C2)`, several cells of one row | `=SUM(Jan, Feb, Mar)` |

**`=SUM(Qty)` is not the total of the column.** `Qty` means the Qty of this row, so that is all it adds. The status bar says so. `AVERAGE`, `MIN`, `MAX` and `COUNT` work the same way, and have `COLUMN_AVG`, `COLUMN_MIN`, `COLUMN_MAX` and `COLUMN_COUNT` for a whole column.

**Numbers are on the right, text is on the left.** A number that stays on the left, such as `1,5`, is text to formulas too. Dates are on the right in a column [shown as a date](#column-formats-dates).

### Picking cells instead of typing names

While you type a formula, **click a cell** and Columnwright writes what that cell is called. It works wherever a name can go: after `=`, an operator, `(` or a comma. The pointer turns into a cross, and the picked cell gets a dashed outline. Typing in row 5:

| You click | It writes |
|---|---|
| A cell in the same row | `Depreciation` |
| The cell one row up | `LAG(Value)`, the Value of the row before |
| The cell three rows up | `LAG(Value, 3)` |
| The cell one row down | `LEAD(Value)`, the Value of the row after |
| A column header | `Value`. Inside `COLUMN_SUM(` that gives the total of the column |

So for "last year's value minus last year's depreciation", type `=`, click the Value above, type `-`, click the Depreciation above, and press Enter.

- **Clicked the wrong cell?** Click another; it replaces the first until you type something.
- **The arrow keys pick too**, when you typed the formula from scratch. **F2** switches them between picking cells and moving the caret; when you open an existing formula they move the caret.
- **A pick is a direction, not an address.** `LAG(Value)` is "the row before" in whichever row the formula stands, so it can be copied down as it is. To use one fixed cell everywhere, such as a tax rate, make it a [named value](#14-values-totals-and-other-table-wide-results).
- **Before and after go by the [order of the table](#the-order-of-the-rows)**, even when the grid is sorted differently or shows the last rows first. If the order starts over for each account, a row of another account can't be picked.
- Inside a function that goes through all rows itself, such as `RUNNING_SUM(`, any cell gives just the name of its column.

Anywhere else, clicking a cell finishes the edit as usual.

### Operators

From loosest to tightest binding:

| Operators | Meaning |
|---|---|
| `=`  `<>` (or `!=`)  `<`  `<=`  `>`  `>=` | Comparison. Gives **1** (true) or **0** (false) |
| `\|\|` | Join text: `="Item " \|\| Id` |
| `+`  `-` | Add, subtract |
| `*`  `/` | Multiply, divide |
| `^` | Power (`2^3^2` is `2^(3^2)`) |
| `-`  `+` (in front of a value) | Negative / positive. Note, as in Excel, that `-2^2` is `4` |
| `( )` | Grouping |
| `AND`, `OR` | Both conditions, or either: `=Qty > 0 AND Price > 0`. `AND` is applied before `OR` |
| `? :` | Choose a value: `=Qty > 10 ? "bulk" : "single"` |
| `CASE ... END` | Choose between several: see [Choosing with CASE](#choosing-with-case) |

From tightest to loosest binding: sign, `^`, `*` `/`, `+` `-`, `||`, comparisons, `AND`, `OR`, `? :`.

`a AND b` is the same as `AND(a, b)`, `a OR b` as `OR(a, b)`, and `c ? a : b` as `IF(c, a, b)`; error messages may use the function names. Only the chosen side of `? :` is calculated. Both sides of `AND` and `OR` always are.

> **`&` is not an operator.** Use `||` to join text. A formula that still uses `&` shows `#PARSE!` and says so; its text is kept, so you only need to change the operator.

Comparing numbers compares their values; if either side is text, both are compared as text, ignoring case. There are no separate true/false values: conditions are numbers, where 0 is false and anything else is true.

### Choosing with CASE

When there are more than two possibilities, `CASE` reads better than `IF` inside `IF`. It is written as in SQL:

```
=CASE
  WHEN Qty >= 100 THEN "pallet"
  WHEN Qty >= 10 THEN "box"
  ELSE "single"
END
```

The first `WHEN` that is true gives the result, and nothing after it is calculated. With a value after `CASE`, each `WHEN` is compared with it, as `=` would:

```
=CASE Status WHEN "new" THEN 1 WHEN "open" THEN 2 ELSE 9 END
```

- **Without `ELSE`**, the result is blank when nothing fits.
- **It is a value like any other**, so it can stand inside a sum, a function or another `CASE`: `=COLUMN_SUM(CASE WHEN Region = "East" THEN Amount END)`.
- **It can go on one line or many.** Alt+Enter starts a line in the cell, and [Ctrl+F2](#writing-a-long-text) opens a window with more room.
- **Text is in double quotes**, as everywhere in formulas, not in single quotes as in SQL.
- **Columns called `End`, `When` and so on still work.** Only a column called `Case` may need brackets, `[Case]`, where a `WHEN` follows it.

### Looking up another row: LookupByID

`LookupByID(id).Column` gives the value of a column in the row that has that ID, in **any** table of the file. No table name is needed, because every row's [ID](#the-id-column) is unique.

```
=LookupByID(CustomerID).Name
=LookupByID(ProductID).[Unit price] * Qty
=LookupByID(LookupByID(OrderID).CustomerID).Name
```

Here `CustomerID` is a column of yours holding the ID copied from the customer's row.

| When | The cell shows |
|---|---|
| The ID is blank | blank |
| No row has that ID | `#N/A` |
| More than one row has that ID | `#VALUE!` |
| The row's table has no such column | `#NAME?` |
| Lookups lead back to where they started | `#CYCLE!` |

- Results follow edits in the other table. Renaming a column rewrites the `.Column` of the lookups that read it, but not inside custom function definitions. Deleting a column does not warn about lookups in use.
- A new row has no ID until the table is saved or switched between Grid and Text, so it can't be looked up before then.
- A very long chain of lookups (each row looking up the one before, a hundred or more deep) shows an error. For running totals use `RUNNING_SUM`.

### Dates

Dates are numbers, as in Excel: the count of days since 30 December 1899, so 3 January 2025 is **45660**. A time of day is the fraction of a day (45660.5 is noon).

- Dates in your data are normally **text** such as `2025-01-03`. Every function that takes a date accepts that text (also `2025/01/03`, or with a time: `2025-01-03 14:30`) as well as a number.
- `DATE(2025, 1, 3)` builds a date. A month or day that runs over rolls into the next: `DATE(2025, 14, 1)` is 1 February 2026, and day 0 is the last day of the previous month (`DATE(2025, 3, 0)` is 28 February 2025).
- Dates calculate: `=DATE(2025, 1, 31) + 30`, or the library's `Days(end, start)`.
- **Arithmetic and comparisons read ISO date text as a date:** `=Due + 30`, `=End - Start` (days between) and `=Due < TODAY()` work. Functions that total a column, such as `COLUMN_MAX`, don't.
- The result of date arithmetic is a number. To show it as a date, give the column a [date format](#column-formats-dates), or use `TEXT` (`=TEXT(x, "yyyy-mm-dd")`) or the library's `IsoDate(x)`.
- Supported dates run from 1 March 1900 to 31 December 9999. As in Excel, a year from 0 to 1899 is counted from 1900, so `DATE(25, 1, 3)` is in 1925.
- `TODAY()` is worked out when the row is calculated, so it refreshes the next time the row changes or the file is opened, not while the window sits open overnight.

### Formatting with TEXT

`TEXT(value, format)` shows a number or date the way you describe. Text in `"quotes"` and symbols such as `$ - ( )` are copied as they are.

| Format | Value | Shows |
|---|---|---|
| `0` | 1234.5 | `1235` |
| `0.00` | 1234.5 | `1234.50` |
| `#,##0` | 1234.5 | `1,235` |
| `#,##0.00` | 1234567.891 | `1,234,567.89` |
| `$#,##0.00` | -1234.5 | `-$1,234.50` |
| `000` | 5 | `005` |
| `0%` and `0.0%` | 0.256 | `26%` and `25.6%` |
| `0;(0)` | -5 | `(5)` (sections: positive; negative; zero) |
| `yyyy-mm-dd` | 45660 | `2025-01-03` |
| `dd/mm/yyyy` | 45660 | `03/01/2025` |
| `d mmm yy` | 45660 | `3 Jan 25` |
| `dddd, mmmm d, yyyy` | 45660 | `Friday, January 3, 2025` |
| `hh:mm` and `h:mm AM/PM` | 0.75 | `18:00` and `6:00 PM` |

`0` is a digit that is always shown; `#` is a digit shown only when needed. In dates, `m` next to hours or seconds means minutes, otherwise months. Month and day names are in English. A value that isn't a number or date is shown unchanged. Formats with more than one block of digits (such as `000-000`) and scientific formats are not supported.

### Seeing and understanding formulas

- **Colour.** Formula cells are drawn in blue; formula cells that show an error are drawn in red.
- **ƒ in the header.** A column with at least one formula has a blue **ƒ** in its header (very narrow columns leave it out to keep room for the name). Hover over the header to see how many cells are formulas.
- **Where the value comes from.** Select a cell whose formula reads another row (`LAG`, `LEAD`, `FIRST`, `LAST`), and the cells it reads get a dashed outline. The status bar names them, even if they are out of sight: `Reads Value and Depreciation of Year 3.`
- **Formula bar.** Select a formula cell and the bar above the grid shows its formula. If the cell shows an error, the status bar at the bottom explains it.
- **Hover tips.** Rest the mouse over a formula cell to see its formula and its result (or the error and why).
- **Editing.** When you press F2 on a formula cell, or click in the formula bar, you edit the formula as typed, not its result.
- **Help while you type.** Inside a function's parentheses, the status bar shows how to call it, with the argument you are on in bold:

  ```
  ROUND(number [, digits])  —  Rounds half away from zero to the given decimals...
         ^^^^^^ bold while you type the first argument
  ```

  If the name isn't a function, it says so and suggests the nearest one: `Roun is not a function. Did you mean ROUND?`

### Errors

A formula that can't produce a value shows an error code instead. Select the cell to read the explanation.

| Shows | Meaning | Typical fix |
|---|---|---|
| `#PARSE!` | The formula isn't written correctly (a missing `)`, an unfinished piece, a stray character). | Press F2; the explanation says what and where. |
| `#NAME?` | A column or function name isn't known, or a custom function is invalid. | Check the spelling. The explanation often suggests the right name (`Did you mean Qty?`). Put a name containing spaces in `[brackets]`. A function needs parentheses: `SUM(...)`. |
| `#VALUE!` | A value of the wrong kind (text where a number is needed), or the wrong number of arguments. | The explanation names the offending value, or gives the correct usage. |
| `#DIV/0!` | Division by zero (or averaging nothing). | Guard it: `=IF(Qty = 0, 0, Net / Qty)`, or wrap it in `IFERROR`. |
| `#NUM!` | The result isn't a usable number (for example `SQRT(-1)`, or a number too large). | Check the inputs. |
| `#N/A` | `IFS` found no true condition, or `SWITCH` found no match and had no default. | Add a final catch-all: `IFS(..., 1, "other")`, or a default value for `SWITCH`. |
| `#CYCLE!` | Formulas depend on each other in a loop (`A` uses `B`, and `B` uses `A`), or an analytic function depends on its own column. | The explanation shows the loop, such as `A -> B -> A`. Break it. A `LAG` on its own column needs the table to have [an order](#the-order-of-the-rows). |

An error in one cell **spreads** to every formula that uses it, so look for the first one in the chain. `IFERROR(value, fallback)` lets a formula recover.

### Good to know

- Formulas calculate **within a row**. To look at *other* rows, use the [analytic functions](#10-analytic-functions-looking-at-other-rows). For a total or constant that belongs to the whole table, use a [value](#14-values-totals-and-other-table-wide-results).
- A cell's text is a formula only if it **starts** with `=`. A leading space makes it plain text. If you open a file that already contains text beginning with `=`, Columnwright will treat it as a formula (nothing is changed until you edit and save). To keep such text as text, put a second `=` in front of it.

---

## 9. Function reference

Columnwright has **86 built-in functions**: 64 ordinary ones and 22 analytic ones. They are deliberately only the functions that cannot be written in terms of others (`TEXT`, `FIND`, `DATE`, `IFS`, `ROUNDUP`, `MEDIAN`, `RUNNING_SUM`...). The rest of what you would expect from a spreadsheet, such as `Clamp`, `Contains`, `EoMonth`, `Pmt` or `SumIf`, is in the shared [library](#11-custom-functions-and-the-library). Everything below is also listed, with live examples, in the **Function reference** table of the sample tables. In the usage lines, `[ ... ]` marks an optional part and `...` means "as many as you like". Function names are not case-sensitive.

### Logic

| Function | What it does | Example |
|---|---|---|
| `IF(condition, then [, else])` | Gives then when the condition is true (not 0), otherwise else (blank if omitted). | `=IF(5 > 3, "yes", "no")` |
| `CASE [value] WHEN condition THEN result ... [ELSE result] END` | The result of the first `WHEN` that is true, or that equals the value. Blank if none is and there is no `ELSE`. Not a function, but [part of the language](#choosing-with-case). | `=CASE WHEN 5 > 10 THEN "big" WHEN 5 > 3 THEN "medium" ELSE "small" END` |
| `IFERROR(value, fallback)` | Gives the value, or the fallback when the value is an error. | `=IFERROR(1 / 0, "n/a")` |
| `IFS(condition, value [, condition, value, ...])` | Gives the value after the first condition that is true. Conditions and values come in pairs; if none is true the result is #N/A. | `=IFS(5 > 10, "big", 5 > 3, "medium", 1, "small")` |
| `SWITCH(expression, value, result [, value, result, ...])` | Compares the expression with each value in turn and gives the matching result. A last, unpaired argument is the default; with no default, no match is #N/A. | `=SWITCH(2, 1, "one", 2, "two", "other")` |
| `CHOOSE(index, value, ...)` | Gives the value in position index (the first is 1). | `=CHOOSE(2, "a", "b", "c")` |
| `AND(condition, ...)` | 1 when every condition is true, otherwise 0. | `=AND(1 < 2, 2 < 3)` |
| `OR(condition, ...)` | 1 when any condition is true, otherwise 0. | `=OR(1 > 2, 2 < 3)` |
| `NOT(condition)` | 1 when the condition is false (0), otherwise 0. | `=NOT(0)` |
| `ISBLANK(value)` | 1 when the value is blank, otherwise 0. | `=ISBLANK(Notes)` |
| `ISNUMBER(value)` | 1 when the value is a number, otherwise 0. | `=ISNUMBER(42)` |
| `ISTEXT(value)` | 1 when the value is text, otherwise 0. | `=ISTEXT("a")` |
| `ISERROR(value)` | 1 when the value is an error such as #DIV/0!, otherwise 0. | `=ISERROR(1 / 0)` |

### Math

| Function | What it does | Example |
|---|---|---|
| `ABS(number)` | The number without its sign. | `=ABS(-3.5)` |
| `ROUND(number [, digits])` | Rounds half away from zero to the given decimals; negative digits round to tens, hundreds... | `=ROUND(2.567, 1)` |
| `ROUNDUP(number [, digits])` | Rounds away from zero to the given decimals. | `=ROUNDUP(2.341, 2)` |
| `ROUNDDOWN(number [, digits])` | Rounds towards zero to the given decimals (the extra digits are cut off). | `=ROUNDDOWN(2.349, 2)` |
| `FLOOR(number)` | Rounds down to the nearest whole number. | `=FLOOR(-3.5)` |
| `CEILING(number)` | Rounds up to the nearest whole number. | `=CEILING(-3.5)` |
| `SQRT(number)` | The square root of a number. | `=SQRT(16)` |
| `POWER(base, exponent)` | The base raised to the exponent. | `=POWER(2, 10)` |
| `MOD(number, divisor)` | The remainder after division; it takes the sign of the divisor. | `=MOD(-1, 3)` |
| `EXP(number)` | e (2.718...) raised to a power. | `=EXP(1)` |
| `LN(number)` | The natural logarithm of a number above 0. | `=LN(10)` |
| `SIN(angle)` | The sine of an angle given in radians. | `=ROUND(SIN(1), 4)` |
| `COS(angle)` | The cosine of an angle given in radians. | `=COS(0)` |
| `ATAN2(x, y)` | The angle, in radians, from the x axis to the point (x, y). | `=ATAN2(1, 1)` |
| `SUM(number, ...)` | Adds the numbers given; blanks are skipped. For a whole column, use COLUMN_SUM. | `=SUM(1, 2, 3)` |
| `AVERAGE(number, ...)` | The average of the numbers given; blanks are skipped. For a whole column, use COLUMN_AVG. | `=AVERAGE(2, 4, 9)` |
| `MIN(number, ...)` | The smallest of the numbers given; blanks are skipped. For a whole column, use COLUMN_MIN. | `=MIN(3, 1, 2)` |
| `MAX(number, ...)` | The largest of the numbers given; blanks are skipped. For a whole column, use COLUMN_MAX. | `=MAX(3, 1, 2)` |
| `COUNT(value, ...)` | How many of the values given are numbers. For a whole column, use COLUMN_COUNT. | `=COUNT(1, "a", 3)` |
| `COUNTA(value, ...)` | How many of the values are not blank. | `=COUNTA(1, "a", 3)` |
| `PRODUCT(number, ...)` | Multiplies the numbers; blanks are skipped. | `=PRODUCT(2, 3, 4)` |
| `MEDIAN(number, ...)` | The middle number when they are put in order (the average of the two middle ones if there is an even count). | `=MEDIAN(5, 1, 9, 3)` |
| `STDEV(number, ...)` | The sample standard deviation of the numbers (needs at least two). | `=STDEV(2, 4, 4, 4, 5, 5, 7, 9)` |
| `VAR(number, ...)` | The sample variance of the numbers (needs at least two). | `=VAR(2, 4, 4, 4, 5, 5, 7, 9)` |

### Text

| Function | What it does | Example |
|---|---|---|
| `LEN(text)` | The number of characters in the text. | `=LEN("hello")` |
| `UPPER(text)` | Converts text to upper case. | `=UPPER("abC")` |
| `LOWER(text)` | Converts text to lower case. | `=LOWER("abC")` |
| `PROPER(text)` | Capitalises the first letter of each word and lower-cases the rest. | `=PROPER("hello wORLD")` |
| `TRIM(text)` | Removes leading and trailing spaces and collapses repeated spaces. | `=TRIM("  a   b ")` |
| `LEFT(text [, count])` | The first characters of the text (1 if count is omitted). | `=LEFT("abcdef", 2)` |
| `RIGHT(text [, count])` | The last characters of the text (1 if count is omitted). | `=RIGHT("abcdef", 2)` |
| `MID(text, start, count)` | count characters starting at position start (the first character is 1). | `=MID("abcdef", 2, 3)` |
| `FIND(find, within [, start])` | The position of find inside within (the first character is 1), matching capital letters; #VALUE! if it isn't there. | `=FIND("c", "abcabc")` |
| `SUBSTITUTE(text, old, new [, instance])` | Replaces old with new throughout the text, or only the nth occurrence when instance is given. | `=SUBSTITUTE("a-b-c", "-", "+")` |
| `REPT(text, times)` | Repeats the text the given number of times. | `=REPT("ab", 3)` |
| `CONCAT(value, ...)` | Joins the values into one text. | `=CONCAT("a", 1, "b")` |
| `TEXTJOIN(delimiter, ignore_empty, value, ...)` | Joins the values with the delimiter between them; with ignore_empty 1, empty values are skipped. | `=TEXTJOIN(", ", 1, "a", "", "c")` |
| `EXACT(text1, text2)` | 1 when the two texts are identical, capital letters included. | `=EXACT("a", "A")` |
| `CHAR(code)` | The character with the given code (65 is A, 10 is a line break). | `=CHAR(65)` |
| `CODE(text)` | The code of the first character of the text. | `=CODE("A")` |
| `TEXT(value, format)` | Shows a number or date in the given format: 0.00, #,##0, 0%, yyyy-mm-dd, dddd d mmmm... | `=TEXT(1234.567, "#,##0.00")` |
| `URLENCODE(text)` | The text made safe to put in a web address. | `=URLENCODE("a b&c")` |
| `VALUE(text)` | Converts text that looks like a number into a number. | `=VALUE("12.5") + 1` |

### Date

| Function | What it does | Example |
|---|---|---|
| `DATE(year, month, day)` | The date for a year, month and day, as a serial number. A month or day that runs over rolls into the next one (day 0 is the end of the previous month). | `=DATE(2025, 1, 3)` |
| `DATEVALUE(date)` | The serial number of a date written as text, such as 2025-01-03. | `=DATEVALUE("2025-01-03")` |
| `YEAR(date)` | The year of a date. | `=YEAR("2025-01-03")` |
| `MONTH(date)` | The month of a date (1 to 12). | `=MONTH("2025-01-03")` |
| `DAY(date)` | The day of the month of a date. | `=DAY("2025-01-03")` |
| `WEEKDAY(date [, type])` | The day of the week: type 1 (default) Sunday = 1 to Saturday = 7; type 2 Monday = 1 to Sunday = 7; type 3 Monday = 0 to Sunday = 6. | `=WEEKDAY("2025-01-03")` |
| `TODAY()` | Today's date as a serial number. It is worked out when the row is calculated, so it refreshes when the row next changes or the file is opened. | `=TODAY()` |

### Database

| Function | What it does | Example |
|---|---|---|
| `SQL(query [, value, ...] [STEP n])` | The answer of a `SELECT` over your tables, filled in by Run SQL. See [Running SQL](#12-running-sql). | `=SQL("SELECT TOTAL(Qty) FROM Sales WHERE Sku = ?", Sku)` |

### Linked rows

| Function | What it does | Example |
|---|---|---|
| `COUNTBYID(ids)` | How many rows a list of linked rows holds. `SumByID(ids).Column` adds up a column of theirs. | `=COUNTBYID("a, b")` |

### Analytic

| Function | What it does | Example |
|---|---|---|
| `LAG(expr [, n] [, default] [BY key] [ORDER BY key])` | The value of expr n rows earlier (default 1) in the group; default (blank) when there is none. A column can build on its own earlier rows. | `=LAG(Amount, 1, 0)` |
| `LEAD(expr [, n] [, default] [BY key] [ORDER BY key])` | The value of expr n rows later (default 1) in the group; default (blank) when there is none. | `=LEAD(Amount, 1, 0)` |
| `FIRST(expr [BY key] [ORDER BY key])` | The value of expr on the first row of the group. | `=FIRST(Amount BY Region)` |
| `LAST(expr [BY key] [ORDER BY key])` | The value of expr on the last row of the group. | `=LAST(Amount BY Region)` |
| `ROW_NUMBER([BY key] [ORDER BY key])` | The position of the row within its group, starting at 1. | `=ROW_NUMBER(BY Region)` |
| `ROW_COUNT([BY key])` | The number of rows in the group. | `=ROW_COUNT(BY Region)` |
| `RANK(expr [, order] [BY key])` | Rank of expr in the group: 1 is the largest (or the smallest when order is 1); ties share a rank. | `=RANK(Amount BY Region)` |
| `RUNNING_SUM(expr [BY key] [ORDER BY key])` | Running total of expr, from the first row of the group to this row. | `=RUNNING_SUM(Amount BY Region)` |
| `RUNNING_AVG(expr [BY key] [ORDER BY key])` | Running average of expr, from the first row of the group to this row. | `=RUNNING_AVG(Amount BY Region)` |
| `RUNNING_MIN(expr [BY key] [ORDER BY key])` | Smallest so far of expr, from the first row of the group to this row. | `=RUNNING_MIN(Amount BY Region)` |
| `RUNNING_MAX(expr [BY key] [ORDER BY key])` | Largest so far of expr, from the first row of the group to this row. | `=RUNNING_MAX(Amount BY Region)` |
| `RUNNING_COUNT(expr [BY key] [ORDER BY key])` | Running count of non-blank values of expr, from the first row of the group to this row. | `=RUNNING_COUNT(Amount BY Region)` |
| `MOVING_SUM(expr, window [BY key] [ORDER BY key])` | Sum of expr over this row and the window - 1 rows before it in the group. | `=MOVING_SUM(Amount, 3)` |
| `MOVING_AVG(expr, window [BY key] [ORDER BY key])` | Average of expr over this row and the window - 1 rows before it in the group. | `=MOVING_AVG(Amount, 3)` |
| `MOVING_MIN(expr, window [BY key] [ORDER BY key])` | Smallest value of expr over this row and the window - 1 rows before it in the group. | `=MOVING_MIN(Amount, 3)` |
| `MOVING_MAX(expr, window [BY key] [ORDER BY key])` | Largest value of expr over this row and the window - 1 rows before it in the group. | `=MOVING_MAX(Amount, 3)` |
| `MOVING_COUNT(expr, window [BY key] [ORDER BY key])` | Count of non-blank values of expr over this row and the window - 1 rows before it in the group. | `=MOVING_COUNT(Amount, 3)` |
| `COLUMN_SUM(expr [BY key])` | Total of expr over the whole column (or the group). | `=COLUMN_SUM(Amount BY Region)` |
| `COLUMN_AVG(expr [BY key])` | Average of expr over the whole column (or the group). | `=COLUMN_AVG(Amount BY Region)` |
| `COLUMN_MIN(expr [BY key])` | Smallest value of expr over the whole column (or the group). | `=COLUMN_MIN(Amount BY Region)` |
| `COLUMN_MAX(expr [BY key])` | Largest value of expr over the whole column (or the group). | `=COLUMN_MAX(Amount BY Region)` |
| `COLUMN_COUNT(expr [BY key])` | Count of non-blank values of expr over the whole column (or the group). | `=COLUMN_COUNT(Amount BY Region)` |


---

## 10. Analytic functions: looking at other rows

Ordinary functions see only their own row. **Analytic functions** look down the whole column, in the [order of the table](#the-order-of-the-rows). They are the ones in the *Analytic* group above.

The first argument is an **expression**, calculated for every row. It can be a column name (`Amount`), or any formula (`Qty * Price`), even one that uses other formulas.

### Groups with BY

Add `BY key` after the arguments to work **separately within each group of rows that share the same key**:

```
=RUNNING_SUM(Amount)                 running total over the whole table
=RUNNING_SUM(Amount BY Region)       running total that restarts for each Region
=LAG(Amount, 1, 0 BY Region)         previous Amount in the same Region
=ROW_NUMBER(BY Region)               1, 2, 3... within each Region
```

Rows belong to the same group when their keys are equal (numbers by value, text ignoring case, all blanks together). A row whose key is an error shows that error.

### Which row is "the previous one"

"The previous row" and "so far" go by the [order you chose for the table](#the-order-of-the-rows). You say it once, for the table, and the formulas don't mention it. If you haven't, Columnwright asks when you enter the first formula that depends on it. If the order starts over for each account, say, then so do these functions, unless the formula has a `BY` of its own.

To see which row it is, select the cell: the row it reads is [outlined](#seeing-and-understanding-formulas). If you sort the grid by something else, or show the last rows first, that need not be the row above.

### Another order with ORDER BY

Now and then one formula needs a different order from the rest of the table. Add `ORDER BY key`:

```
=ROW_NUMBER(ORDER BY Amount DESC, Name)          1 for the largest Amount; equal ones by Name
=RUNNING_SUM(Amount BY Region ORDER BY Amount)   running total from the smallest up, within each Region
```

- `BY` goes before `ORDER BY`. Each key can be followed by `DESC` for the largest first.
- Numbers and dates come first, by value, then text (`Year 2` before `Year 10`), then blanks, which stay last with `DESC` too. Rows with equal keys keep the table's order. A row whose key is an error shows that error and is left out for the others.
- `RANK`, `ROW_COUNT` and the `COLUMN_` functions give the same answer in any order, so they don't take `ORDER BY`.

### Columns that build on themselves

A `LAG` can look at the results of its own column in earlier rows. A value that loses its depreciation each year:

| Period | Value | Depreciation |
|---|---|---|
| Year 1 | `1000` | `=Value * 0.2` |
| Year 2 | `=LAG(Value) - LAG(Depreciation)` | `=Value * 0.2` |
| Year 3 | *the same formula* | `=Value * 0.2` |

You can write the formula in Year 2 by [clicking the two cells above](#picking-cells-instead-of-typing-names). The table goes by Period, and the values are 1000, 800, 640 and so on. They stay with their years if you sort the grid. Enter Year 5 before Year 4, and Year 4 goes to its place and both are worked out again.

Here the table **must** have an order. Until you choose it, every such cell shows `#CYCLE!`. If some of the `LAG`s have an `ORDER BY`, all that build on each other need the same one. `LEAD` works the same way, from the last row up, but the two can't be mixed in one loop.

### Recipes

| You want | Write |
|---|---|
| A running balance with interest | `=LAG(Balance, 1, 0) * 1.01 + Amount` in the Balance column |
| A running total | `=RUNNING_SUM(Amount)` |
| ...restarting for each group | `=RUNNING_SUM(Amount BY Region)` |
| The previous row's value | `=LAG(Amount)` (blank on the first row) |
| ...with a value for the first row | `=LAG(Amount, 1, 0)` |
| The change since the previous row | `=Amount - LAG(Amount, 1, Amount)` |
| Share of the column total | `=ROUND(Amount / COLUMN_SUM(Amount) * 100, 1)` |
| Share of the group total | `=ROUND(Amount / COLUMN_SUM(Amount BY Region) * 100, 1)` |
| Rank (1 = largest) | `=RANK(Amount)` |
| Rank within a group | `=RANK(Amount BY Region)` |
| Rank (1 = smallest) | `=RANK(Amount, 1)` |
| Average of this row and the two before | `=MOVING_AVG(Amount, 3)` |
| Number the rows within a group | `=ROW_NUMBER(BY Region)` |
| Compare with the first value in the group | `=Amount / FIRST(Amount BY Region)` |

### Rules

- **Fixed numbers must be written in the formula.** The offset of `LAG`/`LEAD`, the window of the `MOVING_` functions and the order of `RANK` have to be plain numbers such as `1` or `3`, not other columns, because one calculation serves every row.
- **Blanks are skipped.** `RUNNING_AVG`, `_MIN` and `_MAX` show nothing until a number has been seen; `_SUM` and `_COUNT` show 0.
- **Text that isn't a number** in a column being summed or averaged gives `#VALUE!` from that row on. (`COUNT` and `LAG`/`LEAD`/`FIRST`/`LAST` accept any value.) An error in a row affects every result that includes that row.
- **They follow the order of the table, not the sort you see.** [Sorting](#sorting-and-filtering) the grid doesn't change any result.
- **Only `LAG` and `LEAD` can depend on their own column,** and only once the table has an order. Any other analytic function that does shows `#CYCLE!`, because it would need its own row's answer first.
- **Everything recalculates after every edit.** Editing a cell, adding a row, or changing a formula updates results in every row. This is instant for ordinary tables and takes a fraction of a second on very large ones.

---

## 11. Custom functions and the library

Columnwright's built-in functions are deliberately few: only those that can't be written in terms of others. Everything else (`Clamp`, `Contains`, `EoMonth`, `Pmt`, `SumIf`, `PctOfTotal`...) is an ordinary **custom function** that you can read, change and add to. Functions can live in two places.

### Adding and changing functions in the panel



A table named **Library** defines functions for *every* table in the file. Each row is one function:

| Column | Holds |
|---|---|
| **Function** (required) | the name, for example `Clamp` |
| **Definition** (required) | `parameters => expression`, for example `x, low, high => MIN(MAX(x, low), high)` |
| anything else | for the reader: a category, a description, an example, a live result |

The sample Library has 71 functions, all built from the core ones:

| Group | Functions |
|---|---|
| Logic | `TRUE`, `FALSE`, `XOR`, `Between`, `IfBlank`, `SafeDiv` |
| Math | `Sign`, `Int`, `Trunc`, `IsEven`, `IsOdd`, `Clamp`, `MRound`, `Log`, `Log10`, `Pi`, `Radians`, `Degrees`, `Tan`, `Atan`, `Asin`, `Acos`, `Distance`, `PctChange` |
| Finance | `Pmt`, `Fv`, `Pv`, `Compound` |
| Text | `Contains`, `StartsWith`, `EndsWith`, `Search`, `Replace`, `TextBefore`, `TextAfter`, `FirstWord`, `PadLeft`, `PadRight`, `CountChar`, `Initials`, `Money`, `PercentText` |
| Date | `EoMonth`, `EDate`, `Days`, `AddDays`, `IsoDate`, `Quarter`, `IsWeekend`, `DayName`, `MonthName`, `StartOfMonth`, `Age` |
| Analytic | `PctOfTotal`, `PctOfGroup`, `Change`, `ChangePct`, `CumPct`, `VsAverage`, `Normalize`, `StdevAll`, `ZScore`, `CountIf`, `SumIf`, `AvgIf`, `CountIfBy`, `SumIfBy`, `IsTop`, `IsFirst`, `IsLast`, `DaysSincePrevious` |


- **To add a function,** type a name and a definition into a blank row at the bottom of the Library table. It works in every table at once, including tables you create later.
- **To change one,** edit its definition cell. Every formula that uses it updates.
- **To remove one,** clear its row. **Renaming or deleting the Library table** removes all of the shared functions.
- The column and table names are not case-sensitive. Rows without both a name and a definition are ignored (that is how the blank rows and the notes row are skipped).
- A definition that doesn't work doesn't stop anything: calls to it show `#NAME?`, and the explanation (select the cell) says what is wrong with the definition.
- A function with no parameters is written `() => 42` here, because a cell whose text starts with `=` would be read as a formula.

### A table's own functions

A function that only one table needs can be defined in that table's **Text view**, in a `[functions]` section at the top. Each line is `Name = "parameters => expression"`:

```toml
[functions]
Margin  = "price, cost => (price - cost) / price"
WithVat = "price => ROUND(price * 1.23, 2)"
Tier    = 'margin => CASE WHEN margin >= 0.4 THEN "high" WHEN margin >= 0.25 THEN "medium" ELSE "low" END'
```

A definition that contains double quotes is written in *single* quotes, as `Tier` is above, so nothing needs escaping. That is how Columnwright writes it too. The **Custom functions** example table does exactly this. If a table defines a function with the same name as a library function, **the table's own wins** in that table.

### Writing a function

- **Syntax:** `parameters => expression`. Parameters are names separated by commas, optionally in parentheses: `x, y` or `(x, y)`. With none, write `() => 42`.
- **Names:** letters, digits and `_`, not starting with a digit, and not the name of a built-in function. Capital letters don't matter.
- **Only the parameters are visible.** The body can use its parameters, built-in functions and other custom functions (library or own), but **not columns**. Pass columns in as arguments.
- **No recursion.** A function can't call itself, directly or through others.

**Building on other functions** is the point. These are all in the sample library:

```
Between   = x, low, high => AND(x >= low, x <= high)
EoMonth   = date, months => DATE(YEAR(date), MONTH(date) + months + 1, 0)
EDate     = date, months => MIN(DATE(YEAR(date), MONTH(date) + months, DAY(date)), EoMonth(date, months))
```

### Functions that take whole columns

If a function's body uses an analytic function (`RUNNING_SUM`, `COLUMN_SUM`, `LAG`, `RANK`...), it receives its arguments as **expressions**, not single values, so that the analytic function can work them out for every row:

```
PctOfTotal = x => x / COLUMN_SUM(x)
SumIf      = test, x => COLUMN_SUM(IF(test, x, 0))
```

```
=PctOfTotal(Amount)                       each row's share of the column total
=SumIf(Region = "East", Amount)           total of the East rows (the test is an expression!)
=PctOfTotal(Qty * Price)                  any expression will do
```

What follows from that:

- A fixed number such as a window or offset must be written in the call (`MA(Amount, 3)`) or the definition, not computed from a column, exactly as for the analytic functions themselves.
- An argument that is never used is never calculated, so `Ignore(1 / 0)` is harmless if the function ignores its argument.
- An argument used several times is calculated several times. That's cheap for ordinary expressions, but deeply nested definitions are cut off with an explanation (`The formula needs too much work to calculate` or `is nested too deeply`) rather than being allowed to run away.

### Where they are saved

- **The library** is an ordinary table: it is saved with the file like any other, and appears in the Text view as rows.
- **A table's own functions** are stored in a small table named `table_meta`, created only when some table has its own functions or validations. Columnwright doesn't show it as a sheet. If your file already has an unrelated table with that name and a different layout, Columnwright leaves it alone, and saving a table that has its own functions then stops with an explanation.
- Library functions are **not** part of any other table's Text view or `[functions]` section.

---

## 12. Running SQL

There are two ways, and both only **look**: neither changes your tables. `SQL()` puts an answer in a cell; **Query with SQL** shows results in a window.

### Queries in cells: SQL()

```
=SQL("SELECT TOTAL(Qty) FROM Sales WHERE Sku = ?", Sku)
```

`SQL()` is a formula like any other: the cell stores the formula and shows the answer. The one difference is that queries wait until you choose **Data → Run SQL** (**F9**, or the **▶ Run SQL** button on the menu bar), which runs them all in every table. Until then the cell shows a gray `#SQL?`, and so does any formula that uses it. Gray, because nothing is wrong: errors are red.

- **One value.** A query must give one column and at most one row; total the rows or end with `LIMIT 1`. If it finds nothing, the cell is blank. The answer can be calculated with: `=OnHand - SQL(...)`.
- **Values.** Each `?` takes the next value after the query. They are passed to SQL as values, so quotes in your data are harmless. A blank is passed as `NULL`.
- **Formulas run first.** A query reads what the tables show, formula results included. A query whose value comes from another query waits for that answer by itself.
- **Order.** `STEP n` sets when a query runs: lower first, 1 if omitted. Give a query a higher step when it reads a column that other queries fill in.
- **Answers are not saved** and are not updated by edits. If a value passed to a query changes, its cell shows `#SQL?` again; if only the table it reads changes, press **F9** again.
- **SELECT only,** one statement per cell. A query that fails shows `#SQL!`; select the cell to see why.
- **Numbers.** A column whose values are all plain numbers compares as numbers. Any other column, including codes such as `007`, compares as text.
- Quote names that are SQL words or contain spaces: `[Order]`, `"Unit price"`. Inside a formula's text, write a double quote twice.

### Looking: Query with SQL

**Data → Query with SQL...** opens a window where you can query your tables with SQL.

- It works on an **in-memory snapshot** of the state that saving would produce, so it **includes your unsaved changes**. Nothing you run there changes your file or your grid; even `UPDATE` or `DELETE` only affects the throwaway snapshot.
- In the snapshot, **formula cells hold their calculated results**, so you can query and total them. (The saved file itself holds the formulas.)
- **Numbers are numbers,** as for `SQL()`: a column whose values are all plain numbers sorts and totals as numbers, and its blank cells are `NULL`. Any other column is text, so convert a mixed one with `CAST("Amount" AS REAL)`. (A number is shown without trailing zeros: `500.00` reads `500`.)
- `SQL()` formulas are run as the window opens, so columns filled by queries have their answers.
- **Save as Report...** keeps the query as a [report](#saved-reports). Select part of the text first to save only that part.
- Table and column names with spaces or capitals need double quotes: `"Custom functions"`, `"Unit price"`.

**Using the window**

- Type SQL in the top box and press **F5** (or Ctrl+Enter, or click **Run**) to run it. You can run several statements at once; each result set gets its own tab (`Result 1`, `Result 2`, ...). The bottom line reports errors or rows affected.
- **Chart...** draws the result you are looking at; see [Charts in reports](#charts-in-reports).
- The **Tables** tab shows every table of the snapshot, read-only.
- When the window opens it runs its starter query straight away, so you immediately see your table names.
- The editor starts with a **data dictionary** of your tables, columns written as comments, followed by a starter query. It holds no sample values.

**Writing a query from a question**

Type a question in the box at the top, such as *total sales by customer*, and press **Enter** or **Ask AI**. The query appears below the data dictionary. **Check it, then press F5** to run it; it is never run for you, and Ctrl+Z takes it out again. With your own assistant, choose **Copy Prompt** and paste its reply into the SQL box; Markdown code fences are removed when you run it.

- **What is sent:** your question, and the data dictionary: table, view and column names, column types, keys and row counts. Values from your tables are sent only if you check **Include sample values**, which often gets a better query.
- **Where it goes:** to the [built-in AI service](#working-with-an-ai-assistant), with the same warning about logging, terms and limits.

**Example** (on the sample tables): total amount by region.

```sql
SELECT "Region", SUM(CAST("Amount" AS REAL)) AS total
FROM "Analytics"
GROUP BY "Region"
ORDER BY total DESC;
```

### Saved reports

A **report** is a query you keep: one or more SQL statements that run in order, each result in its own tab. Choose **Data → Reports...**, pick a report on the left, and it runs. **F5** runs it again.

Reports are the rows of a table named **Reports**, shared by the whole file and saved with it. It has the columns **Name**, **Description** (optional) and **SQL**. Make one with **Save as Report...** in the Query with SQL window, or type into the table; edit a report there too (**Shift+Enter** starts a new line in a cell). Rows without both a name and SQL are ignored.

```sql
-- Detail
SELECT Region, Date, Amount FROM Analytics WHERE Region <> '' ORDER BY Region, Date;
-- Totals by region
SELECT Region, SUM(Amount) AS Total FROM Analytics WHERE Region <> '' GROUP BY Region;
```

- **Statements** are separated by `;`. A `-- comment` on its own line just before a statement names its tab.
- **Temporary tables** let later statements build on earlier ones: `CREATE TEMP TABLE big AS SELECT ...;` then `SELECT SUM(Gross) FROM big;`. Each run starts from a fresh copy of your data, so nothing is left over and nothing in your file changes.
- **An error stops the report** at that statement; the results before it are still shown.
- **Links** hold IDs. Join to show names: `SELECT o.Item, c.Name FROM Orders o JOIN Customers c ON c.ID = o.Customer`.
- [Values](#14-values-totals-and-other-table-wide-results) are not tables, so a report works out its own totals.
- A report can't `ATTACH` another database (or `VACUUM INTO` a file), so running one from someone else's file can't touch other files.

**Saving the results.** **Save Tab as CSV...** writes the tab you are looking at, for a spreadsheet. **Save Report as HTML...** writes every result to one page that you can print from a browser.

**Charts.** Choose **Chart...** to draw the tab you are looking at over its rows; see [Charts in reports](#charts-in-reports).

The sample tables (**File → New from Samples**) include two reports.

### Other report writers: Export for Reporting

A saved Columnwright file holds your **formulas**, not their results, so a report writer such as Crystal Reports can't usefully read it. **File → Export → All Tables for Reporting (SQLite)...** writes a separate SQLite database that it can:

- every table, with formulas and `SQL()` already calculated;
- whole-number columns as `INTEGER`, other all-number columns as `REAL`, everything else as `TEXT` (dates are `yyyy-mm-dd` text);
- link columns as IDs, to join on the linked table's `ID`.

Crystal Reports reads SQLite through an ODBC driver, which you install separately. Point it at the exported file. The export is a copy: export again, to the same name, after your data changes. A cell showing an error makes its whole column text, and the status bar says how many there were.

---

## External tables: pulling from a file or a URL

An **external table** is an ordinary table that also knows where its rows come from. Nothing is read until you ask: **Data → Pull Current Table** or **Pull All**. Opening a file never pulls. A pull window shows what each table is doing, then what came of it, and stays open until you close it. Errors there can be selected and copied; **Copy** (or Ctrl+C with nothing selected) takes the whole report. Each table succeeds or fails on its own. **Cancel** (or Esc) stops the rest and keeps the tables already pulled. The **Request / Response** tab shows what was sent and what came back for the table picked in the list, with likely keys and cookies hidden unless you check **Show keys and cookies**.

**Setting one up:** add a table (or pick one) and choose **Table → External Source...** (or **Add...** on the **External** tab of the panel on the right). The window goes in four steps, and you can return to any of them:

1. **Source:** give the address or file and the format (and the sheet, for an Excel workbook), then **Get Data**. A failure is explained here, with the request and response.
2. **Data:** check that what arrived is what you expected.
3. **Query:** make rows of it with a query, usually one an AI writes for you, and **Preview** them.
4. **Table:** choose the key columns, mode and order, and say how dates and amounts are written if it asks. **OK**.

Then pull.

**The query.** Press **Ask AI**: the query goes into the box and is previewed, and if it fails it is sent back once to be fixed. It is asked to name its results after the table's columns, so a pull fills them; the line under the preview says which results would be new columns. To get something different, say what you want in the box at the top and press it again; **Ctrl+Z** in the query box brings back the old one. It uses the [built-in AI service](#working-with-an-ai-assistant), and sends your request, the query so far, the table's column names and types and the data's shape, plus a few sample values only if you check **Include sample values** (queries are much better with them). The source's address isn't sent. To use your own assistant, choose **Copy Prompt**, then paste its reply into the query box. You can also write or edit the query yourself; **Preview** or **F5** runs it.

It is one SQLite `SELECT`. It sees JSON as `@body`. XML is turned into JSON first: attributes become `"@name"`, text beside them `"#text"`, and any element with attributes or children is an array even when there is only one. CSV, Excel sheets and TOML are a table called `data`, and need no query if you want them as they are. The query can only read what it is given, and is stopped after 30 seconds. The same settings appear in the Text view:

```toml
[external]
source = "https://api.bls.gov/publicAPI/v2/timeseries/data/CUUR0000SA0"
format = "json"
transform = <<SQL
SELECT json_extract(d.value, '$.year') || '-' || substr(json_extract(d.value, '$.period'), 2) || '-01' AS Date,
       nullif(json_extract(d.value, '$.value'), '-') AS CPI
FROM json_each(@body, '$.Results.series') AS s, json_each(s.value, '$.data') AS d
WHERE json_extract(d.value, '$.period') <> 'M13'
SQL
key = ["Date"]
order = ["Date"]
mode = "upsert"
```

| Setting | Meaning |
|---|---|
| `source` | A URL (a plain GET) or a file path. A relative path starts from the file's folder. Starting with `=`, it is a formula using built-in and Library functions, such as `="feeds/" \|\| Symbol() \|\| ".json"`; `URLENCODE` makes a value safe for a URL. |
| `format` | `json`, `xml`, `toml` (the `[[rows]]` of a Columnwright Text view; other sections are ignored), `csv` (the first line names the columns; commas, semicolons or tabs, whichever that line has most of) or `xlsx` (a sheet of an Excel workbook; the first row names the columns). |
| `sheet` | For `xlsx`: the name of the sheet. Left out, it is the first one. |
| `transform` | The query that makes the rows; its column names become the table's columns. Required for `json` and `xml`. |
| `convert` | How dates and amounts are written, for columns to be turned into `yyyy-mm-dd` and plain numbers: `["Date: day first", "Amount: 1,234.50"]`. The choices are `year first`, `month first`, `day first`, `1,234.50` and `1.234,50`. |
| `key` | The columns that identify a row. |
| `order` | Columns to sort the table by after the pull: numbers by value, then text (`Year 2` before `Year 10`). |
| `mode` | `upsert`: update rows with the same key, add the rest (needs a key). `add`: add only new keys (without a key, every row). `purge`: replace the rows; where the key matches, the ID and your own columns are kept. |
| `fields` | Written by Columnwright: what the last pull supplied. A pull that lacks one of these is refused. |

**Example: CPI from FRED.** Use FRED's API (it needs a [free key](https://fred.stlouisfed.org/docs/api/api_key.html)); the website's download links don't answer Columnwright.

```toml
[external]
source = "https://api.stlouisfed.org/fred/series/observations?series_id=CPIAUCSL&file_type=json&api_key=YOUR_KEY"
format = "json"
transform = <<SQL
SELECT json_extract(value, '$.date') AS Date, nullif(json_extract(value, '$.value'), '.') AS CPI
FROM json_each(@body, '$.observations')
SQL
key = ["Date"]
mode = "upsert"
```
**What a pull guarantees**

- **All or nothing per table.** The result is built on a copy and the [validations](#13-validations) are checked there. If any validation newly fails, or can't be checked, nothing changes and you are told which. Rows that already failed don't block.
- **Nothing is run.** Incoming text starting with `=` stays text.
- **An empty result is an error**, so `purge` can't empty a table because a server had a bad day. A blank or repeated key is also an error.
- Columns you add beside the imported ones (notes, formulas) stay. A column with a column formula can't also be imported.
- **Formulas that go by the order of the rows are protected.** Pulled rows go to their places in the [table's order](#the-order-of-the-rows). If you haven't chosen one, and the pull would change the order of rows that functions such as `LAG` go by, you are asked first.
- **Ctrl+Z** undoes a pull.

**Dates** are stored as `yyyy-mm-dd`. Whole dates written another way are converted in step 4 (`convert`); have the query turn year and month fields, or Unix times (`date(t, 'unixepoch')`), into that. A value that `convert` can't read stays as it is, and the pull window says so.

**IDs built from the data.** In **Column Settings...** for the ID column, choose **Start with a value** and give a formula such as `=Series || "|" || Date`. It is worked out once, when the row gets its ID. A pull is refused if it gives two rows the same ID.

**Safety.** The source is saved in the file, including any API key in a URL (the AI export [hides what looks like a key](#working-with-an-ai-assistant)). Before pulling in a file someone else made, look at its sources: a pull contacts that address or reads that path, and a network share path makes Windows sign in to that server.

---

## 13. Validations

A **validation** is something that has to be true of a table, such as `Qty > 0`. While any validation is not met, a big red banner is shown over that table.

Add, change and delete validations on the **Validations** tab of the panel on the right (**F4**), or with **Table → Add Validation...**. The tab shows whether each validation is met, and if not, on which rows.

**Validations that Columnwright asks about**

Once a table has an [order](#the-order-of-the-rows) and at least 20 filled rows, the bar above the grid may ask about something the table already seems to follow:

> Each Sku appears once?  **Not in rows 13 and 31**  **Yes**  **No**  **Other**

| Click | To |
|---|---|
| **Not in rows...** | Go to the rows that don't fit, one after the other. They may be mistakes |
| **Yes** | Add the validation. Rows that don't fit then show in the red banner until you correct them |
| **No** | Not be asked this about the column again. The answer is saved with the file |
| **Other** | Change the message or the formula before adding it |

It asks one thing at a time, and only when the name of a column and what is in it agree:

- a code or number that identifies a row, such as `Sku` or `Invoice No`, appears once;
- a quantity, price or the like is 0 or more;
- a status, type or the like is one of a few values. One that looks mistyped, such as `shiped`, is pointed out.

It doesn't ask about calculated columns, links, or columns that already have a validation, and it stops after a while: after about 6 questions for a table with 500 filled cells, and 11 for one with 50,000. **Ctrl+Z** takes back any answer. Nothing is sent anywhere.

**Suggestions from AI**

**Suggest with AI...** on the Validations tab (or **Table → Suggest Validations with AI...**) opens a window where AI proposes validations for the table. Type anything it should know, such as *these are customer invoices*, and choose **Ask AI**. With your own assistant, choose **Copy Prompt**, copy its reply, then choose **Paste Reply**; the validations are checked in the same way.

- No validations are suggested for calculated columns (a column formula, or a column whose filled cells are all formulas), including comparisons between one and a typed column. You can still write those yourself.
- Each validation is tried on your table as it is. The list shows whether it is met or how many rows fail it; select it to see the formula, the reason and the failing rows. A failing row means either a mistake in your data or a wrong validation.
- Check the validations you want and choose **Add checked**. Nothing is added until you do.
- To change a validation, select it, say what is wrong (*blank is fine until it ships*) and choose **Send**. The box also takes answers to the assistant's questions; with no validation selected, it is a general remark.
- Validations that don't parse or name unknown columns are sent back to be corrected, up to twice, so one suggestion can use up to three requests.
- **What is sent:** the table's column names, column settings (types, formulas, defaults), custom functions, values and existing validations, the names of other tables and their columns, and what you type. Cell values are sent only with **Include sample values**; failing rows are never sent.
- It uses the [built-in AI service](#working-with-an-ai-assistant), with the same warning about logging, terms and limits.

**Writing validations yourself**

In the Text view, each line is `"what the banner should say" = "formula"`:

```toml
[validations]
"Stock cannot be negative" = "OnHand >= 0"
"Each SKU appears once" = "COLUMN_COUNT(Sku BY Sku) = 1"
"Debits equal credits" = "COLUMN_SUM(Debit) = COLUMN_SUM(Credit)"
Status = 'Status = "open" OR Status = "closed"'
```

- A validation is an ordinary formula (the leading `=` is optional). It is met when it gives a number other than 0, as the condition of `IF` does. It can use the table's columns, built-in functions, analytic functions, the table's own functions, library functions and `LookupByID`.
- **Row validations** are checked on every row that has something in it (a row holding only its `ID` counts as blank). The banner lists the rows that fail, and their row numbers turn red.
- **Table validations** use columns only inside whole-column totals (`COLUMN_SUM`, `COLUMN_COUNT`, `ROW_COUNT`..., without `BY`). They are checked once, and the banner says the table as a whole does not meet them; no row is marked. In a table with no filled rows, nothing is checked.
- A validation that gives an error fails. A validation that names an unknown column or function is shown as *cannot be checked*, with the reason.
- The banner shows up to five validations; rest the mouse on it to see all of them and their formulas.
- **Saving** while any table has a failing validation asks **Save anyway?** first.
- Renaming a column rewrites the validations that use it (but not the `.Column` of a `LookupByID` inside a validation). Deleting a column that a validation uses asks you to confirm.
- Validations are saved with the file, in the same `table_meta` table as a table's own functions. Validations never block editing.

---

## 14. Values: totals and other table-wide results

A **value** is a named formula that belongs to a table as a whole, not to any row: a total, a tax rate, a grand total. They do the job of a spreadsheet's footer rows, without taking up rows or being tied to one column.

They are listed on the **Values** tab of the panel on the right of the window. Click the narrow strip, press **F4**, or choose **View → Formulas Panel** to open or close it.

| To do this | Do this |
|---|---|
| Total a column | Right-click the column → **Total This Column** (also in the **Column** menu) |
| Add a value | **Add...** in the panel, or **Table → Add Value...** |
| Change or rename one | Double-click it, or select it and choose **Edit...** (or press Enter) |
| Delete one | Select it and choose **Delete** (or press Delete) |

Rest the mouse on a value to see its formula, its result and any error. While you type a formula in the Add or Edit window, it shows how to call the function you are in.

### A first total

1. Right-click the column you want to add up and choose **Total This Column**. A value such as `Total Amount` appears in the panel.
2. Choose **Add...**, name it `Tax rate` and give it `0.23`.
3. Add `Amount due` with the formula `[Total Amount] * (1 + [Tax rate])`.

The **Invoice** table of the sample tables is a larger worked example.

### What a value can hold

| Kind | Example |
|---|---|
| A constant | `0.08`, or `"East"` (text goes in quotes) |
| A total of a column | `COLUMN_SUM(Amount)`, `COLUMN_AVG(Price * Qty)`, `ROW_COUNT()` |
| Other values, in any order | `Subtotal * TaxRate` |
| A library function | `SumIf(Region = "East", Amount)` |
| A cell of any table | `LookupByID("3f2b9c1e-...").Rate` |
| A query over your tables | `SQL("SELECT TOTAL(Qty) FROM Sales")`, run with **F9** like any [SQL() formula](#12-running-sql) |

A leading `=` is optional. There is no current row, so a column can only be used inside a total (`COLUMN_SUM`, `COLUMN_AVG`, `COLUMN_MIN`, `COLUMN_MAX`, `COLUMN_COUNT`, without `BY`) or inside a library function that totals it. `Amount * 2` on its own is an error that says so.

### Using values in cells and validations

Row formulas and [validations](#13-validations) use a value by its name: `=Amount / Subtotal`, `=Price * TaxRate`. A name with spaces goes in brackets: `[Total Amount]`.

- A **column** with the same name wins. The panel greys out such a value and says why when you rest on it.
- Values that depend on each other in a loop show `#CYCLE!`, including a loop through a column (`Subtotal` totals `Share`, and `Share` divides by `Subtotal`).
- Renaming a value, or a column, rewrites the formulas that mention it.
- A value belongs to its table. Other tables reach its data with `LookupByID` or `SQL()`, not by the value's name.

### Where they are saved

With the file, in the same `table_meta` table as a table's own functions and validations. In the Text view they are the `[values]` section:

```toml
[values]
Subtotal = "COLUMN_SUM(Amount)"
TaxRate = "0.08"
Total = "Subtotal * (1 + TaxRate)"
```

**Ctrl+Z** undoes changes made in the panel too.

---

## Charts

**Select the column or columns, right-click, Chart...** You get a sensible chart at once: the numbers totalled for each name, or by date. Picking two columns of numbers and nothing else plots one against the other. **Column → Chart...** does the same, and **Data → Charts** lists the charts the table already has.

The window stays open beside the grid and **follows your changes**. What goes **up** is chosen at the left of the chart and what goes **across** under it; a `bar` chart, being sideways, swaps them. The table's name, the kind of chart and the filter are at the top.

| Control | What it does |
|---|---|
| The list at the top | `column`, `bar` (sideways, for long names), `line` or `scatter` (one number against another). |
| **up** | The columns of numbers. Tick none to count rows. |
| **across** | The column along the bottom, such as years, dates or names. |
| **order** | Shown when **across** holds names: **Largest first**, **Smallest first**, **A to Z** or **As in the table**. Month and weekday names start in **Calendar order**. Numbers and dates always run from least to most. |
| **Filter** | Which rows: pick a column and untick the values to leave out, as with the [grid's filter](#sorting-and-filtering). Linked rows are listed by name. |

**More options** holds the rest, showing only what applies to the chart:

| Setting | What it does |
|---|---|
| **split by** | A separate series for each value of another column. |
| **total** | `sum`, `average` or `count` of the rows that fall together. |
| **dates** | Group dates by `day`, `month`, `quarter` or `year`. |
| **Stacked** | Put the series on top of each other instead of side by side. |
| **where** | For what ticking can't say: a condition written like a [validation](#13-validations), such as `Amount > 100`. It compares a linked column's ID, not its name; use **Filter** for names. |

- **Ctrl+Z** in the chart window, or **Undo**, takes back your last choice.
- **Point** at a bar or point to read it. **Click** it to list the rows behind it; double-click one to go to it.
- **Keep This Chart** makes the chart part of the table. You can then rename it, **Save** changes to it or **Delete** it. Nothing is kept until you do, and **Ctrl+Z** takes a save or delete back.
- If the grid is [filtered](#sorting-and-filtering) when you make a chart, the chart's **Filter** starts the same. After that the two are independent.
- A value added to a column later is not ticked in a filter on that column.
- **Copy Picture** puts the chart on the clipboard, to paste into a document.
- The chart says under its title how it is filtered and what it left out or grouped: rows with errors, text where a number was needed, or the smallest of many series gathered into **Other**.

In the [Text view](#7-the-text-view) a table's charts are its `[charts]` section:

```toml
[charts]
"Amount by region" = { type = "column", x = "Region", y = ["Amount"] }
"East over time" = { type = "line", x = "Date", y = ["Amount"], dates = "month", only = [["Region", "East"]] }
```

`only` lists, for each filtered column, its name and then the values kept, as the cells hold them. Charts name columns, not cells, so rows you add are included, and renaming a column renames it in the charts.

### Charts in reports

**Choose Chart... under a result**, in **Query with SQL** or in **Reports**. You get a chart at once: the first column across, and the columns of numbers up. Change it as you would a table's chart, then choose **Keep This Chart**. It is drawn over the rows, and **Save Report as HTML** includes the picture. **Edit Chart...** changes it or takes it out.

The rows stay in the order the query gives them, so sort and filter in the SQL, with `ORDER BY` and `WHERE`. When you ask the AI for a query, you can ask for a chart too: *total sales by month as a line chart*.

The chart is kept in the SQL, as a line above the statement. Other programs take it for a comment. You can also type it yourself:

```sql
-- Totals by region
-- chart: column
SELECT Region, SUM(Amount) AS Total FROM Analytics WHERE Region <> '' GROUP BY Region ORDER BY Total DESC;
```

What the line leaves out is chosen for you, as above. To say otherwise: `-- chart: line stacked x=Date y=Amount split=Region` (also `total=average`; quote a name with spaces, `y="Unit price"`).

---

## 15. Keyboard and mouse cheat sheet

### Anywhere

| Keys | Action |
|---|---|
| Ctrl+N / Ctrl+O | New / Open |
| Ctrl+S / Ctrl+Shift+S | Save / Save As |
| Ctrl+W | Close file |
| Ctrl+F / Ctrl+H | [Find / Replace](#finding-something) |
| F3 / Shift+F3 | Next / previous match |
| Ctrl+Page Up / Ctrl+Page Down | Previous / next table |
| F4 | Show or hide the panel of values, functions and validations |
| F9 | Run SQL |

### In the grid (not editing)

| Keys | Action |
|---|---|
| Arrows, Page Up/Down, Home/End, Ctrl+Home/End | Move |
| Enter, Shift+Enter | Move down / up |
| Tab, Shift+Tab | Next / previous cell |
| F2, double-click, or just start typing | Edit the cell (in a link cell, choose rows) |
| Click in the formula bar | Edit the cell there |
| Ctrl+Shift+U | Make the formula bar taller, or one line again |
| Ctrl+F2 | Edit the cell in a window, for a long text |
| Shift + any of the keys that move | Select more cells |
| Ctrl+Space / Shift+Space / Ctrl+A | Select the column / the row / the table |
| Delete, Backspace | Clear the selected cells |
| Ctrl+C / Ctrl+X / Ctrl+V | Copy / cut / paste the selected cells |
| Ctrl+D | Fill down |
| Ctrl+Z / Ctrl+Y | Undo / redo |

### While editing a cell

| Keys | Action |
|---|---|
| Enter | Finish and move down |
| Alt+Enter, or Shift+Enter | New line in the cell |
| Ctrl+F2 | Go on in a window, for a long text |
| Tab, Shift+Tab | Finish and move right / left |
| Esc | Cancel the edit |
| Click another cell or a header, or use the arrows | [Pick it](#picking-cells-instead-of-typing-names) for the formula, where a name can go |
| F2 | Switch the arrows between picking cells and moving the caret |
| Arrows | Move the caret (Up/Down move between lines, or leave the cell from the first/last line) |
| Home / End, Ctrl+Home / Ctrl+End | Start / end of the line, start / end of the text |
| Ctrl+Left / Ctrl+Right | Jump by word |
| Shift + movement | Select |
| Ctrl+A, Ctrl+C/X/V | Select all, copy, cut, paste text |
| Backspace / Delete, with Ctrl | Delete a character / a word |

### Mouse

| Action | Result |
|---|---|
| Click a cell | Select it |
| Drag over cells, or Shift+click | Select a block |
| Click a row number / the corner | Select the row / the table |
| Double-click a cell | Edit it (in a link cell, choose rows) |
| Double-click a chip in a link cell | Go to that row |
| Click a column header | Select the column and [sort](#sorting-and-filtering) by it: up, down, off |
| Shift+click a column header | Sort by that column as well |
| Double-click a column header | Rename the column |
| Right-click a header or cell | Column menu |
| Drag the fill handle | Copy the selected cells up or down |
| Double-click the fill handle | Fill the blank cells below |
| Drag a header edge | Resize the column / row |
| Double-click a header edge | Fit to contents |
| Wheel / Shift+wheel | Scroll vertically / sideways |
| Rest over a formula cell or a ƒ header | Show a tip |
| Table tabs: click / double-click / right-click | Select / rename / menu |

---

## 16. Limits and things to know

- **Rows are deleted one at a time.** To remove many, delete their `[[rows]]` blocks in the [Text view](#7-the-text-view).
- **All columns are text.** Numbers are stored as text and treated as numbers when a formula or comparison needs them.
- **Row heights aren't saved.** Column widths are, if you chose them.
- **A table with zero columns isn't saved.** Every table needs at least one column.
- **Links:** see [Names and links](#names-and-links-between-tables). A friendship (same at both ends) is stored on one of its two rows; nothing stops loops such as someone being their own grandparent; and there is no limit on how many rows a list holds.
- **Undo** goes back at most 20 changes to columns, tables and formulas in the panel, and does not cover column widths, row heights, sorting and filtering ([see Undo and redo](#undo-and-redo)).
- **Whole tables are held in memory.** Very large files take memory in proportion to their size.
- **Only `LAG` and `LEAD` can refer to their own column**, in a table that has an order (see [section 10](#columns-that-build-on-themselves)).
- **Functions have no dialog yet.** A table's own functions are written in the Text view; the shared ones are rows of the Library table, which needs the columns `Function` and `Definition`.
- **No ranges,** so no `VLOOKUP` or `INDEX`/`MATCH`, and no random or clock functions apart from `TODAY()`. Conditional totals are `SumIf` and `CountIf` from the library.
- **Dates start on 1 March 1900,** and `TEXT` supports one block of digits per format.
- **Text starting with a single `=` is a formula,** including in databases that came from elsewhere. Use `==` to keep a leading `=` as text.
- **Calculated numbers use 15 significant digits,** like a spreadsheet.

---

## 17. Troubleshooting

| Problem | What to try |
|---|---|
| A cell shows `#NAME?` and I'm sure the column exists | Names with spaces need brackets: `[Unit price]`. Check the explanation (select the cell): it may say "Did you mean ...?". Addresses such as `A1` are not used here; see [Coming from Excel](#coming-from-excel). If you deleted or renamed the column elsewhere, restore the name. |
| `=SUM(Qty)` shows one row's number, not the total | `Qty` is the value in this row. The total of the column is `=COLUMN_SUM(Qty)`. |
| `=SUM` shows `#NAME?` | A function needs parentheses: `=SUM(A, B)`. The explanation shows the usage. |
| I typed `=1+1` as plain text and it calculated | A leading `=` makes a formula. Type `==1+1` to keep the text. |
| `#VALUE!` in a column I thought was numbers | One of the inputs is text that isn't a number (like `n/a`). Select the cell: the explanation names the value. Use `IFERROR` to cope. |
| `#CYCLE!` | Two formulas use each other, or an analytic function uses its own column. The explanation shows the path, or says that the table needs [an order](#the-order-of-the-rows). |
| A row jumped somewhere else | It went to its place in the [table's order](#the-order-of-the-rows). Change the order in the bar above the grid. |
| A running total or rank looks wrong | Analytic functions follow the [order of the table](#the-order-of-the-rows), not the sort you see. Select a cell with `LAG` to see which row it reads. Check that the bar above the grid has no orange mark. They skip blanks. Check for text values and for a `BY` key that differs in unexpected ways (for example `East` vs `East ` with a space). |
| "Could not parse TOML" | The Text view couldn't be read; the message says where. Common causes: a missing closing quote, a `<<EOT` block with no matching `EOT` line, a `[functions]` entry that isn't a definition (`name = "params => expression"`), or a custom function definition with a problem (the message lists each one). |
| A link shows in red | The row it pointed to has gone, or a name was pasted or imported that matches no row or several. Rest the mouse on it for the reason, then choose again. |
| A table isn't offered to link to | It needs a column called **Name**. |
| A value says a name is a column | A value has no current row. Total the column, as in `COLUMN_SUM(Amount)`. |
| A value is greyed out | A column has the same name, and formulas get the column. Rename one of them. |
| I don't see the Invoice sample | Your file was made before it was added. Use **File → New from Samples**. |
| A table I deleted before is still in the file | Earlier versions left deleted tables in the file. Delete it again and save. |
| SQL says "no such column" | Quote the names, and remember formula columns exist in the snapshot as their results. Table names with spaces need quotes. |
| A date shows as a number such as 45660 | Dates are numbers. Show one with `TEXT(x, "yyyy-mm-dd")` or the library's `IsoDate(x)`. |
| `#N/A` | `IFS` found no true condition, or `SWITCH` found no match. Add a catch-all pair or a default. |
| A library function shows `#NAME?` | The table must be named **Library** and have the columns **Function** and **Definition**. Select the cell for the explanation: it may say the definition itself has a problem. |
| `=TODAY()` still shows yesterday | It is worked out when the row is calculated; edit the row, or reopen the file. |
