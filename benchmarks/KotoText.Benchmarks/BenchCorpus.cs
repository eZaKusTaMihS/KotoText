using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using KotoText.Unicode;

namespace KotoText.Benchmarks;

/// <summary>
/// Loads deterministic benchmark corpora, default styles, and rich-text segments from external
/// <c>Data/corpora.json</c> and referenced UTF-8 text files so corpora can be swapped without recompiling.
/// </summary>
internal static class BenchCorpus {
    private const string ManifestFileName = "corpora.json";

    private static readonly JsonSerializerOptions JsonOptions = new() {
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly LoadedCorpora Loaded = LoadManifest();

    public static readonly string ShortUiLabel = Loaded.ShortUiLabel;
    public static readonly string EnglishParagraph = Loaded.EnglishParagraph;
    public static readonly string CjkMixedParagraph = Loaded.CjkMixedParagraph;
    public static readonly string ComplexUnicode = Loaded.ComplexUnicode;
    public static readonly string LongDocument =
        EnglishParagraph + "\n\n" + CjkMixedParagraph + "\n\n" + EnglishParagraph + "\n\n" + CjkMixedParagraph;
    public static readonly string DenseCjkMonologueSeed = Loaded.LargeCjkSeed;
    public static readonly TextStyle DefaultStyle = Loaded.DefaultStyle;
    public static readonly RichSegment[] RichTextSegments = Loaded.RichTextSegments;

    /// <summary>
    /// Builds a deterministic large ASCII/English benchmark text of approximately <paramref name="targetChars"/>
    /// UTF-16 code units, cleanly terminated on a UAX #29 grapheme cluster boundary.
    /// </summary>
    public static string BuildLargeAsciiText(int targetChars) =>
        TileSeedToTarget(EnglishParagraph, targetChars);

    /// <summary>
    /// Builds a deterministic large CJK benchmark text of approximately <paramref name="targetChars"/> UTF-16 code units,
    /// cleanly terminated on a UAX #29 grapheme cluster boundary.
    /// Set environment variable <c>KOTOTEXT_BENCH_FILE</c> to benchmark any local UTF-8 text file instead.
    /// </summary>
    public static string BuildLargeCjkText(int targetChars) =>
        TileSeedToTarget(LoadOptionalExternalSeed() ?? DenseCjkMonologueSeed, targetChars);

    private static string TileSeedToTarget(string seed, int targetChars) {
        if (seed.Length >= targetChars)
            return SliceAtClusterBoundary(seed, targetChars);

        var sb = new StringBuilder(targetChars + 64);
        while (sb.Length < targetChars) {
            if (sb.Length > 0)
                sb.Append("\n\n");
            var remaining = targetChars - sb.Length;
            if (remaining >= seed.Length) {
                sb.Append(seed);
            } else {
                sb.Append(SliceAtClusterBoundary(seed, remaining));
                break;
            }
        }

        return sb.ToString();
    }

    public static void PopulateRichText(TextLayoutBuilder builder) {
        builder.Clear();
        foreach (ref readonly var seg in RichTextSegments.AsSpan()) {
            if (seg.IsInline)
                builder.AppendInline(in seg.Inline, in seg.Style);
            else
                builder.Append(seg.Text, in seg.Style);
        }
    }

    private static TextStyle BuildStyle(StyleEntry? entry, TextStyle fallback) {
        if (entry is null)
            return fallback;
        return new TextStyle(
            Font: entry.Font.HasValue ? new FontId(entry.Font.Value) : fallback.Font,
            FontSize: entry.FontSize ?? fallback.FontSize,
            Color: entry.Color is not null ? ParseRgbaHex(entry.Color) : fallback.Color,
            Decorations: entry.Decorations ?? fallback.Decorations,
            LetterSpacing: entry.LetterSpacing ?? fallback.LetterSpacing,
            UserTag: entry.UserTag ?? fallback.UserTag
        );
    }

    private static LoadedCorpora LoadManifest() {
        var dataDir = ResolveDataDirectory();
        var manifestPath = Path.Combine(dataDir, ManifestFileName);
        var json = File.ReadAllText(manifestPath, Encoding.UTF8);
        var manifest = JsonSerializer.Deserialize<CorporaManifest>(json, JsonOptions)
            ?? throw new InvalidDataException($"Failed to parse benchmark corpora manifest: {manifestPath}");

        var defaultStyle = BuildStyle(manifest.DefaultStyle, fallback: new TextStyle(
            FontId.Default,
            FontSize: 16f,
            Color: new TextColor(240, 240, 240, 255)
        ));

        var texts = manifest.Texts ?? throw new InvalidDataException($"Missing 'texts' section in {manifestPath}");
        var richText = new List<RichSegment>(manifest.RichText?.Count ?? 0);
        if (manifest.RichText is not null) {
            foreach (var entry in manifest.RichText) {
                var style = BuildStyle(entry, fallback: defaultStyle);
                if (entry.Inline is not null) {
                    var inline = new InlineObject(
                        entry.Inline.Id,
                        entry.Inline.Width,
                        entry.Inline.Height,
                        entry.Inline.BaselineOffset,
                        entry.Inline.Alignment
                    );
                    richText.Add(RichSegment.FromInline(inline, style));
                } else {
                    richText.Add(RichSegment.FromText(entry.Text ?? string.Empty, style));
                }
            }
        }

        return new LoadedCorpora(
            ShortUiLabel: ResolveText(texts, "shortUiLabel", dataDir),
            EnglishParagraph: ResolveText(texts, "englishParagraph", dataDir),
            CjkMixedParagraph: ResolveText(texts, "cjkMixedParagraph", dataDir),
            ComplexUnicode: ResolveText(texts, "complexUnicode", dataDir),
            LargeCjkSeed: ResolveText(texts, "largeCjkSeed", dataDir),
            DefaultStyle: defaultStyle,
            RichTextSegments: [.. richText]
        );
    }

    private static string? LoadOptionalExternalSeed() {
        var path = Environment.GetEnvironmentVariable("KOTOTEXT_BENCH_FILE");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;
        var text = NormalizeTextFile(File.ReadAllText(path, Encoding.UTF8));
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static string NormalizeTextFile(string text) {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.StartsWith("// <auto-generated", StringComparison.Ordinal)) {
            var pos = 0;
            while (pos < normalized.Length && normalized.AsSpan(pos).StartsWith("//")) {
                var nl = normalized.IndexOf('\n', pos);
                pos = nl < 0 ? normalized.Length : nl + 1;
            }

            while (pos < normalized.Length && normalized[pos] == '\n')
                pos++;
            normalized = normalized[pos..];
        }

        return normalized.TrimEnd('\n');
    }

    private static TextColor ParseRgbaHex(string hex) {
        var span = hex.AsSpan().Trim();
        if (span.StartsWith("#"))
            span = span[1..];
        if (span.Length != 8 || !uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba))
            throw new InvalidDataException($"Invalid RGBA hex color '{hex}'; expected '#RRGGBBAA'.");
        return TextColor.FromRgba32(rgba);
    }

