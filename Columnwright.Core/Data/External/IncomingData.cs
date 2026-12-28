using System.Globalization;
using System.Text;

namespace Columnwright;

/// <summary>What every reader of other programs' data needs: its text, saying what arrived instead, and dates.</summary>
internal static class IncomingData
{
    /// <summary>The text of a file: by its byte order mark, else UTF-8, else Windows-1252 (what Excel's plain CSV uses).</summary>
    public static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: true);
        try
        {
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes);
        }
    }

    public static bool LooksLikeWebPage(string text)
    {
        string start = text.TrimStart();
        return start.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
               start.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What arrived, for data that couldn't be read: its beginning, and the format it looks to be.</summary>
    public static string Received(string text, string format)
    {
        string start = string.Join(' ', text[..Math.Min(text.Length, 400)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (start.Length == 0) return "\nNothing was received.";
        if (start.Length > 120) start = start[..120] + "...";
        string hint = LooksLikeWebPage(text) ? "\nThat is a web page, not data: check the source address."
            : text.StartsWith("PK", StringComparison.Ordinal) && format != "xlsx" ? "\nThat looks like an Excel workbook: set the format to xlsx."
            : start[0] == '<' && format != "xml" ? "\nThat looks like XML: set the format to xml, or ask the service for another."
            : start[0] == '{' && format != "json" ? "\nThat looks like JSON: set the format to json."
            : string.Empty;
        return $"\nThe data begins: {start}{hint}";
    }

    /// <summary>A date as yyyy-mm-dd, with the time of day if it has one.</summary>
    public static string IsoDate(DateTime date)
    {
        string pattern = date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd"
            : date.Second == 0 ? "yyyy-MM-dd HH:mm"
            : "yyyy-MM-dd HH:mm:ss";
        return date.ToString(pattern, CultureInfo.InvariantCulture);
    }
}
