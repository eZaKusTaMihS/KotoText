using KotoText.Unicode;
using static KotoText.Unicode.LineBreakClass;

namespace KotoText.Tests.Unicode;

public sealed class LineBreakTableAndEnumTests {
    [Fact]
    public void LineBreakClass_ValuesAreContiguousAndFitInMask() {
        var values = Enum.GetValues<LineBreakClass>();
        Assert.NotEmpty(values);
        Assert.True(values.Length <= LineBreakEntry.ClassMask + 1,
            $"Enum count {values.Length} exceeds 6-bit ClassMask capacity ({LineBreakEntry.ClassMask + 1}).");
        Assert.True(values.Length <= 64,
            $"Enum count {values.Length} exceeds 64-bit ulong bitmask capacity.");

        var ordered = values.Select(v => (int)v).OrderBy(v => v).ToArray();
        for (var i = 0; i < ordered.Length; i++) {
            Assert.Equal(i, ordered[i]);
        }
    }

    [Fact]
    public void LineBreakClass_EnumeratorRangeInvariantsHold() {
        Assert.Equal(0, (int)BK);

        AssertContiguousRange(BK, NL, [BK, CR, LF, NL]);
        AssertContiguousRange(BK, ZW, [BK, CR, LF, NL, SP, ZW]);
        AssertContiguousRange(ZWJ, CM, [ZWJ, CM]);
        AssertContiguousRange(HY, HH, [HY, HH]);
        AssertContiguousRange(CL, SY, [CL, CP, EX, SY]);
        AssertContiguousRange(CL, IS, [CL, CP, EX, SY, IS]);
        AssertContiguousRange(SY, PO, [SY, IS, NU, PR, PO]);
        AssertContiguousRange(QU, QU_Pf, [QU, QU_Pi, QU_Pf]);
        AssertContiguousRange(JL, H3, [JL, JV, JT, H2, H3]);
        AssertContiguousRange(ID, EM, [ID, EB, EM]);
    }

    [Fact]
    public void LineBreakTable_Unicode18SamplesMatchExpected() {
        (int Codepoint, LineBreakClass ExpectedClass, bool ExpectedEastAsian, bool ExpectedExtPictCn)[] samples = [
            (0x002D, HY, false, false),       // HYPHEN-MINUS
            (0x00AD, HH, false, false),       // SOFT HYPHEN (Unicode 18.0: BA -> HH)
            (0x05BE, HH, false, false),       // HEBREW PUNCTUATION MAQAF (HH)
            (0x2010, HH, false, false),       // HYPHEN (HH)
            (0x2012, BA, false, false),       // FIGURE DASH (Unicode 18.0: HH -> BA)
            (0x2013, BA, false, false),       // EN DASH (Unicode 18.0: HH -> BA)
            (0x00A0, GL, false, false),       // NBSP
            (0x201C, QU_Pi, false, false),    // LEFT DOUBLE QUOTATION MARK
            (0x201D, QU_Pf, false, false),    // RIGHT DOUBLE QUOTATION MARK
            (0x4E2D, ID, true, false),        // '中'
            (0x3002, CL, true, false),        // '。'
            (0x1F600, ID, true, false),       // 😀
            (0x1F8FF, AL, false, true),       // <reserved-1F8FF>: XX -> AL + ExtPict_Cn
            (0x1FA7D, ID, false, true),       // <reserved-1FA7D>: ID + ExtPict_Cn
            (-1, AL, false, false),           // Below valid scalar range -> AL fallback
            (0x110000, AL, false, false),     // Above valid scalar range -> AL fallback
        ];

        foreach (var (codepoint, expectedClass, expectedEastAsian, expectedExtPictCn) in samples) {
            Assert.Equal(expectedClass, LineBreakTable.LookupClass(codepoint));
            Assert.Equal(expectedEastAsian, LineBreakTable.IsEastAsian(codepoint));
            Assert.Equal(expectedExtPictCn, LineBreakTable.IsExtPictCn(codepoint));
        }
    }

    [Fact]
    public void LineBreakTable_MandatoryBreaksMatchTableAndSearchValues() {
        for (var cp = 0; cp <= 0x10FFFF; cp++) {
            var expected = LineBreakTable.LookupClass(cp) <= NL;
            var actual = LineBreakTable.IsMandatoryBreak(cp);
            Assert.Equal(expected, actual);
            if (cp <= char.MaxValue)
                Assert.Equal(expected, LineBreakTable.MandatoryBreaks.Contains((char)cp));
        }

        Assert.False(LineBreakTable.IsMandatoryBreak(-1));
        Assert.False(LineBreakTable.IsMandatoryBreak(0x1000A));
        Assert.False(LineBreakTable.IsMandatoryBreak(0x110000));
    }

    private static void AssertContiguousRange(LineBreakClass start, LineBreakClass end, LineBreakClass[] expectedMembers) {
        Assert.True(start <= end, $"Expected {start} ({(int)start}) <= {end} ({(int)end}).");

        var actual = Enumerable.Range((int)start, (int)end - (int)start + 1)
            .Select(v => (LineBreakClass)v)
            .ToArray();

        Assert.Equal(expectedMembers.Length, actual.Length);
        Assert.Equal(expectedMembers.ToHashSet(), actual.ToHashSet());
    }
}
