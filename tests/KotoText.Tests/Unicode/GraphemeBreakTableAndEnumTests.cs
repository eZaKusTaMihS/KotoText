using KotoText.Unicode;
using static KotoText.Unicode.GraphemeBreakClass;

namespace KotoText.Tests.Unicode;

public sealed class GraphemeBreakTableAndEnumTests {
    [Fact]
    public void GraphemeBreakClass_ValuesAreContiguousAndFitInMask() {
        var values = Enum.GetValues<GraphemeBreakClass>();
        Assert.NotEmpty(values);
        Assert.True(values.Length <= GraphemeBreakEntry.ClassMask + 1,
            $"Enum count {values.Length} exceeds 4-bit ClassMask capacity ({GraphemeBreakEntry.ClassMask + 1}).");

        var ordered = values.Select(v => (int)v).OrderBy(v => v).ToArray();
        for (var i = 0; i < ordered.Length; i++) {
            Assert.Equal(i, ordered[i]);
        }
    }

    [Fact]
    public void GraphemeBreakClass_RangeInvariantsHold() {
        Assert.Equal(0, (int)Other);

        AssertContiguousRange(CR, Control, [CR, LF, Control]);
        AssertContiguousRange(Extend, SpacingMark, [Extend, ZWJ, SpacingMark]);
        AssertContiguousRange(L, LVT, [L, V, LV, LVT]);
        AssertContiguousRange(L, T, [L, V, LV, LVT, T]);
    }

    [Fact]
    public void GraphemeBreakTable_Unicode18SamplesMatchExpected() {
        (int Codepoint, GraphemeBreakClass ExpectedClass, IndicConjunctBreak ExpectedInCb, bool ExpectedExtPict)[] samples = [
            (0x0041, Other, IndicConjunctBreak.None, false),            // 'A'
            (0x000D, CR, IndicConjunctBreak.None, false),               // '\r'
            (0x000A, LF, IndicConjunctBreak.None, false),               // '\n'
            (0x0000, Control, IndicConjunctBreak.None, false),          // NUL
            (0x0308, Extend, IndicConjunctBreak.Extend, false),         // COMBINING DIAERESIS
            (0x200C, Extend, IndicConjunctBreak.None, false),           // ZWNJ (Extend, NOT InCB=Extend)
            (0x200D, ZWJ, IndicConjunctBreak.Extend, false),            // ZWJ (InCB=Extend)
            (0x0903, SpacingMark, IndicConjunctBreak.None, false),      // DEVANAGARI SIGN VISARGA
            (0x0600, Prepend, IndicConjunctBreak.None, false),          // ARABIC NUMBER SIGN
            (0x0915, Other, IndicConjunctBreak.Consonant, false),       // DEVANAGARI LETTER KA
            (0x094D, Extend, IndicConjunctBreak.Linker, false),         // DEVANAGARI SIGN VIRAMA
            (0x1CF5, Other, IndicConjunctBreak.Linker, false),          // VEDIC SIGN JIHVAMULIYA (Other + Linker)
            (0x1F1FA, RI, IndicConjunctBreak.None, false),              // REGIONAL INDICATOR U
            (0x1F600, Other, IndicConjunctBreak.None, true),            // 😀
            (0x1100, L, IndicConjunctBreak.None, false),                // Hangul L
            (0x1160, V, IndicConjunctBreak.None, false),                // Hangul V
            (0x11A8, T, IndicConjunctBreak.None, false),                // Hangul T
            (0xAC00, LV, IndicConjunctBreak.None, false),               // Hangul LV
            (0xAC01, LVT, IndicConjunctBreak.None, false),              // Hangul LVT
            (-1, Other, IndicConjunctBreak.None, false),                // Below valid scalar range -> Other
            (0x110000, Other, IndicConjunctBreak.None, false),          // Above valid scalar range -> Other
        ];

        foreach (var (codepoint, expectedClass, expectedInCb, expectedExtPict) in samples) {
            Assert.Equal(expectedClass, GraphemeBreakTable.LookupClass(codepoint));
            Assert.Equal(expectedInCb, GraphemeBreakTable.LookupIndicConjunctBreak(codepoint));
            Assert.Equal(expectedExtPict, GraphemeBreakTable.IsExtendedPictographic(codepoint));
        }
    }

    private static void AssertContiguousRange(GraphemeBreakClass start, GraphemeBreakClass end, GraphemeBreakClass[] expectedMembers) {
        Assert.True(start <= end, $"Expected {start} ({(int)start}) <= {end} ({(int)end}).");

        var actual = Enumerable.Range((int)start, (int)end - (int)start + 1)
            .Select(v => (GraphemeBreakClass)v)
            .ToArray();

        Assert.Equal(expectedMembers.Length, actual.Length);
        Assert.Equal(expectedMembers.ToHashSet(), actual.ToHashSet());
    }
}
