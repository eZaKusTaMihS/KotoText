namespace KotoText.UnicodeGen.Generators;

/// <summary>
/// Validates and generates UAX #14 <c>LineBreakClass.g.cs</c> and <c>LineBreakTable.g.cs</c>.
/// </summary>
internal static class LineBreakGenerator {
    public const byte ClassMask = 0x3F;
    private const byte EastAsianBit = 0x40;
    private const byte ExtPictCnBit = 0x80;

    public static LoadedSchema LoadAndValidateSchema(string schemaPath) {
        var loaded = SchemaLoader.Load(schemaPath, ClassMask, "AL");
        SchemaLoader.ValidateDenseBijection(loaded.ClassMap, loaded.NamesByValue, ClassMask, "LineBreakClass");

        if (!loaded.ClassMap.TryGetValue("BK", out var bkVal) || bkVal != 0)
            throw new InvalidDataException("Schema invariant failed: 'BK' must have enum value 0 (required by <= NL checks).");

        // Verify every contiguous enum range relied on by LineBreakEnumerator.
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB4/LB5/LB6 mandatory breaks", "BK", "NL", ["BK", "CR", "LF", "NL"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB9 !CanAttachCm & prefix masks", "BK", "ZW", ["BK", "CR", "LF", "NL", "SP", "ZW"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB9 transparent", "ZWJ", "CM", ["ZWJ", "CM"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB12a/LB20a/LB21a hyphens", "HY", "HH", ["HY", "HH"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB13 closing/exclamation", "CL", "SY", ["CL", "CP", "EX", "SY"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB15b followers", "CL", "IS", ["CL", "CP", "EX", "SY", "IS"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB25 numeric followers", "SY", "PO", ["SY", "IS", "NU", "PR", "PO"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "Quotation marks", "QU", "QU_Pf", ["QU", "QU_Pi", "QU_Pf"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB27 Hangul", "JL", "H3", ["JL", "JV", "JT", "H2", "H3"]);
        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "LB23a ideographs/emoji", "ID", "EM", ["ID", "EB", "EM"]);

        return loaded;
    }

    public static async Task GenerateAsync(LoadedSchema loaded, UcdData ucd, GeneratorPaths paths) {
        Console.WriteLine(
            $"Loaded {loaded.NamesByValue.Length} LineBreakClass entries from {Path.GetRelativePath(paths.RepoRoot, loaded.SourcePath)} (Unicode {loaded.Schema.UnicodeVersion})");

        var (rawTable, extPictCnClasses) = BuildRawTable(ucd, loaded.ClassMap);
        ValidateCoverage(rawTable, loaded.NamesByValue);

        var stats = await TableEmitter.EmitByteTableAsync(
            loaded,
            rawTable,
            paths,
            "LineBreakClass.g.cs",
            "LineBreakTable.g.cs");

        var extPictSummary = string.Join(", ", extPictCnClasses.Select(kv => $"'{kv.Key}': {kv.Value}"));
        Console.WriteLine($"ExtPict_Cn source classes: {{{extPictSummary}}}");
        TableEmitter.PrintEmittedSummary(paths.RepoRoot, loaded.NamesByValue.Length, stats);
        PrintSamples(rawTable, loaded.NamesByValue);
    }

    private static (byte[] Table, Dictionary<string, int> ExtPictCnClasses) BuildRawTable(
        UcdData ucd,
        Dictionary<string, byte> classMap
    ) {
        var table = new byte[UcdData.CodePointCount];
        var extPictCnClasses = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var cp = 0; cp < UcdData.CodePointCount; cp++) {
            var cls = ucd.LineBreak[cp];
            var cat = ucd.GeneralCategories[cp];

            // Offline LB1 resolution.
            cls = cls switch {
                "AI" or "SG" or "XX" => "AL",
                "CJ" => "NS",
                "SA" => cat is "Mn" or "Mc" ? "CM" : "AL",
                "QU" when cat == "Pi" => "QU_Pi",
                "QU" when cat == "Pf" => "QU_Pf",
                _ => cls,
            };

            if (!classMap.TryGetValue(cls, out var classValue)) {
                throw new KeyNotFoundException(
                    $"LineBreak class '{cls}' at U+{cp:X4} is missing from LineBreakClasses.json");
            }

            var entry = classValue;
            if (ucd.EastAsianWide[cp])
                entry |= EastAsianBit;

            // LB30b: [\p{Extended_Pictographic}&\p{Cn}] packed as orthogonal bit 7 so true LB1 class (ID, AL, ...) is preserved.
            if (cat == "Cn" && ucd.ExtendedPictographic[cp]) {
                extPictCnClasses[cls] = extPictCnClasses.GetValueOrDefault(cls) + 1;
                entry |= ExtPictCnBit;
            }

            table[cp] = entry;
        }

        return (table, extPictCnClasses);
    }

