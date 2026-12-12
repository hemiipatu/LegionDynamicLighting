namespace LegionLightingProfiles.Core;

/// <summary>
/// A profile being edited, with undo and redo. Change Document freely, then call Commit
/// with what was done: everything since the last commit is one step, so a drag across
/// many keys is undone at once.
/// </summary>
public sealed class ProfileHistory
{
    /// <summary>The oldest steps are dropped after this many.</summary>
    public const int MaxSteps = 200;

    /// <summary>A state of the profile, and what was done to reach it.</summary>
    private sealed record State(ProfileDocument Document, string Text, string Step);

    private readonly List<State> _states = [];
    private int _at;
    private ProfileDocument _saved;
    private string _savedText;

    /// <summary>
    /// The profile as it is now. Undo, Redo and Revert replace it, so do not keep hold of
    /// it or its groups across them.
    /// </summary>
    public ProfileDocument Document { get; private set; }

    public ProfileHistory(ProfileDocument document)
    {
        Document = document;
        _saved = document.Clone();
        _savedText = document.ToJson();
        _states.Add(new State(_saved, _savedText, ""));
    }

    /// <summary>What Undo would undo, for example "Paint W", or null.</summary>
    public string? UndoStep => _at > 0 ? _states[_at].Step : null;

    /// <summary>What Redo would do again, or null.</summary>
    public string? RedoStep => _at < _states.Count - 1 ? _states[_at + 1].Step : null;

    /// <summary>True when the profile, as last committed, differs from the saved one; false again if it is undone back to it.</summary>
    public bool IsChanged => _states[_at].Text != _savedText;

    /// <summary>Records the changes since the last commit as one step. False, recording nothing, if there were none.</summary>
    public bool Commit(string step)
    {
        var text = Document.ToJson();
        if (text == _states[_at].Text)
            return false;
        _states.RemoveRange(_at + 1, _states.Count - _at - 1);
        _states.Add(new State(Document.Clone(), text, step));
        if (_states.Count > MaxSteps + 1)
            _states.RemoveAt(0);
        _at = _states.Count - 1;
        return true;
    }

    /// <summary>Goes back one step, dropping any changes not committed. Returns the step undone, or null.</summary>
    public string? Undo()
    {
        if (UndoStep is not { } step)
            return null;
        _at--;
        Document = _states[_at].Document.Clone();
        return step;
    }

    /// <summary>Goes forward one step again, dropping any changes not committed. Returns the step redone, or null.</summary>
    public string? Redo()
    {
        if (RedoStep is not { } step)
            return null;
        _at++;
        Document = _states[_at].Document.Clone();
        return step;
    }

    /// <summary>Goes back to the saved profile, as a step of its own that can be undone.</summary>
    public bool Revert(string step)
    {
        Document = _saved.Clone();
        return Commit(step);
    }

    /// <summary>Call after writing Document to its file.</summary>
    public void MarkSaved()
    {
        _saved = Document.Clone();
        _savedText = Document.ToJson();
    }
}
