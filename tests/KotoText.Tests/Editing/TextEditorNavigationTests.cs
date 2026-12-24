using KotoText.Tests.TestSupport;

namespace KotoText.Tests.Editing;

public sealed class TextEditorNavigationTests {
    private static readonly TextStyle Style16 = new(FontId.Default, 16f, new TextColor(255, 255, 255, 255));

    [Fact]
    public void MoveLeftRight_ClustersWordsSelectionCollapseAndLoneSurrogates() {
        var editor = new TextEditorState();
        editor.SetText("hi 👨‍👩‍👧‍👦 go");
        var v0 = editor.Version;

        editor.SetSelection(0, 0);
        Assert.True(editor.MoveRight()); // 'h' -> 1
        Assert.Equal(1, editor.Selection.Active);
        Assert.True(editor.MoveRight()); // 'i' -> 2
        Assert.True(editor.MoveRight()); // ' ' -> 3
        Assert.True(editor.MoveRight()); // ZWJ family (11 code units) -> 14
        Assert.Equal(14, editor.Selection.Active);

        Assert.True(editor.MoveLeft()); // back over ZWJ family -> 3
        Assert.Equal(3, editor.Selection.Active);

        // Selection collapse without Shift: Left -> Start, Right -> End
        editor.SetSelection(3, 14);
        Assert.True(editor.MoveLeft());
        Assert.Equal(TextSelection.Collapsed(3), editor.Selection);

        editor.SetSelection(14, 3); // reversed selection
        Assert.True(editor.MoveRight());
        Assert.Equal(TextSelection.Collapsed(14), editor.Selection);

        // Word navigation & extendSelection
        editor.SetSelection(0, 0);
        Assert.True(editor.MoveRight(extendSelection: true, byWord: true));
        Assert.Equal(new TextSelection(0, 2), editor.Selection); // "hi"
        Assert.True(editor.MoveRight(extendSelection: false, byWord: true));
        Assert.Equal(TextSelection.Collapsed(14), editor.Selection); // after family emoji
        Assert.True(editor.MoveLeft(byWord: true));
        Assert.Equal(TextSelection.Collapsed(3), editor.Selection);

        // Pure navigation never increments Version
        Assert.Equal(v0, editor.Version);

        // Malformed lone surrogates make strictly monotonic progress
        editor.SetText("\uD800a\uDC00");
        editor.SetSelection(0, 0);
        Assert.True(editor.MoveRight());
        Assert.Equal(1, editor.Selection.Active);
        Assert.True(editor.MoveRight());
        Assert.Equal(2, editor.Selection.Active);
        Assert.True(editor.MoveRight());
        Assert.Equal(3, editor.Selection.Active);
        Assert.False(editor.MoveRight());
    }

    [Fact]
    public void MoveLineStartAndEnd_HandlesHardBreaksTrailingSpacesAndSoftWraps() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        var editor = new TextEditorState();

