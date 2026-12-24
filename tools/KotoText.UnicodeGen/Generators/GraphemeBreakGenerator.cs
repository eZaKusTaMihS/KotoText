namespace KotoText.UnicodeGen.Generators;

/// <summary>
/// Validates and generates UAX #29 <c>GraphemeBreakClass.g.cs</c> and <c>GraphemeBreakTable.g.cs</c>.
/// </summary>
internal static class GraphemeBreakGenerator {
    public const byte ClassMask = 0x0F;
    private const int InCbShift = 4;
    private const byte InCbMask = 0x30;
    private const byte ExtPictBit = 0x40;

    public static LoadedSchema LoadAndValidateSchema(string schemaPath) {
        var loaded = SchemaLoader.Load(schemaPath, ClassMask, "Other");
        SchemaLoader.ValidateDenseBijection(loaded.ClassMap, loaded.NamesByValue, ClassMask, "GraphemeBreakClass");

        if (!loaded.ClassMap.TryGetValue("Other", out var otherVal) || otherVal != 0)
            throw new InvalidDataException("Schema invariant failed: 'Other' must have enum value 0.");

        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "GB3/GB4/GB5 controls", "CR", "Control", ["CR", "LF", "Control"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "GB9/GB9a extenders", "Extend", "SpacingMark", ["Extend", "ZWJ", "SpacingMark"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "GB6 Hangul L followers", "L", "LVT", ["L", "V", "LV", "LVT"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "GB6/GB7/GB8 Hangul", "L", "T", ["L", "V", "LV", "LVT", "T"]);

        return loaded;
    }

    public static async Task GenerateAsync(LoadedSchema loaded, UcdData ucd, GeneratorPaths paths) {
        Console.WriteLine(
            $"Loaded {loaded.NamesByValue.Length} GraphemeBreakClass entries from {Path.GetRelativePath(paths.RepoRoot, loaded.SourcePath)} (Unicode {loaded.Schema.UnicodeVersion})");

        var rawTable = BuildRawTable(ucd, loaded.ClassMap);
        ValidateCoverage(rawTable, loaded.NamesByValue);

        var stats = await TableEmitter.EmitByteTableAsync(
            loaded,
            rawTable,
            paths,
            "GraphemeBreakClass.g.cs",
            "GraphemeBreakTable.g.cs");

        TableEmitter.PrintEmittedSummary(paths.RepoRoot, loaded.NamesByValue.Length, stats);
        PrintSamples(rawTable, loaded.NamesByValue);
    }

    private static byte[] BuildRawTable(UcdData ucd, Dictionary<string, byte> classMap) {
        var table = new byte[UcdData.CodePointCount];
        for (var cp = 0; cp < UcdData.CodePointCount; cp++) {
            var cls = ucd.GraphemeBreak[cp];
            if (!classMap.TryGetValue(cls, out var classValue)) {
                throw new KeyNotFoundException(
                    $"GraphemeBreak class '{cls}' at U+{cp:X4} is missing from GraphemeBreakClasses.json");
            }

            var entry = (byte)(classValue | (ucd.IndicConjunctBreak[cp] << InCbShift));
            if (ucd.ExtendedPictographic[cp])
                entry |= ExtPictBit;

            table[cp] = entry;
        }

        return table;
    }

    private static void ValidateCoverage(byte[] rawTable, string[] namesByValue) {
        var counts = new int[namesByValue.Length];
        var inCbCounts = new int[4];
        const byte validMask = ClassMask | InCbMask | ExtPictBit;

        for (var cp = 0; cp < rawTable.Length; cp++) {
            var entry = rawTable[cp];
            if ((entry & ~validMask) != 0) {
                throw new InvalidOperationException(
                    $"Packed grapheme entry 0x{entry:X2} at U+{cp:X4} sets reserved bits outside 0x{validMask:X2}.");
            }

            var cls = entry & ClassMask;
            if (cls >= namesByValue.Length) {
                throw new InvalidOperationException(
                    $"Packed grapheme class value {cls} at U+{cp:X4} is out of enum range [0, {namesByValue.Length - 1}].");
            }

            counts[cls]++;
            inCbCounts[(entry & InCbMask) >> InCbShift]++;
        }

        var unused = new List<string>();
        for (var i = 0; i < counts.Length; i++) {
            if (counts[i] == 0)
                unused.Add($"{namesByValue[i]} ({i})");
        }

        if (unused.Count > 0) {
            throw new InvalidDataException(
                $"Unused GraphemeBreakClass entries with 0 mapped code points: {string.Join(", ", unused)}.");
        }

        for (var i = 0; i < inCbCounts.Length; i++) {
            if (inCbCounts[i] == 0)
                throw new InvalidDataException($"Unused InCB value {i} with 0 mapped code points.");
        }
    }

    private static void PrintSamples(byte[] rawTable, string[] classNamesByValue) {
        string[] inCbNames = ["None", "Consonant", "Extend", "Linker"];
        (int Cp, string Label)[] samples = [
            (0x0041, "'A'"),
            (0x000D, "'\\r'"),
            (0x000A, "'\\n'"),
            (0x0308, "COMBINING DIAERESIS"),
            (0x200C, "ZWNJ"),
            (0x200D, "ZWJ"),
            (0x0915, "DEVANAGARI KA"),
            (0x094D, "DEVANAGARI VIRAMA"),
            (0x1CF5, "VEDIC JIHVAMULIYA"),
            (0x1F1FA, "RI U"),
            (0x1F600, "😀"),
            (0xAC00, "Hangul LV"),
            (0xAC01, "Hangul LVT"),
        ];

        Console.WriteLine("GraphemeBreak sample verification:");
        foreach (var (cp, label) in samples) {
            var v = rawTable[cp];
            var clsName = classNamesByValue[v & ClassMask];
            var inCbName = inCbNames[(v & InCbMask) >> InCbShift];
            var isExtPict = (v & ExtPictBit) != 0;
            Console.WriteLine($"  U+{cp:X4} ({label}): class={clsName}, inCB={inCbName}, isExtPict={isExtPict}");
        }
    }
}
