using System.Buffers;
using System.IO.Compression;
using System.Text;
using CsToml;
using CsToml.Formatter;
using CsToml.Formatter.Resolver;
using CsToml.Values;

namespace Columnwright;

/// <summary>
/// Reads and writes a set of <see cref="TableEntry"/> as a <c>.clrz</c> zip archive containing
/// one global manifest (<c>global.toml</c>) and one local TOML file per table.
/// </summary>
internal static class TomlArchiveStore
{
    public const string GlobalEntryName = "global.toml";
    private const string TablesDirectory = "tables/";
    private const int CurrentVersion = 1;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    static TomlArchiveStore()
    {
        if (!TomlValueFormatterResolver.IsRegistered<GlobalManifest>())
            TomlValueFormatterResolver.Register(new GlobalManifestTomlFormatter());
    }

    public static IReadOnlyList<TableEntry> Load(string archivePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(archivePath);
        return Load(File.ReadAllBytes(archivePath));
    }

    public static IReadOnlyList<TableEntry> Load(byte[] archiveBytes)
    {
        ArgumentNullException.ThrowIfNull(archiveBytes);
        using var memory = new MemoryStream(archiveBytes, writable: false);
        return Load(memory);
    }

    public static IReadOnlyList<TableEntry> Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        var globalEntry = FindEntry(archive, GlobalEntryName)
            ?? throw new InvalidDataException($"The archive is missing '{GlobalEntryName}'.");

        string globalText = ReadEntryText(globalEntry);
        var manifest = CsTomlSerializer.Deserialize<GlobalManifest>(
            Encoding.UTF8.GetBytes(HeredocToml.ExpandHeredocs(globalText)));

        if (manifest.Tables.Count == 0)
            return Array.Empty<TableEntry>();

        // Read every table's raw TOML text first so any missing entry fails before deserializing.
        var tableTexts = new string[manifest.Tables.Count];
        for (int i = 0; i < manifest.Tables.Count; i++)
        {
            var spec = manifest.Tables[i];
            var entry = FindEntry(archive, spec.File)
                ?? throw new InvalidDataException($"The archive is missing table file '{spec.File}'.");
            tableTexts[i] = ReadEntryText(entry);
        }

        // Load the Library table first (if present) so custom functions in other tables can reference it.
        var models = new GridModel[manifest.Tables.Count];
        IReadOnlyList<KeyValuePair<string, string>>? libraryFunctions = null;
        int libraryIndex = manifest.Tables.FindIndex(t => FunctionLibrary.IsLibrary(t.Name));
        if (libraryIndex >= 0)
        {
            models[libraryIndex] = GridTomlSerializer.Deserialize(
                tableTexts[libraryIndex], previousModel: null, sharedFunctions: null, strictDefinitions: false);
            libraryFunctions = FunctionLibrary.Read(models[libraryIndex]);
        }

        for (int i = 0; i < manifest.Tables.Count; i++)
        {
            if (i == libraryIndex) continue;
            models[i] = GridTomlSerializer.Deserialize(
                tableTexts[i], previousModel: null, sharedFunctions: libraryFunctions, strictDefinitions: false);
        }

        var result = new List<TableEntry>(manifest.Tables.Count);
        for (int i = 0; i < manifest.Tables.Count; i++)
            result.Add(new TableEntry(manifest.Tables[i].Name, models[i]));

