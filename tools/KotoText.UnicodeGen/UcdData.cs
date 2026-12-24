using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KotoText.UnicodeGen;

/// <summary>
/// Downloads, caches, and parses shared Unicode Character Database (UCD) properties
/// across all code points (<c>0x0000..0x10FFFF</c>).
/// </summary>
internal sealed partial class UcdData {
    public const int CodePointCount = 0x110000;

    public const byte InCbNone = 0;
    public const byte InCbConsonant = 1;
    public const byte InCbExtend = 2;
    public const byte InCbLinker = 3;

    public string[] GeneralCategories { get; }
    public string[] LineBreak { get; }
    public bool[] EastAsianWide { get; }
    public bool[] ExtendedPictographic { get; }
    public string[] GraphemeBreak { get; }
    public byte[] IndicConjunctBreak { get; }
    public string[] Scripts { get; }
    public string[] ScriptExtensions { get; }

    private UcdData(
        string[] generalCategories,
        string[] lineBreak,
        bool[] eastAsianWide,
        bool[] extendedPictographic,
        string[] graphemeBreak,
        byte[] indicConjunctBreak,
        string[] scripts,
        string[] scriptExtensions
    ) {
        GeneralCategories = generalCategories;
        LineBreak = lineBreak;
        EastAsianWide = eastAsianWide;
        ExtendedPictographic = extendedPictographic;
        GraphemeBreak = graphemeBreak;
        IndicConjunctBreak = indicConjunctBreak;
        Scripts = scripts;
        ScriptExtensions = scriptExtensions;
    }

    public static async Task<UcdData> LoadAsync(
        string ucdDir,
        string testDataDir,
        string unicodeVersion,
        bool allowDownload,
        bool forceDownload
    ) {
        await EnsureUcdFilesAsync(ucdDir, testDataDir, unicodeVersion, allowDownload, forceDownload);

        return new UcdData(
            generalCategories: LoadGeneralCategories(Path.Combine(ucdDir, "UnicodeData.txt")),
            lineBreak: LoadLineBreakRaw(Path.Combine(ucdDir, "LineBreak.txt")),
            eastAsianWide: LoadEastAsianWide(Path.Combine(ucdDir, "EastAsianWidth.txt")),
            extendedPictographic: LoadExtendedPictographic(Path.Combine(ucdDir, "emoji-data.txt")),
            graphemeBreak: LoadGraphemeBreakRaw(Path.Combine(ucdDir, "GraphemeBreakProperty.txt")),
            indicConjunctBreak: LoadIndicConjunctBreak(Path.Combine(ucdDir, "DerivedCoreProperties.txt")),
            scripts: LoadScripts(Path.Combine(ucdDir, "Scripts.txt")),
            scriptExtensions: LoadScriptExtensions(Path.Combine(ucdDir, "ScriptExtensions.txt"))
        );
    }

    [GeneratedRegex(@"^#\s*@missing:\s*([0-9A-Fa-f]+)\.\.([0-9A-Fa-f]+);\s*(\w+)")]
    private static partial Regex MissingDirectiveRegex();

