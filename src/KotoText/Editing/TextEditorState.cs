using KotoText.Unicode;
using KotoText.Utils;

namespace KotoText;

/// <summary>
/// Editable plain-text buffer with selection, undo/redo, and IME composition.
/// </summary>
/// <remarks>
/// Single-threaded and mutable, with zero steady-state heap allocations on edits, navigation, and undo/redo.
/// Mutations never trigger layout automatically: rebuild <see cref="TextLayout"/> when <see cref="Version"/> changes,
/// and update caret or selection geometry when only <see cref="SelectionVersion"/> changes.
/// While <see cref="Composition"/> is active, regular editing, navigation, selection, and undo/redo methods throw
/// <see cref="InvalidOperationException"/>. Returned <see cref="ReadOnlySpan{T}"/> views remain valid until the next mutation.
/// </remarks>
public sealed partial class TextEditorState {
    private readonly TextUndoStack _stack;
    private ValueBuffer<char> _text;
    private ValueBuffer<char> _scratch;
    private ValueBuffer<char> _preCompositionReplaced;
    private TextSelection _preCompositionSelection;
    private float _preferredX = float.NaN;

    /// <summary>
    /// Configuration fixed at construction.
    /// </summary>
    public TextEditorOptions Options { get; }

    /// <summary>
    /// Incremented whenever <see cref="DisplayText"/> or <see cref="Composition"/> changes.
    /// </summary>
    public ulong Version { get; private set; }

    /// <summary>
    /// Incremented whenever <see cref="Selection"/> changes, even when <see cref="Version"/> does not.
    /// </summary>
    public ulong SelectionVersion { get; private set; }

    /// <summary>
    /// Active IME pre-edit range; <see cref="TextComposition.IsActive"/> is <see langword="false"/> when idle.
    /// </summary>
    public TextComposition Composition { get; private set; }

    /// <summary>
    /// Current caret position or directed selection range.
    /// </summary>
    public TextSelection Selection { get; private set; }

    /// <summary>
    /// Current UTF-16 buffer contents, including any active IME pre-edit text.
    /// </summary>
    public ReadOnlySpan<char> DisplayText => _text.AsReadOnlySpan();

    /// <summary>
    /// Currently selected UTF-16 slice, or empty while composing or when the caret is collapsed.
    /// </summary>
    public ReadOnlySpan<char> SelectedText =>
        Composition.IsActive || Selection.IsEmpty
            ? ReadOnlySpan<char>.Empty
            : _text.AsReadOnlySpan().Slice(Selection.Start, Selection.Length);

    /// <summary>
    /// Whether at least one undo step is available.
    /// </summary>
    public bool CanUndo => _stack.CanUndo;

    /// <summary>
    /// Whether at least one redo step is available.
    /// </summary>
    public bool CanRedo => _stack.CanRedo;

    /// <summary>
    /// Whether <see cref="DisplayText"/> is empty.
    /// </summary>
    public bool IsEmpty => _text.IsEmpty;

    /// <summary>
    /// UTF-16 code-unit length of <see cref="DisplayText"/>.
    /// </summary>
    public int Length => _text.Count;

    /// <summary>
    /// Number of stored redo operations.
    /// </summary>
    public int RedoCount => _stack.RedoCount;

    /// <summary>
    /// Number of stored undo operations.
    /// </summary>
    public int UndoCount => _stack.UndoCount;

    /// <summary>
    /// Creates an editor with <see cref="TextEditorOptions.Default"/>.
    /// </summary>
    public TextEditorState() : this(in TextEditorOptions.Default) { }

    /// <summary>
    /// Creates an editor with the specified <paramref name="options"/>.
    /// </summary>
    /// <param name="options">Line-break, length-limit, and undo-budget settings.</param>
    public TextEditorState(in TextEditorOptions options) {
        _stack = new TextUndoStack(options.MaxUndoSteps, options.MaxUndoCharBudget, options.CoalesceWindowMs);
        Options = options;
    }

    /// <summary>
    /// Prevents the next edit from merging into the preceding undo entry, e.g. after focus loss or a save.
    /// </summary>
    public void BreakUndoCoalescing() => _stack.BreakCoalescing();

    /// <summary>
    /// Empties the buffer and undo history, placing the caret at index <c>0</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// An IME composition session is active or an edit group is open.
    /// </exception>
    public void Clear() => SetText(ReadOnlySpan<char>.Empty);

