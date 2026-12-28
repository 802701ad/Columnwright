# Formulas

Part of the [Columnwright Code Guide](../CodeGuide.md), whose section numbers go on here. Paths that start with `Model/` or `Data/` are in `Columnwright.Core/`; others are in `Columnwright/`.

## 7. The formula engine

`Columnwright.Formulas/`, a library that knows nothing of tables: the program that uses it implements `IReferenceResolver`, `ILookupHost`, `ISqlHost` and `IAnalyticHost`.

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
* `ORDER` is a keyword only before `BY`, after a complete argument or `BY` key, or first in a call without arguments; `ASC`/`DESC` only at the end of an order key. So `RUNNING_SUM(Order BY Region)` still means a column called Order. See `IsOrderKeyword` and `IsDirectionKeyword`, also shared with the rewriter.
* `AND` and `OR` are operators only straight after a complete operand (`FormulaSyntax.IsOperatorKeyword`, shared with the rewriter); elsewhere they are column names, or functions if `(` follows.
* `CASE`, `WHEN`, `THEN`, `ELSE` and `END` are told from columns of those names by `CaseWords.Mark`, once, at the end of tokenizing. They get token kinds of their own, so nothing after the lexer has to ask. `WHEN` to `END` are words only after a complete value inside a `CASE`, where a column can't stand; `CASE` only where a value can start and another follows, which used to be a syntax error, so no older formula changed its meaning. `QuoteColumnName` always brackets a column called Case. There is no node for it: the parser makes an `IFS` or `SWITCH` call, which don't nest, with a blank for a missing `ELSE`. `FormulaHelp.ReadCaseWord` is the tolerant version for half-typed text.
* `LookupByID(id).Column` parses to a `LookupNode`. `Model/TableLinks.cs` holds the tables that can see each other (`Document.RefreshLibrary` keeps it current), indexes rows by ID, carries a version number bumped by every change so that rows which looked elsewhere are recalculated, detects cycles, and rewrites `.Column` names on rename.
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

`BuiltIns` is a `partial` class: the registry and the most common functions are in `BuiltIns.cs`, and the others are grouped by theme in `BuiltIns.Logic.cs` (IFS, SWITCH, CHOOSE, COUNTBYID, ISTEXT), `.Numbers.cs` (ROUNDUP/DOWN, EXP, LN, SIN, COS, ATAN2, COUNT, COUNTA, PRODUCT, MEDIAN, STDEV, VAR), `.Text.cs` (FIND, SUBSTITUTE, REPT, PROPER, EXACT, CHAR, CODE, TEXT, TEXTJOIN, URLENCODE) and `.Dates.cs` (DATE, DATEVALUE, YEAR, MONTH, DAY, WEEKDAY, TODAY). Rounding in a direction goes through `decimal`, so `ROUNDUP(2.3, 1)` is 2.3 and not 2.4.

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

`Data/Workbook/FunctionLibrary.cs`. A table named `Library` (`FunctionLibrary.TableName`, matched ignoring case and surrounding spaces) with columns `Function` and `Definition` defines functions for every table. It is an **ordinary table**: nothing about it is special in storage, in the Text view, or in the grid, which is why no new persistence was needed.

* `FunctionLibrary.Read(model)` turns rows that have both a name and a definition into `(name, definition)` pairs (reading *source* text, so a definition is never evaluated).
* `FunctionLibrary.Apply(tables)` reads the library table, if there is one, and gives the result to every table (the library table included, so its own examples work) through `GridModel.SetSharedFunctionDefinitions`, which rebuilds that table's function table (own definitions first, then shared ones they don't override) and recalculates only if the shared set actually changed.
* `Document.RefreshLibrary()` calls `Apply` on its tables after anything that can change the answer: tables being loaded, added, removed, renamed or replaced, any cell change in the library table itself, and the end of any change made through `Document.Change`.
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
