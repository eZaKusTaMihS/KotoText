namespace KotoText;

public sealed partial class TextEditorState {
    /// <summary>
    /// Commits the active IME composition with <paramref name="committedText"/> as a single undo entry.
    /// </summary>
    /// <remarks>
    /// If no composition is active and <paramref name="committedText"/> is non-empty, inserts it without coalescing
    /// (handles platform event streams that send an empty pre-edit update right before commit).
    /// If non-empty input is rejected by <see cref="TextEditorOptions.SingleLine"/> or
    /// <see cref="TextEditorOptions.MaxLength"/>, the pre-composition text and selection are restored.
    /// </remarks>
    /// <param name="committedText">Final UTF-16 text from the IME.</param>
    /// <param name="timestampMs">Monotonic time in milliseconds stored on the undo entry.</param>
    /// <returns>Whether buffer or composition state changed.</returns>
    /// <exception cref="InvalidOperationException">An edit group is open.</exception>
    public bool CommitComposition(ReadOnlySpan<char> committedText, long timestampMs = 0) {
        ThrowIfInEditGroup();
        if (!Composition.IsActive)
            return !committedText.IsEmpty && InsertText(committedText, timestampMs, allowCoalesce: false);

        var compStart = Composition.Start;
        var compLen = Composition.Length;
        var sanitized = SanitizeInput(committedText, compStart, compLen, applyMaxLength: true);
        // Restore pre-composition state when non-empty input was completely rejected by SingleLine/MaxLength,
        // or when an empty commit over a collapsed caret makes no net buffer change.
        if (sanitized.IsEmpty && (!committedText.IsEmpty || _preCompositionReplaced.IsEmpty))
            return CancelComposition();
        var edit = new TextEditDelta(
            compStart,
            _preCompositionReplaced.AsReadOnlySpan(),
            sanitized,
            _preCompositionSelection,
            TextSelection.Collapsed(compStart + sanitized.Length),
            CoalesceMode.None,
            timestampMs
        );
        CommitMutation(compStart, compLen, in edit);

        Composition = default;
        _preCompositionReplaced.Clear();
        _preCompositionSelection = default;
        return true;
    }

    /// <summary>
    /// Starts or updates an IME pre-edit session without pushing to undo history.
    /// </summary>
    /// <remarks>
    /// On entry, any active selection is saved so <see cref="CancelComposition"/> can restore it.
    /// Pre-edit text skips <see cref="TextEditorOptions.MaxLength"/> so multi-keystroke input (such as Pinyin or Kana)
    /// still works near the limit; the limit is enforced on <see cref="CommitComposition"/>.
    /// Passing an empty <paramref name="compositionText"/> cancels an active session.
    /// </remarks>
    /// <param name="compositionText">Current pre-edit UTF-16 text.</param>
    /// <param name="cursorOffset">Caret offset within <paramref name="compositionText"/>; clamped and snapped to a cluster start.</param>
    /// <param name="targetStart">Highlighted conversion clause start within <paramref name="compositionText"/>.</param>
    /// <param name="targetLength">UTF-16 length of the highlighted conversion clause.</param>
    /// <returns>Whether buffer or composition state changed.</returns>
    /// <exception cref="InvalidOperationException">An edit group is open.</exception>
    public bool UpdateComposition(
        ReadOnlySpan<char> compositionText,
        int cursorOffset,
        int targetStart = 0,
        int targetLength = 0
    ) {
        ThrowIfInEditGroup();
        var removeStart = Composition.IsActive ? Composition.Start : Selection.Start;
        var removeLength = Composition.IsActive ? Composition.Length : Selection.Length;
        var sanitized = SanitizeInput(compositionText, removeStart, removeLength, applyMaxLength: false);
        if (sanitized.IsEmpty)
            return CancelComposition();
        int compStart;
        if (!Composition.IsActive) {
            _preCompositionSelection = Selection;
            _preCompositionReplaced.Clear();
            _preCompositionReplaced.Append(_text.AsReadOnlySpan().Slice(Selection.Start, Selection.Length));
            compStart = Selection.Start;
            _text.Replace(compStart, Selection.Length, sanitized);
        } else {
            compStart = Composition.Start;
            _text.Replace(compStart, Composition.Length, sanitized);
        }

        var compLen = sanitized.Length;
        var compSlice = _text.Slice(compStart, compLen);
        var clampedCursor = WordBoundaryUtils.AlignToClusterStart(compSlice, Math.Clamp(cursorOffset, 0, compLen));
        var clampedTargetStart = WordBoundaryUtils.AlignToClusterStart(compSlice, Math.Clamp(targetStart, 0, compLen));
        var rawTargetEnd = clampedTargetStart + Math.Min(Math.Max(0, targetLength), compLen - clampedTargetStart);
        var clampedTargetEnd = WordBoundaryUtils.AlignToClusterEnd(compSlice, rawTargetEnd);
        Composition = new TextComposition(
            Start: compStart,
            Length: compLen,
            CursorOffset: clampedCursor,
            TargetStart: clampedTargetStart,
            TargetLength: clampedTargetEnd - clampedTargetStart
        );
        Selection = TextSelection.Collapsed(compStart + clampedCursor);
        _preferredX = float.NaN;
        Version++;
        SelectionVersion++;
        return true;
    }

    /// <summary>
    /// Cancels the active IME composition and restores the pre-composition text and selection.
    /// </summary>
    /// <returns>Whether an active composition was canceled.</returns>
    public bool CancelComposition() {
        if (!Composition.IsActive)
            return false;
        _text.Replace(Composition.Start, Composition.Length, _preCompositionReplaced.AsReadOnlySpan());
        Selection = _preCompositionSelection;
        Composition = default;
        _preCompositionReplaced.Clear();
        _preCompositionSelection = default;
        _preferredX = float.NaN;
        Version++;
        SelectionVersion++;
        return true;
    }

    /// <summary>
    /// Returns the anchor rectangle for positioning an OS IME candidate window.
    /// </summary>
    /// <remarks>
    /// While composing, anchors to the highlighted clause (<c>Start + TargetStart</c>) when
    /// <see cref="TextComposition.TargetLength"/> is positive, or the pre-edit caret (<c>Start + CursorOffset</c>)
    /// otherwise. When idle, returns the current caret rectangle.
    /// </remarks>
    /// <param name="layout">Layout built from the current <see cref="DisplayText"/>.</param>
    /// <param name="caretWidth">Desired anchor width; negative values clamp to <c>0</c>, non-finite values default to <c>1</c>.</param>
    /// <returns>Anchor rectangle in layout coordinates.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    public TextRect GetImeTargetRect(TextLayout layout, float caretWidth = 1f) {
        ArgumentNullException.ThrowIfNull(layout);
        if (Composition.IsActive) {
            var targetIndex = Composition.TargetLength > 0
                ? Composition.Start + Composition.TargetStart
                : Composition.Start + Composition.CursorOffset;
            return layout.GetCaretRect(targetIndex, CaretAffinity.Downstream, caretWidth);
        }

        return layout.GetCaretRect(Selection.Active, Selection.Affinity, caretWidth);
    }
}
