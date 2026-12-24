using KotoText.Unicode;

namespace KotoText;

public sealed partial class TextEditorState {
    /// <summary>
    /// Starts a compound undo group so enclosed edits undo and redo together.
    /// </summary>
    /// <remarks>
    /// Calls may nest; each must be paired with <see cref="EndEditGroup"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">An IME composition session is active.</exception>
    public void BeginEditGroup() {
        ThrowIfComposing();
        _stack.BeginEditGroup();
    }

    /// <summary>
    /// Closes the innermost edit group started by <see cref="BeginEditGroup"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">An IME composition session is active or no edit group is open.</exception>
    public void EndEditGroup() {
        ThrowIfComposing();
        _stack.EndEditGroup();
    }

    /// <summary>
    /// Inserts <paramref name="text"/> at the caret, or replaces the current selection.
    /// </summary>
    /// <remarks>
    /// Respects <see cref="TextEditorOptions.SingleLine"/> and <see cref="TextEditorOptions.MaxLength"/>.
    /// If non-empty input is rejected by those rules, the existing selection is kept.
    /// </remarks>
    /// <param name="text">UTF-16 text to insert.</param>
    /// <param name="timestampMs">Monotonic time in milliseconds; edits within <see cref="TextEditorOptions.CoalesceWindowMs"/> merge into one undo step.</param>
    /// <returns>Whether the buffer changed.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is active.</exception>
    public bool InsertText(ReadOnlySpan<char> text, long timestampMs = 0) {
        ThrowIfComposing();
        return InsertText(text, timestampMs, true);
    }

    /// <summary>
    /// Deletes the active selection, or deletes one grapheme cluster or word to the left of the caret.
    /// </summary>
    /// <param name="byWord"><see langword="true"/> for Ctrl+Backspace: when nothing is selected, deletes to the previous word start.</param>
    /// <param name="timestampMs">Monotonic time in milliseconds for undo coalescing.</param>
    /// <returns>Whether any text was deleted.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is active.</exception>
    public bool Backspace(bool byWord = false, long timestampMs = 0) {
        ThrowIfComposing();
        if (!Selection.IsEmpty) {
            ApplyEdit(Selection.Start, Selection.Length, timestampMs: timestampMs);
            return true;
        }

        if (Selection.Active <= 0)
            return false;
        var span = _text.AsReadOnlySpan();
        var delStart = byWord
            ? WordBoundaryUtils.GetPrevWordStart(span, Selection.Active)
            : GraphemeUtils.GetPrevClusterStart(span, Selection.Active);
        var delLen = Selection.Active - delStart;
        if (delLen <= 0)
            return false;
        var coalesce = !byWord && !LineBreakTable.IsMandatoryBreak(span[delStart])
            ? CoalesceMode.Backspace
            : CoalesceMode.None;
        ApplyEdit(delStart, delLen, coalesce: coalesce, timestampMs: timestampMs);
        return true;
    }

    /// <summary>
    /// Deletes the active selection, or deletes one grapheme cluster or word to the right of the caret.
    /// </summary>
    /// <param name="byWord"><see langword="true"/> for Ctrl+Delete: when nothing is selected, deletes to the next word end.</param>
    /// <param name="timestampMs">Monotonic time in milliseconds for undo coalescing.</param>
    /// <returns>Whether any text was deleted.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is active.</exception>
    public bool Delete(bool byWord = false, long timestampMs = 0) {
        ThrowIfComposing();
        if (!Selection.IsEmpty) {
            ApplyEdit(Selection.Start, Selection.Length, timestampMs: timestampMs);
            return true;
        }

        if (Selection.Active >= _text.Count)
            return false;
        var span = _text.AsReadOnlySpan();
        var delStart = Selection.Active;
        var delEnd = byWord
            ? WordBoundaryUtils.GetNextWordEnd(span, delStart)
            : delStart + GraphemeUtils.GetNextClusterLength(span, delStart);
        var delLen = delEnd - delStart;
        if (delLen <= 0)
            return false;
        var coalesce = !byWord && !LineBreakTable.IsMandatoryBreak(span[delStart])
            ? CoalesceMode.Delete
            : CoalesceMode.None;
        ApplyEdit(delStart, delLen, coalesce: coalesce, timestampMs: timestampMs);
        return true;
    }

