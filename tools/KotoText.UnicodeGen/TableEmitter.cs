using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KotoText.UnicodeGen;

internal readonly record struct GeneratorPaths(
    string RepoRoot,
    string TemplatesDir,
    string OutputDir
);

internal readonly record struct EmittedTableStats(
    string EnumOutputPath,
    string TableOutputPath,
    int UniqueBlocks,
    int Stage1Bytes,
    int Stage2Bytes
) {
    public int TotalBytes => Stage1Bytes + Stage2Bytes;
}

/// <summary>
/// Compresses code-point lookup tables into two-stage byte or nibble-packed tries,
/// verifies lossless round-trip across all scalar values, and renders C# templates.
/// </summary>
internal static partial class TableEmitter {
    private const int BlockShift = 7;
    private const int BlockSize = 1 << BlockShift;
    private const int BlockMask = BlockSize - 1;
    private const int PackedNibbleBlockShift = BlockShift - 1;
    private const int PackedNibbleBlockSize = BlockSize / 2;
    private const byte NibbleMask = 0x0F;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<EmittedTableStats> EmitByteTableAsync(
        LoadedSchema loaded,
        byte[] rawTable,
        GeneratorPaths paths,
        string enumFileName,
        string tableFileName
    ) {
        var (stage1, stage2, uniqueBlocks) = CompressTwoStage(rawTable);
        VerifyCompressedTable(rawTable, stage1, stage2);

        return await RenderAndWriteAsync(loaded, paths, enumFileName, tableFileName, stage1, stage2, uniqueBlocks, nibblePacked: false);
    }

    public static async Task<EmittedTableStats> EmitNibbleTableAsync(
        LoadedSchema loaded,
        byte[] rawTable,
        GeneratorPaths paths,
        string enumFileName,
        string tableFileName
    ) {
        var (stage1, stage2, uniqueBlocks) = CompressTwoStageNibble(rawTable);
        VerifyCompressedNibbleTable(rawTable, stage1, stage2);

        return await RenderAndWriteAsync(loaded, paths, enumFileName, tableFileName, stage1, stage2, uniqueBlocks, nibblePacked: true);
    }

    public static void PrintEmittedSummary(string repoRoot, int classCount, EmittedTableStats stats) {
        Console.WriteLine($"Generated {Path.GetRelativePath(repoRoot, stats.EnumOutputPath)}: {classCount} classes");
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Generated {Path.GetRelativePath(repoRoot, stats.TableOutputPath)}: {stats.UniqueBlocks} unique blocks, Stage1={stats.Stage1Bytes:N0} B, Stage2={stats.Stage2Bytes:N0} B, Total={stats.TotalBytes:N0} B"));
    }

    [GeneratedRegex(@"\{\{([A-Za-z0-9_]+)\}\}")]
    private static partial Regex TemplateTokenRegex();

    private static async Task<EmittedTableStats> RenderAndWriteAsync(
        LoadedSchema loaded,
        GeneratorPaths paths,
        string enumFileName,
        string tableFileName,
        int[] stage1,
        byte[] stage2,
        int uniqueBlocks,
        bool nibblePacked
    ) {
        var enumOutPath = Path.Combine(paths.OutputDir, enumFileName);
        var tableOutPath = Path.Combine(paths.OutputDir, tableFileName);
        var enumSource = GenerateEnumCSharp(Path.Combine(paths.TemplatesDir, enumFileName + ".tmpl"), loaded.Schema, loaded.ClassMap);
        var tableSource = GenerateTableCSharp(
            Path.Combine(paths.TemplatesDir, tableFileName + ".tmpl"),
            loaded.Schema,
            stage1,
            stage2,
            uniqueBlocks,
            nibblePacked,
            out var stage1Bytes);

        await File.WriteAllTextAsync(enumOutPath, enumSource, Utf8NoBom);
        await File.WriteAllTextAsync(tableOutPath, tableSource, Utf8NoBom);

        return new EmittedTableStats(enumOutPath, tableOutPath, uniqueBlocks, stage1Bytes, stage2.Length);
    }

    private static (int[] Stage1, byte[] Stage2, int UniqueBlockCount) CompressTwoStage(byte[] table) {
        var blockCount = UcdData.CodePointCount / BlockSize;
        var stage1 = new int[blockCount];
        var blockMap = new Dictionary<BlockKey, int>();
        var uniqueBlocks = new List<byte[]>();

        for (var blockIdx = 0; blockIdx < blockCount; blockIdx++) {
            var slice = table.AsSpan(blockIdx * BlockSize, BlockSize);
            var key = new BlockKey(slice.ToArray());

            if (!blockMap.TryGetValue(key, out var uniqueIdx)) {
                uniqueIdx = uniqueBlocks.Count;
                blockMap[key] = uniqueIdx;
                uniqueBlocks.Add(key.Bytes);
            }

            stage1[blockIdx] = uniqueIdx;
        }

        var stage2 = new byte[uniqueBlocks.Count * BlockSize];
        for (var i = 0; i < uniqueBlocks.Count; i++)
            Buffer.BlockCopy(uniqueBlocks[i], 0, stage2, i * BlockSize, BlockSize);

        return (stage1, stage2, uniqueBlocks.Count);
    }

