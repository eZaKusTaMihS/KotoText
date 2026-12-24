namespace KotoText.UnicodeGen.Generators;

/// <summary>
/// Validates and generates editor word-boundary <c>WordCategory.g.cs</c> and <c>WordCategoryTable.g.cs</c>.
/// </summary>
internal static class WordCategoryGenerator {
    public const byte CategoryMask = 0x0F;

    public static LoadedSchema LoadAndValidateSchema(string schemaPath) {
        var loaded = SchemaLoader.Load(schemaPath, CategoryMask, "Punctuation");
        SchemaLoader.ValidateDenseBijection(loaded.ClassMap, loaded.NamesByValue, CategoryMask, "WordCategory");

        if (!loaded.ClassMap.TryGetValue("Punctuation", out var punctVal) || punctVal != 0)
            throw new InvalidDataException("Schema invariant failed: 'Punctuation' must have enum value 0.");

        SchemaLoader.AssertContiguousRange(loaded.ClassMap, loaded.NamesByValue, "Japanese kana categories", "Hiragana", "KanaExtend", ["Hiragana", "Katakana", "KanaExtend"]);

        return loaded;
    }

    public static async Task GenerateAsync(LoadedSchema loaded, UcdData ucd, GeneratorPaths paths) {
        Console.WriteLine(
            $"Loaded {loaded.NamesByValue.Length} WordCategory entries from {Path.GetRelativePath(paths.RepoRoot, loaded.SourcePath)} (Unicode {loaded.Schema.UnicodeVersion})");

        var rawTable = BuildRawTable(ucd, loaded.ClassMap);
        ValidateCoverage(rawTable, loaded.NamesByValue);

        var stats = await TableEmitter.EmitNibbleTableAsync(
            loaded,
            rawTable,
            paths,
            "WordCategory.g.cs",
            "WordCategoryTable.g.cs");

        TableEmitter.PrintEmittedSummary(paths.RepoRoot, loaded.NamesByValue.Length, stats);
        PrintSamples(rawTable, loaded.NamesByValue);
    }

    private static byte[] BuildRawTable(UcdData ucd, Dictionary<string, byte> categoryMap) {
        var punctuation = categoryMap["Punctuation"];
        var lineBreak = categoryMap["LineBreak"];
        var whitespace = categoryMap["Whitespace"];
        var word = categoryMap["Word"];
        var ideograph = categoryMap["Ideograph"];
        var hiragana = categoryMap["Hiragana"];
        var katakana = categoryMap["Katakana"];
        var kanaExtend = categoryMap["KanaExtend"];
        var hangul = categoryMap["Hangul"];
        var emoji = categoryMap["Emoji"];
        var inlineObject = categoryMap["Object"];

        var table = new byte[UcdData.CodePointCount];
        for (var cp = 0; cp < UcdData.CodePointCount; cp++) {
            var cat = ucd.GeneralCategories[cp];
            byte entry;
            if (ucd.LineBreak[cp] is "BK" or "CR" or "LF" or "NL") {
                entry = lineBreak;
            } else if (cp == '\t' || cat == "Zs") {
                entry = whitespace;
            } else if (cp == 0xFFFC) {
                entry = inlineObject;
            } else if ((ucd.ExtendedPictographic[cp] && cat == "So") || ucd.GraphemeBreak[cp] == "RI") {
                entry = emoji;
            } else if (IsWordFormingGeneralCategory(cat)) {
                var script = ucd.Scripts[cp];
                var scx = ucd.ScriptExtensions[cp];
                if (script == "Han" || scx == "Hani") {
                    entry = ideograph;
                } else if (script == "Hiragana") {
                    entry = hiragana;
                } else if (script == "Katakana") {
                    entry = katakana;
                } else if (scx == "Hira Kana") {
                    entry = kanaExtend;
                } else if (script == "Hangul") {
                    entry = hangul;
                } else {
                    entry = word;
                }
            } else {
                entry = punctuation;
            }

            table[cp] = entry;
        }

        return table;
    }

    private static bool IsWordFormingGeneralCategory(string gc) =>
        gc is "Lu" or "Ll" or "Lt" or "Lm" or "Lo" or "Nd" or "Nl" or "No" or "Pc" or "Mn" or "Mc";

    private static void ValidateCoverage(byte[] rawTable, string[] namesByValue) {
        var counts = new int[namesByValue.Length];

        for (var cp = 0; cp < rawTable.Length; cp++) {
            var entry = rawTable[cp];
            if ((entry & ~CategoryMask) != 0) {
                throw new InvalidOperationException(
                    $"WordCategory entry 0x{entry:X2} at U+{cp:X4} exceeds 4-bit nibble mask 0x{CategoryMask:X2}.");
            }

            if (entry >= namesByValue.Length) {
                throw new InvalidOperationException(
                    $"WordCategory value {entry} at U+{cp:X4} is out of enum range [0, {namesByValue.Length - 1}].");
            }

            counts[entry]++;
        }

        var unused = new List<string>();
        for (var i = 0; i < counts.Length; i++) {
            if (counts[i] == 0)
                unused.Add($"{namesByValue[i]} ({i})");
        }

        if (unused.Count > 0) {
            throw new InvalidDataException(
                $"Unused WordCategory entries with 0 mapped code points: {string.Join(", ", unused)}.");
        }
    }

    private static void PrintSamples(byte[] rawTable, string[] categoryNamesByValue) {
        (int Cp, string Label)[] samples = [
            (0x0041, "'A'"),
            (0x005F, "'_'"),
            (0x0020, "' '"),
            (0x0009, "'\\t'"),
            (0x000A, "'\\n'"),
            (0x2028, "LINE SEPARATOR"),
            (0x3000, "IDEOGRAPHIC SPACE"),
            (0x4E2D, "'中'"),
            (0x3005, "'々'"),
            (0x3006, "'〆'"),
            (0x3007, "'〇'"),
            (0x323B0, "CJK Ext J"),
            (0x3042, "'あ'"),
            (0x309B, "'゛' (Sk)"),
            (0x30A2, "'ア'"),
            (0x30FB, "'・'"),
            (0x30FC, "'ー'"),
            (0xFF70, "'ｰ'"),
            (0x31F0, "'ㇰ'"),
            (0xAC00, "'가' (Hangul)"),
            (0x1100, "Hangul Jamo L"),
            (0x3260, "Circled Hangul (So)"),
            (0x1F600, "😀"),
            (0x1F1FA, "RI U"),
            (0xFFFC, "OBJ"),
            (0x200B, "ZWSP"),
        ];

        Console.WriteLine("WordCategory sample verification:");
        foreach (var (cp, label) in samples)
            Console.WriteLine($"  U+{cp:X4} ({label}): category={categoryNamesByValue[rawTable[cp]]}");
    }
}
