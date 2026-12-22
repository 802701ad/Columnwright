using System.Globalization;

namespace Exceler;

/// <summary>The error codes a formula cell can show.</summary>
internal static class FormulaErrors
{
    public const string Parse = "#PARSE!";
    public const string Name = "#NAME?";
    public const string Value = "#VALUE!";
    public const string DivZero = "#DIV/0!";
    public const string Num = "#NUM!";
    public const string Cycle = "#CYCLE!";
    public const string NotAvailable = "#N/A";
}

/// <summary>
/// The result of evaluating (part of) a formula: blank, a number, text, or an error. Errors carry a code such as
/// <c>#DIV/0!</c> plus an explanation, and propagate through every operation that receives one.
/// </summary>
internal readonly struct FormulaValue
{
    public enum Kinds : byte { Blank = 0, Number, Text, Error }

    // Text: the text.  Error: the code.  Number: the original literal text, if the number came from a
    // cell (so "007" still displays as "007" when a formula just passes it through), otherwise null.
    private readonly string? _text;
    private readonly double _number;

    private FormulaValue(Kinds kind, double number, string? text, string? detail)
    {
        Kind = kind;
        _number = number;
        _text = text;
        Detail = detail;
    }

    public Kinds Kind { get; }

    /// <summary>For an error, what went wrong in words; otherwise null.</summary>
    public string? Detail { get; }

    /// <summary>For the result of SQL(...), the statement waiting to be run; otherwise null.</summary>
    public SqlStatement? Statement { get; private init; }

    public static FormulaValue FromStatement(SqlStatement statement) =>
        new(Kinds.Text, 0, statement.Preview, null) { Statement = statement };

    /// <summary>
    /// The value as other cells see it. A statement belongs to the one cell that wrote it; anything that reads that
    /// cell gets only its text, so the statement can never be run twice.
    /// </summary>
    public FormulaValue WithoutStatement() => Statement == null ? this : FromText(_text!);

    public bool IsBlank => Kind == Kinds.Blank;
    public bool IsError => Kind == Kinds.Error;

    public static FormulaValue FromNumber(double value) =>
        double.IsFinite(value)
            ? new FormulaValue(Kinds.Number, value, null, null)
            : Error(FormulaErrors.Num, "The result is not a finite number");

    public static FormulaValue FromText(string text) => new(Kinds.Text, 0, text, null);

    public static FormulaValue FromBool(bool value) => new(Kinds.Number, value ? 1 : 0, null, null);

    public static FormulaValue Error(string code, string detail) => new(Kinds.Error, 0, code, detail);

    /// <summary>Interprets a literal cell's text: empty is blank, a plain number is a number, anything else is text.</summary>
    public static FormulaValue ParseLiteral(string text)
    {
        if (text.Length == 0) return default;
        return TryParseNumber(text, out double d)
            ? new FormulaValue(Kinds.Number, d, text, null)
            : FromText(text);
    }

    /// <summary>The way a value is shown in a cell (and stored in a values-only snapshot).</summary>
    public string ToDisplay() => Kind switch
    {
        Kinds.Blank => string.Empty,
        Kinds.Number => _text ?? FormatNumber(_number),
        _ => _text ?? string.Empty
    };

    /// <summary>
    /// Blank is 0 and numbers are themselves; text counts if it reads as a plain number ("5", "-2.5", "1e3").
    /// Returns false for errors and for text that isn't a number.
    /// </summary>
    public bool TryGetNumber(out double number)
    {
        switch (Kind)
        {
            case Kinds.Blank: number = 0; return true;
            case Kinds.Number: number = _number; return true;
            case Kinds.Text: return TryParseNumber(_text!, out number);
            default: number = 0; return false;
        }
    }

    /// <summary>
    /// The value as bound to a SQL parameter: null, a number, or text. A number that was typed in an unusual way
    /// ("007", "1.50") is bound as the typed text, which is what a text column holds.
    /// </summary>
    public object? ToSqlParameter()
    {
        if (Kind == Kinds.Blank) return null;
        if (Kind != Kinds.Number || (_text != null && _text != FormatNumber(_number))) return _text;
        return _number == Math.Floor(_number) && Math.Abs(_number) < 9e15 ? (object)(long)_number : _number;
    }

    private static bool TryParseNumber(string text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    /// <summary>15 significant digits, like a spreadsheet, so 0.1 + 0.2 shows as 0.3.</summary>
    private static string FormatNumber(double value) =>
        value == 0 ? "0" : value.ToString("G15", CultureInfo.InvariantCulture);
}
