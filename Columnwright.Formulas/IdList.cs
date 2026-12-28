namespace Columnwright;

/// <summary>Several IDs in one value, with commas between them, as a cell that links to several rows holds them.</summary>
public static class IdList
{
    public static List<string> Split(string value) =>
        value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
}
