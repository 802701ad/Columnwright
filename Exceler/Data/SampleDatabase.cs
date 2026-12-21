using System.Globalization;

namespace Exceler;

/// <summary>Creates the demo database that is opened on first start: example tables, then a large table to scroll through.</summary>
internal static class SampleDatabase
{
    public static void Create(string databasePath)
    {
        // The example tables go in first, so they are the first tabs to open: they show what formulas, analytic
        // functions and custom functions look like, and the Function reference lists everything that is available.
        SqliteTableStore.Save(databasePath, SampleTables.Create(), overwriteTarget: true);

        string[] columns = new[] { "Id", "Product", "Category", "Qty", "Unit price", "Notes" }
            .Concat(Enumerable.Range(1, 12).Select(i => $"Extra {i}"))
            .ToArray();
        string quotedColumns = string.Join(", ", columns.Select(name => $"{SqliteTableStore.QuoteIdentifier(name)} TEXT"));
        using var connection = SqliteTableStore.OpenConnection(databasePath);
        using var transaction = connection.BeginTransaction();

        using var createCommand = connection.CreateCommand();
        createCommand.Transaction = transaction;
        createCommand.CommandText = $"CREATE TABLE SampleData ({quotedColumns})";
        createCommand.ExecuteNonQuery();

        string quotedTableColumns = string.Join(", ", columns.Select(SqliteTableStore.QuoteIdentifier));
        string parameters = string.Join(", ", Enumerable.Range(0, columns.Length).Select(i => $"@p{i}"));
        using var insertCommand = connection.CreateCommand();
        insertCommand.Transaction = transaction;
        insertCommand.CommandText = $"INSERT INTO SampleData ({quotedTableColumns}) VALUES ({parameters})";
        for (int column = 0; column < columns.Length; column++)
            insertCommand.Parameters.AddWithValue($"@p{column}", string.Empty);

        string[] products = { "Widget", "Gadget", "Sprocket", "Flange", "Bracket", "Gasket", "Valve", "Bearing" };
        string[] categories = { "Hardware", "Electrical", "Plumbing", "Fasteners" };
        var rng = new Random(1234);
        for (int row = 1; row <= 5000; row++)
        {
            var values = new string[columns.Length];
            values[0] = row.ToString("D5", CultureInfo.InvariantCulture);
            values[1] = $"{products[rng.Next(products.Length)]} {rng.Next(100, 999)}";
            values[2] = categories[rng.Next(categories.Length)];
            values[3] = rng.Next(1, 500).ToString(CultureInfo.InvariantCulture);
            values[4] = (rng.NextDouble() * 100).ToString("F2", CultureInfo.InvariantCulture);
            values[5] = row % 7 == 0 ? "Double-click or press F2 to edit me" : string.Empty;
            for (int column = 6; column < columns.Length; column++)
                values[column] = $"R{row}C{column + 1}";

            for (int column = 0; column < values.Length; column++)
                insertCommand.Parameters[column].Value = values[column];
            insertCommand.ExecuteNonQuery();
        }

        transaction.Commit();
    }
}