    private static (int[] Stage1, byte[] Stage2, int UniqueBlockCount) CompressTwoStageNibble(byte[] table) {
        var blockCount = UcdData.CodePointCount / BlockSize;
        var stage1 = new int[blockCount];
        var blockMap = new Dictionary<BlockKey, int>();
        var uniqueBlocks = new List<byte[]>();

        for (var blockIdx = 0; blockIdx < blockCount; blockIdx++) {
            var srcStart = blockIdx * BlockSize;
            var packed = new byte[PackedNibbleBlockSize];
            for (var i = 0; i < PackedNibbleBlockSize; i++) {
                var lo = table[srcStart + (i << 1)];
                var hi = table[srcStart + (i << 1) + 1];
                packed[i] = (byte)((lo & NibbleMask) | ((hi & NibbleMask) << 4));
            }

            var key = new BlockKey(packed);
            if (!blockMap.TryGetValue(key, out var uniqueIdx)) {
                uniqueIdx = uniqueBlocks.Count;
                blockMap[key] = uniqueIdx;
                uniqueBlocks.Add(packed);
            }

            stage1[blockIdx] = uniqueIdx;
        }

        var stage2 = new byte[uniqueBlocks.Count * PackedNibbleBlockSize];
        for (var i = 0; i < uniqueBlocks.Count; i++)
            Buffer.BlockCopy(uniqueBlocks[i], 0, stage2, i * PackedNibbleBlockSize, PackedNibbleBlockSize);

        return (stage1, stage2, uniqueBlocks.Count);
    }

    private static void VerifyCompressedTable(byte[] raw, int[] stage1, byte[] stage2) {
        for (var cp = 0; cp < UcdData.CodePointCount; cp++) {
            var lookedUp = stage2[(stage1[cp >> BlockShift] << BlockShift) | (cp & BlockMask)];
            if (lookedUp != raw[cp]) {
                throw new InvalidOperationException(
                    $"Compression mismatch at U+{cp:X4}: expected 0x{raw[cp]:X2}, got 0x{lookedUp:X2}");
            }
        }
    }

    private static void VerifyCompressedNibbleTable(byte[] raw, int[] stage1, byte[] stage2) {
        for (var cp = 0; cp < UcdData.CodePointCount; cp++) {
            var blockIdx = stage1[cp >> BlockShift];
            var offset = cp & BlockMask;
            var packed = stage2[(blockIdx << PackedNibbleBlockShift) | (offset >> 1)];
            var lookedUp = (byte)((packed >> ((offset & 1) << 2)) & NibbleMask);
            if (lookedUp != raw[cp]) {
                throw new InvalidOperationException(
                    $"Nibble compression mismatch at U+{cp:X4}: expected 0x{raw[cp]:X2}, got 0x{lookedUp:X2}");
            }
        }
    }

    private static void AppendXmlSummary(
        StringBuilder sb,
        IReadOnlyList<string>? lines,
        string indent,
        string unicodeVersion
    ) {
        if (lines is null || lines.Count == 0)
            return;

        sb.Append(indent).Append("/// <summary>\n");
        foreach (var line in lines) {
            sb.Append(indent)
              .Append("/// ")
              .Append(line.Replace("{UnicodeVersion}", unicodeVersion, StringComparison.Ordinal))
              .Append('\n');
        }
        sb.Append(indent).Append("/// </summary>\n");
    }

    private static string FormatByteArray(ReadOnlySpan<byte> values, string indent = "        ", int perLine = 16) {
        var sb = new StringBuilder(values.Length * 6);
        for (var i = 0; i < values.Length; i += perLine) {
            if (i > 0)
                sb.Append('\n');
            sb.Append(indent);
            var end = Math.Min(i + perLine, values.Length);
            for (var j = i; j < end; j++) {
                if (j > i)
                    sb.Append(", ");
                sb.Append("0x");
                sb.Append(values[j].ToString("X2", CultureInfo.InvariantCulture));
            }
            sb.Append(',');
        }
        return sb.ToString();
    }

    private static string FormatByteArrayFromInts(ReadOnlySpan<int> values, string indent = "        ", int perLine = 16) {
        var bytes = new byte[values.Length];
        for (var i = 0; i < values.Length; i++)
            bytes[i] = checked((byte)values[i]);
        return FormatByteArray(bytes, indent, perLine);
    }

    private static string FormatEnumMembers(ClassSchema schema, Dictionary<string, byte> classMap) {
        var sb = new StringBuilder(8192);

        for (var g = 0; g < schema.Groups.Count; g++) {
            var group = schema.Groups[g];
            if (g > 0)
                sb.Append('\n');
            if (!string.IsNullOrWhiteSpace(group.Comment))
                sb.Append("    // ").Append(group.Comment).Append('\n');

            foreach (var entry in group.Entries) {
                AppendXmlSummary(sb, entry.Summary, "    ", schema.UnicodeVersion);
                sb.Append("    ")
                  .Append(entry.Name)
                  .Append(" = ")
                  .Append(classMap[entry.Name].ToString(CultureInfo.InvariantCulture))
                  .Append(",\n");
            }
        }

        if (sb.Length > 0 && sb[^1] == '\n')
            sb.Length--;

        return sb.ToString();
    }

