using KotoText.Unicode;

namespace KotoText;

public sealed partial class TextEditorState {
    /// <summary>
    /// Moves the caret one grapheme cluster, or one word, to the left.
    /// </summary>
    /// <remarks>
    /// A non-empty selection collapses to its start instead, unless <paramref name="extendSelection"/> or
    /// <paramref name="byWord"/> is set.
    /// </remarks>
    /// <param name="extendSelection"><see langword="true"/> when Shift is held: the anchor stays put and the selection grows or shrinks.</param>
    /// <param name="byWord"><see langword="true"/> for Ctrl+Arrow: jumps to the start of the previous word.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool MoveLeft(bool extendSelection = false, bool byWord = false) {
        ThrowIfComposing();
        if (!extendSelection && !Selection.IsEmpty && !byWord)
            return SetSelection(TextSelection.Collapsed(Selection.Start));
        var span = _text.AsReadOnlySpan();
        var target = byWord
            ? WordBoundaryUtils.GetPrevWordStart(span, Selection.Active)
            : GraphemeUtils.GetPrevClusterStart(span, Selection.Active);
        var next = extendSelection
            ? new TextSelection(Selection.Anchor, target)
            : TextSelection.Collapsed(target);
        return SetSelection(next);
    }

    /// <summary>
    /// Moves the caret one grapheme cluster, or one word, to the right.
    /// </summary>
    /// <remarks>
    /// A non-empty selection collapses to its end instead, unless <paramref name="extendSelection"/> or
    /// <paramref name="byWord"/> is set.
    /// </remarks>
    /// <param name="extendSelection"><see langword="true"/> when Shift is held: the anchor stays put and the selection grows or shrinks.</param>
    /// <param name="byWord"><see langword="true"/> for Ctrl+Arrow: jumps to the end of the next word.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool MoveRight(bool extendSelection = false, bool byWord = false) {
        ThrowIfComposing();
        if (!extendSelection && !Selection.IsEmpty && !byWord)
            return SetSelection(TextSelection.Collapsed(Selection.End));
        var span = _text.AsReadOnlySpan();
        var target = byWord
            ? WordBoundaryUtils.GetNextWordEnd(span, Selection.Active)
            : Selection.Active + GraphemeUtils.GetNextClusterLength(span, Selection.Active);
        var next = extendSelection
            ? new TextSelection(Selection.Anchor, target)
            : TextSelection.Collapsed(target);
        return SetSelection(next);
    }

    /// <summary>
    /// Moves the caret up one visual line. Repeated vertical moves keep the original horizontal position,
    /// so passing a short line does not pull the caret left.
    /// </summary>
    /// <remarks>
    /// On the first line, extending the selection moves it to index <c>0</c>.
    /// </remarks>
    /// <param name="layout">Layout built from the current <see cref="DisplayText"/>.</param>
    /// <param name="extendSelection"><see langword="true"/> when Shift is held: the anchor stays put and the selection grows or shrinks.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool MoveUp(TextLayout layout, bool extendSelection = false) =>
        MoveVertical(layout, -1, extendSelection);

    /// <summary>
    /// Moves the caret down one visual line, keeping the horizontal position like <see cref="MoveUp"/>.
    /// </summary>
    /// <remarks>
    /// On the last line, extending the selection moves it to <see cref="Length"/>.
    /// </remarks>
    /// <param name="layout">Layout built from the current <see cref="DisplayText"/>.</param>
    /// <param name="extendSelection"><see langword="true"/> when Shift is held: the anchor stays put and the selection grows or shrinks.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool MoveDown(TextLayout layout, bool extendSelection = false) =>
        MoveVertical(layout, 1, extendSelection);

    /// <summary>
    /// Moves the caret to index <c>0</c>.
    /// </summary>
    /// <param name="extendSelection"><see langword="true"/> when Shift is held: the anchor stays put and the selection grows or shrinks.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool MoveDocumentStart(bool extendSelection = false) => MoveDocument(0, extendSelection);

    /// <summary>
    /// Moves the caret to <see cref="Length"/>.
    /// </summary>
    /// <param name="extendSelection"><see langword="true"/> when Shift is held: the anchor stays put and the selection grows or shrinks.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool MoveDocumentEnd(bool extendSelection = false) => MoveDocument(_text.Count, extendSelection);

    /// <summary>
    /// Moves the caret to the start of its visual line.
    /// </summary>
    /// <param name="layout">Layout built from the current <see cref="DisplayText"/>.</param>
    /// <param name="extendSelection"><see langword="true"/> when Shift is held: the anchor stays put and the selection grows or shrinks.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool MoveLineStart(TextLayout layout, bool extendSelection = false) {
        ThrowIfComposing();
        ArgumentNullException.ThrowIfNull(layout);
        var lines = layout.Lines;
        var target = lines.IsEmpty
            ? 0
            : ClampAndSnapStart(lines[FindVisualLineIndex(layout, Selection.Active, Selection.Affinity)].TextStart);
        var next = extendSelection
            ? new TextSelection(Selection.Anchor, target)
            : TextSelection.Collapsed(target);
        return SetSelection(next);
    }

    /// <summary>
    /// Moves the caret to the end of its visual line, before any trailing line break.
    /// </summary>
    /// <remarks>
    /// At a soft wrap the caret gets <see cref="CaretAffinity.Upstream"/>;
    /// otherwise it would be drawn at the start of the next line.
    /// </remarks>
    /// <param name="layout">Layout built from the current <see cref="DisplayText"/>.</param>
    /// <param name="extendSelection"><see langword="true"/> when Shift is held: the anchor stays put and the selection grows or shrinks.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool MoveLineEnd(TextLayout layout, bool extendSelection = false) {
        ThrowIfComposing();
        ArgumentNullException.ThrowIfNull(layout);
        var lines = layout.Lines;
        var (target, affinity) = lines.IsEmpty
            ? (_text.Count, CaretAffinity.Downstream)
            : GetVisualLineEditableEnd(layout, FindVisualLineIndex(layout, Selection.Active, Selection.Affinity));
        target = ClampAndSnapStart(target);
        var next = extendSelection
            ? new TextSelection(Selection.Anchor, target, affinity)
            : TextSelection.Collapsed(target, affinity);
        return SetSelection(next);
    }

    /// <summary>
    /// Selects all text.
    /// </summary>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool SelectAll() {
        ThrowIfComposing();
        return SetSelection(new TextSelection(0, _text.Count));
    }

    /// <summary>
    /// Selects the visual line that contains <paramref name="charIndex"/>, e.g. on triple-click.
    /// </summary>
    /// <param name="layout">Layout built from the current <see cref="DisplayText"/>.</param>
    /// <param name="charIndex">Any UTF-16 index on the line.</param>
    /// <param name="includeLineBreak">Whether the line's trailing line break is selected too.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool SelectLineAt(TextLayout layout, int charIndex, bool includeLineBreak = true) {
        ThrowIfComposing();
        ArgumentNullException.ThrowIfNull(layout);
        var lines = layout.Lines;
        if (lines.IsEmpty)
            return SetSelection(TextSelection.Collapsed(0));
        var lineIdx = FindVisualLineIndex(layout, charIndex, CaretAffinity.Downstream);
        ref readonly var line = ref lines[lineIdx];
        var start = ClampAndSnapStart(line.TextStart);
        int end;
        CaretAffinity affinity;
        if (includeLineBreak) {
            end = ClampAndSnapStart(line.TextStart + line.TextLength);
            affinity = IsSoftWrapBoundary(layout, lineIdx) ? CaretAffinity.Upstream : CaretAffinity.Downstream;
        } else {
            (end, affinity) = GetVisualLineEditableEnd(layout, lineIdx);
            end = ClampAndSnapStart(end);
        }

        return SetSelection(new TextSelection(start, end, affinity));
    }

    /// <summary>
    /// Selects the word at <paramref name="charIndex"/>, e.g. on double-click.
    /// </summary>
    /// <param name="charIndex">UTF-16 index; out-of-range values are clamped.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool SelectWordAt(int charIndex) {
        ThrowIfComposing();
        var (start, end) = WordBoundaryUtils.GetWordRangeAt(_text.AsReadOnlySpan(), charIndex);
        return SetSelection(new TextSelection(start, end));
    }

    /// <summary>
    /// Moves the caret to the point <c>(x, y)</c> in layout coordinates, e.g. on mouse click or drag.
    /// </summary>
    /// <param name="layout">Layout built from the current <see cref="DisplayText"/>.</param>
    /// <param name="x">Pointer X in layout coordinates.</param>
    /// <param name="y">Pointer Y in layout coordinates.</param>
    /// <param name="extendSelection"><see langword="true"/> for Shift+click or dragging: the anchor stays put and the selection follows the pointer.</param>
    /// <returns>The hit-test result, so the caller can read <see cref="HitTestResult.UserTag"/> under the pointer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public HitTestResult SetCaretFromPoint(TextLayout layout, float x, float y, bool extendSelection = false) {
        ThrowIfComposing();
        ArgumentNullException.ThrowIfNull(layout);
        var hit = layout.HitTest(x, y);
        var idx = ClampAndSnapStart(hit.CharIndex);
        var next = extendSelection
            ? new TextSelection(Selection.Anchor, idx, hit.Affinity)
            : TextSelection.Collapsed(idx, hit.Affinity);
        SetSelection(next);
        return hit;
    }

    /// <summary>
    /// Sets the selection. Both ends are clamped to <c>[0, Length]</c> and moved to the start of the
    /// grapheme cluster they fall in.
    /// </summary>
    /// <param name="anchor">The end that stays fixed.</param>
    /// <param name="active">The moving end, where the caret is drawn.</param>
    /// <param name="affinity">Which line the caret is drawn on when <paramref name="active"/> sits at a soft wrap.</param>
    /// <returns>Whether <see cref="Selection"/> changed.</returns>
    /// <exception cref="InvalidOperationException">An IME composition session is currently active.</exception>
    public bool SetSelection(int anchor, int active, CaretAffinity affinity = CaretAffinity.Downstream) {
        ThrowIfComposing();
        var next = new TextSelection(ClampAndSnapStart(anchor), ClampAndSnapStart(active), affinity);
        return SetSelection(next);
    }

    private bool MoveDocument(int index, bool extendSelection) {
        ThrowIfComposing();
        var next = extendSelection
            ? new TextSelection(Selection.Anchor, index)
            : TextSelection.Collapsed(index);
        return SetSelection(next);
    }

    /// <summary>
    /// <see cref="_preferredX"/> survives consecutive vertical moves so the caret returns to its column after
    /// crossing a shorter line. Any other caret or text change resets it.
    /// </summary>
    private bool MoveVertical(TextLayout layout, int deltaLines, bool extendSelection) {
        ThrowIfComposing();
        ArgumentNullException.ThrowIfNull(layout);
        var lines = layout.Lines;
        if (lines.IsEmpty)
            return false;
        var originIndex = !extendSelection && !Selection.IsEmpty
            ? deltaLines < 0 ? Selection.Start : Selection.End
            : Selection.Active;
        var originAffinity = !extendSelection && !Selection.IsEmpty
            ? deltaLines < 0 ? CaretAffinity.Downstream : CaretAffinity.Upstream
            : Selection.Affinity;
        var originLineIdx = FindVisualLineIndex(layout, originIndex, originAffinity);
        var lineIdx = originLineIdx + deltaLines;
        if (lineIdx < 0) {
            if (extendSelection) {
                var nextTop = new TextSelection(Selection.Anchor, 0);
                return nextTop != Selection && SetSelection(nextTop);
            }

            return !Selection.IsEmpty && SetSelection(TextSelection.Collapsed(Selection.Start));
        }

        if (lineIdx >= lines.Length) {
            if (extendSelection) {
                var nextBottom = new TextSelection(Selection.Anchor, _text.Count);
                return nextBottom != Selection && SetSelection(nextBottom);
            }

            return !Selection.IsEmpty && SetSelection(TextSelection.Collapsed(Selection.End));
        }

        var originSwitched = originIndex != Selection.Active
            || (originAffinity != Selection.Affinity
                && originLineIdx != FindVisualLineIndex(layout, Selection.Active, Selection.Affinity));
        var preferredX = float.IsNaN(_preferredX) || originSwitched
            ? layout.GetCaretRect(originIndex, originAffinity).X
            : _preferredX;
        var (charIndex, affinity) = layout.HitTestLine(lineIdx, preferredX);
        var targetIdx = ClampAndSnapStart(charIndex);
        var next = extendSelection
            ? new TextSelection(Selection.Anchor, targetIdx, affinity)
            : TextSelection.Collapsed(targetIdx, affinity);
        if (!SetSelection(next, resetPreferredX: false))
            return false;
        _preferredX = preferredX;
        return true;
    }

    /// <summary>
    /// Must pick lines the same way as <see cref="TextLayout.GetCaretRect"/>;
    /// otherwise an upstream caret at a soft wrap is drawn on one line but navigates from another.
    /// </summary>
    private static int FindVisualLineIndex(TextLayout layout, int charIndex, CaretAffinity affinity) {
        var lines = layout.Lines;
        var clamped = Math.Clamp(charIndex, 0, layout.LogicalText.Length);
        var lineIdx = layout.FindLineByCharIndex(clamped);
        if (lineIdx > 0
            && affinity is CaretAffinity.Upstream
            && clamped == lines[lineIdx].TextStart
            && IsSoftWrapBoundary(layout, lineIdx - 1)
        ) {
            return lineIdx - 1;
        }

        return lineIdx;
    }

    /// <summary>
    /// The last caret position on a line: before its trailing line break, or upstream at a soft-wrap end.
    /// </summary>
    private static (int Index, CaretAffinity Affinity) GetVisualLineEditableEnd(TextLayout layout, int lineIdx) {
        ref readonly var line = ref layout.Lines[lineIdx];
        if (line.ClusterCount <= 0)
            return (line.TextStart, CaretAffinity.Downstream);
        ref readonly var last = ref layout.Clusters[line.ClusterStart + line.ClusterCount - 1];
        if (LineBreakTable.IsMandatoryBreak(layout.LogicalText[last.CharIndex]))
            return (last.CharIndex, CaretAffinity.Downstream);
        var endIdx = last.CharIndex + last.CharLength;
        var affinity = IsSoftWrapBoundary(layout, lineIdx) ? CaretAffinity.Upstream : CaretAffinity.Downstream;
        return (endIdx, affinity);
    }

    private static bool HasTrailingMandatoryBreak(TextLayout layout, in TextLine line) {
        if (line.ClusterCount <= 0)
            return false;
        ref readonly var last = ref layout.Clusters[line.ClusterStart + line.ClusterCount - 1];
        return LineBreakTable.IsMandatoryBreak(layout.LogicalText[last.CharIndex]);
    }

    private static bool IsSoftWrapBoundary(TextLayout layout, int lineIdx) {
        var lines = layout.Lines;
        if (lineIdx < 0 || lineIdx + 1 >= lines.Length)
            return false;
        ref readonly var prev = ref lines[lineIdx];
        ref readonly var next = ref lines[lineIdx + 1];
        return prev.TextStart + prev.TextLength == next.TextStart && !HasTrailingMandatoryBreak(layout, in prev);
    }
}