    private static async Task EnsureUcdFilesAsync(
        string ucdDir,
        string testDataDir,
        string unicodeVersion,
        bool allowDownload,
        bool forceDownload
    ) {
        Directory.CreateDirectory(ucdDir);
        Directory.CreateDirectory(testDataDir);

        var ucdBaseUrl = $"https://www.unicode.org/Public/{unicodeVersion}/ucd";
        (string Path, string Url, string? ExpectedHeader)[] ucdFiles = [
            (Path.Combine(ucdDir, "LineBreak.txt"), $"{ucdBaseUrl}/LineBreak.txt", $"# LineBreak-{unicodeVersion}.txt"),
            (Path.Combine(ucdDir, "UnicodeData.txt"), $"{ucdBaseUrl}/UnicodeData.txt", null),
            (Path.Combine(ucdDir, "EastAsianWidth.txt"), $"{ucdBaseUrl}/EastAsianWidth.txt", $"# EastAsianWidth-{unicodeVersion}.txt"),
            (Path.Combine(ucdDir, "emoji-data.txt"), $"{ucdBaseUrl}/emoji/emoji-data.txt", null),
            (Path.Combine(ucdDir, "GraphemeBreakProperty.txt"), $"{ucdBaseUrl}/auxiliary/GraphemeBreakProperty.txt", $"# GraphemeBreakProperty-{unicodeVersion}.txt"),
            (Path.Combine(ucdDir, "DerivedCoreProperties.txt"), $"{ucdBaseUrl}/DerivedCoreProperties.txt", $"# DerivedCoreProperties-{unicodeVersion}.txt"),
            (Path.Combine(ucdDir, "Scripts.txt"), $"{ucdBaseUrl}/Scripts.txt", $"# Scripts-{unicodeVersion}.txt"),
            (Path.Combine(ucdDir, "ScriptExtensions.txt"), $"{ucdBaseUrl}/ScriptExtensions.txt", $"# ScriptExtensions-{unicodeVersion}.txt"),
        ];
        (string Path, string Url, string? ExpectedHeader)[] testFiles = [
            (Path.Combine(testDataDir, "LineBreakTest.txt"), $"{ucdBaseUrl}/auxiliary/LineBreakTest.txt", $"# LineBreakTest-{unicodeVersion}.txt"),
            (Path.Combine(testDataDir, "GraphemeBreakTest.txt"), $"{ucdBaseUrl}/auxiliary/GraphemeBreakTest.txt", $"# GraphemeBreakTest-{unicodeVersion}.txt"),
        ];

        // If any version-stamped UCD cache file in data/ belongs to a different Unicode version,
        // refresh all UCD cache files together (including headerless UnicodeData.txt / emoji-data.txt).
        var ucdCacheStale = false;
        foreach (var (dst, _, expectedHeader) in ucdFiles) {
            if (expectedHeader is not null && File.Exists(dst) && !HasExpectedFirstLine(dst, expectedHeader)) {
                ucdCacheStale = true;
                break;
            }
        }

        var toDownload = new List<(string Dst, string Url)>();
        CollectDownloads(ucdFiles, forceDownload || ucdCacheStale, allowDownload, toDownload);
        CollectDownloads(testFiles, forceDownload, allowDownload, toDownload);

        if (toDownload.Count == 0)
            return;

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("KotoText-UCD-Generator/1.0");

        foreach (var (dst, url) in toDownload) {
            Console.WriteLine($"Downloading {url} -> {dst} ...");
            var bytes = await http.GetByteArrayAsync(url);
            await File.WriteAllBytesAsync(dst, bytes);
        }
    }

    private static void CollectDownloads(
        (string Path, string Url, string? ExpectedHeader)[] files,
        bool forceRefresh,
        bool allowDownload,
        List<(string Dst, string Url)> toDownload
    ) {
        foreach (var (dst, url, expectedHeader) in files) {
            var exists = File.Exists(dst);
            var versionMismatch = exists && expectedHeader is not null && !HasExpectedFirstLine(dst, expectedHeader);
            if (exists && !forceRefresh && !versionMismatch)
                continue;

            if (!allowDownload) {
                if (!exists) {
                    throw new FileNotFoundException(
                        $"Missing required Unicode data file: {dst} (re-run without --no-download to fetch from {url})",
                        dst);
                }

                var detail = expectedHeader is not null ? $" (expected header '{expectedHeader}')" : string.Empty;
                throw new InvalidDataException(
                    $"Stale Unicode data file{detail}: {dst} (re-run without --no-download to fetch from {url})");
            }

            toDownload.Add((dst, url));
        }
    }

    private static bool HasExpectedFirstLine(string path, string expectedHeader) {
        using var reader = new StreamReader(path, Encoding.UTF8);
        var firstLine = reader.ReadLine();
        return string.Equals(firstLine, expectedHeader, StringComparison.Ordinal);
    }

