namespace Columnwright;

/// <summary>
/// The states of something before each change to it, to go back to and forward again. The function given to go
/// either way makes the state being left, out of the one gone to, so that nothing is lost.
/// </summary>
internal sealed class ChangeHistory<T> where T : class
{
    internal const int Limit = 20; // each state is a copy of the whole workbook

    private readonly List<T> _past = new();
    private readonly List<T> _future = new();

    public bool CanUndo => _past.Count > 0;
    public bool CanRedo => _future.Count > 0;
    public IEnumerable<T> All => _past.Concat(_future);

    /// <summary>A change is about to be made. What was undone before can't be redone after it.</summary>
    public void Add(T before)
    {
        _future.Clear();
        _past.Add(before);
        if (_past.Count > Limit) _past.RemoveAt(0);
    }

    public T? Undo(Func<T, T> now) => Go(_past, _future, now);

    public T? Redo(Func<T, T> now) => Go(_future, _past, now);

    public void ForgetRedo() => _future.Clear();

    public void Clear()
    {
        _past.Clear();
        _future.Clear();
    }

    private static T? Go(List<T> from, List<T> to, Func<T, T> now)
    {
        if (from.Count == 0) return null;
        var state = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(now(state));
        return state;
    }
}
