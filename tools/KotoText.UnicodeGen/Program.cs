using System.Text;
using KotoText.UnicodeGen.Generators;

namespace KotoText.UnicodeGen;

/// <summary>
/// CLI entry point for generating UAX #14 (<c>LineBreak*</c>), UAX #29 (<c>GraphemeBreak*</c>),
/// and editor word-boundary (<c>WordCategory*</c>) lookup tables from Unicode UCD data files.
/// </summary>
internal static class Program {
    private static async Task<int> Main(string[] args) {
        Console.OutputEncoding = Encoding.UTF8;

        var allowDownload = true;
        var forceDownload = false;
        string? repoRootOverride = null;
        string? schemasDirOverride = null;
        string? templatesDirOverride = null;

        for (var i = 0; i < args.Length; i++) {
            switch (args[i]) {
                case "--no-download":
                    allowDownload = false;
                    break;
                case "--force-download":
                    forceDownload = true;
                    break;
                case "--repo-root" when i + 1 < args.Length:
                    repoRootOverride = args[++i];
                    break;
                case "--schemas-dir" when i + 1 < args.Length:
                    schemasDirOverride = args[++i];
                    break;
                case "--templates" when i + 1 < args.Length:
                    templatesDirOverride = args[++i];
                    break;
                case "-h":
                case "--help":
                    PrintUsage();
                    return 0;
                default:
                    await Console.Error.WriteLineAsync($"Unknown argument: {args[i]}");
                    PrintUsage();
                    return 2;
            }
        }

        var repoRoot = repoRootOverride is not null
            ? Path.GetFullPath(repoRootOverride)
            : FindRepoRoot();

        var toolDir = Path.Combine(repoRoot, "tools", "KotoText.UnicodeGen");
        var schemasDir = schemasDirOverride is not null
            ? Path.GetFullPath(schemasDirOverride)
            : toolDir;
        var lineBreakSchemaPath = Path.Combine(schemasDir, "LineBreakClasses.json");
        var graphemeSchemaPath = Path.Combine(schemasDir, "GraphemeBreakClasses.json");
        var wordCategorySchemaPath = Path.Combine(schemasDir, "WordCategories.json");
        var templatesDir = templatesDirOverride is not null
            ? Path.GetFullPath(templatesDirOverride)
            : Path.Combine(toolDir, "Templates");

        var lineBreakSchema = LineBreakGenerator.LoadAndValidateSchema(lineBreakSchemaPath);
        var graphemeSchema = GraphemeBreakGenerator.LoadAndValidateSchema(graphemeSchemaPath);
        var wordCategorySchema = WordCategoryGenerator.LoadAndValidateSchema(wordCategorySchemaPath);
        ValidateSharedUnicodeVersion(lineBreakSchema.Schema, graphemeSchema.Schema, wordCategorySchema.Schema);

        var ucdDir = Path.Combine(repoRoot, "data");
        var testDataDir = Path.Combine(repoRoot, "tests", "KotoText.Tests", "Data");
        var unicodeOutDir = Path.Combine(repoRoot, "src", "KotoText", "Unicode", "Generated");
        Directory.CreateDirectory(unicodeOutDir);

        var ucd = await UcdData.LoadAsync(
            ucdDir,
            testDataDir,
            lineBreakSchema.Schema.UnicodeVersion,
            allowDownload,
            forceDownload);

        var paths = new GeneratorPaths(repoRoot, templatesDir, unicodeOutDir);

        await LineBreakGenerator.GenerateAsync(lineBreakSchema, ucd, paths);
        Console.WriteLine();
        await GraphemeBreakGenerator.GenerateAsync(graphemeSchema, ucd, paths);
        Console.WriteLine();
        await WordCategoryGenerator.GenerateAsync(wordCategorySchema, ucd, paths);
        return 0;
    }

    private static string FindRepoRoot() {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory }) {
            var dir = new DirectoryInfo(start);
            while (dir is not null) {
                if (File.Exists(Path.Combine(dir.FullName, "KotoText.slnx")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }

        throw new DirectoryNotFoundException(
            "Could not locate repository root (KotoText.slnx). Pass --repo-root <path> explicitly.");
    }

    private static void PrintUsage() {
        Console.WriteLine("""
            Generate KotoText UAX #14 LineBreak, UAX #29 GraphemeBreak, and WordCategory enums and compressed lookup tables.

            Usage:
                dotnet run --project tools/KotoText.UnicodeGen
                dotnet run --project tools/KotoText.UnicodeGen -- --no-download
                dotnet run --project tools/KotoText.UnicodeGen -- --force-download
                dotnet run --project tools/KotoText.UnicodeGen -- --repo-root <path>
                dotnet run --project tools/KotoText.UnicodeGen -- --schemas-dir <path>
                dotnet run --project tools/KotoText.UnicodeGen -- --templates <path>
            """);
    }

    private static void ValidateSharedUnicodeVersion(
        ClassSchema lineBreak,
        ClassSchema grapheme,
        ClassSchema wordCategory
    ) {
        if (!string.Equals(lineBreak.UnicodeVersion, grapheme.UnicodeVersion, StringComparison.Ordinal)
            || !string.Equals(lineBreak.UnicodeVersion, wordCategory.UnicodeVersion, StringComparison.Ordinal)
        ) {
            throw new InvalidDataException(
                $"Unicode version mismatch between schemas: LineBreakClasses.json='{lineBreak.UnicodeVersion}', " +
                $"GraphemeBreakClasses.json='{grapheme.UnicodeVersion}', " +
                $"WordCategories.json='{wordCategory.UnicodeVersion}'.");
        }
    }
}