        RowOrders.ArrangeAll(result);
        return result;
    }

    public static byte[] SaveToBytes(IReadOnlyList<TableEntry> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);

        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var manifestEntries = new List<TableSpec>(tables.Count);

            foreach (var (name, model) in tables)
            {
                string entryPath = MakeUniqueTablePath(name, usedPaths);
                manifestEntries.Add(new TableSpec(name, entryPath));

                var tableEntry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
                WriteEntryText(tableEntry, GridTomlSerializer.Serialize(model));
            }

            var globalEntry = archive.CreateEntry(GlobalEntryName, CompressionLevel.Optimal);
            WriteEntryText(globalEntry, SerializeManifest(manifestEntries));
        }

        return memory.ToArray();
    }

    /// <summary>Writes the archive beside its place and then puts it there.</summary>
    /// <param name="check">Called right before an archive there is replaced. If it throws, that one stays.</param>
    public static void Save(string archivePath, IReadOnlyList<TableEntry> tables, Action? check = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(archivePath);
        byte[] bytes = SaveToBytes(tables);

        string? directory = Path.GetDirectoryName(archivePath);
        if (string.IsNullOrEmpty(directory))
            directory = AppContext.BaseDirectory;
        Directory.CreateDirectory(directory);

        string tempPath = Path.Combine(directory, $".{Path.GetFileName(archivePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tempPath, bytes);
            check?.Invoke();
            File.Move(tempPath, archivePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }
            throw;
        }
    }

    private static string SerializeManifest(IReadOnlyList<TableSpec> tables)
    {
        const string NewLine = "\r\n";
        var sb = new StringBuilder();
        sb.Append("version = ").Append(CurrentVersion).Append(NewLine);

        foreach (var table in tables)
        {
            sb.Append(NewLine);
            sb.Append("[[tables]]").Append(NewLine);
            HeredocToml.AppendKeyValue(sb, "name", table.Name, NewLine);
            sb.Append(NewLine);
            HeredocToml.AppendKeyValue(sb, "file", table.File, NewLine);
            sb.Append(NewLine);
        }

        return sb.ToString();
    }

    private static string MakeUniqueTablePath(string tableName, HashSet<string> usedPaths)
    {
        string baseName = SanitizeFileName(tableName);
        string candidate = $"{TablesDirectory}{baseName}.toml";
        for (int suffix = 2; !usedPaths.Add(candidate); suffix++)
            candidate = $"{TablesDirectory}{baseName}_{suffix}.toml";
        return candidate;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char ch in name)
        {
            if (ch == '/' || ch == '\\' || Array.IndexOf(invalid, ch) >= 0)
                sb.Append('_');
            else
                sb.Append(ch);
        }

        string sanitized = sb.ToString().Trim().TrimEnd('.');
        return sanitized.Length > 0 ? sanitized : "table";
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive archive, string entryPath)
    {
        string normalized = entryPath.Replace('\\', '/').TrimStart('/');
        var exact = archive.GetEntry(normalized);
        if (exact != null) return exact;

        foreach (var entry in archive.Entries)
        {
            if (string.Equals(entry.FullName.Replace('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return null;
    }

    private static string ReadEntryText(ZipArchiveEntry entry)
    {
        using var entryStream = entry.Open();
        using var reader = new StreamReader(entryStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static void WriteEntryText(ZipArchiveEntry entry, string content)
    {
        using var entryStream = entry.Open();
        using var writer = new StreamWriter(entryStream, Utf8NoBom);
        writer.Write(content);
    }

    private sealed record TableSpec(string Name, string File);

    private sealed class GlobalManifest
    {
        public List<TableSpec> Tables { get; } = new();
    }

    private sealed class GlobalManifestTomlFormatter : ITomlValueFormatter<GlobalManifest>
    {
        public GlobalManifest Deserialize(ref TomlDocumentNode rootNode, CsTomlSerializerOptions options)
        {
            var versionNode = rootNode["version"u8];
            if (versionNode.HasValue)
            {
                if (!versionNode.TryGetInt64(out long version) || version != CurrentVersion)
                    throw new FormatException("Unsupported .clrz format version.");
            }

            var manifest = new GlobalManifest();
            var tablesNode = rootNode["tables"u8];
            if (!tablesNode.HasValue)
                return manifest;

            if (!tablesNode.TryGetArray(out var tableArray))
                throw new FormatException("'tables' in global.toml must be an array of tables ([[tables]]).");

            foreach (var item in tableArray)
            {
                if (!item.TryGetObject(out var obj) || obj is not IDictionary<object, object> dict)
                    throw new FormatException("Each entry in [[tables]] must be a TOML table.");

                if (!dict.TryGetValue("name", out var nameObj) || nameObj is not string name || name.Length == 0)
                    throw new FormatException("Each [[tables]] entry in global.toml must have a non-empty 'name' string.");

                if (!dict.TryGetValue("file", out var fileObj) || fileObj is not string file || file.Length == 0)
                    throw new FormatException($"Table '{name}' in global.toml must have a non-empty 'file' string.");

                manifest.Tables.Add(new TableSpec(name, file));
            }

            return manifest;
        }

        public void Serialize<TBufferWriter>(ref Utf8TomlDocumentWriter<TBufferWriter> writer, GlobalManifest target, CsTomlSerializerOptions options)
            where TBufferWriter : IBufferWriter<byte>
        {
            throw new NotSupportedException();
        }
    }
}