    private static IEnumerable<(int Start, int End, string Field1)> ParseUcdRanges(string path) {
        foreach (var rawLine in File.ReadLines(path, Encoding.UTF8)) {
            var commentIdx = rawLine.IndexOf('#');
            var line = (commentIdx >= 0 ? rawLine[..commentIdx] : rawLine).Trim();
            if (line.Length == 0)
                continue;

            var semi1 = line.IndexOf(';');
            if (semi1 < 0)
                continue;

            var rng = line[..semi1].Trim();
            var rest = line[(semi1 + 1)..];
            var semi2 = rest.IndexOf(';');
            var field1 = (semi2 >= 0 ? rest[..semi2] : rest).Trim();

            int start, end;
            var dots = rng.IndexOf("..", StringComparison.Ordinal);
            if (dots >= 0) {
                start = int.Parse(rng[..dots], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                end = int.Parse(rng[(dots + 2)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            } else {
                start = end = int.Parse(rng, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }

            yield return (start, end, field1);
        }
    }

    private static bool[] LoadEastAsianWide(string path) {
        var ea = new bool[CodePointCount];

        // EastAsianWidth.txt explicitly enumerates all W/F/H code points, including unassigned Cn ranges.
        foreach (var (start, end, width) in ParseUcdRanges(path)) {
            var isEa = width is "F" or "W" or "H";
            for (var c = start; c <= end; c++)
                ea[c] = isEa;
        }

        return ea;
    }

    private static bool[] LoadExtendedPictographic(string path) {
        var extPict = new bool[CodePointCount];
        foreach (var (start, end, prop) in ParseUcdRanges(path)) {
            if (prop != "Extended_Pictographic")
                continue;
            for (var c = start; c <= end; c++)
                extPict[c] = true;
        }

        return extPict;
    }

    private static string[] LoadGeneralCategories(string path) {
        var gc = new string[CodePointCount];
        Array.Fill(gc, "Cn");

        (int StartCp, string Category)? rangeStart = null;
        foreach (var rawLine in File.ReadLines(path, Encoding.UTF8)) {
            if (rawLine.Length == 0)
                continue;

            var parts = rawLine.Split(';');
            var cp = int.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var name = parts[1];
            var cat = parts[2];

            if (name.EndsWith(", First>", StringComparison.Ordinal)) {
                rangeStart = (cp, cat);
            } else if (name.EndsWith(", Last>", StringComparison.Ordinal)) {
                if (rangeStart is null)
                    throw new InvalidDataException($"Unmatched Last> range at U+{cp:X4}");
                var (startCp, startCat) = rangeStart.Value;
                for (var c = startCp; c <= cp; c++)
                    gc[c] = startCat;
                rangeStart = null;
            } else {
                gc[cp] = cat;
            }
        }

        return gc;
    }

    private static string[] LoadGraphemeBreakRaw(string path) {
        var gb = new string[CodePointCount];
        Array.Fill(gb, "Other");

        foreach (var (start, end, cls) in ParseUcdRanges(path)) {
            var normalized = cls == "Regional_Indicator" ? "RI" : cls;
            for (var c = start; c <= end; c++)
                gb[c] = normalized;
        }

        return gb;
    }

    private static byte[] LoadIndicConjunctBreak(string path) {
        var inCb = new byte[CodePointCount];

        foreach (var rawLine in File.ReadLines(path, Encoding.UTF8)) {
            var commentIdx = rawLine.IndexOf('#');
            var line = (commentIdx >= 0 ? rawLine[..commentIdx] : rawLine).Trim();
            if (line.Length == 0)
                continue;

            var semi1 = line.IndexOf(';');
            if (semi1 < 0)
                continue;
            var semi2 = line.IndexOf(';', semi1 + 1);
            if (semi2 < 0)
                continue;

            var prop = line.AsSpan(semi1 + 1, semi2 - semi1 - 1).Trim();
            if (prop is not "InCB")
                continue;

            var valueStr = line.AsSpan(semi2 + 1).Trim();
            var encoded = valueStr switch {
                "Consonant" => InCbConsonant,
                "Extend" => InCbExtend,
                "Linker" => InCbLinker,
                _ => throw new InvalidDataException($"Unknown InCB value '{valueStr}' in {path}"),
            };

            var rng = line.AsSpan(0, semi1).Trim();
            int start, end;
            var dots = rng.IndexOf("..", StringComparison.Ordinal);
            if (dots >= 0) {
                start = int.Parse(rng[..dots], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                end = int.Parse(rng[(dots + 2)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            } else {
                start = end = int.Parse(rng, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }

            for (var c = start; c <= end; c++)
                inCb[c] = encoded;
        }

        return inCb;
    }

    private static string[] LoadLineBreakRaw(string path) {
        var lb = new string[CodePointCount];
        Array.Fill(lb, "XX");

        // 1. Apply any @missing defaults from header comments.
        var missingRegex = MissingDirectiveRegex();
        foreach (var rawLine in File.ReadLines(path, Encoding.UTF8)) {
            var m = missingRegex.Match(rawLine);
            if (!m.Success)
                continue;

            var start = int.Parse(m.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var end = int.Parse(m.Groups[2].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var cls = m.Groups[3].Value;
            for (var c = start; c <= end; c++)
                lb[c] = cls;
        }

        // 2. Override with explicit assignments from LineBreak.txt (which also enumerates normative Cn ID/PR ranges).
        foreach (var (start, end, cls) in ParseUcdRanges(path)) {
            for (var c = start; c <= end; c++)
                lb[c] = cls;
        }

        return lb;
    }

    private static string[] LoadScriptExtensions(string path) {
        var scriptExt = new string[CodePointCount];
        Array.Fill(scriptExt, string.Empty);

        foreach (var (start, end, ext) in ParseUcdRanges(path)) {
            for (var c = start; c <= end; c++)
                scriptExt[c] = ext;
        }

        return scriptExt;
    }

    private static string[] LoadScripts(string path) {
        var scripts = new string[CodePointCount];
        Array.Fill(scripts, "Unknown");

        foreach (var (start, end, script) in ParseUcdRanges(path)) {
            for (var c = start; c <= end; c++)
                scripts[c] = script;
        }

        return scripts;
    }
}