    private static string ResolveDataDirectory() {
        var envDir = Environment.GetEnvironmentVariable("KOTOTEXT_BENCH_DATA");
        if (!string.IsNullOrWhiteSpace(envDir) && File.Exists(Path.Combine(envDir, ManifestFileName)))
            return Path.GetFullPath(envDir);

        var outputDataDir = Path.Combine(AppContext.BaseDirectory, "Data");
        if (File.Exists(Path.Combine(outputDataDir, ManifestFileName)))
            return outputDataDir;

        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory }) {
            var dir = new DirectoryInfo(start);
            while (dir is not null) {
                var candidate = Path.Combine(dir.FullName, "benchmarks", "KotoText.Benchmarks", "Data");
                if (File.Exists(Path.Combine(candidate, ManifestFileName)))
                    return candidate;
                dir = dir.Parent;
            }
        }

        throw new FileNotFoundException(
            $"Could not locate benchmark corpora manifest '{ManifestFileName}'. Set KOTOTEXT_BENCH_DATA if needed.");
    }

    private static string ResolveText(Dictionary<string, TextSourceEntry> texts, string key, string dataDir) {
        if (!texts.TryGetValue(key, out var source))
            throw new InvalidDataException($"Missing corpus entry '{key}' in {ManifestFileName}.");
        if (!string.IsNullOrWhiteSpace(source.File)) {
            var filePath = Path.IsPathRooted(source.File) ? source.File : Path.Combine(dataDir, source.File);
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Missing corpus text file '{filePath}' referenced by '{key}'.", filePath);
            return NormalizeTextFile(File.ReadAllText(filePath, Encoding.UTF8));
        }

        return source.Text ?? throw new InvalidDataException($"Corpus entry '{key}' must specify 'file' or 'text'.");
    }

    private static string SliceAtClusterBoundary(string text, int maxChars) {
        if (maxChars >= text.Length)
            return text;
        var span = text.AsSpan();
        var pos = 0;
        while (pos < span.Length) {
            var len = GraphemeUtils.GetNextClusterLength(span, pos);
            if (pos + len > maxChars)
                break;
            pos += len;
        }

        return text[..pos];
    }

    private sealed class CorporaManifest {
        public StyleEntry? DefaultStyle { get; set; }
        public Dictionary<string, TextSourceEntry>? Texts { get; set; }
        public List<RichSegmentEntry>? RichText { get; set; }
    }

    private sealed class InlineEntry {
        public int Id { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
        public float BaselineOffset { get; set; }
        public InlineVerticalAlignment Alignment { get; set; }
    }

    private readonly record struct LoadedCorpora(
        string ShortUiLabel,
        string EnglishParagraph,
        string CjkMixedParagraph,
        string ComplexUnicode,
        string LargeCjkSeed,
        TextStyle DefaultStyle,
        RichSegment[] RichTextSegments
    );

    private sealed class RichSegmentEntry : StyleEntry {
        public string? Text { get; set; }
        public InlineEntry? Inline { get; set; }
    }

    private class StyleEntry {
        public int? Font { get; set; }
        public float? FontSize { get; set; }
        public string? Color { get; set; }
        public TextDecorations? Decorations { get; set; }
        public float? LetterSpacing { get; set; }
        public int? UserTag { get; set; }
    }

    private sealed class TextSourceEntry {
        public string? File { get; set; }
        public string? Text { get; set; }
    }

    internal readonly struct RichSegment(
        string text,
        bool isInline,
        InlineObject inline,
        TextStyle style
    ) {
        public readonly string Text = text;
        public readonly bool IsInline = isInline;
        public readonly InlineObject Inline = inline;
        public readonly TextStyle Style = style;

        public static RichSegment FromText(string text, TextStyle style) =>
            new(text, isInline: false, default, style);

        public static RichSegment FromInline(InlineObject inline, TextStyle style) =>
            new(string.Empty, isInline: true, inline, style);
    }
}
