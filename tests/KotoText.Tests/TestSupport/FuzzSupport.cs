using System.Text;
using KotoText.Unicode;

namespace KotoText.Tests.TestSupport;

/// <summary>
/// Environment-configurable sizing and deterministic poison-input generators shared by L1–L3 fuzz tests.
/// Override scale via <c>KOTOTEXT_FUZZ_SCALE</c>, exact iterations via <c>KOTOTEXT_FUZZ_ITERATIONS</c>,
/// or base seed via <c>KOTOTEXT_FUZZ_SEED</c> (integer or <c>"random"</c>).
/// </summary>
internal static class FuzzSupport {
    private const int DefaultSeed = 0x4B4F544F; // "KOTO"

    private static readonly string[] UnicodeTokens = [
        "a", "W", "i", " ", "\t", "\n", "\v", "\f", "\r", "\r\n", "\u0085", "\u2028", "\u2029",
        "\u00AD", "\u200B", "\u200C", "\u200D", "\u2060", "\u00A0", "\u0600", "\uFE0F",
        "e\u0301", "\u0301", "\u0308", "中", "国", "あ", "ア", "ー", "。", "!", "-", "(", ")", "\"",
        "‘", "’", "0", "$", "/", ",", ".",
        "😀", "👍🏽", "🇺🇸", "🇨🇳", "\uD83C\uDDFA", "\uD83C\uDDF8", "👨‍👩‍👧‍👦", "👩\u200D🔬",
        "한", "\u1100", "\u1161", "\u11A8", "\u1100\u1161\u11A8",
        "\u0915", "\u094D", "\u0903", "\u0915\u094D\u0937", "\uD800", "\uDC00", "\uDC00\uD800"
    ];

    private static readonly string[] LayoutTokens = [
        "a", "W", "A", "V", "T", ".", "i", " ", "  ", "\t", "\n", "\v", "\f", "\r", "\r\n",
        "\u0085", "\u2028", "\u2029", "\u00AD", "\u200B", "\u200C", "\u200D", "e\u0301", "\u0301",
        "中", "😀", "👍🏽", "🇺🇸", "\uD83C\uDDFA", "👨‍👩‍👧‍👦", "\uD800", "\uDC00"
    ];

    private static readonly string[] EditTokens = [
        "a", "b", " ", "\t", "\n", "\v", "\f", "\r", "\r\n", "\u0085", "\u2028", "\u2029",
        "e\u0301", "\u0301", "\u200B", "\u200D", "\u00AD",
        "中", "あ", "ア", "ー", "!", ".", "😀", "👍🏽", "🇺🇸", "\uD83C\uDDFA", "👨‍👩‍👧‍👦",
        "\u0915\u094D\u0937", "\uD800", "\uDC00"
    ];

    public static int BaseSeed { get; } = ResolveSeed();

    public static int GetIterations(int defaultCount) {
        if (TryReadPositiveInt("KOTOTEXT_FUZZ_ITERATIONS", out var exact))
            return exact;
        if (TryReadPositiveInt("KOTOTEXT_FUZZ_SCALE", out var scale))
            return checked(defaultCount * scale);
        return defaultCount;
    }

    public static Random CreateRandom(int salt) => new(MixSeed(BaseSeed, salt));

    public static string NextUnicodeText(Random rng, int minTokens, int maxTokens) =>
        NextFromPool(rng, UnicodeTokens, minTokens, maxTokens);

    public static string NextLayoutText(Random rng, int minTokens, int maxTokens) =>
        NextFromPool(rng, LayoutTokens, minTokens, maxTokens);

    public static string NextEditText(Random rng, int minTokens, int maxTokens) =>
        NextFromPool(rng, EditTokens, minTokens, maxTokens);

    public static HashSet<int> CollectClusterBoundaries(ReadOnlySpan<char> text) {
        var boundaries = new HashSet<int> { 0 };
        AddSegmentBoundaries(text, 0, boundaries);
        return boundaries;
    }

    /// <summary>
    /// Collects expected cluster boundaries when <paramref name="inlineIndices"/> (sorted, distinct)
    /// mark atomic single-code-unit inline objects that cannot merge with adjacent text clusters.
    /// </summary>
    public static HashSet<int> CollectClusterBoundaries(ReadOnlySpan<char> text, IReadOnlyList<int> inlineIndices) {
        if (inlineIndices.Count == 0)
            return CollectClusterBoundaries(text);
        var boundaries = new HashSet<int> { 0 };
        var segStart = 0;
        for (var i = 0; i < inlineIndices.Count; i++) {
            var inlinePos = inlineIndices[i];
            if (inlinePos > segStart)
                AddSegmentBoundaries(text[segStart..inlinePos], segStart, boundaries);
            boundaries.Add(inlinePos);
            boundaries.Add(inlinePos + 1);
            segStart = inlinePos + 1;
        }

        if (segStart < text.Length)
            AddSegmentBoundaries(text[segStart..], segStart, boundaries);
        return boundaries;
    }

    public static string EscapeForMessage(ReadOnlySpan<char> text) {
        var sb = new StringBuilder(text.Length * 2);
        var limit = Math.Min(text.Length, 80);
        for (var i = 0; i < limit; i++) {
            var c = text[i];
            if (c is >= ' ' and <= '~' and not '\\') {
                sb.Append(c);
            } else {
                sb.Append($"\\u{(int)c:X4}");
            }
        }

        if (text.Length > limit)
            sb.Append($"...(+{text.Length - limit})");
        return sb.ToString();
    }

    private static void AddSegmentBoundaries(ReadOnlySpan<char> segment, int baseOffset, HashSet<int> boundaries) {
        var pos = 0;
        while (pos < segment.Length) {
            var len = GraphemeUtils.GetNextClusterLength(segment, pos);
            Assert.True(
                len > 0 && pos + len <= segment.Length,
                $"Invalid cluster length {len} at {baseOffset + pos} (segLen={segment.Length})."
            );
            pos += len;
            boundaries.Add(baseOffset + pos);
        }
    }

    /// <summary>
    /// Deterministic cross-process integer mix (Murmur3 finalizer) avoiding <see cref="HashCode"/>'s per-process random seed.
    /// </summary>
    private static int MixSeed(int seed, int salt) {
        unchecked {
            var h = (uint)seed ^ ((uint)salt * 0x9E3779B9u);
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return (int)h;
        }
    }

    private static string NextFromPool(Random rng, string[] pool, int minTokens, int maxTokens) {
        var count = rng.Next(minTokens, maxTokens + 1);
        if (count == 0)
            return string.Empty;
        var sb = new StringBuilder(count * 2);
        for (var i = 0; i < count; i++)
            sb.Append(pool[rng.Next(pool.Length)]);
        return sb.ToString();
    }

    private static int ResolveSeed() {
        var raw = Environment.GetEnvironmentVariable("KOTOTEXT_FUZZ_SEED");
        if (string.IsNullOrWhiteSpace(raw))
            return DefaultSeed;
        if (raw.Equals("random", StringComparison.OrdinalIgnoreCase))
            return Random.Shared.Next();
        return int.TryParse(raw, out var parsed) ? parsed : DefaultSeed;
    }

    private static bool TryReadPositiveInt(string envName, out int value) {
        var raw = Environment.GetEnvironmentVariable(envName);
        if (int.TryParse(raw, out value) && value > 0)
            return true;
        value = 0;
        return false;
    }
}
