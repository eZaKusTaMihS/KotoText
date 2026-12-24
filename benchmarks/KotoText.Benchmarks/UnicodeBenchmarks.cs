using System.Globalization;
using BenchmarkDotNet.Attributes;
using KotoText.Unicode;

namespace KotoText.Benchmarks;

[MemoryDiagnoser]
public class UnicodeBenchmarks {
    private string _english = string.Empty;
    private string _cjkMixed = string.Empty;
    private string _complex = string.Empty;

    [GlobalSetup]
    public void GlobalSetup() {
        _english = BenchCorpus.EnglishParagraph;
        _cjkMixed = BenchCorpus.CjkMixedParagraph;
        _complex = BenchCorpus.ComplexUnicode;
    }

    [Benchmark]
    public int LineBreak_English() => CountLineBreaks(_english);

    [Benchmark]
    public int LineBreak_CjkMixed() => CountLineBreaks(_cjkMixed);

    [Benchmark]
    public int LineBreak_ComplexUnicode() => CountLineBreaks(_complex);

    [Benchmark]
    public int GraphemeForward_English() => WalkGraphemesForward(_english);

    [Benchmark]
    public int BclStringInfo_English() => WalkBclStringInfo(_english);

    [Benchmark]
    public int GraphemeForward_CjkMixed() => WalkGraphemesForward(_cjkMixed);

    [Benchmark]
    public int BclStringInfo_CjkMixed() => WalkBclStringInfo(_cjkMixed);

    [Benchmark]
    public int GraphemeForward_ComplexUnicode() => WalkGraphemesForward(_complex);

    [Benchmark]
    public int BclStringInfo_ComplexUnicode() => WalkBclStringInfo(_complex);

    [Benchmark]
    public int GraphemeBackward_ComplexUnicode() {
        var span = _complex.AsSpan();
        var pos = span.Length;
        var count = 0;
        while (pos > 0) {
            pos = GraphemeUtils.GetPrevClusterStart(span, pos);
            count++;
        }

        return count;
    }

    [Benchmark]
    public int WordBoundary_CjkMixed_RoundTrip() {
        var span = _cjkMixed.AsSpan();
        int pos = 0, count = 0;
        while (pos < span.Length) {
            pos = WordBoundaryUtils.GetNextWordEnd(span, pos);
            count++;
        }

        while (pos > 0) {
            pos = WordBoundaryUtils.GetPrevWordStart(span, pos);
            count++;
        }

        return count;
    }

    private static int CountLineBreaks(ReadOnlySpan<char> text) {
        var acc = 0;
        foreach (var opp in new LineBreakEnumerator(text))
            acc += opp.CharIndex + (int)opp.Kind;
        return acc;
    }

    private static int WalkBclStringInfo(ReadOnlySpan<char> text) {
        int pos = 0, count = 0;
        while (pos < text.Length) {
            pos += StringInfo.GetNextTextElementLength(text[pos..]);
            count++;
        }

        return count;
    }

    private static int WalkGraphemesForward(ReadOnlySpan<char> text) {
        int pos = 0, count = 0;
        while (pos < text.Length) {
            pos += GraphemeUtils.GetNextClusterLength(text, pos);
            count++;
        }

        return count;
    }
}