    private static string FormatUShortArray(ReadOnlySpan<int> values, string indent = "        ", int perLine = 16) {
        var sb = new StringBuilder(values.Length * 6);
        for (var i = 0; i < values.Length; i += perLine) {
            if (i > 0)
                sb.Append('\n');
            sb.Append(indent);
            var end = Math.Min(i + perLine, values.Length);
            for (var j = i; j < end; j++) {
                if (j > i)
                    sb.Append(", ");
                sb.Append(values[j].ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(',');
        }
        return sb.ToString();
    }

    private static string GenerateEnumCSharp(
        string templatePath,
        ClassSchema schema,
        Dictionary<string, byte> classMap
    ) {
        return RenderTemplate(templatePath, new Dictionary<string, string>(StringComparer.Ordinal) {
            ["UnicodeVersion"] = schema.UnicodeVersion,
            ["EnumMembers"] = FormatEnumMembers(schema, classMap),
        });
    }

    private static string GenerateTableCSharp(
        string templatePath,
        ClassSchema schema,
        int[] stage1,
        byte[] stage2,
        int uniqueBlockCount,
        bool nibblePacked,
        out int stage1Bytes
    ) {
        string stage1Header;
        string stage1Data;

        if (uniqueBlockCount <= 256) {
            stage1Header = "private static ReadOnlySpan<byte> Stage1 =>";
            stage1Data = FormatByteArrayFromInts(stage1);
            stage1Bytes = stage1.Length;
        } else {
            stage1Header = "private static readonly ushort[] Stage1 =";
            stage1Data = FormatUShortArray(stage1);
            stage1Bytes = stage1.Length * 2;
        }

        var totalBytes = stage1Bytes + stage2.Length;
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal) {
            ["UnicodeVersion"] = schema.UnicodeVersion,
            ["Stage1Length"] = stage1.Length.ToString(CultureInfo.InvariantCulture),
            ["BlockSize"] = BlockSize.ToString(CultureInfo.InvariantCulture),
            ["UniqueBlockCount"] = uniqueBlockCount.ToString(CultureInfo.InvariantCulture),
            ["TotalBytes"] = totalBytes.ToString("N0", CultureInfo.InvariantCulture),
            ["BlockShift"] = BlockShift.ToString(CultureInfo.InvariantCulture),
            ["BlockMask"] = string.Create(CultureInfo.InvariantCulture, $"0x{BlockMask:X2}"),
            ["Stage1Header"] = stage1Header,
            ["Stage1Data"] = stage1Data,
            ["Stage2Data"] = FormatByteArray(stage2),
        };

        if (nibblePacked) {
            tokens["PackedBlockSize"] = PackedNibbleBlockSize.ToString(CultureInfo.InvariantCulture);
            tokens["PackedBlockShift"] = PackedNibbleBlockShift.ToString(CultureInfo.InvariantCulture);
        }

        return RenderTemplate(templatePath, tokens);
    }

    private static string NormalizeCrlf(string text) => text.Replace("\r\n", "\n").Replace("\n", "\r\n");

    private static string RenderTemplate(string templatePath, IReadOnlyDictionary<string, string> tokens) {
        if (!File.Exists(templatePath))
            throw new FileNotFoundException($"Missing code template: {templatePath}", templatePath);

        var template = File.ReadAllText(templatePath, Encoding.UTF8);
        var usedKeys = new HashSet<string>(StringComparer.Ordinal);
        var rendered = TemplateTokenRegex().Replace(template, match => {
            var key = match.Groups[1].Value;
            if (!tokens.TryGetValue(key, out var value)) {
                throw new InvalidDataException(
                    $"Unknown placeholder '{{{{{key}}}}}' in template: {templatePath}");
            }

            usedKeys.Add(key);
            return value;
        });

        foreach (var key in tokens.Keys) {
            if (!usedKeys.Contains(key)) {
                throw new InvalidDataException(
                    $"Unused template token '{{{{{key}}}}}' when rendering: {templatePath}");
            }
        }

        return NormalizeCrlf(rendered);
    }

    private readonly struct BlockKey : IEquatable<BlockKey> {
        private readonly int _hash;
        public byte[] Bytes { get; }

        public BlockKey(byte[] bytes) {
            Bytes = bytes;
            var hc = new HashCode();
            hc.AddBytes(bytes);
            _hash = hc.ToHashCode();
        }

        public bool Equals(BlockKey other) => Bytes.AsSpan().SequenceEqual(other.Bytes);

        public override bool Equals(object? obj) => obj is BlockKey other && Equals(other);

        public override int GetHashCode() => _hash;
    }
}
