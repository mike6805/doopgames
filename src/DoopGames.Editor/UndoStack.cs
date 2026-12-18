namespace DoopGames.Editor;

/// <summary>
/// Snapshot-based undo: before each change the whole scene is saved to JSON.
/// Simple, and it can't get out of sync with what the change did.
/// </summary>
public sealed class UndoStack
{
    public readonly record struct Entry(string Label, string SceneJson, Guid? Selected);

    private readonly List<Entry> _undo = new();
    private readonly List<Entry> _redo = new();
    public int Capacity { get; set; } = 200;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoLabel => _undo.Count > 0 ? _undo[^1].Label : null;
    public string? RedoLabel => _redo.Count > 0 ? _redo[^1].Label : null;

    public void Push(Entry e)
    {
        _undo.Add(e);
        if (_undo.Count > Capacity) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>Returns the state to restore, saving <paramref name="current"/> for redo.</summary>
    public Entry? Undo(Entry current)
    {
        if (_undo.Count == 0) return null;
        var e = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(current with { Label = e.Label });
        return e;
    }

    public Entry? Redo(Entry current)
    {
        if (_redo.Count == 0) return null;
        var e = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(current with { Label = e.Label });
        return e;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
