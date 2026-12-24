using KotoText.Tests.TestSupport;
using KotoText.Unicode;

namespace KotoText.Tests.Unicode;

public sealed class UnicodeFuzzTests {
    [Fact]
    public void GraphemeUtils_RandomPoisonText_ForwardAndBackwardBoundariesAlwaysMatch() {
        var iterations = FuzzSupport.GetIterations(400);
        var rng = FuzzSupport.CreateRandom(salt: 101);

        for (var iter = 0; iter < iterations; iter++) {
            var text = FuzzSupport.NextUnicodeText(rng, 0, 24);
            var span = text.AsSpan();
            var ctx = $"seed={FuzzSupport.BaseSeed} iter={iter} text=\"{FuzzSupport.EscapeForMessage(span)}\"";

            var forward = new List<int> { 0 };
            var pos = 0;
            while (pos < span.Length) {
                var len = GraphemeUtils.GetNextClusterLength(span, pos);
                Assert.True(len > 0 && pos + len <= span.Length, $"Forward progress violated ({ctx}) at {pos}: len={len}");
                pos += len;
                forward.Add(pos);
            }

            var backward = new List<int> { span.Length };
            pos = span.Length;
            while (pos > 0) {
                var prev = GraphemeUtils.GetPrevClusterStart(span, pos);
                Assert.True(prev >= 0 && prev < pos, $"Backward progress violated ({ctx}) at {pos}: prev={prev}");
                pos = prev;
                backward.Add(pos);
            }

            backward.Reverse();
            Assert.True(
                forward.SequenceEqual(backward),
                $"Forward/backward cluster mismatch ({ctx}): F=[{string.Join(',', forward)}] B=[{string.Join(',', backward)}]"
            );

            // Out-of-bounds clamping and mid-cluster backward resolution
            Assert.Equal(0, GraphemeUtils.GetNextClusterLength(span, -1));
            Assert.Equal(0, GraphemeUtils.GetNextClusterLength(span, span.Length));
            Assert.Equal(0, GraphemeUtils.GetPrevClusterStart(span, -1));
            Assert.Equal(0, GraphemeUtils.GetPrevClusterStart(span, 0));
            Assert.Equal(
                span.IsEmpty ? 0 : forward[^2],
                GraphemeUtils.GetPrevClusterStart(span, span.Length + 5)
            );

            for (var c = 0; c + 1 < forward.Count; c++) {
                int cStart = forward[c], cEnd = forward[c + 1];
                for (var i = cStart + 1; i <= cEnd; i++) {
                    if (i < cEnd) {
                        Assert.False(
                            GraphemeUtils.IsGuaranteedBoundary(span, i),
                            $"IsGuaranteedBoundary({i}) returned true inside cluster [{cStart}..{cEnd}) ({ctx})"
                        );
                    }
                    var prevStart = GraphemeUtils.GetPrevClusterStart(span, i);
                    Assert.True(
                        prevStart == cStart,
                        $"GetPrevClusterStart({i})={prevStart} != expected cluster start {cStart} ({ctx})"
                    );
                }
            }
        }
    }

    [Fact]
    public void LineBreakEnumerator_RandomPoisonText_IsStrictlyMonotonicAndValid() {
        var iterations = FuzzSupport.GetIterations(400);
        var rng = FuzzSupport.CreateRandom(salt: 102);

        for (var iter = 0; iter < iterations; iter++) {
            var text = FuzzSupport.NextUnicodeText(rng, 0, 32);
            var span = text.AsSpan();
            var ctx = $"seed={FuzzSupport.BaseSeed} iter={iter} text=\"{FuzzSupport.EscapeForMessage(span)}\"";

            var mandatoryPositions = new HashSet<int>();
            var prevIndex = 0;
            var count = 0;
            LineBreakKind lastKind = default;
            foreach (var opp in new LineBreakEnumerator(span)) {
                Assert.True(
                    opp.CharIndex > prevIndex && opp.CharIndex <= span.Length,
                    $"Non-monotonic or out-of-range break {opp.CharIndex} after {prevIndex} ({ctx})"
                );
                if (opp.CharIndex < span.Length) {
                    Assert.False(
                        char.IsHighSurrogate(span[opp.CharIndex - 1]) && char.IsLowSurrogate(span[opp.CharIndex]),
                        $"Line break split valid UTF-16 surrogate pair at {opp.CharIndex} ({ctx})"
                    );
                    Assert.False(
                        span[opp.CharIndex - 1] == '\r' && span[opp.CharIndex] == '\n',
                        $"Line break split CR+LF at {opp.CharIndex} ({ctx})"
                    );
                }

                if (opp.Kind is LineBreakKind.Mandatory)
                    mandatoryPositions.Add(opp.CharIndex);
                prevIndex = opp.CharIndex;
                lastKind = opp.Kind;
                count++;
            }

            if (span.IsEmpty) {
                Assert.Equal(0, count);
            } else {
                Assert.True(prevIndex == span.Length, $"Final break {prevIndex} != length {span.Length} ({ctx})");
                Assert.True(lastKind is LineBreakKind.Mandatory, $"Final break at EOT must be Mandatory ({ctx})");
                for (var i = 0; i < span.Length; i++) {
                    if (!LineBreakTable.IsMandatoryBreak(span[i]))
                        continue;
                    if (span[i] == '\r' && i + 1 < span.Length && span[i + 1] == '\n')
                        continue;
                    Assert.True(
                        mandatoryPositions.Contains(i + 1),
                        $"Missing Mandatory break after U+{(int)span[i]:X4} at {i + 1} ({ctx})"
                    );
                }
            }
        }
    }
}
