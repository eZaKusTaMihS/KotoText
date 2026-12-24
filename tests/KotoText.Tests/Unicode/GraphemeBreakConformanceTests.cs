using System.Globalization;
using System.Text;
using KotoText.Unicode;

namespace KotoText.Tests.Unicode;

public sealed class GraphemeBreakConformanceTests {
    private const char NoBreakSign = '\u00D7'; // ×
    private const char BreakSign = '\u00F7'; // ÷
    private const int TotalCaseNum = 853; // Keep in sync with Data/GraphemeBreakTest.txt

    [Fact]
    public void Uax29_OfficialGraphemeBreakTest() {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "GraphemeBreakTest.txt");
        Assert.True(File.Exists(path), $"Missing Unicode test data: {path}");

        var sb = new StringBuilder(32);
        var expected = new List<int>(16);
        var actual = new List<int>(16);
        int totalCases = 0, failedCases = 0, lineNumber = 0;
        var failures = new List<string>();

        foreach (var line in File.ReadLines(path, Encoding.UTF8)) {
            lineNumber++;
            if (!TryParseLine(line, sb, expected))
                continue;

            totalCases++;
            var text = sb.ToString();
            var span = text.AsSpan();

            // Forward pass via GetNextClusterLength
            actual.Clear();
            actual.Add(0);
            var pos = 0;
            while (pos < span.Length) {
                var len = GraphemeUtils.GetNextClusterLength(span, pos);
                Assert.True(len > 0, $"Non-positive cluster length at line {lineNumber}, offset {pos}.");
                pos += len;
                actual.Add(pos);
            }

            if (!expected.SequenceEqual(actual)) {
                failedCases++;
                if (failures.Count < 15) {
                    failures.Add(
                        $"Line {lineNumber} (forward): expected=[{string.Join(',', expected)}] " +
                        $"actual=[{string.Join(',', actual)}]\n    {line.Trim()}");
                }
                continue;
            }

            // Backward pass via GetPrevClusterStart
            var backPos = span.Length;
            for (var i = expected.Count - 2; i >= 0; i--) {
                var prev = GraphemeUtils.GetPrevClusterStart(span, backPos);
                if (prev != expected[i]) {
                    failedCases++;
                    if (failures.Count < 15) {
                        failures.Add(
                            $"Line {lineNumber} (backward @ {backPos}): expected={expected[i]} actual={prev}\n    {line.Trim()}");
                    }
                    break;
                }
                backPos = prev;
            }

            // IsGuaranteedBoundary must never claim a break inside a cluster
            for (var c = 0; c + 1 < expected.Count; c++) {
                for (var idx = expected[c] + 1; idx < expected[c + 1]; idx++) {
                    if (GraphemeUtils.IsGuaranteedBoundary(span, idx)) {
                        failedCases++;
                        if (failures.Count < 15) {
                            failures.Add(
                                $"Line {lineNumber} (IsGuaranteedBoundary false positive @ {idx})\n    {line.Trim()}");
                        }
                        break;
                    }
                }
            }
        }

