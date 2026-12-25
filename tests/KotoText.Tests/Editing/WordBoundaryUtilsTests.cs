namespace KotoText.Tests.Editing;

public sealed class WordBoundaryUtilsTests {
    [Fact]
    public void Ascii_IdentifiersAndPunctuation() {
        // "KARAKURI_4U"(0..11), "  "(11..13), "==="(13..16), "  "(16..18), "forU"(18..22), "!"(22..23)
        const string text = "KARAKURI_4U  ===  forU!";

        // Forward word-end steps: "KARAKURI_4U"(11), "  ==="(16), "  forU"(22), "!"(23)
        Assert.Equal(11, WordBoundaryUtils.GetNextWordEnd(text, 0));
        Assert.Equal(16, WordBoundaryUtils.GetNextWordEnd(text, 11));
        Assert.Equal(22, WordBoundaryUtils.GetNextWordEnd(text, 16));
        Assert.Equal(23, WordBoundaryUtils.GetNextWordEnd(text, 22));
        Assert.Equal(23, WordBoundaryUtils.GetNextWordEnd(text, 23));

        // Backward word-start steps: "!"(22), "forU"(18), "===  "(13), "KARAKURI_4U  "(0)
        Assert.Equal(22, WordBoundaryUtils.GetPrevWordStart(text, 23));
        Assert.Equal(18, WordBoundaryUtils.GetPrevWordStart(text, 22));
        Assert.Equal(13, WordBoundaryUtils.GetPrevWordStart(text, 18));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(text, 13));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(text, 0));

        // Double-click ranges
        Assert.Equal((0, 11), WordBoundaryUtils.GetWordRangeAt(text, 4));
        Assert.Equal((11, 13), WordBoundaryUtils.GetWordRangeAt(text, 11));
        Assert.Equal((13, 16), WordBoundaryUtils.GetWordRangeAt(text, 14));
        Assert.Equal((18, 22), WordBoundaryUtils.GetWordRangeAt(text, 20));
        Assert.Equal((22, 23), WordBoundaryUtils.GetWordRangeAt(text, 22));
        Assert.Equal((22, 23), WordBoundaryUtils.GetWordRangeAt(text, text.Length));

        // Katakana middle dots & consecutive punctuation: "ワタシ"(0..3) "・"(3..4) "愛"(4..5) "・"(5..6) "forU"(6..10) "!!"(10..12)
        const string withMiddleDots = "ワタシ・愛・forU!!";
        Assert.Equal((0, 3), WordBoundaryUtils.GetWordRangeAt(withMiddleDots, 1));
        Assert.Equal((3, 4), WordBoundaryUtils.GetWordRangeAt(withMiddleDots, 3));
        Assert.Equal((4, 5), WordBoundaryUtils.GetWordRangeAt(withMiddleDots, 4));
        Assert.Equal((5, 6), WordBoundaryUtils.GetWordRangeAt(withMiddleDots, 5));
        Assert.Equal((6, 10), WordBoundaryUtils.GetWordRangeAt(withMiddleDots, 7));
        Assert.Equal((10, 12), WordBoundaryUtils.GetWordRangeAt(withMiddleDots, 10));
    }

    [Fact]
    public void MixedScripts_AndCjkExtJ() {
        // "DD1943"(0..6) | "島風々〆〇"+ExtJ(6..13) | "ぜかまし"(13..17) | "シマカゼ"(17..21)
        var extJ = char.ConvertFromUtf32(0x323B0);
        var text = $"DD1943島風々〆〇{extJ}ぜかましシマカゼ";

        Assert.Equal((0, 6), WordBoundaryUtils.GetWordRangeAt(text, 2));
        Assert.Equal((6, 13), WordBoundaryUtils.GetWordRangeAt(text, 6));
        Assert.Equal((6, 13), WordBoundaryUtils.GetWordRangeAt(text, 9));   // '〆' stays in Ideograph
        Assert.Equal((6, 13), WordBoundaryUtils.GetWordRangeAt(text, 10));  // '〇' stays in Ideograph
        Assert.Equal((6, 13), WordBoundaryUtils.GetWordRangeAt(text, 11));  // Ext J high surrogate
        Assert.Equal((6, 13), WordBoundaryUtils.GetWordRangeAt(text, 12));  // Ext J low surrogate snaps to cluster
        Assert.Equal((13, 17), WordBoundaryUtils.GetWordRangeAt(text, 15));
        Assert.Equal((17, 21), WordBoundaryUtils.GetWordRangeAt(text, 19));

        Assert.Equal(6, WordBoundaryUtils.GetNextWordEnd(text, 0));
        Assert.Equal(13, WordBoundaryUtils.GetNextWordEnd(text, 6));
        Assert.Equal(17, WordBoundaryUtils.GetNextWordEnd(text, 13));
        Assert.Equal(21, WordBoundaryUtils.GetNextWordEnd(text, 17));

        Assert.Equal(17, WordBoundaryUtils.GetPrevWordStart(text, 21));
        Assert.Equal(13, WordBoundaryUtils.GetPrevWordStart(text, 17));
        Assert.Equal(6, WordBoundaryUtils.GetPrevWordStart(text, 13));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(text, 6));

        // Kanji + Hiragana: "連装砲"(0..3) | "ちゃん"(3..6)
        const string kanjiKana = "連装砲ちゃん";
        Assert.Equal((0, 3), WordBoundaryUtils.GetWordRangeAt(kanjiKana, 1));
        Assert.Equal((3, 6), WordBoundaryUtils.GetWordRangeAt(kanjiKana, 4));
    }

    [Fact]
    public void KoreanHangul_AndJamoClusters() {
        // Pure spaced Korean: "디제이"(0..3) " "(3..4) "난모와카란"(4..9)
        const string spaced = "디제이 난모와카란";
        Assert.Equal((0, 3), WordBoundaryUtils.GetWordRangeAt(spaced, 1));
        Assert.Equal((4, 9), WordBoundaryUtils.GetWordRangeAt(spaced, 6));
        Assert.Equal(3, WordBoundaryUtils.GetNextWordEnd(spaced, 0));
        Assert.Equal(9, WordBoundaryUtils.GetNextWordEnd(spaced, 3));
        Assert.Equal(4, WordBoundaryUtils.GetPrevWordStart(spaced, 9));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(spaced, 4));

        // Non-ASCII Latin 'Ø' (U+00D8) stays inside Word; attached Korean particles split cleanly
        // "UniChØrd"(0..8) "에서"(8..10) " "(10..11) "4"(11..12) "명"(12..13)
        const string mixed = "UniChØrd에서 4명";
        Assert.Equal((0, 8), WordBoundaryUtils.GetWordRangeAt(mixed, 5)); // on 'Ø'
        Assert.Equal((8, 10), WordBoundaryUtils.GetWordRangeAt(mixed, 8));
        Assert.Equal((11, 12), WordBoundaryUtils.GetWordRangeAt(mixed, 11));
        Assert.Equal((12, 13), WordBoundaryUtils.GetWordRangeAt(mixed, 12));
        Assert.Equal(8, WordBoundaryUtils.GetNextWordEnd(mixed, 0));
        Assert.Equal(10, WordBoundaryUtils.GetNextWordEnd(mixed, 8));
        Assert.Equal(12, WordBoundaryUtils.GetNextWordEnd(mixed, 10));
        Assert.Equal(13, WordBoundaryUtils.GetNextWordEnd(mixed, 12));
        Assert.Equal(12, WordBoundaryUtils.GetPrevWordStart(mixed, 13));
        Assert.Equal(11, WordBoundaryUtils.GetPrevWordStart(mixed, 12));
        Assert.Equal(8, WordBoundaryUtils.GetPrevWordStart(mixed, 11));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(mixed, 8));

        // Decomposed Hangul Jamo cluster (\u1112\u1161\u11AB = "한") stays intact and joins adjacent Hangul
        const string jamo = "UniChØrd\u1112\u1161\u11AB글!";
        Assert.Equal((0, 8), WordBoundaryUtils.GetWordRangeAt(jamo, 0));
        Assert.Equal((8, 12), WordBoundaryUtils.GetWordRangeAt(jamo, 9)); // mid-Jamo cluster
        Assert.Equal((12, 13), WordBoundaryUtils.GetWordRangeAt(jamo, 12));
    }

    [Fact]
    public void JapaneseKana_ProlongedSoundMark() {
        // Hiragana + consecutive prolonged sound marks stay a single word
        const string hira = "おっそーーい";
        for (var i = 0; i <= hira.Length; i++)
            Assert.Equal((0, hira.Length), WordBoundaryUtils.GetWordRangeAt(hira, i));
        Assert.Equal(hira.Length, WordBoundaryUtils.GetNextWordEnd(hira, 0));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(hira, hira.Length));

        // Fullwidth Katakana + 'ー' and halfwidth Katakana + 'ｰ' + 'ﾞ'
        const string kata = "ユニコード ﾕﾆｺｰﾄﾞ";
        Assert.Equal((0, 5), WordBoundaryUtils.GetWordRangeAt(kata, 3));
        Assert.Equal((6, 12), WordBoundaryUtils.GetWordRangeAt(kata, 9));

        // Boundary between prolonged Hiragana and Katakana: "にっこにっこにー"(0..8) | "ニコニー"(8..12)
        const string prolongedBoundary = "にっこにっこにーニコニー";
        Assert.Equal((0, 8), WordBoundaryUtils.GetWordRangeAt(prolongedBoundary, 0));
        Assert.Equal((0, 8), WordBoundaryUtils.GetWordRangeAt(prolongedBoundary, 7)); // on trailing Hiragana 'ー'
        Assert.Equal((8, 12), WordBoundaryUtils.GetWordRangeAt(prolongedBoundary, 8)); // on 'ニ'
        Assert.Equal((8, 12), WordBoundaryUtils.GetWordRangeAt(prolongedBoundary, 11)); // on trailing Katakana 'ー'
        Assert.Equal(8, WordBoundaryUtils.GetNextWordEnd(prolongedBoundary, 0));
        Assert.Equal(12, WordBoundaryUtils.GetNextWordEnd(prolongedBoundary, 8));
        Assert.Equal(8, WordBoundaryUtils.GetPrevWordStart(prolongedBoundary, 12));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(prolongedBoundary, 8));

        // Standalone KanaExtend not preceded by Hiragana/Katakana: "nico"(0..4) | "ーー"(4..6) | "にこ"(6..8)
        const string standalone = "nicoーーにこ";
        Assert.Equal((0, 4), WordBoundaryUtils.GetWordRangeAt(standalone, 0));
        Assert.Equal((4, 6), WordBoundaryUtils.GetWordRangeAt(standalone, 4));
        Assert.Equal((4, 6), WordBoundaryUtils.GetWordRangeAt(standalone, 5));
        Assert.Equal((6, 8), WordBoundaryUtils.GetWordRangeAt(standalone, 6));
        Assert.Equal(4, WordBoundaryUtils.GetNextWordEnd(standalone, 0));
        Assert.Equal(6, WordBoundaryUtils.GetNextWordEnd(standalone, 4));
        Assert.Equal(8, WordBoundaryUtils.GetNextWordEnd(standalone, 6));
        Assert.Equal(6, WordBoundaryUtils.GetPrevWordStart(standalone, 8));
        Assert.Equal(4, WordBoundaryUtils.GetPrevWordStart(standalone, 6));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(standalone, 4));

        // Middle dot '・' stays Punctuation: "空栗"(0..2) "ヒトハ"(2..5) "・"(5..6) "フタバ"(6..9)
        const string middleDot = "空栗ヒトハ・フタバ";
        Assert.Equal((0, 2), WordBoundaryUtils.GetWordRangeAt(middleDot, 0));
        Assert.Equal((2, 5), WordBoundaryUtils.GetWordRangeAt(middleDot, 3));
        Assert.Equal((5, 6), WordBoundaryUtils.GetWordRangeAt(middleDot, 5)); // '・'
        Assert.Equal((6, 9), WordBoundaryUtils.GetWordRangeAt(middleDot, 7));

        // Standalone voiced mark '゛' (Sk) stays Punctuation
        const string voicedMark = "ぜ゛か";
        Assert.Equal((0, 1), WordBoundaryUtils.GetWordRangeAt(voicedMark, 0));
        Assert.Equal((1, 2), WordBoundaryUtils.GetWordRangeAt(voicedMark, 1)); // '゛'
        Assert.Equal((2, 3), WordBoundaryUtils.GetWordRangeAt(voicedMark, 2));
    }

    [Fact]
    public void EmojiCombiningMarksAndInlineObject() {
        // Combining acute accent stays inside the word; unaligned offset snaps cleanly
        const string accented = "cafe\u0301!";
        Assert.Equal((0, 5), WordBoundaryUtils.GetWordRangeAt(accented, 4)); // inside 'e\u0301'
        Assert.Equal((5, 6), WordBoundaryUtils.GetWordRangeAt(accented, 5));

        // Greek 'μ' (U+03BC) is Word; apostrophe splits; ZWJ emoji + flag stay intact and separate from '!'
        const string emojiText = "μ's 👩‍🎤🇯🇵!";
        Assert.Equal((0, 1), WordBoundaryUtils.GetWordRangeAt(emojiText, 0)); // 'μ'
        Assert.Equal((1, 2), WordBoundaryUtils.GetWordRangeAt(emojiText, 1)); // '\''
        Assert.Equal((2, 3), WordBoundaryUtils.GetWordRangeAt(emojiText, 2)); // 's'
        const int emojiStart = 4;
        var bangIndex = emojiText.IndexOf('!');
        Assert.Equal((emojiStart, bangIndex), WordBoundaryUtils.GetWordRangeAt(emojiText, emojiStart + 2)); // mid-ZWJ
        Assert.Equal((bangIndex, emojiText.Length), WordBoundaryUtils.GetWordRangeAt(emojiText, bangIndex));
        Assert.Equal(bangIndex, WordBoundaryUtils.GetNextWordEnd(emojiText, 3));
        Assert.Equal(emojiStart, WordBoundaryUtils.GetPrevWordStart(emojiText, bangIndex));

        // Inline object U+FFFC does not merge with adjacent kana, punctuation, or kanji
        const string withObject = "ぜかまし\uFFFC,島風";
        Assert.Equal((0, 4), WordBoundaryUtils.GetWordRangeAt(withObject, 0));
        Assert.Equal((4, 5), WordBoundaryUtils.GetWordRangeAt(withObject, 4));
        Assert.Equal((5, 6), WordBoundaryUtils.GetWordRangeAt(withObject, 5));
        Assert.Equal((6, 8), WordBoundaryUtils.GetWordRangeAt(withObject, 6));
    }

    [Fact]
    public void LineBreaks_AndEmptyLines() {
        // "4U"(0..2), "\r\n"(2..4), "\r\n"(4..6), "  "(6..8), "KARAKURI"(8..16)
        const string text = "4U\r\n\r\n  KARAKURI";

        // Forward: "4U"(2), "\r\n"(4), "\r\n"(6), "  KARAKURI"(16)
        Assert.Equal(2, WordBoundaryUtils.GetNextWordEnd(text, 0));
        Assert.Equal(4, WordBoundaryUtils.GetNextWordEnd(text, 2));
        Assert.Equal(4, WordBoundaryUtils.GetNextWordEnd(text, 3)); // mid-\r\n aligns to start of \r\n
        Assert.Equal(6, WordBoundaryUtils.GetNextWordEnd(text, 4));
        Assert.Equal(16, WordBoundaryUtils.GetNextWordEnd(text, 6));

        // Backward: "KARAKURI"(8), "  "(6, stops at line start without eating \r\n), "\r\n"(4), "\r\n"(2), "4U"(0)
        Assert.Equal(8, WordBoundaryUtils.GetPrevWordStart(text, 16));
        Assert.Equal(6, WordBoundaryUtils.GetPrevWordStart(text, 8));
        Assert.Equal(4, WordBoundaryUtils.GetPrevWordStart(text, 6));
        Assert.Equal(2, WordBoundaryUtils.GetPrevWordStart(text, 4));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(text, 2));

        // Double-click before first \r\n selects "4U"; on empty line yields empty range
        Assert.Equal((0, 2), WordBoundaryUtils.GetWordRangeAt(text, 2));
        Assert.Equal((4, 4), WordBoundaryUtils.GetWordRangeAt(text, 4));

        // All 7 UAX #14 mandatory line-break characters act as word-navigation barriers
        ReadOnlySpan<char> mandatoryBreaks = ['\n', '\v', '\f', '\r', '\u0085', '\u2028', '\u2029'];
        foreach (var brk in mandatoryBreaks) {
            var single = $"ab{brk}cd";
            Assert.Equal(2, WordBoundaryUtils.GetNextWordEnd(single, 0));
            Assert.Equal(3, WordBoundaryUtils.GetNextWordEnd(single, 2));
            Assert.Equal(5, WordBoundaryUtils.GetNextWordEnd(single, 3));
            Assert.Equal(3, WordBoundaryUtils.GetPrevWordStart(single, 5));
            Assert.Equal(2, WordBoundaryUtils.GetPrevWordStart(single, 3));
            Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(single, 2));
            Assert.Equal((0, 2), WordBoundaryUtils.GetWordRangeAt(single, 2));

            var emptyLine = $"ab{brk}{brk}cd";
            Assert.Equal((3, 3), WordBoundaryUtils.GetWordRangeAt(emptyLine, 3));
        }
    }

    [Fact]
    public void UnicodeCategories_EdgeCases() {
        // NBSP (U+00A0) and Ideographic Space (U+3000) behave as horizontal whitespace
        const string unicodeSpaces = "ab\u00A0\u3000cd";
        Assert.Equal((2, 4), WordBoundaryUtils.GetWordRangeAt(unicodeSpaces, 2));
        Assert.Equal(2, WordBoundaryUtils.GetNextWordEnd(unicodeSpaces, 0));
        Assert.Equal(6, WordBoundaryUtils.GetNextWordEnd(unicodeSpaces, 2));
        Assert.Equal(4, WordBoundaryUtils.GetPrevWordStart(unicodeSpaces, 6));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(unicodeSpaces, 4));

        // ZWSP (U+200B) is punctuation: separates words and groups with punctuation
        const string withZwsp = "a\u200Bb";
        Assert.Equal((0, 1), WordBoundaryUtils.GetWordRangeAt(withZwsp, 0));
        Assert.Equal((1, 2), WordBoundaryUtils.GetWordRangeAt(withZwsp, 1));
        Assert.Equal((2, 3), WordBoundaryUtils.GetWordRangeAt(withZwsp, 2));
        Assert.Equal((0, 3), WordBoundaryUtils.GetWordRangeAt("!\u200B!", 1));

        // Circled Hangul (U+3260, So) and double exclamation (U+203C, Po) are punctuation, not Hangul or Emoji
        const string circledHangul = "가\u3260!";
        Assert.Equal((0, 1), WordBoundaryUtils.GetWordRangeAt(circledHangul, 0));
        Assert.Equal((1, 3), WordBoundaryUtils.GetWordRangeAt(circledHangul, 1));

        const string doubleBang = "😀\u203C!";
        Assert.Equal((0, 2), WordBoundaryUtils.GetWordRangeAt(doubleBang, 0));
        Assert.Equal((2, 4), WordBoundaryUtils.GetWordRangeAt(doubleBang, 2));

        // Information source letter (U+2139, Ll) merges with Latin word characters
        const string infoWord = "a\u2139b!";
        Assert.Equal((0, 3), WordBoundaryUtils.GetWordRangeAt(infoWord, 1));
        Assert.Equal((3, 4), WordBoundaryUtils.GetWordRangeAt(infoWord, 3));
    }

    [Fact]
    public void EmptyAndMalformedSurrogates() {
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(ReadOnlySpan<char>.Empty, 5));
        Assert.Equal(0, WordBoundaryUtils.GetNextWordEnd(ReadOnlySpan<char>.Empty, -5));
        Assert.Equal((0, 0), WordBoundaryUtils.GetWordRangeAt(ReadOnlySpan<char>.Empty, 0));

        const string malformed = "\uD800abc\uDC00";
        var pos = 0;
        var steps = 0;
        while (pos < malformed.Length) {
            var next = WordBoundaryUtils.GetNextWordEnd(malformed, pos);
            Assert.True(next > pos);
            pos = next;
            steps++;
            Assert.True(steps <= malformed.Length);
        }

        steps = 0;
        while (pos > 0) {
            var prev = WordBoundaryUtils.GetPrevWordStart(malformed, pos);
            Assert.True(prev < pos);
            pos = prev;
            steps++;
            Assert.True(steps <= malformed.Length);
        }

        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart("4U", -10));
        Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart("4U", 100));
        Assert.Equal(2, WordBoundaryUtils.GetNextWordEnd("4U", -10));
        Assert.Equal(2, WordBoundaryUtils.GetNextWordEnd("4U", 100));
    }

    [Fact]
    public void SteadyState_ZeroAllocations() {
        string[] samples = [
            "KARAKURI_4U  ===  空栗ヒトハ・フタバ\r\nワタシ・愛・forU!!",
            "UniChØrd에서 4명 ユニコード ﾕﾆｺｰﾄﾞ",
            "μ's 矢澤にこ にっこにっこにーニコニー 👩‍🎤🇯🇵!",
            "DD1943島風々〆〇\uD888\uDFB0ぜかまし\uFFFC,連装砲ちゃん おっそーーい"
        ];

        // Warm up JIT
        _ = RunPass(samples);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var checksum = RunPass(samples);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(checksum > 0);
        Assert.Equal(0L, allocated);
        return;

        static int RunPass(string[] inputs) {
            var acc = 0;
            foreach (var s in inputs) {
                var text = s.AsSpan();
                for (var i = 0; i <= text.Length; i++) {
                    acc += WordBoundaryUtils.GetPrevWordStart(text, i);
                    acc += WordBoundaryUtils.GetNextWordEnd(text, i);
                    var (start, end) = WordBoundaryUtils.GetWordRangeAt(text, i);
                    acc += start + end;
                }
            }

            return acc;
        }
    }

    [Fact]
    public void LongRuns_LinearAndMultiWindowKana() {
        // Long RI/Indic runs must stay linear with 0 B, and long KanaExtend runs must respect script anchoring.
        const string prefix = "prefix ";
        var flags = prefix + string.Concat(Enumerable.Repeat("🇯🇵", 8000));
        var indic = prefix + string.Concat(Enumerable.Repeat("\u0915\u093C", 8000));

        // Warm up JIT and steady-state editor/undo buffers
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 4, MaxUndoCharBudget: 65_536));
        editor.SetText(flags);
        Assert.True(editor.Backspace(byWord: true));
        Assert.True(editor.Undo());
        _ = WordBoundaryUtils.GetPrevWordStart(flags, flags.Length);
        _ = WordBoundaryUtils.GetPrevWordStart(indic, indic.Length);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var beforeAlloc = GC.GetAllocatedBytesForCurrentThread();

        var prevFlags = WordBoundaryUtils.GetPrevWordStart(flags, flags.Length);
        var rangeFlags = WordBoundaryUtils.GetWordRangeAt(flags, flags.Length);
        var prevIndic = WordBoundaryUtils.GetPrevWordStart(indic, indic.Length);
        var rangeIndic = WordBoundaryUtils.GetWordRangeAt(indic, indic.Length);

        var selected = editor.SelectWordAt(editor.Length);
        var selAfterWord = editor.Selection;
        editor.MoveDocumentEnd();
        var moved = editor.MoveLeft(byWord: true);
        var selAfterMove = editor.Selection;
        editor.MoveDocumentEnd();
        var deleted = editor.Backspace(byWord: true);

        var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
        sw.Stop();

        Assert.Equal(prefix.Length, prevFlags);
        Assert.Equal((prefix.Length, flags.Length), rangeFlags);
        Assert.Equal(prefix.Length, prevIndic);
        Assert.Equal((prefix.Length, indic.Length), rangeIndic);
        Assert.True(selected);
        Assert.Equal(new TextSelection(prefix.Length, flags.Length), selAfterWord);
        Assert.True(moved);
        Assert.Equal(TextSelection.Collapsed(prefix.Length), selAfterMove);
        Assert.True(deleted);
        Assert.Equal(prefix, editor.DisplayText.ToString());
        Assert.Equal(0L, allocated);
        Assert.True(sw.ElapsedMilliseconds < 4000, $"Expected sub-linear-frame execution, took {sw.ElapsedMilliseconds} ms.");

        // Multi-window KanaExtend runs must only absorb extenders anchored to a preceding matching kana script
        var unanchored = "n" + new string('ー', 80) + "あ";
        Assert.Equal(81, WordBoundaryUtils.GetPrevWordStart(unanchored, unanchored.Length));
        Assert.Equal((81, 82), WordBoundaryUtils.GetWordRangeAt(unanchored, 81));
        Assert.Equal((1, 81), WordBoundaryUtils.GetWordRangeAt(unanchored, 40));

        var mixedKana = "ア" + new string('ー', 80) + "あ" + new string('ー', 80);
        Assert.Equal(81, WordBoundaryUtils.GetPrevWordStart(mixedKana, mixedKana.Length));
        Assert.Equal((81, mixedKana.Length), WordBoundaryUtils.GetWordRangeAt(mixedKana, mixedKana.Length));
        Assert.Equal((0, 81), WordBoundaryUtils.GetWordRangeAt(mixedKana, 50));

        // Combining voiced marks (\u3099/\u309A) and lone surrogates straddling 4^k window offsets (pos - 4, pos - 16, pos - 64)
        var boundaryStraddle = "\uD800あ\u3099" + string.Concat(Enumerable.Repeat("ー\u309A", 35)) + "\uDC00";
        var kanaEnd = boundaryStraddle.Length - 1;
        Assert.Equal(kanaEnd, WordBoundaryUtils.GetPrevWordStart(boundaryStraddle, boundaryStraddle.Length));
        Assert.Equal(1, WordBoundaryUtils.GetPrevWordStart(boundaryStraddle, kanaEnd));
        Assert.Equal((1, kanaEnd), WordBoundaryUtils.GetWordRangeAt(boundaryStraddle, kanaEnd - 4));
    }
}