    /// <summary>
    /// Discards all undo and redo history without changing the text or selection.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// An IME composition session is active or an edit group is open.
    /// </exception>
    public void ClearUndoHistory() {
        ThrowIfComposing();
        ThrowIfInEditGroup();
        _stack.Clear();
    }

    /// <summary>
    /// Copies <see cref="SelectedText"/> into <paramref name="destination"/>, truncating if the buffer is too small.
    /// </summary>
    /// <param name="destination">Buffer receiving the selected UTF-16 code units.</param>
    /// <returns>Number of UTF-16 code units written.</returns>
    public int CopySelection(Span<char> destination) {
        var selected = SelectedText;
        var count = Math.Min(selected.Length, destination.Length);
        selected[..count].CopyTo(destination);
        return count;
    }

    /// <summary>
    /// Replaces the entire buffer with <paramref name="text"/>, clears undo history, and places the caret at the end.
    /// </summary>
    /// <remarks>
    /// Input is sanitized against <see cref="TextEditorOptions.SingleLine"/> and <see cref="TextEditorOptions.MaxLength"/>.
    /// </remarks>
    /// <param name="text">Replacement UTF-16 text.</param>
    /// <exception cref="InvalidOperationException">
    /// An IME composition session is active or an edit group is open.
    /// </exception>
    public void SetText(ReadOnlySpan<char> text) {
        ThrowIfComposing();
        ThrowIfInEditGroup();
        var input = SanitizeInput(text, 0, _text.Count, true);
        _text.Clear();
        _text.Append(input);
        _stack.Clear();
        Selection = TextSelection.Collapsed(_text.Count);
        _preferredX = float.NaN;
        Version++;
        SelectionVersion++;
    }

    private int ClampAndSnapStart(int index) {
        var clamped = Math.Clamp(index, 0, _text.Count);
        return WordBoundaryUtils.AlignToClusterStart(_text.AsReadOnlySpan(), clamped);
    }

    private int CountRetainedUnits(int removeStart, int removeLength) {
        if (Options.MaxLengthMode is TextLengthLimitMode.Utf16CodeUnits)
            return _text.Count - removeLength;
        if (removeStart == 0 && removeLength == _text.Count)
            return 0;
        var span = _text.AsReadOnlySpan();
        return CountGraphemeClusters(span[..removeStart]) + CountGraphemeClusters(span[(removeStart + removeLength)..]);
    }

    /// <summary>
    /// Copies into <see cref="_scratch"/> when <paramref name="input"/> aliases <see cref="_text"/> or needs breaks
    /// stripped, so callers can safely pass slices of <see cref="DisplayText"/>.
    /// </summary>
    private ReadOnlySpan<char> SanitizeInput(
        ReadOnlySpan<char> input,
        int removeStart,
        int removeLength,
        bool applyMaxLength
    ) {
        if (input.IsEmpty)
            return ReadOnlySpan<char>.Empty;
        var usedScratch = false;
        if (input.Overlaps(_text.AsSpan())) {
            _scratch.Clear();
            _scratch.Append(input);
            input = _scratch.AsReadOnlySpan();
            usedScratch = true;
        }

        if (Options.SingleLine && input.ContainsAny(LineBreakTable.MandatoryBreaks)) {
            if (usedScratch) {
                StripMandatoryBreaks(ref _scratch);
            } else {
                _scratch.Clear();
                AppendWithoutBreaks(input, ref _scratch);
            }

            input = _scratch.AsReadOnlySpan();
        }

        if (!applyMaxLength || Options.MaxLength <= 0 || input.IsEmpty)
            return input;
        // Every grapheme cluster spans at least one UTF-16 code unit, so fitting within MaxLength
        // in UTF-16 length guarantees fitting in both Utf16CodeUnits and GraphemeClusters modes.
        if (_text.Count - removeLength <= Options.MaxLength - input.Length)
            return input;
        var remaining = Options.MaxLength - CountRetainedUnits(removeStart, removeLength);
        if (remaining <= 0)
            return ReadOnlySpan<char>.Empty;
        if (Options.MaxLengthMode is TextLengthLimitMode.Utf16CodeUnits)
            return TruncateToUtf16Limit(input, remaining);
        var truncated = TruncateToGraphemeLimit(input, remaining, out var truncatedClusters);
        var span = _text.AsReadOnlySpan();
        return TrimForSurrogateSplits(
            truncated,
            truncatedClusters,
            span[..removeStart],
            span[(removeStart + removeLength)..],
            remaining
        );
    }

