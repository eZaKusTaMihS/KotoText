using System.Globalization;
using BenchmarkDotNet.Attributes;
using KotoText.Unicode;

namespace KotoText.Benchmarks;

/// <summary>
/// Large-document scaling benchmarks (5K / 20K / 50K UTF-16 chars) comparing narrow vs editor-width wrapping,
/// dense CJK vs ASCII prose, syntax-highlighted rich text, early-exit truncation, O(log N) hit-testing,
/// mid-buffer editing, and full single-keystroke edit+rebuild frames up to the ~100 KB design target.
/// </summary>
[MemoryDiagnoser]
public class LargeTextBenchmarks {
    private static readonly TextLayoutOptions Wrap320Options = new(
        MaxWidth: 320f,
        Wrapping: TextWrapping.WrapWithOverflow
    );

    private static readonly TextLayoutOptions Wrap800Options = new(
        MaxWidth: 800f,
        Wrapping: TextWrapping.WrapWithOverflow
    );

    private static readonly TextLayoutOptions MaxLines3EllipsisOptions = new(
        MaxWidth: 320f,
        MaxLines: 3,
        Wrapping: TextWrapping.WrapWithOverflow,
        Overflow: TextOverflow.Ellipsis
    );

    private static readonly TextStyle[] HighlightStyles = [
        BenchCorpus.DefaultStyle,
        BenchCorpus.DefaultStyle with { Color = new TextColor(160, 170, 185, 255) },
        BenchCorpus.DefaultStyle with { Color = new TextColor(255, 196, 120, 255) },
        BenchCorpus.DefaultStyle with { Color = new TextColor(120, 210, 255, 255) },
        BenchCorpus.DefaultStyle with { Color = new TextColor(150, 240, 165, 255) },
        BenchCorpus.DefaultStyle with {
            Color = new TextColor(255, 145, 145, 255),
            Decorations = TextDecorations.Underline
        }
    ];

    private readonly BenchFontProvider _provider = default;
    private readonly TextLayout _layout = new();
    private readonly TextLayout _queryLayout = new();
    private readonly TextLayout _richLayout = new();
    private readonly TextLayoutBuilder _richBuilder = new();
    private readonly TextLayout _frameLayout = new();
    private TextEditorState _editor = null!;
    private TextEditorState _frameEditor = null!;
    private string _text = string.Empty;
    private string _asciiText = string.Empty;
    private HighlightToken[] _highlightTokens = [];
    private TextPoint[] _probePoints = [];
    private int _midIndex;
    private long _timestampMs = 1_000;
    private long _frameTimestampMs = 1_000;

    /// <summary>
    /// Document sizes: 5,000 chars (~10 KB, light-novel monologue / visual-novel wall-of-text scale),
    /// 20,000 chars (~40 KB, long chapter), and 50,000 chars (~100 KB, editor buffer upper target).
    /// </summary>
    [Params(5_000, 20_000, 50_000)]
    public int CharCount { get; set; }