        // Hard break with trailing spaces and \r\n: "ab  \r\ncd"
        editor.SetText("ab  \r\ncd");
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);

        editor.SetSelection(1, 1);
        Assert.True(editor.MoveLineEnd(layout));
        Assert.Equal(TextSelection.Collapsed(4, CaretAffinity.Downstream), editor.Selection); // after spaces, before \r\n

        Assert.True(editor.MoveLineStart(layout));
        Assert.Equal(TextSelection.Collapsed(0, CaretAffinity.Downstream), editor.Selection);

        // Soft wrap: "Hello world" at MaxWidth=60 -> Line 0: "Hello " (0..6), Line 1: "world" (6..11)
        var wrapOpts = new TextLayoutOptions(MaxWidth: 60f);
        editor.SetText("Hello world");
        layout.Build(editor.DisplayText, in Style16, in wrapOpts, in provider);

        editor.SetSelection(2, 2);
        Assert.True(editor.MoveLineEnd(layout));
        Assert.Equal(TextSelection.Collapsed(6, CaretAffinity.Upstream), editor.Selection);

        // MoveLineStart from Upstream end of line 0 returns to start of line 0
        Assert.True(editor.MoveLineStart(layout));
        Assert.Equal(TextSelection.Collapsed(0, CaretAffinity.Downstream), editor.Selection);

        // On line 1, MoveLineStart lands on 6 Downstream and MoveLineEnd lands on 11 Downstream
        editor.SetSelection(8, 8);
        Assert.True(editor.MoveLineStart(layout));
        Assert.Equal(TextSelection.Collapsed(6, CaretAffinity.Downstream), editor.Selection);
        Assert.True(editor.MoveLineEnd(layout));
        Assert.Equal(TextSelection.Collapsed(11, CaretAffinity.Downstream), editor.Selection);
    }

    [Fact]
    public void MoveUpDown_PreservesPreferredXAcrossEmptyAndShortLines() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        var editor = new TextEditorState();

        // Line 0: "01234567" (0..9), Line 1: "" (9..10), Line 2: "ab" (10..13), Line 3: "ABCDEFGH" (13..21)
        editor.SetText("01234567\n\nab\nABCDEFGH");
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);

        // Start at column 6 on Line 0 ('6', X=60)
        editor.SetSelection(6, 6);
        Assert.True(editor.MoveDown(layout)); // Line 1 (empty) -> index 9
        Assert.Equal(9, editor.Selection.Active);
        Assert.True(editor.MoveDown(layout)); // Line 2 ("ab", len 2) -> index 12
        Assert.Equal(12, editor.Selection.Active);
        Assert.True(editor.MoveDown(layout)); // Line 3 ("ABCDEFGH") -> restores column 6 (13 + 6 = 19)!
        Assert.Equal(19, editor.Selection.Active);

        // Last line Down without Shift is no-op; Shift+Down extends to document end
        Assert.False(editor.MoveDown(layout));
        Assert.True(editor.MoveDown(layout, extendSelection: true));
        Assert.Equal(new TextSelection(19, 21), editor.Selection);

        // Horizontal move resets PreferredX (collapse to 19 -> col 6, then MoveLeft -> col 5 -> index 18)
        editor.SetSelection(18, 18);
        Assert.True(editor.MoveUp(layout)); // Line 2 -> index 12
        Assert.True(editor.MoveUp(layout)); // Line 1 -> index 9
        Assert.True(editor.MoveUp(layout)); // Line 0 -> column 5 (index 5)!
        Assert.Equal(5, editor.Selection.Active);

        // First line Shift+Up extends to index 0
        Assert.True(editor.MoveUp(layout, extendSelection: true));
        Assert.Equal(new TextSelection(5, 0), editor.Selection);

        // Soft-wrapped line selection ending at a soft-wrap boundary moves down to the next line without skipping
        var wrapOpts = new TextLayoutOptions(MaxWidth: 60f);
        editor.SetText("aaaaaabbbbbbcccccc"); // L0: [0..6), L1: [6..12), L2: [12..18)
        layout.Build(editor.DisplayText, in Style16, in wrapOpts, in provider);

        Assert.True(editor.SelectLineAt(layout, 0));
        Assert.Equal(new TextSelection(0, 6, CaretAffinity.Upstream), editor.Selection);
        Assert.True(editor.MoveDown(layout));
        Assert.Equal(TextSelection.Collapsed(12, CaretAffinity.Upstream), editor.Selection);
        Assert.True(editor.MoveDown(layout));
        Assert.Equal(TextSelection.Collapsed(18, CaretAffinity.Downstream), editor.Selection);
    }

    [Fact]
    public void MoveVertical_BoundaryNoOp_DoesNotPollutePreferredX() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        var leftOpts = new TextLayoutOptions(MaxWidth: 200f, HorizontalAlignment: TextHorizontalAlignment.Left);
        var rightOpts = new TextLayoutOptions(MaxWidth: 200f, HorizontalAlignment: TextHorizontalAlignment.Right);

        // Top boundary no-op must not cache stale X before layout changes
        var control = new TextEditorState();
        control.SetText("01234567\nabcdefgh");
        control.SetSelection(6, 6);
        layout.Build(control.DisplayText, in Style16, in rightOpts, in provider);
        Assert.True(control.MoveDown(layout));

        var editor = new TextEditorState();
        editor.SetText("01234567\nabcdefgh");
        editor.SetSelection(6, 6);
        layout.Build(editor.DisplayText, in Style16, in leftOpts, in provider);
        Assert.False(editor.MoveUp(layout));
        layout.Build(editor.DisplayText, in Style16, in rightOpts, in provider);
        Assert.True(editor.MoveDown(layout));
        Assert.Equal(control.Selection, editor.Selection);

        // Bottom boundary no-op must not cache stale X either
        control.SetSelection(15, 15);
        layout.Build(control.DisplayText, in Style16, in rightOpts, in provider);
        Assert.True(control.MoveUp(layout));

        editor.SetSelection(15, 15);
        layout.Build(editor.DisplayText, in Style16, in leftOpts, in provider);
        Assert.False(editor.MoveDown(layout));
        layout.Build(editor.DisplayText, in Style16, in rightOpts, in provider);
        Assert.True(editor.MoveUp(layout));
        Assert.Equal(control.Selection, editor.Selection);

        // Already-established PreferredX across a short line is preserved when bumping the top wall
        editor.SetText("ab\n01234567");
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);
        editor.SetSelection(9, 9); // Line 1, col 6
        Assert.True(editor.MoveUp(layout)); // Line 0, col 2 (index 2)
        Assert.False(editor.MoveUp(layout)); // top wall no-op preserves PreferredX
        Assert.True(editor.MoveDown(layout)); // restores Line 1, col 6 (index 9)
        Assert.Equal(TextSelection.Collapsed(9), editor.Selection);

        // Extending-selection boundary no-ops must also preserve established PreferredX
        editor.SetText("\n01234567");
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);
        editor.SetSelection(7, 7); // Line 1, col 6
        Assert.True(editor.MoveUp(layout, extendSelection: true)); // Line 0 (empty), index 0
        Assert.False(editor.MoveUp(layout, extendSelection: true)); // top wall no-op preserves PreferredX
        Assert.True(editor.MoveDown(layout, extendSelection: true)); // restores Line 1, col 6
        Assert.Equal(new TextSelection(7, 7), editor.Selection);

        editor.SetText("01234567\n");
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);
        editor.SetSelection(6, 6); // Line 0, col 6
        Assert.True(editor.MoveDown(layout, extendSelection: true)); // Line 1 (empty), index 9
        Assert.False(editor.MoveDown(layout, extendSelection: true)); // bottom wall no-op preserves PreferredX
        Assert.True(editor.MoveUp(layout, extendSelection: true)); // restores Line 0, col 6
        Assert.Equal(new TextSelection(6, 6), editor.Selection);

        // Collapsing a vertically-extended selection from its opposite endpoint recomputes PreferredX from that endpoint
        const string fourLines = "01234567\n01234567\n01234567\n01234567";
        control.SetText(fourLines);
        layout.Build(control.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);
        control.SetSelection(11, 24); // Line 1 col 2 .. Line 2 col 6
        Assert.True(control.MoveUp(layout));
        Assert.Equal(TextSelection.Collapsed(2), control.Selection);

        editor.SetText(fourLines);
        editor.SetSelection(11, 15); // Line 1 col 2 .. Line 1 col 6
        Assert.True(editor.MoveDown(layout, extendSelection: true)); // (11, 24) with PreferredX = col 6
        Assert.True(editor.MoveUp(layout)); // origin switches to Start (Line 1 col 2) -> must land on Line 0 col 2
        Assert.Equal(control.Selection, editor.Selection);

        control.SetSelection(24, 11); // Anchor = Line 2 col 6, Active = Line 1 col 2
        Assert.True(control.MoveDown(layout));
        Assert.Equal(TextSelection.Collapsed(33), control.Selection);

        editor.SetSelection(24, 20); // Anchor = Line 2 col 6, Active = Line 2 col 2
        Assert.True(editor.MoveUp(layout, extendSelection: true)); // (24, 11) with PreferredX = col 2
        Assert.True(editor.MoveDown(layout)); // origin switches to End (Line 2 col 6) -> must land on Line 3 col 6
        Assert.Equal(control.Selection, editor.Selection);

        // Continuing in the same vertical direction after extending over a short line keeps PreferredX intact
        editor.SetText("01234567\nab\nABCDEFGH");
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);
        editor.SetSelection(6, 6);
        Assert.True(editor.MoveDown(layout, extendSelection: true)); // Line 1 ("ab") -> (6, 11)
        Assert.True(editor.MoveDown(layout)); // origin stays on Active (11) -> restores Line 2 col 6 (index 18)
        Assert.Equal(TextSelection.Collapsed(18), editor.Selection);

        // Collapsing at a soft-wrap boundary recomputes PreferredX when origin affinity switches visual lines
        var wrap60 = new TextLayoutOptions(MaxWidth: 60f);
        const string wrappedThreeLines = "aaaaaabbbbbbcccccc"; // L0:[0..6), L1:[6..12), L2:[12..18)
        control.SetText(wrappedThreeLines);
        layout.Build(control.DisplayText, in Style16, in wrap60, in provider);
        control.SetSelection(12, 6, CaretAffinity.Upstream);
        Assert.True(control.MoveUp(layout));
        Assert.Equal(TextSelection.Collapsed(0, CaretAffinity.Downstream), control.Selection);

        editor.SetText(wrappedThreeLines);
        editor.SetSelection(12, 12, CaretAffinity.Upstream); // Line 1 end, X=60
        Assert.True(editor.MoveUp(layout, extendSelection: true)); // (12, 6, Upstream) with PreferredX=60
        Assert.True(editor.MoveUp(layout)); // origin switches to (6, Downstream) (Line 1 start) -> Line 0 start
        Assert.Equal(control.Selection, editor.Selection);

        control.SetSelection(6, 12, CaretAffinity.Downstream);
        Assert.True(control.MoveDown(layout));
        Assert.Equal(TextSelection.Collapsed(18, CaretAffinity.Downstream), control.Selection);

        editor.SetSelection(6, 6, CaretAffinity.Downstream); // Line 1 start, X=0
        Assert.True(editor.MoveDown(layout, extendSelection: true)); // (6, 12, Downstream) with PreferredX=0
        Assert.True(editor.MoveDown(layout)); // origin switches to (12, Upstream) (Line 1 end) -> Line 2 end
        Assert.Equal(control.Selection, editor.Selection);

        // When soft-wrap collapse origin stays on the same visual line as Active, PreferredX is still preserved
        var wrap90 = new TextLayoutOptions(MaxWidth: 90f);
        editor.SetText("01234567 abcd 01234567"); // L0:"01234567 " [0..9), L1:"abcd " [9..14), L2:"01234567" [14..22)
        layout.Build(editor.DisplayText, in Style16, in wrap90, in provider);
        editor.SetSelection(7, 7); // Line 0 col 7, X=70
        Assert.True(editor.MoveDown(layout, extendSelection: true)); // Line 1 end -> (7, 14, Upstream), PreferredX=70
        Assert.Equal(new TextSelection(7, 14, CaretAffinity.Upstream), editor.Selection);
        Assert.True(editor.MoveDown(layout)); // origin stays (14, Upstream) on Line 1 -> Line 2 col 7 (index 21)
        Assert.Equal(TextSelection.Collapsed(21, CaretAffinity.Downstream), editor.Selection);
    }

    [Fact]
    public void SelectAllWordLineAndPointHit_WorkAndHandleStaleOrNullLayout() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        var editor = new TextEditorState();

        editor.SetText("alpha beta\ngamma");
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);

        Assert.True(editor.SelectAll());
        Assert.Equal(new TextSelection(0, 16), editor.Selection);

        Assert.True(editor.SelectWordAt(7)); // inside "beta"
        Assert.Equal(new TextSelection(6, 10), editor.Selection);

        Assert.True(editor.SelectLineAt(layout, 3, includeLineBreak: true));
        Assert.Equal(new TextSelection(0, 11), editor.Selection);

        Assert.True(editor.SelectLineAt(layout, 3, includeLineBreak: false));
        Assert.Equal(new TextSelection(0, 10), editor.Selection);

        // Pointer hit + shift-click extendSelection
        var hit1 = editor.SetCaretFromPoint(layout, 22f, 5f); // 'p' at index 2
        Assert.Equal(2, hit1.CharIndex);
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);

        var hit2 = editor.SetCaretFromPoint(layout, 78f, 5f, extendSelection: true); // index 8
        Assert.Equal(8, hit2.CharIndex);
        Assert.Equal(new TextSelection(2, 8), editor.Selection);

        // Stale longer layout still clamps safely to shorter editor text
        editor.SetText("hi");
        var staleHit = editor.SetCaretFromPoint(layout, 90f, 25f);
        Assert.True(staleHit.CharIndex > editor.Length);
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);

        // Null layout fails fast
        Assert.Throws<ArgumentNullException>(() => editor.MoveUp(null!));
        Assert.Throws<ArgumentNullException>(() => editor.MoveDown(null!));
        Assert.Throws<ArgumentNullException>(() => editor.MoveLineStart(null!));
        Assert.Throws<ArgumentNullException>(() => editor.MoveLineEnd(null!));
        Assert.Throws<ArgumentNullException>(() => editor.SelectLineAt(null!, 0));
        Assert.Throws<ArgumentNullException>(() => editor.SetCaretFromPoint(null!, 0f, 0f));
    }

    [Fact]
    public void NavigationOperations_SteadyStateZeroAllocationsAndNeverBumpVersion() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        var editor = new TextEditorState();
        editor.SetText("hello world\nsecond line\nthird line");
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);

        // Warm up
        editor.MoveDocumentStart();
        editor.MoveRight(byWord: true);
        editor.MoveDown(layout);
        editor.MoveLineEnd(layout);
        editor.SetCaretFromPoint(layout, 25f, 5f);

        var versionBefore = editor.Version;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 50; i++) {
            editor.MoveDocumentStart();
            editor.MoveRight();
            editor.MoveRight(byWord: true);
            editor.MoveLeft(extendSelection: true);
            editor.MoveDown(layout);
            editor.MoveDown(layout);
            editor.MoveUp(layout);
            editor.MoveLineStart(layout);
            editor.MoveLineEnd(layout);
            editor.SelectWordAt(7);
            editor.SelectLineAt(layout, 14);
            editor.SelectAll();
            editor.SetCaretFromPoint(layout, 35f, 22f);
            editor.MoveDocumentEnd();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(versionBefore, editor.Version);
    }

    [Fact]
    public void MoveUpDown_NegativeLineSpacing_NavigatesAdjacentLines() {
        var provider = new MockFontProvider(
            defaultAdvance: 10f,
            metrics: new FontMetrics(Ascent: 12f, Descent: -4f, LineGap: 2f, LineHeight: 20f)
        );
        var layout = new TextLayout();
        var editor = new TextEditorState();

        // LineHeight=20, LineSpacing=-15 -> advance=5 (line centers overlap subsequent lines)
        editor.SetText("abcd\nefgh\nijkl");
        var neg15 = new TextLayoutOptions(LineSpacing: -15f);
        layout.Build(editor.DisplayText, in Style16, in neg15, in provider);

        editor.SetSelection(7, 7); // Line 1, col 2 ('g')
        Assert.True(editor.MoveUp(layout));
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection); // Line 0, col 2 ('c')
        Assert.True(editor.MoveDown(layout));
        Assert.Equal(TextSelection.Collapsed(7), editor.Selection); // Line 1, col 2 ('g')
        Assert.True(editor.MoveDown(layout));
        Assert.Equal(TextSelection.Collapsed(12), editor.Selection); // Line 2, col 2 ('k')
        Assert.True(editor.MoveUp(layout));
        Assert.Equal(TextSelection.Collapsed(7), editor.Selection); // Line 1, col 2 ('g')

        // LineHeight=20, LineSpacing=-12 -> advance=8 (Line 0 center=10 falls past Line 1 Top=8)
        editor.SetText("abcd\nefgh");
        var neg12 = new TextLayoutOptions(LineSpacing: -12f);
        layout.Build(editor.DisplayText, in Style16, in neg12, in provider);

        editor.SetSelection(7, 7);
        Assert.True(editor.MoveUp(layout));
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);
    }
}
