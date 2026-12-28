using System.Data.SQLite;

namespace Columnwright;

/// <summary>What queries that may come from someone else's file are allowed to do, and how names go into SQL.</summary>
internal static class SqliteRules
{
    public static string QuoteIdentifier(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    /// <summary>From here on, only reading: no other files, no settings, no changes.</summary>
    /// <param name="refused">Called when something else is asked for, which fails.</param>
    public static void AllowOnlyReading(SQLiteConnection connection, Action? refused = null) =>
        connection.Authorize += (_, e) =>
        {
            if (e.ActionCode is SQLiteAuthorizerActionCode.Select or SQLiteAuthorizerActionCode.Read
                or SQLiteAuthorizerActionCode.Function or SQLiteAuthorizerActionCode.Recursive) return;
            refused?.Invoke();
            e.ReturnCode = SQLiteAuthorizerReturnCode.Deny;
        };

    /// <summary>
    /// For a throwaway copy of the data, which may be changed: only attaching and detaching other database files is
    /// refused, so that nothing elsewhere on the disk can be read or written.
    /// </summary>
    public static void RefuseOtherFiles(SQLiteConnection connection) =>
        connection.Authorize += (_, e) =>
        {
            if (e.ActionCode is SQLiteAuthorizerActionCode.Attach or SQLiteAuthorizerActionCode.Detach)
                e.ReturnCode = SQLiteAuthorizerReturnCode.Deny;
        };
}
