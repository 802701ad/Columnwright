namespace Columnwright;

/// <summary>A named table and its in-memory contents.</summary>
internal sealed record TableEntry(string Name, GridModel Model);