    private bool SetSelection(TextSelection next, bool resetPreferredX = true, bool breakCoalescing = true) {
        if (resetPreferredX)
            _preferredX = float.NaN;
        if (breakCoalescing)
            _stack.BreakCoalescing();
        if (next == Selection)
            return false;
        Selection = next;
        SelectionVersion++;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ThrowIfComposing() {
        if (Composition.IsActive)
            throw new InvalidOperationException("Cannot perform this operation while an IME composition is active.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ThrowIfInEditGroup() {
        if (_stack.IsInEditGroup)
            throw new InvalidOperationException("Cannot perform this operation while an edit group is open.");
    }

    private static void AppendWithoutBreaks(ReadOnlySpan<char> input, ref ValueBuffer<char> dst) {
        while (!input.IsEmpty) {
            var idx = input.IndexOfAny(LineBreakTable.MandatoryBreaks);
            if (idx < 0) {
                dst.Append(input);
                break;
            }

            if (idx > 0)
                dst.Append(input[..idx]);
            input = input[(idx + 1)..];
        }
    }

    /// <summary>
    /// Joining a trailing high surrogate with a leading low surrogate can form a supplementary Control scalar that
    /// splits both flanking clusters, pushing the result 1 cluster past <see cref="TextEditorOptions.MaxLength"/>.
    /// </summary>
    private static bool CausesSurrogateClusterSplit(ReadOnlySpan<char> left, ReadOnlySpan<char> right) {
        if (left.Length < 2 || right.Length < 2)
            return false;
        var hi = left[^1];
        var lo = right[0];
        if (!char.IsSurrogatePair(hi, lo))
            return false;
        return GraphemeBreakTable.LookupClass(char.ConvertToUtf32(hi, lo)) is GraphemeBreakClass.Control
            && !GraphemeUtils.IsGuaranteedBoundary(left, left.Length - 1)
            && !GraphemeUtils.IsGuaranteedBoundary(right, 1);
    }

    private static int CountGraphemeClusters(ReadOnlySpan<char> span) {
        int count = 0, pos = 0;
        while (pos < span.Length) {
            pos += GraphemeUtils.GetNextClusterLength(span, pos);
            count++;
        }

        return count;
    }

    private static bool IsSingleCoalesceableCluster(ReadOnlySpan<char> span) {
        if (span.IsEmpty)
            return false;
        var len = GraphemeUtils.GetNextClusterLength(span, 0);
        return len == span.Length && !LineBreakTable.IsMandatoryBreak(span[0]);
    }

    private static void StripMandatoryBreaks(ref ValueBuffer<char> buffer) {
        var span = buffer.AsSpan();
        var write = 0;
        for (var read = 0; read < span.Length; read++) {
            var ch = span[read];
            if (!LineBreakTable.IsMandatoryBreak(ch))
                span[write++] = ch;
        }

        buffer.Truncate(write);
    }

    private static ReadOnlySpan<char> TrimForSurrogateSplits(
        ReadOnlySpan<char> truncated,
        int truncatedClusters,
        ReadOnlySpan<char> left,
        ReadOnlySpan<char> right,
        int remaining
    ) {
        while (!truncated.IsEmpty) {
            var extra = (CausesSurrogateClusterSplit(left, truncated) ? 1 : 0)
                + (CausesSurrogateClusterSplit(truncated, right) ? 1 : 0);
            if (truncatedClusters + extra <= remaining)
                break;
            truncated = truncated[..GraphemeUtils.GetPrevClusterStart(truncated, truncated.Length)];
            truncatedClusters--;
        }

        return truncated;
    }

    private static ReadOnlySpan<char> TruncateToGraphemeLimit(
        ReadOnlySpan<char> input,
        int remaining,
        out int clusters
    ) {
        int offset = 0, count = 0;
        while (offset < input.Length && count < remaining) {
            offset += GraphemeUtils.GetNextClusterLength(input, offset);
            count++;
        }

        clusters = count;
        return input[..offset];
    }

    private static ReadOnlySpan<char> TruncateToUtf16Limit(ReadOnlySpan<char> input, int remaining) {
        if (input.Length <= remaining)
            return input;
        var pos = 0;
        while (pos < input.Length) {
            var len = GraphemeUtils.GetNextClusterLength(input, pos);
            if (pos + len > remaining)
                break;
            pos += len;
        }

        return input[..pos];
    }
}
