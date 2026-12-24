using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KotoText.UnicodeGen;

internal sealed class ClassSchema {
    [JsonPropertyName("unicodeVersion")]
    public string UnicodeVersion { get; set; } = string.Empty;

    [JsonPropertyName("groups")]
    public List<ClassGroupSchema> Groups { get; set; } = [];
}

internal sealed class ClassGroupSchema {
    [JsonPropertyName("comment")]
    public string? Comment { get; set; }

    [JsonPropertyName("entries")]
    public List<ClassEntrySchema> Entries { get; set; } = [];
}

internal sealed class ClassEntrySchema {
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("summary")]
    public List<string>? Summary { get; set; }
}

internal readonly record struct LoadedSchema(
    ClassSchema Schema,
    Dictionary<string, byte> ClassMap,
    string[] NamesByValue,
    string SourcePath
);

/// <summary>
/// Loads JSON class schemas and validates dense enum bijection and contiguous range invariants.
/// </summary>
internal static class SchemaLoader {
    private static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static LoadedSchema Load(string schemaPath, byte classMask, string requiredFallbackClass) {
        if (!File.Exists(schemaPath))
            throw new FileNotFoundException($"Missing schema JSON: {schemaPath}", schemaPath);

        var json = File.ReadAllText(schemaPath, Encoding.UTF8);
        var schema = JsonSerializer.Deserialize<ClassSchema>(json, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize schema: {schemaPath}");

        if (string.IsNullOrWhiteSpace(schema.UnicodeVersion))
            throw new InvalidDataException("Schema field 'unicodeVersion' must be non-empty.");
        if (schema.Groups is null || schema.Groups.Count == 0)
            throw new InvalidDataException("Schema field 'groups' must contain at least one group.");

        var (classMap, namesByValue) = BuildClassLookup(schema, classMask, requiredFallbackClass);
        return new LoadedSchema(schema, classMap, namesByValue, schemaPath);
    }

    public static void ValidateDenseBijection(
        Dictionary<string, byte> classMap,
        string[] namesByValue,
        byte classMask,
        string enumName
    ) {
        if (namesByValue.Length == 0 || namesByValue.Length > classMask + 1) {
            throw new InvalidOperationException(
                $"{enumName} count ({namesByValue.Length}) must be in [1, {classMask + 1}].");
        }

        for (var i = 0; i < namesByValue.Length; i++) {
            var name = namesByValue[i];
            if (!classMap.TryGetValue(name, out var mapped) || mapped != i) {
                throw new InvalidOperationException(
                    $"Non-contiguous enum value mapping for '{name}': expected {i}, got {mapped}.");
            }
        }
    }

    public static void AssertContiguousRange(
        Dictionary<string, byte> classMap,
        string[] namesByValue,
        string ruleName,
        string startName,
        string endName,
        string[] expectedMembers
    ) {
        if (!classMap.TryGetValue(startName, out var start))
            throw new InvalidDataException($"Schema invariant failed ({ruleName}): missing start class '{startName}'.");
        if (!classMap.TryGetValue(endName, out var end))
            throw new InvalidDataException($"Schema invariant failed ({ruleName}): missing end class '{endName}'.");
        if (start > end) {
            throw new InvalidDataException(
                $"Schema invariant failed ({ruleName}): '{startName}' ({start}) must precede '{endName}' ({end}).");
        }

        var actualSpan = namesByValue.AsSpan(start, end - start + 1);
        var expectedSet = new HashSet<string>(expectedMembers, StringComparer.Ordinal);
        var actualSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in actualSpan)
            actualSet.Add(name);

        if (actualSpan.Length != expectedMembers.Length || !actualSet.SetEquals(expectedSet)) {
            throw new InvalidDataException(
                $"Schema invariant failed ({ruleName}): range {startName}..{endName} contains " +
                $"[{string.Join(", ", actualSpan.ToArray())}], expected exact set [{string.Join(", ", expectedMembers)}].");
        }
    }

    private static (Dictionary<string, byte> ClassMap, string[] NamesByValue) BuildClassLookup(
        ClassSchema schema,
        byte classMask,
        string requiredFallbackClass
    ) {
        var classMap = new Dictionary<string, byte>(StringComparer.Ordinal);
        var names = new List<string>();

        foreach (var group in schema.Groups) {
            if (group.Entries is null)
                continue;

            foreach (var entry in group.Entries) {
                if (string.IsNullOrWhiteSpace(entry.Name))
                    throw new InvalidDataException("Encountered a schema entry with empty name.");
                if (names.Count > classMask) {
                    throw new InvalidOperationException(
                        $"Enum entry '{entry.Name}' at index {names.Count} exceeds class mask capacity ({classMask}).");
                }

                var value = (byte)names.Count;
                if (!classMap.TryAdd(entry.Name, value))
                    throw new InvalidDataException($"Duplicate enum entry '{entry.Name}' in schema JSON.");

                names.Add(entry.Name);
            }
        }

        if (!classMap.ContainsKey(requiredFallbackClass))
            throw new InvalidDataException($"Schema must define '{requiredFallbackClass}' as the fallback class.");

        return (classMap, names.ToArray());
    }
}
