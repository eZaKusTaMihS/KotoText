using System.Globalization;
using System.Text;
using KotoText.Unicode;

namespace KotoText.Tests.Unicode;

public sealed class LineBreakConformanceTests {
    private const char NoBreakSign = '\u00D7'; // ×
    private const char BreakSign = '\u00F7'; // ÷
    private const int MaxReportedRules = 15;
    private const int TotalCaseNum = 19_346; // Should keep up to date with Data/LineBreakTest.txt

    [Fact]
    public void Uax14_OfficialLineBreakTest() {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "LineBreakTest.txt");
        Assert.True(File.Exists(path), $"Missing Unicode test data: {path}");

        var sb = new StringBuilder(64);
        var expected = new List<int>(32);
        var actual = new List<int>(32);
        var boundaryOffsets = new List<int>(32);
        var boundaryRules = new List<string>(32);
        var ruleBuckets = new Dictionary<string, RuleFailureBucket>(StringComparer.Ordinal);
        int totalCases = 0, failedCases = 0, lineNumber = 0;

        foreach (var line in File.ReadLines(path, Encoding.UTF8)) {
            lineNumber++;
            if (!TryParseLine(line, sb, expected, boundaryOffsets, boundaryRules, out var comment))
                continue;
            totalCases++;
            var text = sb.ToString();
            actual.Clear();
            foreach (var opp in LineBreakEnumerator.New(text))
                actual.Add(opp.CharIndex);
            if (expected.SequenceEqual(actual))
                continue;
            failedCases++;
            var (diffOffset, isMissingBreak) = FindFirstMismatch(expected, actual);
            var ruleTag = ResolveRuleTag(diffOffset, boundaryOffsets, boundaryRules);
            if (!ruleBuckets.TryGetValue(ruleTag, out var bucket)) {
                var kind = isMissingBreak ? "missing ÷" : "unexpected ÷";
                var sample =
                    $"Line {lineNumber} ({kind} @ utf16={diffOffset}): " +
                    $"expected=[{string.Join(',', expected)}] actual=[{string.Join(',', actual)}]\n" +
                    $"    Raw:     {line.Trim()}\n" +
                    $"    Comment: {comment}";
                bucket = new RuleFailureBucket(sample);
                ruleBuckets[ruleTag] = bucket;
            }

            bucket.Count++;
        }

        Assert.True(totalCases == TotalCaseNum, $"Unexpected test case count parsed: {totalCases} / {TotalCaseNum}");
        if (failedCases > 0) {
            var report = new StringBuilder();
            report.AppendLine(
                $"UAX #14 conformance failed: {failedCases} / {totalCases} cases failed " +
                $"across {ruleBuckets.Count} rule(s):"
            );
            foreach (var (rule, bucket) in ruleBuckets
                         .OrderByDescending(static kv => kv.Value.Count)
                         .ThenBy(static kv => kv.Key, StringComparer.Ordinal)
                         .Take(MaxReportedRules)) {
                report.AppendLine($"  {rule} ({bucket.Count} cases) -> {bucket.FirstSample}");
            }

            Assert.Fail(report.ToString());
        }
    }

    [Theory]
    [InlineData("a\nb", 2)]
    [InlineData("a\r\nb", 3)]
    [InlineData("a\rb", 2)]
    [InlineData("a\u000Bb", 2)] // VT (BK)
    [InlineData("a\u000Cb", 2)] // FF (BK)
    [InlineData("a\u0085b", 2)] // NEL (NL)
    [InlineData("a\u2028b", 2)] // LS (BK)
    [InlineData("a\u2029b", 2)] // PS (BK)
    public void Uax14_HardBreaks_ReportMandatoryKind(string input, int expectedBreakIndex) {
        var breaks = new List<LineBreakOpportunity>();
        var enumerator = new LineBreakEnumerator(input.AsSpan());
        while (enumerator.MoveNext()) {
            breaks.Add(enumerator.Current);
        }

        Assert.Equal(2, breaks.Count);
        Assert.Equal(new LineBreakOpportunity(expectedBreakIndex, LineBreakKind.Mandatory), breaks[0]);
        Assert.Equal(new LineBreakOpportunity(input.Length, LineBreakKind.Mandatory), breaks[1]);
    }

    [Fact]
    public void LineBreakEnumerator_NullOrEmptyString_YieldsNoOpportunities() {
        var nullEnum = LineBreakEnumerator.New(null);
        Assert.False(nullEnum.MoveNext());

        var emptyEnum = LineBreakEnumerator.New(string.Empty);
        Assert.False(emptyEnum.MoveNext());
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

    private static void ExtractBoundaryRules(ReadOnlySpan<char> comment, List<string> rules) {
        rules.Clear();
        for (var i = 2; i < comment.Length; i++) {
            if (comment[i] is not '[' || comment[i - 1] is not ' ' || comment[i - 2] is not (BreakSign or NoBreakSign))
                continue;
            var closeRel = comment[i..].IndexOf(']');
            if (closeRel <= 1)
                continue;
            rules.Add(comment[i..(i + closeRel + 1)].ToString());
            i += closeRel;
        }
    }

    private static (int Offset, bool IsMissingBreak) FindFirstMismatch(List<int> expected, List<int> actual) {
        var minCount = Math.Min(expected.Count, actual.Count);
        for (var i = 0; i < minCount; i++) {
            if (expected[i] == actual[i])
                continue;
            return expected[i] < actual[i] ? (expected[i], true) : (actual[i], false);
        }

        return expected.Count > actual.Count
            ? (expected[minCount], true)
            : (actual[minCount], false);
    }

    private static string ResolveRuleTag(int diffOffset, List<int> boundaryOffsets, List<string> boundaryRules) {
        var idx = boundaryOffsets.IndexOf(diffOffset);
        if (idx < 0)
            return "[invalid-utf16-offset]";
        return idx < boundaryRules.Count ? boundaryRules[idx] : "[unknown]";
    }

    private static bool TryParseLine(
        string line,
        StringBuilder builder,
        List<int> expectedBreaks,
        List<int> boundaryOffsets,
        List<string> boundaryRules,
        out string comment
        ) {
        comment = string.Empty;
        var span = line.AsSpan().Trim();
        if (span.IsEmpty || span[0] is '#')
            return false;

        ReadOnlySpan<char> data;
        var hashIdx = span.IndexOf('#');
        if (hashIdx >= 0) {
            data = span[..hashIdx].Trim();
            var commentSpan = span[(hashIdx + 1)..].Trim();
            comment = commentSpan.ToString();
            ExtractBoundaryRules(commentSpan, boundaryRules);
        } else {
            data = span;
            boundaryRules.Clear();
        }

        if (data.IsEmpty)
            return false;

        builder.Clear();
        expectedBreaks.Clear();
        boundaryOffsets.Clear();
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
            switch (token.Length) {
                case 1 when token[0] is NoBreakSign:
                    boundaryOffsets.Add(builder.Length);
                    continue;
                case 1 when token[0] is BreakSign:
                    boundaryOffsets.Add(builder.Length);
                    expectedBreaks.Add(builder.Length);
                    continue;
                default: {
                    var cp = int.Parse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    AppendCodepoint(builder, cp);
                    break;
                }
            }
        }

        return builder.Length > 0;
    }

    private sealed class RuleFailureBucket(string firstSample) {
        public int Count { get; set; }
        public string FirstSample { get; } = firstSample;
    }
}
