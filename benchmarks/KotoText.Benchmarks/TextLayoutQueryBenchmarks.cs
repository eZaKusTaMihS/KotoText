using BenchmarkDotNet.Attributes;

namespace KotoText.Benchmarks;

[MemoryDiagnoser]
public class TextLayoutQueryBenchmarks {
    private readonly BenchFontProvider _provider = default;
    private readonly TextLayout _layout = new();
    private TextPoint[] _probePoints = [];
    private int[] _probeIndices = [];
    private int _selectionStart;
    private int _selectionEnd;

    [GlobalSetup]
    public void GlobalSetup() {
        var options = new TextLayoutOptions(MaxWidth: 320f, Wrapping: TextWrapping.WrapWithOverflow);
        _layout.Build(BenchCorpus.LongDocument, in BenchCorpus.DefaultStyle, in options, in _provider);

        var lines = _layout.Lines;
        var textLen = _layout.LogicalText.Length;
        _probePoints = new TextPoint[8];
        _probeIndices = new int[8];
        for (var i = 0; i < 8; i++) {
            var lineIdx = i * (lines.Length - 1) / 7;
            ref readonly var line = ref lines[lineIdx];
            var frac = (i % 4 + 0.5f) * 0.22f;
            _probePoints[i] = new TextPoint(line.X + line.Width * frac, line.Top + line.Height * 0.5f);
            _probeIndices[i] = i % 2 == 0
                ? line.TextStart
                : Math.Min(textLen, line.TextStart + line.TrimmedTextLength / 2);
        }

        var startLine = Math.Min(2, lines.Length - 1);
        var endLine = Math.Min(startLine + 10, lines.Length - 1);
        _selectionStart = lines[startLine].TextStart + Math.Min(4, lines[startLine].TrimmedTextLength);
        _selectionEnd = lines[endLine].TextStart + lines[endLine].TrimmedTextLength / 2;
    }

    [Benchmark(OperationsPerInvoke = 8)]
    public int HitTest() {
        var acc = 0;
        var points = _probePoints;
        for (var i = 0; i < points.Length; i++) {
            var p = points[i];
            var hit = _layout.HitTest(p.X, p.Y);
            acc += hit.CharIndex + hit.LineIndex;
        }

        return acc;
    }

    [Benchmark(OperationsPerInvoke = 8)]
    public float GetCaretRect() {
        var acc = 0f;
        var indices = _probeIndices;
        for (var i = 0; i < indices.Length; i++) {
            var affinity = (i & 1) == 0 ? CaretAffinity.Upstream : CaretAffinity.Downstream;
            var rect = _layout.GetCaretRect(indices[i], affinity);
            acc += rect.X + rect.Y;
        }

        return acc;
    }

    [Benchmark]
    public int GetSelectionRects_10Lines() {
        Span<TextRect> buffer = stackalloc TextRect[32];
        var count = _layout.GetSelectionRects(_selectionStart, _selectionEnd, buffer);
        return count > 0 ? count + (int)buffer[count - 1].Width : 0;
    }
}
