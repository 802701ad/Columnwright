# Columnwright

A table editor for Windows with spreadsheet-style formulas. Formulas refer to columns by name (`=Qty * [Unit price]`), and your tables are saved as a SQLite database.

![Columnwright showing a table of running totals, rankings and changes, each calculated by a formula](docs/screenshot.png)

## Download

**[Download the latest beta](https://github.com/802701ad/ColumnWright/releases)**: under the newest release, get `Columnwright.exe` and open it. There is nothing to install, and .NET is not needed. It runs on 64-bit Windows 10 and 11.

- **Windows may warn you about it.** The program is not signed yet, so Windows may say the publisher is unknown. Choose **More info**, then **Run anyway**. To check your download first, compare `Get-FileHash Columnwright.exe` in PowerShell with `Columnwright.exe.sha256`.
- **It is a beta.** Keep a copy of any file that matters to you.
- **The built-in AI service may log what you send it.** Don't use it for personal or confidential data.

For a tour, choose **File → New from Samples**.

## What it does

- **Formulas by column name**, including running totals, previous value, ranking and other looks at other rows.
- **Your own functions**, and a library of ready-made ones written in the same formulas.
- **Linked tables**, so each customer or product is stored once.
- **Validations** that say which rows break your rules.
- **SQL queries**, saved reports and charts.
- **Import** from CSV and Excel files, and pulling tables from a file or URL.

Columnwright is not a general database editor: saving over another program's SQLite database can change its data. See [databases made by other programs](UserGuide.md#databases-made-by-other-programs).

## More

- [User guide](UserGuide.md), which is also in the program's Help menu
- [Code guide](CodeGuide.md), for changing the program

To build it yourself, with the .NET 10 SDK on Windows:

```powershell
dotnet run --project Columnwright
```
