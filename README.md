# KotoText

[![NuGet](https://img.shields.io/nuget/v/KotoText.svg)](https://www.nuget.org/packages/KotoText)
![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://github.com/eZaKusTaMihS/KotoText/blob/master/LICENSE)

Pure C# text layout and editing kernel for .NET 10, built for custom game engines, self-drawn GUIs, and interactive editors that bring their own font rasterizer and renderer.

![KotoText Showcase](https://raw.githubusercontent.com/eZaKusTaMihS/KotoText/master/assets/showcase.gif)

*This showcase is written and recorded in a separate host engine and differs from the standalone sample (see [Interactive Sample](#interactive-sample) for details).*

## Core Features
- **Zero dependencies and Trim & NativeAOT ready.** Depends only on the .NET BCL, with no reflection or runtime code generation.
- **Bundled Unicode 18.0.0 data.** Grapheme, line-break, and word-boundary tables are compiled in, so results don't change with the host's ICU version.
- **Bring your own font backend.** Layout reads glyph metrics through a custom font provider and returns read-only geometry, while drawing stays on your side.
- **0 B heap allocation in steady state.** Rebuilding a reused layout, geometry queries, typing, undo/redo, and IME updates don't allocate.

## Scope & Non-Goals
### In Scope
#### Unicode & Line Breaking
- Unicode 18.0.0 UAX #29 extended grapheme clusters
- Unicode 18.0.0 UAX #14 line breaking (LB1–LB31)
- Category-based word boundaries for word navigation and double-click selection
- Safe handling of malformed UTF-16 lone surrogates

#### Layout & Rendering Output
- Plain-text fast path and multi-style rich-text runs
- Inline placeholder objects with baseline, top, center, or bottom alignment
- Shared-baseline line metrics and horizontal/vertical alignment
- Merged underline and strikethrough geometry
- Line wrapping, tab stops, clipping, and customizable ellipsis truncation
- Single-pass batched runs and per-glyph positions via a custom font metrics provider

#### Geometry Queries
- Hit testing with grapheme midpoint snapping and custom run tags
- Caret rectangles with soft-wrap affinity
- Multi-line selection rectangles

#### Plain-Text Editing & IME
- Selection and grapheme, word, line, and document navigation
- Single-line mode and grapheme or UTF-16 length limits
- Bounded undo/redo with time-window coalescing and nested edit groups
- Platform-agnostic IME composition with target-clause tracking, cancel rollback, and candidate-window anchoring

### Non-Goals
- OpenType GSUB/GPOS complex shaping (e.g., Arabic shaping, Indic glyph reordering)
- UAX #9 BiDi visual reordering
- Dictionary-based line breaking (e.g., Thai, Myanmar)
- Markup parsers (BBCode, XML, HTML, Markdown) and WYSIWYG rich-text editing
- Knuth-Plass multi-line breaking, full justification, and visible end-of-line hyphen synthesis for `U+00AD`
- Font file parsing, glyph rasterization, texture atlases, and GPU draw calls
- Implicit DPI scaling, system clocks, clipboard access, and OS window/IME bindings

## Requirements & Installation
KotoText targets .NET 10 (`net10.0`) with zero external dependencies.

Install via the .NET CLI:
```bash
dotnet add package KotoText
```

Or add a package reference directly to your `.csproj`:
```xml
<PackageReference Include="KotoText" Version="0.1.0" />
```

## Quick Start
### 1. Adapt Your Font Backend (Implementing `IFontMetricsProvider`)
Use a `readonly struct` when possible so that generic `in TProvider` calls avoid boxing.
```csharp
using KotoText;

// Suppose your host has a FontBank that indexes fonts with FontId
readonly struct HostFontProvider(FontBank fonts) : IFontMetricsProvider {
    public FontMetrics GetFontMetrics(FontId font, float pxSize) {
        var face = fonts.GetFace(font);
        // OpenType/FreeType Y-up convention: Ascent > 0, Descent < 0
        return new FontMetrics(
            Ascent: face.GetAscent(pxSize),
            Descent: face.GetDescent(pxSize),
            LineGap: face.GetLineGap(pxSize),
            LineHeight: face.GetLineHeight(pxSize)
        );
    }

    public Glyph ResolveGlyph(FontId font, float pxSize, int codepoint, FontId prevFont, uint prevGlyphIndex) {
        // Walk your fallback chain and return the font that actually owns the glyph
        var (resolvedFont, glyphIndex, advance) = fonts.ResolveWithFallback(font, pxSize, codepoint);
        var kerning = prevGlyphIndex != 0 && resolvedFont == prevFont
            ? fonts.GetKerning(resolvedFont, pxSize, prevGlyphIndex, glyphIndex)
            : 0f;
        return new Glyph(resolvedFont, glyphIndex, advance, kerning);
    }

    public float GetTabAdvance(FontId font, float pxSize) => fonts.GetSpaceAdvance(font, pxSize) * 4f;
}
```

### 2. Render a Rich-Text Widget
For plain text, call `layout.Build(textSpan, in style, in options, in provider)` directly.
For mixed styles or inline icons, reuse a `TextLayoutBuilder`.
```csharp
var provider = new HostFontProvider(fontBank);
var builder = new TextLayoutBuilder();
var layout = new TextLayout();

var bodyStyle = new TextStyle(FontId.Default, 16f, TextColor.FromRgba32(0xFFFFFFFF));
var linkStyle = bodyStyle with {
    Color = TextColor.FromRgba32(0x66AAFFFF),
    Decorations = TextDecorations.Underline,
    UserTag = 1 // host-defined link ID
};
var icon = new InlineObject(Id: 42, Width: 16f, Height: 16f, Alignment: InlineVerticalAlignment.Center);
var options = TextLayoutOptions.Default with {
    MaxWidth = 280f,
    MaxLines = 3,
    Overflow = TextOverflow.Ellipsis
};

builder.Clear();
builder.Append("Press ", in bodyStyle)
       .AppendInline(in icon, in bodyStyle)
       .Append(" to open ", in bodyStyle)
       .Append("Settings", in linkStyle);

layout.Build(builder, in options, in provider);

// Draw runs (already split by resolved fallback font and style)
foreach (ref readonly var run in layout.Runs) {
    if (run.IsInlineObject) {
        DrawIcon(run.InlineObjectId, run.X, run.Top, run.Width, run.Height);
        continue;
    }

    // Glyph-atlas / SDF backend: emit quads directly without re-decoding UTF-16
    foreach (ref readonly var g in layout.Glyphs.Slice(run.GlyphStart, run.GlyphCount))
        DrawGlyphQuad(g.ResolvedFont, run.FontSize, g.GlyphIndex, g.X, g.BaselineY, run.Color);

    // Whole-string texture cache backend: use layout.GetRunText(in run) when !run.HasLetterSpacing
}

// Draw merged underline and strikethrough rectangles
foreach (ref readonly var dec in layout.Decorations)
    DrawRect(dec.X, dec.Y, dec.Width, dec.Thickness, dec.Color);

// Pointer hit-testing for clickable links
HitTestResult hit = layout.HitTest(mouseX, mouseY);
if (hit.IsInsideText && hit.UserTag == 1)
    OpenSettings();
```

### 3. Drive an Editable Box with IME
`TextEditorState` owns the buffer, selection, undo stack, and IME pre-edit state.
Rebuild `TextLayout` only when `Version` changes;
when only `SelectionVersion` changes, query caret and selection geometry from the existing layout.
```csharp
using KotoText;

var editor = new TextEditorState();
var imeStyle = bodyStyle with { Decorations = TextDecorations.Underline };
ulong lastTextVersion = ulong.MaxValue;

// Feed host input events (keyboard, pointer, OS IME)
editor.InsertText("Hello ", timestampMs: 100);
editor.UpdateComposition("にほんご", cursorOffset: 4, targetStart: 0, targetLength: 4);

// Rebuild layout only when text or IME composition changed
if (editor.Version != lastTextVersion) {
    var text = editor.DisplayText;
    var comp = editor.Composition;
    if (comp.IsActive) {
        builder.Clear();
        builder.Append(text[..comp.Start], in bodyStyle)
               .Append(text.Slice(comp.Start, comp.Length), in imeStyle)
               .Append(text[comp.End..], in bodyStyle);
        layout.Build(builder, in bodyStyle, in options, in provider); // bodyStyle supplies empty-text caret height
    } else {
        layout.Build(text, in bodyStyle, in options, in provider);
    }

    lastTextVersion = editor.Version;
}

// Draw selection highlights and caret without rebuilding layout
// At most one rect per visual line: layout.Lines.Length is always enough (32 covers MaxLines = 3 here)
Span<TextRect> selRects = stackalloc TextRect[32];
int selCount = layout.GetSelectionRects(editor.Selection.Start, editor.Selection.End, selRects);
for (int i = 0; i < selCount; i++)
    DrawRect(selRects[i].X, selRects[i].Y, selRects[i].Width, selRects[i].Height, selectionColor);

TextRect caret = layout.GetCaretRect(editor.Selection.Active, editor.Selection.Affinity);
DrawRect(caret.X, caret.Y, caret.Width, caret.Height, caretColor);

// Anchor the OS IME candidate window (e.g. SDL_SetTextInputArea / Win32 TSF)
TextRect imeAnchor = editor.GetImeTargetRect(layout);
SetOsImeArea(imeAnchor);
```

## Interactive Sample
A self-contained sample using [`ppy.SDL3-CS`](https://github.com/ppy/SDL3-CS) and [`StbTrueTypeNext`](https://github.com/StbSharp/StbTrueTypeNext) (sample-only dependencies; the `KotoText` package itself stays dependency-free) lives under [`samples/KotoText.Samples.Sdl3`](https://github.com/eZaKusTaMihS/KotoText/tree/master/samples/KotoText.Samples.Sdl3). It demonstrates a zero-boxing `IFontMetricsProvider` adapter over system fonts, glyph texture caching, a draggable `MaxWidth` guide with live `0 B` rebuild allocation reporting, clickable `HitTest` links, inline badges, and a multi-line editor wired to native OS IME.

```bash
dotnet run --project samples/KotoText.Samples.Sdl3
```

Pass `--font` (repeatable) to prepend custom `.ttf`/`.otf`/`.ttc` files ahead of system font fallbacks:

```bash
dotnet run --project samples/KotoText.Samples.Sdl3 -- --font path/to/font.ttf
```

## Integration Notes
### Font Backends & Coordinates
`FontMetrics` uses the OpenType/FreeType Y-up sign convention (`Ascent > 0`, `Descent < 0`, `UnderlinePosition < 0`, `StrikethroughPosition > 0`), while layout geometry (`TextLine`, `PositionedRun`, `PositionedGlyph`, `DecorationSegment`, `TextRect`) is Y-down from `(0, 0)`. Each decoration field falls back to a layout-derived default on its own: a thickness when `<= 0`, a position only when `0`, so negative underline positions are used as given.

- **`stb_truetype` (`StbTrueTypeSharp` / `StbTrueTypeNext`)**: Scale `stbtt_GetFontVMetrics` by `stbtt_ScaleForMappingEmToPixels` (`descent` is already negative) so `pxSize` means the em size, as in FreeType; `stbtt_ScaleForPixelHeight` fits `ascent - descent` instead and renders smaller at the same `pxSize`. Map `ResolveGlyph` to `stbtt_FindGlyphIndex`, `stbtt_GetGlyphHMetrics`, and `stbtt_GetGlyphKernAdvance`.
- **FreeType (`FreeTypeSharp`)**: Divide `FT_Size_Metrics` `26.6` fixed-point values by `64f` (`descender` is already negative). Underline metrics live on `FT_Face` in font units, so convert them with `FT_MulFix(underline_position, y_scale) / 64f`; strikethrough is only in the OS/2 table, and leaving it at `0` uses the fallback. Map `ResolveGlyph` to `FT_Get_Char_Index`, `FT_Load_Glyph`, and `FT_Get_Kerning`.
- **Prebaked SDF / MSDF / BMFont atlases** (e.g., `msdf-atlas-gen`): Read precomputed vertical metrics, glyph advances, and kerning pairs directly from memory tables with no runtime rasterizer.

KotoText applies no implicit DPI scaling. If your rasterizer quantizes font sizes or advances to integer pixels, run `TextLayout.Build` in quantized raster-pixel units (`logicalSize * rasterScale`) and scale output geometry back by `1f / rasterScale` so wrap breaks match rendered glyph widths. Scale every length input the same way, not just the font size: `MaxWidth`, `MaxHeight`, `LineSpacing`, `LetterSpacing`, and inline object sizes.

### Rendering Paths (Glyph Atlas vs. String Cache)
- **Glyph-atlas / SDF / MSDF renderers** (OpenGL, Vulkan, Direct3D, Veldrid, Silk.NET, MonoGame, SDL_GPU): Iterate `layout.Runs` and `layout.Glyphs.Slice(run.GlyphStart, run.GlyphCount)` to emit quads from `(glyph.ResolvedFont, glyph.GlyphIndex, glyph.X, glyph.BaselineY)` and `run.Color`. No second UTF-16 decode, fallback lookup, or kerning lookup is needed.
- **Whole-string texture caches** (Skia, Direct2D, SDL_ttf): Iterate `layout.Runs` and pass `layout.GetRunText(in run)` with `run.Font` (already the resolved fallback font) and `run.FontSize`; this also covers synthesized ellipsis runs. Fall back to `Glyphs` when `run.HasLetterSpacing` is `true`. The renderer's own advances and kerning must match your provider, or drawn text drifts away from carets and hit-test results. Use `Dictionary<string, TValue>.GetAlternateLookup<ReadOnlySpan<char>>()` so cache hits do not allocate a `string` key.
- Tabs (`\t`) and soft hyphens (`U+00AD`) emit cluster entries without glyphs and split surrounding runs, preventing run-level renderers from mispositioning tabs or drawing invisible soft hyphens.

### Use `.Default`, Not `default`
Always initialize options from `TextLayoutOptions.Default`, `TextEditorOptions.Default`, `TextEditorOptions.SingleLineDefault`, or a parameterless constructor (`new TextLayoutOptions()`), rather than `default(...)`. A zero-initialized `TextLayoutOptions` sets `MaxWidth` and `MaxHeight` to `0` and `EllipsisText` to `null` (no ellipsis). A zero-initialized `TextEditorOptions` sets `MaxUndoSteps` and `MaxUndoCharBudget` to `0` (disabling undo) and `CoalesceWindowMs` to `0` (every keystroke becomes its own undo step).

### Buffer Lifetimes & Explicit Data Flow
- `TextLayout` mirrors input text internally, so temporary `ReadOnlySpan<char>` inputs and `TextLayoutBuilder` instances can be released or cleared right after `Build` returns. All `ReadOnlySpan<T>` views returned by `TextLayout` or `TextEditorState` stay valid until the next `Build` or mutation.
- `TextEditorState` never triggers layout behind the scenes. Rebuild `TextLayout` when `Version` changes, and re-query caret or selection geometry when only `SelectionVersion` changes.
- When building editable views with `TextLayoutBuilder` (for syntax highlighting or IME underlines), use `layout.Build(builder, in emptyStyle, in options, in provider)` so an empty buffer still produces a valid caret height.

### IME Lifecycle & Fail-Fast Contract
- Common OS event mapping (e.g., SDL3): `SDL_EVENT_TEXT_EDITING` → `UpdateComposition`, `SDL_EVENT_TEXT_INPUT` → `CommitComposition`, and `SDL_SetTextInputArea` ← `GetImeTargetRect(layout)`. In SDL3, set `SDL_SetHint(SDL_HINT_IME_IMPLEMENTED_UI, "composition")` before `SDL_Init` so SDL delivers `SDL_EVENT_TEXT_EDITING` for inline pre-edit rendering while leaving the native candidate window anchored to `SDL_SetTextInputArea`. SDL reports UTF-8 text with `start` / `length` counted in code points (`-1` when unset), so decode the text to UTF-16 and convert both offsets to UTF-16 indices; otherwise they drift after any supplementary-plane character such as an emoji. Without an active composition, `CommitComposition` inserts the text as plain typing, so every `SDL_EVENT_TEXT_INPUT` can go through it.
- While `editor.Composition.IsActive` is `true`, regular edits, `SetText`/`Clear`, navigation, selection changes, edit groups, `Undo`/`Redo`, and `ClearUndoHistory` throw `InvalidOperationException`. Before handling clicks, focus loss, or shortcuts, call `CommitComposition` or `CancelComposition` and notify the OS IME. To keep the pre-edit text on focus loss, pass its slice back directly: `var c = editor.Composition; editor.CommitComposition(editor.DisplayText.Slice(c.Start, c.Length));`.
- Pre-edit text skips `MaxLength` so multi-keystroke input (such as Pinyin or Kana) still works near the limit; `MaxLength` is enforced on `CommitComposition`, restoring the pre-composition text and selection if non-empty input is rejected.

### Thread Safety
Unicode lookups and the stateless helpers (`GraphemeUtils` and `LineBreakEnumerator` in `KotoText.Unicode`, `WordBoundaryUtils` in `KotoText`) are thread-safe. `TextLayout`, `TextLayoutBuilder`, and `TextEditorState` are mutable single-threaded instances; separate instances can be used concurrently on different threads.

## Conformance & Benchmarks
### Unicode 18.0.0 Conformance
- **UAX #14 (`LineBreakTest.txt`)**: 19,346 / 19,346 official test cases passed.
- **UAX #29 (`GraphemeBreakTest.txt`)**: 853 / 853 official test cases passed (forward and backward checks).
- **Table footprint**: ~88.4 KB total embedded in assembly as static `ReadOnlySpan<byte>` data (line break: 36,224 B, grapheme break: 29,824 B, word category: 24,512 B), with no startup decoding or heap allocation.
- **Allocation & Fuzz Tests**: Unit tests assert `0 B` steady-state allocations via `GC.GetAllocatedBytesForCurrentThread()` across Unicode scanning, reused layout rebuilds, geometry queries, and editor/undo/IME operations, alongside property-based fuzz suites.

### Benchmarks
Measured on an Intel Core i7-12700H (.NET 10.0.12, X64 RyuJIT x86-64-v3, BenchmarkDotNet v0.15.8).
Times are mean per reported operation (`1 ms = 1,000 μs = 1,000,000 ns`); `Allocated` is managed heap allocation per operation (`1 KB = 1,024 B`, `1 MB = 1,024 KB`).
Layout benchmarks use an in-memory mock `IFontMetricsProvider` (`BenchFontProvider`), so real host timings also include your font backend's lookup cost.

#### Typical UI, Queries & Editing
| Benchmark | Workload | Mean | Allocated |
| :--- | :--- | ---: | ---: |
| `Build_ShortLabel_NoWrap` | 31-char UI label, no wrap | 1.16 μs | 0 B |
| `Build_English_Wrap320` | 721-char English paragraph, 320px wrap (reused) | 36.02 μs | 0 B |
| `Build_English_Wrap320_Cold` | Same input with a fresh `new TextLayout()` | 40.70 μs | 49.6 KB |
| `Build_CjkMixed_Wrap320` | 383-char CJK/Latin mixed, 320px wrap | 21.09 μs | 0 B |
| `Build_RichText_Wrap320` | Mixed styles, decorations, inline objects, 320px wrap | 17.50 μs | 0 B |
| `HitTest` | Single point query (mean of 8 probes) | 20.1 ns | 0 B |
| `GetCaretRect` | Single caret rect lookup (mean of 8 probes) | 11.1 ns | 0 B |
| `GetSelectionRects_10Lines` | Single selection query spanning 10 lines | 70.1 ns | 0 B |
| `Typing_Coalesced16_AndBackspace16` | Full 32-edit burst (16 coalesced inserts + 16 backspaces) | 882.5 ns | 0 B |
| `Ime_Update4_Commit_AndUndo` | Full IME session (4 pre-edit updates + commit + undo) | 63.2 ns | 0 B |
| `GraphemeForward_English` vs. `StringInfo` | 721-char forward grapheme scan | 0.70 μs vs. 11.55 μs | 0 B |

#### Large-Document Scaling (Dense CJK Monologue)
Uses `benchmarks/KotoText.Benchmarks/Data/dense_cjk_monologue.txt` (5,970 UTF-16 chars of CJK punctuation, mixed Latin/Kana/numbers, and emoji): a single unrepeated slice at 5,000 chars, repeated with `\n\n` at 20,000 and 50,000 chars (~100 KB).

| Benchmark | Workload | 5K chars | 20K chars | 50K chars | Allocated |
| :--- | :--- | ---: | ---: | ---: | ---: |
| `LineBreak_LargeCjk` | UAX #14 full scan | 60.55 μs | 241.45 μs | 568.59 μs | 0 B |
| `GraphemeForward_LargeCjk` | UAX #29 scan (vs. `StringInfo`) | 19.38 μs (80.12 μs) | 81.77 μs (302.60 μs) | 213.48 μs (899.31 μs) | 0 B |
| `Layout_Cjk_Wrap320_Reuse` | 320px wrap, reused layout | 315.33 μs | 1.18 ms | 3.44 ms | 0 B |
| `Layout_Cjk_Wrap800_Reuse` | 800px wrap, reused layout | 321.24 μs | 1.22 ms | 3.26 ms | 0 B |
| `Layout_Cjk_Wrap800_Cold` | 800px wrap, `new TextLayout()` | 350.27 μs | 1.46 ms | 3.70 ms | 422 KB / 1.65 MB / 4.47 MB |
| `Layout_MaxLines3_Ellipsis` | 320px, `MaxLines = 3` + ellipsis | 4.59 μs | 5.49 μs | 6.92 μs | 0 B |
| `Query_HitTest` | Single point query (mean of 8 probes) | 20.7 ns | 23.5 ns | 27.1 ns | 0 B |
| `Editor_MidDoc_Keystroke`* | Mid-doc edit (mean of 1 insert + 1 backspace) | 77.8 ns | 2.38 μs | 5.87 μs | 0 B |

Cold builds (`new TextLayout()`) pay a one-time backing-buffer growth cost (~50 KB for a 721-char paragraph; 422 KB / 1.65 MB / 4.47 MB for 5K / 20K / 50K CJK chars); reusing the `TextLayout` instance keeps subsequent rebuilds at `0 B` with no GC pressure.

*The jump in `Editor_MidDoc_Keystroke` between 5,000 and 20,000 chars comes from the native `memmove` linked into .NET 10 runtime on Windows (MSVC CRT): once the shifted tail exceeds 8,192 bytes (4,096 chars), single-character `Backspace` (`src - dst = 2 B < 64 B`) crosses its `rep movsb` threshold and hits Intel's small-overlap slow path, scaling linearly thereafter (~5.9 μs at 50,000 chars). On other platforms or CRT versions, this threshold may differ or not appear (as tested, it is fixed in the .NET 11 runtime on Windows, where mean time scales linearly across the tested range, just as designed).

## Building & Testing
Build the solution and run the test suite (requires the .NET 10 SDK):
```bash
dotnet build KotoText.slnx -c Release
dotnet test tests/KotoText.Tests/KotoText.Tests.csproj -c Release
```

Run benchmarks with BenchmarkDotNet:
```bash
dotnet run -c Release --project benchmarks/KotoText.Benchmarks -- --filter "*TextLayoutBenchmarks*"
```

Regenerate the compiled Unicode lookup tables under `src/KotoText/Unicode/Generated/` (do not edit `*.g.cs` files by hand):
```bash
dotnet run --project tools/KotoText.UnicodeGen
```
This fetches any missing UCD files from [Unicode](https://www.unicode.org/Public/18.0.0/ucd/) into `data/` and `tests/KotoText.Tests/Data/`. Pass `-- --no-download` to reuse local files already present in `data/`.

## License
This project is licensed under the [MIT License](https://github.com/eZaKusTaMihS/KotoText/blob/master/LICENSE).
