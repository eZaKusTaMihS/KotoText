using BenchmarkDotNet.Attributes;

namespace KotoText.Benchmarks;

[MemoryDiagnoser]
public class TextLayoutBenchmarks {
    private static readonly TextLayoutOptions NoWrapOptions = new(
        MaxWidth: float.PositiveInfinity,
        Wrapping: TextWrapping.NoWrap
    );

    private static readonly TextLayoutOptions Wrap320Options = new(
        MaxWidth: 320f,
        Wrapping: TextWrapping.WrapWithOverflow
    );

    private static readonly TextLayoutOptions Wrap90Options = new(
        MaxWidth: 90f,
        Wrapping: TextWrapping.WrapWithOverflow
    );

    private static readonly TextLayoutOptions MaxLines3EllipsisOptions = new(
        MaxWidth: 320f,
        MaxLines: 3,
        Wrapping: TextWrapping.WrapWithOverflow,
        Overflow: TextOverflow.Ellipsis
    );

    private readonly BenchFontProvider _structProvider = default;
    private readonly ClassBenchFontProvider _classProvider = new();
    private readonly IFontMetricsProvider _interfaceProvider = new ClassBenchFontProvider();
    private readonly TextLayout _layout = new();
    private readonly TextLayoutBuilder _builder = new();
    private TextStyle _defaultStyle;
    private string _shortLabel = string.Empty;
    private string _english = string.Empty;
    private string _cjkMixed = string.Empty;
    private string _longDocument = string.Empty;

    [GlobalSetup]
    public void GlobalSetup() {
        _defaultStyle = BenchCorpus.DefaultStyle;
        _shortLabel = BenchCorpus.ShortUiLabel;
        _english = BenchCorpus.EnglishParagraph;
        _cjkMixed = BenchCorpus.CjkMixedParagraph;
        _longDocument = BenchCorpus.LongDocument;

        // Pre-warm reusable containers to their peak working set (including ellipsis text-buffer headroom)
        // so steady-state benchmarks measure 0 B reuse.
        _layout.Build(_longDocument, in _defaultStyle, in MaxLines3EllipsisOptions, in _structProvider);
        _layout.Build(_longDocument, in _defaultStyle, in Wrap90Options, in _structProvider);
        BenchCorpus.PopulateRichText(_builder);
        _layout.Build(_builder, in _defaultStyle, in Wrap320Options, in _structProvider);
    }

    [Benchmark]
    public int Build_ShortLabel_NoWrap() {
        _layout.Build(_shortLabel, in _defaultStyle, in NoWrapOptions, in _structProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_English_NoWrap() {
        _layout.Build(_english, in _defaultStyle, in NoWrapOptions, in _structProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_English_Wrap320() {
        _layout.Build(_english, in _defaultStyle, in Wrap320Options, in _structProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_English_Wrap90_RewindHeavy() {
        _layout.Build(_english, in _defaultStyle, in Wrap90Options, in _structProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_English_Wrap320_ClassProvider() {
        _layout.Build(_english, in _defaultStyle, in Wrap320Options, in _classProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_English_Wrap320_InterfaceProvider() {
        _layout.Build(_english, in _defaultStyle, in Wrap320Options, in _interfaceProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_CjkMixed_Wrap320() {
        _layout.Build(_cjkMixed, in _defaultStyle, in Wrap320Options, in _structProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_Long_FullWrap320() {
        _layout.Build(_longDocument, in _defaultStyle, in Wrap320Options, in _structProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_Long_MaxLines3_Ellipsis() {
        _layout.Build(_longDocument, in _defaultStyle, in MaxLines3EllipsisOptions, in _structProvider);
        return _layout.Lines.Length + _layout.Glyphs.Length;
    }

    [Benchmark]
    public int Build_RichText_Wrap320() {
        BenchCorpus.PopulateRichText(_builder);
        _layout.Build(_builder, in Wrap320Options, in _structProvider);
        return _layout.Runs.Length + _layout.Decorations.Length;
    }

    [Benchmark]
    public int Build_English_Wrap320_Cold() {
        var coldLayout = new TextLayout();
        coldLayout.Build(_english, in _defaultStyle, in Wrap320Options, in _structProvider);
        return coldLayout.Lines.Length + coldLayout.Glyphs.Length;
    }
}