        Assert.Equal(TotalCaseNum, totalCases);
        Assert.True(failedCases == 0,
            $"UAX #29 conformance failed: {failedCases} / {totalCases} cases failed:\n{string.Join('\n', failures)}");
    }

    [Fact]
    public void GraphemeUtils_BoundaryClamping_ReturnsExpectedIndices() {
        var empty = ReadOnlySpan<char>.Empty;
        Assert.Equal(0, GraphemeUtils.GetNextClusterLength(empty, 0));
        Assert.Equal(0, GraphemeUtils.GetNextClusterLength(empty, -1));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart(empty, 0));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart(empty, 5));

        var ascii = "abc".AsSpan();
        Assert.Equal(0, GraphemeUtils.GetNextClusterLength(ascii, -1));
        Assert.Equal(0, GraphemeUtils.GetNextClusterLength(ascii, 3));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart(ascii, 0));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart(ascii, -3));
        Assert.Equal(2, GraphemeUtils.GetPrevClusterStart(ascii, 3));
        Assert.Equal(2, GraphemeUtils.GetPrevClusterStart(ascii, 99));

        var crlf = "a\r\nb\r\n".AsSpan();
        Assert.Equal(2, GraphemeUtils.GetNextClusterLength(crlf, 1));
        Assert.Equal(4, GraphemeUtils.GetPrevClusterStart(crlf, 6));
        Assert.Equal(3, GraphemeUtils.GetPrevClusterStart(crlf, 4));
        Assert.Equal(1, GraphemeUtils.GetPrevClusterStart(crlf, 3));

        // Mid-surrogate-pair queries on standalone and ZWJ emoji clusters must match full-cluster starts
        const string zwjEmoji = "a\U0001F600\u200D\U0001F600b"; // 'a'(0), "😀‍😀"(1..6), 'b'(6)
        for (var i = 2; i <= 6; i++)
            Assert.Equal(1, GraphemeUtils.GetPrevClusterStart(zwjEmoji.AsSpan(), i));
        Assert.Equal(6, GraphemeUtils.GetPrevClusterStart(zwjEmoji.AsSpan(), 7));

        // BMP CJK, Hangul, and supplementary CJK Ext J step cleanly backward and forward
        var nonAscii = $"中文가나{char.ConvertFromUtf32(0x323B0)}字".AsSpan();
        Assert.Equal(6, GraphemeUtils.GetPrevClusterStart(nonAscii, 7));
        Assert.Equal(4, GraphemeUtils.GetPrevClusterStart(nonAscii, 6));
        Assert.Equal(4, GraphemeUtils.GetPrevClusterStart(nonAscii, 5)); // mid-surrogate of CJK Ext J
        Assert.Equal(3, GraphemeUtils.GetPrevClusterStart(nonAscii, 4));
        Assert.Equal(2, GraphemeUtils.GetPrevClusterStart(nonAscii, 3));
        Assert.Equal(1, GraphemeUtils.GetPrevClusterStart(nonAscii, 2));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart(nonAscii, 1));
    }

    [Fact]
    public void GraphemeUtils_Gb9cAndGb11GuaranteedBoundary_DistinguishesTrueAndFalseMatches() {
        // GB9c: InCB=Extend* without preceding InCB=Linker guarantees a break before Consonant
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("\u0915\u093C\u0915".AsSpan(), 2));
        Assert.Equal(2, GraphemeUtils.GetPrevClusterStart("\u0915\u093C\u0915".AsSpan(), 3));
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("\u0308\u0915".AsSpan(), 1));
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("\u0915\u200D\u0915".AsSpan(), 2));

        // GB9c: Preceding InCB=Linker joins across InCB=Extend* (including ZWJ)
        Assert.False(GraphemeUtils.IsGuaranteedBoundary("\u0915\u094D\u093C\u0915".AsSpan(), 3));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart("\u0915\u094D\u093C\u0915".AsSpan(), 4));
        Assert.False(GraphemeUtils.IsGuaranteedBoundary("\u094D\u0308\u0915".AsSpan(), 2));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart("\u094D\u0308\u0915".AsSpan(), 3));
        Assert.False(GraphemeUtils.IsGuaranteedBoundary("\u0915\u094D\u200D\u0915".AsSpan(), 3));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart("\u0915\u094D\u200D\u0915".AsSpan(), 4));

        // GB11: Consecutive ZWJ, leading ZWJ, non-ExtPict, or lone surrogate before ZWJ guarantees a break before ExtPict
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("\U0001F600\u200D\u200D\U0001F600".AsSpan(), 4));
        Assert.Equal(4, GraphemeUtils.GetPrevClusterStart("\U0001F600\u200D\u200D\U0001F600".AsSpan(), 6));
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("\U0001F600\u200D\u0301\u200D\U0001F600".AsSpan(), 5));
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("\u200D\U0001F600".AsSpan(), 1));
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("a\u200D\U0001F600".AsSpan(), 2));
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("\U0001F600\uD83D\u200D\U0001F600".AsSpan(), 4));
        Assert.True(GraphemeUtils.IsGuaranteedBoundary("\U0001F600\uDE00\u200D\U0001F600".AsSpan(), 4));

        // GB11: Extended_Pictographic Extend* ZWJ joins with following Extended_Pictographic (including supplementary Extend)
        Assert.False(GraphemeUtils.IsGuaranteedBoundary("\U0001F600\u0301\u200D\U0001F600".AsSpan(), 4));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart("\U0001F600\u0301\u200D\U0001F600".AsSpan(), 6));
        Assert.False(GraphemeUtils.IsGuaranteedBoundary("\U0001F600\U0001F3FB\u200D\U0001F600".AsSpan(), 5));
        Assert.Equal(0, GraphemeUtils.GetPrevClusterStart("\U0001F600\U0001F3FB\u200D\U0001F600".AsSpan(), 7));
    }

    [Theory]
    [InlineData("lone-high", new ushort[] { 0xD800 })]
    [InlineData("lone-low", new ushort[] { 0xDC00 })]
    [InlineData("reversed-pair", new ushort[] { 0xDC00, 0xD800 })]
    [InlineData("high-between-ascii", new ushort[] { 'a', 0xD800, 'b' })]
    [InlineData("high-plus-combining", new ushort[] { 0xD800, 0x0308 })]
    public void GraphemeUtils_MalformedUtf16_MakesMonotonicProgress(string _, ushort[] codeUnits) {
        var chars = Array.ConvertAll(codeUnits, static u => (char)u);
        var span = chars.AsSpan();
        var boundaries = new List<int> { 0 };
        var pos = 0;
        while (pos < span.Length) {
            var len = GraphemeUtils.GetNextClusterLength(span, pos);
            Assert.True(len >= 1 && pos + len <= span.Length);
            pos += len;
            boundaries.Add(pos);
        }

        Assert.Equal(span.Length, pos);

        var back = span.Length;
        for (var i = boundaries.Count - 2; i >= 0; i--) {
            var prev = GraphemeUtils.GetPrevClusterStart(span, back);
            Assert.Equal(boundaries[i], prev);
            back = prev;
        }
    }

    [Fact]
    public void GraphemeUtils_ConcurrentCalls_AreThreadSafe() {
        // Multi-codepoint clusters that exercise all stateful rules (GB11 ZWJ emoji, GB9c Indic, GB12/13 flags).
        const string family = "\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466"; // 👨‍👩‍👧‍👦 (11 chars)
        const string indic = "\u0915\u094D\u0924\u094D\u092F"; // क्त्य (5 chars)
        const string flags = "\U0001F1FA\U0001F1F8\U0001F1EF\U0001F1F5"; // 🇺🇸🇯🇵 (4 + 4 chars)
        string[] samples = [family, indic, flags];
        int[] expectedFirstLengths = [family.Length, indic.Length, 4];

        var failures = 0;
        Parallel.For(0, 8, threadId => {
            var idx = threadId % samples.Length;
            var text = samples[idx];
            var expectedLen = expectedFirstLengths[idx];
            for (var i = 0; i < 10_000; i++) {
                if (GraphemeUtils.GetNextClusterLength(text.AsSpan(), 0) != expectedLen) {
                    Interlocked.Increment(ref failures);
                    break;
                }
            }
        });

        Assert.Equal(0, failures);
    }

    [Fact]
    public void UnicodeUtilities_SteadyState_ZeroAllocations() {
        const string sample = "Hello \U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 \u0915\u094D\u0924 中文字素簇\r\nNext line -100%";
        var span = sample.AsSpan();

        // Warm-up
        _ = RunPass(span);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var checksum = RunPass(span);
        var after = GC.GetAllocatedBytesForCurrentThread();

        Assert.True(checksum > 0);
        Assert.Equal(0L, after - before);

        static int RunPass(ReadOnlySpan<char> text) {
            var acc = 0;
            var pos = 0;
            while (pos < text.Length) {
                var len = GraphemeUtils.GetNextClusterLength(text, pos);
                acc += len;
                pos += len;
            }

            while (pos > 0) {
                pos = GraphemeUtils.GetPrevClusterStart(text, pos);
                acc += pos;
            }

            foreach (var brk in new LineBreakEnumerator(text))
                acc += brk.CharIndex;

            return acc;
        }
    }

    private static void AppendCodepoint(StringBuilder builder, int codepoint) {
        if (codepoint <= 0xFFFF) {
            builder.Append((char)codepoint);
        } else {
            codepoint -= 0x10000;
            builder.Append((char)(0xD800 + (codepoint >> 10)));
            builder.Append((char)(0xDC00 + (codepoint & 0x03FF)));
        }
    }

    private static bool TryParseLine(string line, StringBuilder builder, List<int> expectedBreaks) {
        var span = line.AsSpan().Trim();
        if (span.IsEmpty || span[0] is '#')
            return false;

        var hashIdx = span.IndexOf('#');
        var data = hashIdx >= 0 ? span[..hashIdx].Trim() : span;
        if (data.IsEmpty)
            return false;

        builder.Clear();
        expectedBreaks.Clear();
        var pos = 0;
        while (pos < data.Length) {
            while (pos < data.Length && char.IsWhiteSpace(data[pos]))
                pos++;
            if (pos >= data.Length)
                break;

            var start = pos;
            while (pos < data.Length && !char.IsWhiteSpace(data[pos]))
                pos++;
            var token = data[start..pos];

            if (token.Length == 1 && token[0] is NoBreakSign)
                continue;
            if (token.Length == 1 && token[0] is BreakSign) {
                expectedBreaks.Add(builder.Length);
                continue;
            }

            var cp = int.Parse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            AppendCodepoint(builder, cp);
        }

        return builder.Length > 0;
    }
}
