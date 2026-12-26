using System.Globalization;

namespace Columnwright;

/// <summary>
/// Dates as Excel keeps them: a number of days since 30 December 1899 (so 1 January 2025 is 45658), with the time of day
/// as the fraction. Dates before 1 March 1900 are not supported, which sidesteps Excel's famous 1900 leap-year quirk.
/// A date in a cell is normally written as text, so functions that take a date accept either a serial number or text
/// such as <c>2025-01-03</c> (optionally followed by a time).
/// </summary>
internal static class FormulaDates
{
    private static readonly DateTime Epoch = new(1899, 12, 30);

    public const double FirstSerial = 61;        // 1900-03-01
    public const double LastSerial = 2958465;    // 9999-12-31

    private static readonly string[] IsoFormats =
    {
        "yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d",
        "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss",
    };

    public static bool InRange(double serial) => serial >= FirstSerial && serial < LastSerial + 1;

    public static double ToSerial(DateTime date) => (date - Epoch).TotalDays;

    /// <summary>The calendar date (and time) of a serial number; throws for numbers far outside any calendar.</summary>
    public static DateTime ToDateTime(double serial) => Epoch.AddDays(serial);

    /// <summary>Reads text such as <c>2025-01-03</c> or <c>2025-01-03 14:30</c> as a serial number.</summary>
    public static bool TryParseIso(string text, out double serial) => TryParseAnyIso(text, out serial) && InRange(serial);

    /// <summary>The same for dates of any year. Good for putting dates in order; other functions can't take those before 1900.</summary>
    public static bool TryParseAnyIso(string text, out double serial)
    {
        bool isDate = DateTime.TryParseExact(text.Trim(), IsoFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date);
        serial = isDate ? ToSerial(date) : 0;
        return isDate;
    }

    /// <summary>
    /// Reads a date from a value: a number is a serial number; text must read as a date. On failure returns false and the
    /// error to hand back.
    /// </summary>
    public static bool TryRead(FormulaValue value, out double serial, out FormulaValue error)
    {
        serial = 0;
        error = default;

        switch (value.Kind)
        {
            case FormulaValue.Kinds.Error:
                error = value;
                return false;

            case FormulaValue.Kinds.Blank:
                error = FormulaValue.Error(FormulaErrors.Value, "The date is blank");
                return false;

            case FormulaValue.Kinds.Number:
                value.TryGetNumber(out serial);
                break;

            default: // text
                string text = value.ToDisplay();
                if (!TryParseIso(text, out serial) && !value.TryGetNumber(out serial))
                {
                    error = FormulaValue.Error(FormulaErrors.Value, $"'{text}' is not a date; write dates as yyyy-mm-dd");
                    return false;
                }
                break;
        }

        if (!InRange(serial))
        {
            error = FormulaValue.Error(FormulaErrors.Num, "Dates run from 1900-03-01 to 9999-12-31");
            return false;
        }
        return true;
    }

    /// <summary>The serial number of a year, month and day. Months and days outside their usual range roll over, as in Excel.</summary>
    public static FormulaValue Date(double year, double month, double day)
    {
        long y = (long)Math.Truncate(year);
        long m = (long)Math.Truncate(month);
        double d = Math.Truncate(day);
        if (y >= 0 && y < 1900) y += 1900; // as in Excel, 25 means 1925

        try
        {
            long months = y * 12 + (m - 1);
            long fullYear = (long)Math.Floor(months / 12.0);
            int monthOfYear = (int)(months - fullYear * 12) + 1;
            if (fullYear < 1900 || fullYear > 9999) throw new ArgumentOutOfRangeException();

            double serial = ToSerial(new DateTime((int)fullYear, monthOfYear, 1).AddDays(d - 1));
            return InRange(serial)
                ? FormulaValue.FromNumber(serial)
                : FormulaValue.Error(FormulaErrors.Num, "Dates run from 1900-03-01 to 9999-12-31");
        }
        catch (ArgumentOutOfRangeException)
        {
            return FormulaValue.Error(FormulaErrors.Num, "Dates run from 1900-03-01 to 9999-12-31");
        }
    }
}