    /// <summary>
    /// Re-applies the last undone edit or edit group.
    /// </summary>
    /// <returns>Whether a redo step was applied.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is active or an edit group is open.</exception>
    public bool Redo() {
        ThrowIfComposing();
        ThrowIfInEditGroup();
        if (!_stack.TryPopRedo(out var op))
            return false;
        do {
            _text.Replace(op.Index, op.DeletedLength, _stack.GetInserted(in op));
            Selection = op.AfterSelection;
        } while (op.GroupId != 0 && _stack.TryPopRedo(out op, op.GroupId));

        _preferredX = float.NaN;
        Version++;
        SelectionVersion++;
        return true;
    }

    /// <summary>
    /// Reverts the last edit or edit group.
    /// </summary>
    /// <returns>Whether an undo step was applied.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is active or an edit group is open.</exception>
    public bool Undo() {
        ThrowIfComposing();
        ThrowIfInEditGroup();
        if (!_stack.TryPopUndo(out var op))
            return false;
        do {
            _text.Replace(op.Index, op.InsertedLength, _stack.GetDeleted(in op));
            Selection = op.BeforeSelection;
        } while (op.GroupId != 0 && _stack.TryPopUndo(out op, op.GroupId));

        _preferredX = float.NaN;
        Version++;
        SelectionVersion++;
        return true;
    }

    private void ApplyEdit(
        int index,
        int removeLength,
        ReadOnlySpan<char> inserted = default,
        CoalesceMode coalesce = CoalesceMode.None,
        long timestampMs = 0
    ) {
        var edit = new TextEditDelta(
            index,
            _text.Slice(index, removeLength),
            inserted,
            Selection,
            TextSelection.Collapsed(index + inserted.Length),
            coalesce,
            timestampMs
        );
        CommitMutation(index, removeLength, in edit);
    }

    /// <summary>
    /// Must push to <see cref="_stack"/> before mutating <see cref="_text"/> because <see cref="TextEditDelta.Deleted"/>
    /// aliases <see cref="_text"/>; also snaps the caret out of any cluster merged by the edit.
    /// </summary>
    private void CommitMutation(int replaceStart, int replaceLength, in TextEditDelta edit) {
        var recorded = edit.TotalLength > 0 && _stack.Push(in edit);
        _text.Replace(replaceStart, replaceLength, edit.Inserted);
        var afterSel = edit.AfterSelection;
        var snappedCaret = WordBoundaryUtils.AlignToClusterEnd(_text.AsReadOnlySpan(), afterSel.Active);
        if (snappedCaret != afterSel.Active) {
            afterSel = TextSelection.Collapsed(snappedCaret);
            if (recorded)
                _stack.UpdateLastAfterSelection(afterSel);
        }

        Selection = afterSel;
        _preferredX = float.NaN;
        Version++;
        SelectionVersion++;
    }

    private bool InsertText(ReadOnlySpan<char> text, long timestampMs, bool allowCoalesce) {
        int selStart = Selection.Start, selLen = Selection.Length;
        var sanitized = SanitizeInput(text, selStart, selLen, true);
        // If non-empty input was completely rejected by SingleLine/MaxLength, preserve existing selection.
        if (!text.IsEmpty && sanitized.IsEmpty)
            return false;
        if (selLen == 0 && sanitized.IsEmpty)
            return false;
        var coalesce = allowCoalesce && selLen == 0 && IsSingleCoalesceableCluster(sanitized)
            ? CoalesceMode.Insert
            : CoalesceMode.None;
        ApplyEdit(selStart, selLen, sanitized, coalesce, timestampMs);
        return true;
    }
}