    [GlobalSetup]
    public void GlobalSetup() {
        _text = BenchCorpus.BuildLargeCjkText(CharCount);
        _asciiText = BenchCorpus.BuildLargeAsciiText(CharCount);
        _highlightTokens = BuildHighlightTokens(_asciiText);

        // Pre-warm reusable layouts to peak steady-state 0 B capacity (including ellipsis text-buffer headroom).
        _layout.Build(_text, in BenchCorpus.DefaultStyle, in MaxLines3EllipsisOptions, in _provider);
        _layout.Build(_asciiText, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
        _layout.Build(_text, in BenchCorpus.DefaultStyle, in Wrap320Options, in _provider);
        _queryLayout.Build(_text, in BenchCorpus.DefaultStyle, in Wrap320Options, in _provider);
        PopulateHighlighted(_richBuilder, _asciiText, _highlightTokens);
        _richLayout.Build(_richBuilder, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);

        var lines = _queryLayout.Lines;
        _probePoints = new TextPoint[8];
        for (var i = 0; i < 8; i++) {
            var lineIdx = i * (lines.Length - 1) / 7;
            ref readonly var line = ref lines[lineIdx];
            var frac = (i % 4 + 0.5f) * 0.22f;
            _probePoints[i] = new TextPoint(line.X + line.Width * frac, line.Top + line.Height * 0.5f);
        }

        _midIndex = WordBoundaryUtils.GetNextWordEnd(_text, _text.Length / 2);

        _editor = new TextEditorState();
        _editor.SetText(_text);
        _editor.SetSelection(_midIndex, _midIndex);
        // Warm up past MaxUndoSteps (128) so steady-state middle-of-document editing stays 0 B.
        for (var i = 0; i < 140; i++)
            InsertAndBackspaceAtMiddle_Core();

        _frameEditor = new TextEditorState();
        _frameEditor.SetText(_text);
        _frameEditor.SetSelection(_midIndex, _midIndex);
        for (var i = 0; i < 140; i++) {
            var ts = _frameTimestampMs += 2_000;
            _frameEditor.InsertText("啊", ts);
            if (i == 0)
                _frameLayout.Build(_frameEditor.DisplayText, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
            _frameEditor.Backspace(timestampMs: ts + 20);
        }

        _frameLayout.Build(_frameEditor.DisplayText, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
    }

    [Benchmark]
    public int LineBreak_LargeCjk() {
        var acc = 0;
        foreach (var opp in new LineBreakEnumerator(_text.AsSpan()))
            acc += opp.CharIndex + (int)opp.Kind;
        return acc;
    }

    [Benchmark]
    public int GraphemeForward_LargeCjk() {
        var span = _text.AsSpan();
        int pos = 0, count = 0;
        while (pos < span.Length) {
            pos += GraphemeUtils.GetNextClusterLength(span, pos);
            count++;
        }

        return count;
    }

    [Benchmark]
    public int BclStringInfo_LargeCjk() {
        var span = _text.AsSpan();
        int pos = 0, count = 0;
        while (pos < span.Length) {
            pos += StringInfo.GetNextTextElementLength(span[pos..]);
            count++;
        }

        return count;
    }

    [Benchmark]
    public int Layout_Cjk_Wrap320_Reuse() {
        _layout.Build(_text, in BenchCorpus.DefaultStyle, in Wrap320Options, in _provider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Layout_Cjk_Wrap800_Reuse() {
        _layout.Build(_text, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Layout_Cjk_Wrap800_Cold() {
        var coldLayout = new TextLayout();
        coldLayout.Build(_text, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
        return coldLayout.Lines.Length + coldLayout.Glyphs.Length;
    }

    [Benchmark]
    public int Layout_Ascii_Wrap800_Reuse() {
        _layout.Build(_asciiText, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Layout_RichHighlight_Wrap800() {
        PopulateHighlighted(_richBuilder, _asciiText, _highlightTokens);
        _richLayout.Build(_richBuilder, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
        return _richLayout.Runs.Length + _richLayout.Decorations.Length;
    }

    [Benchmark]
    public int Layout_MaxLines3_Ellipsis() {
        _layout.Build(_text, in BenchCorpus.DefaultStyle, in MaxLines3EllipsisOptions, in _provider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark(OperationsPerInvoke = 8)]
    public int Query_HitTest() {
        var acc = 0;
        var points = _probePoints;
        for (var i = 0; i < points.Length; i++) {
            var p = points[i];
            var hit = _queryLayout.HitTest(p.X, p.Y);
            acc += hit.CharIndex + hit.LineIndex;
        }

        return acc;
    }

    [Benchmark(OperationsPerInvoke = 2)]
    public int Editor_MidDoc_Keystroke() => InsertAndBackspaceAtMiddle_Core();

    [Benchmark(OperationsPerInvoke = 2)]
    public int Frame_Cjk_Wrap800_Keystroke() {
        var ts = _frameTimestampMs += 2_000;
        _frameEditor.InsertText("啊", ts);
        _frameLayout.Build(_frameEditor.DisplayText, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
        var c1 = _frameLayout.GetCaretRect(_frameEditor.Selection.Active, _frameEditor.Selection.Affinity);
        _frameEditor.Backspace(timestampMs: ts + 20);
        _frameLayout.Build(_frameEditor.DisplayText, in BenchCorpus.DefaultStyle, in Wrap800Options, in _provider);
        var c2 = _frameLayout.GetCaretRect(_frameEditor.Selection.Active, _frameEditor.Selection.Affinity);
        return (int)(c1.X + c1.Y + c2.X + c2.Y) + _frameLayout.Lines.Length;
    }

    private int InsertAndBackspaceAtMiddle_Core() {
        var ts = _timestampMs += 2_000;
        _editor.InsertText("啊", ts);
        _editor.Backspace(timestampMs: ts + 20);
        return _editor.Length;
    }

    private static HighlightToken[] BuildHighlightTokens(string text) {
        var span = text.AsSpan();
        var tokens = new List<HighlightToken>(text.Length / 6);
        var pos = 0;
        var wordIdx = 0;
        while (pos < span.Length) {
            var start = pos;
            var ch = span[pos];
            int styleIdx;
            if (char.IsWhiteSpace(ch)) {
                while (pos < span.Length && char.IsWhiteSpace(span[pos]))
                    pos++;
                styleIdx = 0;
            } else if (char.IsDigit(ch)) {
                while (pos < span.Length && (char.IsDigit(span[pos]) || span[pos] is '.' or ','))
                    pos++;
                styleIdx = 2;
            } else if (char.IsLetter(ch)) {
                var isUpper = char.IsUpper(ch);
                while (pos < span.Length && (char.IsLetterOrDigit(span[pos]) || span[pos] == '_'))
                    pos++;
                styleIdx = isUpper ? 3 : ++wordIdx % 15 == 0 ? 5 : 4;
            } else {
                while (pos < span.Length && !char.IsWhiteSpace(span[pos]) && !char.IsLetterOrDigit(span[pos]))
                    pos++;
                styleIdx = 1;
            }

            if (tokens.Count > 0 && tokens[^1].StyleIndex == styleIdx) {
                var prev = tokens[^1];
                tokens[^1] = prev with { Length = prev.Length + (pos - start) };
            } else {
                tokens.Add(new HighlightToken(start, pos - start, styleIdx));
            }
        }

        return [.. tokens];
    }

    private static void PopulateHighlighted(
        TextLayoutBuilder builder,
        ReadOnlySpan<char> text,
        HighlightToken[] tokens
    ) {
        builder.Clear();
        var styles = HighlightStyles;
        for (var i = 0; i < tokens.Length; i++) {
            ref readonly var tok = ref tokens[i];
            builder.Append(text.Slice(tok.Start, tok.Length), in styles[tok.StyleIndex]);
        }
    }

    private readonly record struct HighlightToken(int Start, int Length, int StyleIndex);
}
