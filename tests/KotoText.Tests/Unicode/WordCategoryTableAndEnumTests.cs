using KotoText.Unicode;
using static KotoText.Unicode.WordCategory;

namespace KotoText.Tests.Unicode;

public sealed class WordCategoryTableAndEnumTests {
    [Fact]
    public void WordCategory_ValuesAreContiguousAndFitInNibble() {
        var values = Enum.GetValues<WordCategory>();
        Assert.NotEmpty(values);
        Assert.True(values.Length <= 16, $"Enum count {values.Length} exceeds 4-bit nibble capacity (16).");

        var ordered = values.Select(v => (int)v).OrderBy(v => v).ToArray();
        for (var i = 0; i < ordered.Length; i++)
            Assert.Equal(i, ordered[i]);
    }

    [Fact]
    public void WordCategory_RangeInvariantsHold() {
        Assert.Equal(0, (int)Punctuation);
        AssertContiguousRange(Hiragana, KanaExtend, [Hiragana, Katakana, KanaExtend]);
    }

    [Fact]
    public void WordCategoryTable_Unicode18SamplesMatchExpected() {
        (int Codepoint, WordCategory Expected)[] samples = [
            ('A', Word),
            ('z', Word),
            ('0', Word),
            ('_', Word),
            (' ', Whitespace),
            ('\t', Whitespace),
            ('\n', LineBreak),
            ('\r', LineBreak),
            ('\v', LineBreak),
            ('\f', LineBreak),
            (0x0085, LineBreak),     // NEL
            (0x2028, LineBreak),     // LINE SEPARATOR
            (0x2029, LineBreak),     // PARAGRAPH SEPARATOR
            (0x00A0, Whitespace),    // NBSP (Zs)
            (0x3000, Whitespace),    // IDEOGRAPHIC SPACE (Zs)
            ('!', Punctuation),
            ('-', Punctuation),
            (0x200B, Punctuation),   // ZWSP (Cf)
            (0x4E2D, Ideograph),     // '中'
            (0x3400, Ideograph),     // CJK Ext A
            (0xF900, Ideograph),     // CJK Compatibility Ideograph
            (0x20000, Ideograph),    // CJK Ext B
            (0x323B0, Ideograph),    // CJK Ext J (Unicode 17.0 / 18.0)
            (0x33479, Ideograph),    // CJK Ext J last
            (0x3005, Ideograph),     // '々'
            (0x3006, Ideograph),     // '〆' (Script_Extensions=Hani)
            (0x3007, Ideograph),     // '〇' (Script=Han, Nl)
            (0x3042, Hiragana),      // 'あ'
            (0x3040, Punctuation),   // Unassigned inside Hiragana block
            (0x309B, Punctuation),   // '゛' (Sk, non-word symbol)
            (0x309C, Punctuation),   // '゜' (Sk, non-word symbol)
            (0x30A2, Katakana),      // 'ア'
            (0x31F0, Katakana),      // 'ㇰ' (Katakana Phonetic Extensions)
            (0xFF71, Katakana),      // 'ｱ' (Halfwidth Katakana)
            (0x30A0, Punctuation),   // '゠' (Pd)
            (0x30FB, Punctuation),   // '・' (Po)
            (0xFF65, Punctuation),   // '･' (Halfwidth middle dot)
            (0x30FC, KanaExtend),    // 'ー' (Prolonged sound mark)
            (0xFF70, KanaExtend),    // 'ｰ' (Halfwidth prolonged sound mark)
            (0x3031, KanaExtend),    // Vertical kana repeat mark
            (0xAC00, Hangul),        // '가' (Hangul syllable)
            (0x1100, Hangul),        // Hangul Jamo L
            (0x3131, Hangul),        // 'ㄱ' (Hangul Compatibility Jamo)
            (0xFFA1, Hangul),        // Halfwidth Hangul letter
            (0x3260, Punctuation),   // Circled Hangul (So, not word-forming)
            (0x1F600, Emoji),        // 😀
            (0x2764, Emoji),         // ❤ (Extended_Pictographic, So)
            (0x1F1FA, Emoji),        // Regional Indicator U (flag)
            (0x203C, Punctuation),   // ‼ (Po, not So)
            (0x2139, Word),          // ℹ (Ll letter)
            (0xFFFC, WordCategory.Object), // Inline object placeholder
            (0xFA6E, Punctuation),   // Unassigned gap in CJK Compatibility block
            (0x2F000, Punctuation),  // Unassigned gap in SIP
            (-1, Punctuation),       // Below valid scalar range
            (0x110000, Punctuation), // Above valid scalar range
        ];

        foreach (var (codepoint, expected) in samples)
            Assert.Equal(expected, WordCategoryTable.Lookup(codepoint));

        Assert.True(WordCategoryTable.IsWhitespace(' '));
        Assert.True(WordCategoryTable.IsWhitespace('\t'));
        Assert.True(WordCategoryTable.IsWhitespace(0x3000));
        Assert.False(WordCategoryTable.IsWhitespace('\n'));
        Assert.False(WordCategoryTable.IsWhitespace('a'));
    }

    [Fact]
    public void WordCategoryTable_MandatoryBreaksMatchLineBreakTable() {
        for (var cp = 0; cp <= 0x10FFFF; cp++) {
            var expected = LineBreakTable.IsMandatoryBreak(cp);
            var actual = WordCategoryTable.Lookup(cp) is LineBreak;
            Assert.Equal(expected, actual);
        }
    }

    private static void AssertContiguousRange(WordCategory start, WordCategory end, WordCategory[] expectedMembers) {
        Assert.True(start <= end, $"Expected {start} ({(int)start}) <= {end} ({(int)end}).");

        var actual = Enumerable.Range((int)start, (int)end - (int)start + 1)
            .Select(v => (WordCategory)v)
            .ToArray();

        Assert.Equal(expectedMembers.Length, actual.Length);
        Assert.Equal(expectedMembers.ToHashSet(), actual.ToHashSet());
    }
}