    private static void ValidateCoverage(byte[] rawTable, string[] namesByValue) {
        var counts = new int[namesByValue.Length];
        const byte validMask = ClassMask | EastAsianBit | ExtPictCnBit;

        for (var cp = 0; cp < rawTable.Length; cp++) {
            var entry = rawTable[cp];
            if ((entry & ~validMask) != 0) {
                throw new InvalidOperationException(
                    $"Packed entry 0x{entry:X2} at U+{cp:X4} sets reserved bits outside 0x{validMask:X2}.");
            }

            var cls = entry & ClassMask;
            if (cls >= namesByValue.Length) {
                throw new InvalidOperationException(
                    $"Packed class value {cls} at U+{cp:X4} is out of enum range [0, {namesByValue.Length - 1}].");
            }

            var isMandatory = namesByValue[cls] is "BK" or "CR" or "LF" or "NL";
            if (isMandatory != IsHardcodedMandatoryBreak(cp)) {
                throw new InvalidDataException(
                    $"Mandatory break mismatch at U+{cp:X4} ({namesByValue[cls]}): " +
                    "update LineBreakTable.IsMandatoryBreak and LineBreakTable.MandatoryBreaks.");
            }

            counts[cls]++;
        }

        var unused = new List<string>();
        for (var i = 0; i < counts.Length; i++) {
            if (counts[i] == 0)
                unused.Add($"{namesByValue[i]} ({i})");
        }

        if (unused.Count > 0) {
            throw new InvalidDataException(
                $"Unused LineBreakClass entries with 0 mapped code points: {string.Join(", ", unused)}.");
        }
    }

    private static void PrintSamples(byte[] rawTable, string[] classNamesByValue) {
        (int Cp, string Label)[] samples = [
            (0x0041, "'A'"),
            (0x000A, "'\\n'"),
            (0x00A0, "NBSP"),
            (0x002D, "'-'"),
            (0x00AD, "SHY"),
            (0x2010, "HYPHEN"),
            (0x2013, "EN DASH"),
            (0x201C, "'“'"),
            (0x201D, "'”'"),
            (0x4E2D, "'中'"),
            (0x3002, "'。'"),
            (0x1F600, "😀"),
            (0x1F8FF, "Cn+ExtPict(AL)"),
            (0x1FA7D, "Cn+ExtPict(ID)"),
            (0x1FA77, "🩷"),
        ];

        Console.WriteLine("LineBreak sample verification:");
        foreach (var (cp, label) in samples) {
            var v = rawTable[cp];
            var clsName = classNamesByValue[v & ClassMask];
            var isEa = (v & EastAsianBit) != 0;
            var isExtPictCn = (v & ExtPictCnBit) != 0;
            Console.WriteLine($"  U+{cp:X4} ({label}): class={clsName}, isEastAsian={isEa}, isExtPictCn={isExtPictCn}");
        }
    }

    private static bool IsHardcodedMandatoryBreak(int cp) =>
        cp is '\n' or '\v' or '\f' or '\r' or '\u0085' or '\u2028' or '\u2029';
}
