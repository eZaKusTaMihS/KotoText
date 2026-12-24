using KotoText.Utils;

namespace KotoText;

/// <summary>
/// Rich-text builder that assembles styled text runs and <see cref="InlineObject"/> placeholders for <see cref="TextLayout"/>.
/// </summary>
/// <remarks>
/// Single-threaded and mutable. Call <see cref="Clear"/> to reuse the same instance across frames with zero
/// steady-state heap allocations. Each <see cref="AppendInline"/> call writes one <c>U+FFFC</c> code unit into
/// <see cref="Text"/> so logical UTF-16 offsets stay aligned across layout, hit-testing, and editing.
/// Returned <see cref="ReadOnlySpan{T}"/> views remain valid until the next mutation.
/// </remarks>
public sealed class TextLayoutBuilder {
    /// <summary>
    /// Object Replacement Character (<c>U+FFFC</c>) written for each embedded <see cref="InlineObject"/>.
    /// </summary>
    public const char InlineObjectChar = '\uFFFC';

    private ValueBuffer<char> _text;
    private ValueBuffer<TextRun> _runs;

    /// <summary>
    /// Total UTF-16 code-unit length accumulated in <see cref="Text"/>.
    /// </summary>
    public int Length => _text.Count;

    /// <summary>
    /// Whether no text or inline objects have been appended since construction or the last <see cref="Clear"/>.
    /// </summary>
    public bool IsEmpty => _text.IsEmpty;

    /// <summary>
    /// Contiguous UTF-16 logical text accumulated so far.
    /// </summary>
    public ReadOnlySpan<char> Text => _text.AsReadOnlySpan();

    /// <summary>
    /// Contiguous style and inline-object runs partitioning <see cref="Text"/>.
    /// </summary>
    public ReadOnlySpan<TextRun> Runs => _runs.AsReadOnlySpan();

    /// <summary>
    /// Appends <paramref name="text"/> with <paramref name="style"/>, merging into the preceding run when styles match.
    /// </summary>
    /// <param name="text">UTF-16 characters to append; empty spans are ignored.</param>
    /// <param name="style">Style for the appended text.</param>
    /// <returns>This builder for chaining.</returns>
    public TextLayoutBuilder Append(ReadOnlySpan<char> text, in TextStyle style) {
        if (text.IsEmpty)
            return this;
        var start = _text.Count;
        _text.Append(text);
        if (!_runs.IsEmpty) {
            ref var last = ref _runs.Last;
            if (!last.IsInlineObject && last.Style == style) {
                last = last with { TextLength = last.TextLength + text.Length };
                return this;
            }
        }

        _runs.Add(new TextRun(start, text.Length, style));
        return this;
    }

    /// <summary>
    /// Appends an <see cref="InlineObject"/> occupying one <see cref="InlineObjectChar"/> (<c>U+FFFC</c>) code unit.
    /// </summary>
    /// <remarks>
    /// Negative or non-finite dimensions are clamped to <c>0</c>, and non-finite baseline offsets default to <c>0</c>.
    /// </remarks>
    /// <param name="obj">Inline object size and vertical alignment.</param>
    /// <param name="style">Style supplying baseline font metrics, color, decorations, letter spacing, and <see cref="TextStyle.UserTag"/>.</param>
    /// <returns>This builder for chaining.</returns>
    public TextLayoutBuilder AppendInline(in InlineObject obj, in TextStyle style) {
        var start = _text.Count;
        _text.Add(InlineObjectChar);
        var clamped = obj with {
            Width = obj.Width.IsFiniteAndNonNegative() ? obj.Width : 0f,
            Height = obj.Height.IsFiniteAndNonNegative() ? obj.Height : 0f,
            BaselineOffset = float.IsFinite(obj.BaselineOffset) ? obj.BaselineOffset : 0f
        };
        _runs.Add(new TextRun(start, 1, style, clamped, IsInlineObject: true));
        return this;
    }

    /// <summary>
    /// Clears accumulated text and runs while keeping backing buffers for reuse.
    /// </summary>
    public void Clear() {
        _text.Clear();
        _runs.Clear();
    }
}
