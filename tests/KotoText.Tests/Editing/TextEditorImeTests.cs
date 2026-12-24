using KotoText.Tests.TestSupport;

namespace KotoText.Tests.Editing;

public sealed class TextEditorImeTests {
    private static readonly TextStyle Style16 = new(FontId.Default, 16f, new TextColor(255, 255, 255, 255));

    [Fact]
    public void UpdateAndCancelOverSelection_RestoresReplacedTextAndSelectionLosslessly() {
        var editor = new TextEditorState();
        editor.SetText("hello world!");
        editor.SetSelection(11, 6, CaretAffinity.Upstream); // reversed selection covering "world"

        Assert.True(editor.UpdateComposition("ni", cursorOffset: 2, targetStart: 0, targetLength: 2));
        Assert.True(editor.Composition.IsActive);
        Assert.Equal("hello ni!", editor.DisplayText.ToString());
        Assert.Equal(new TextComposition(Start: 6, Length: 2, CursorOffset: 2, TargetStart: 0, TargetLength: 2), editor.Composition);
        Assert.True(editor.SelectedText.IsEmpty);
        Assert.False(editor.CanUndo); // Pre-edit does not push undo history

        // Subsequent update replaces pre-edit in place and clamps/snaps out-of-range offsets (including int.MaxValue)
        Assert.True(editor.UpdateComposition("nihao", cursorOffset: 99, targetStart: -5, targetLength: 20));
        Assert.Equal("hello nihao!", editor.DisplayText.ToString());
        Assert.Equal(new TextComposition(6, 5, 5, 0, 5), editor.Composition);

        Assert.True(editor.UpdateComposition("nihao", cursorOffset: 2, targetStart: 2, targetLength: int.MaxValue));
        Assert.Equal(new TextComposition(6, 5, 2, 2, 3), editor.Composition);

        // Cancel restores original replaced text and exact pre-composition selection (including Affinity)
        Assert.True(editor.CancelComposition());
        Assert.False(editor.Composition.IsActive);
        Assert.Equal("hello world!", editor.DisplayText.ToString());
        Assert.Equal(new TextSelection(11, 6, CaretAffinity.Upstream), editor.Selection);
        Assert.False(editor.CanUndo);
        Assert.False(editor.CancelComposition()); // Idempotent when idle
    }

    [Fact]
    public void EmptyUpdateCancelsAndSubsequentCommitReplacesRestoredSelection() {
        // Models SDL3 / Windows event stream: Update("ni") -> Update("") -> Commit("你")
        var editor = new TextEditorState();
        editor.SetText("hello world");
        editor.SetSelection(6, 11);

        Assert.True(editor.UpdateComposition("ni", cursorOffset: 2));
        Assert.Equal("hello ni", editor.DisplayText.ToString());

        // Empty update restores "world" selected and exits composition
        Assert.True(editor.UpdateComposition(ReadOnlySpan<char>.Empty, cursorOffset: 0));
        Assert.False(editor.Composition.IsActive);
        Assert.Equal("hello world", editor.DisplayText.ToString());
        Assert.Equal(new TextSelection(6, 11), editor.Selection);

        // Immediate CommitComposition replaces restored selection as a single non-coalescing undo entry
        Assert.True(editor.CommitComposition("你", timestampMs: 100));
        Assert.Equal("hello 你", editor.DisplayText.ToString());
        Assert.Equal(1, editor.UndoCount);
        Assert.True(editor.Undo());
        Assert.Equal("hello world", editor.DisplayText.ToString());
        Assert.Equal(new TextSelection(6, 11), editor.Selection);
    }

    [Fact]
    public void CommitComposition_PushesSingleNonCoalescingUndoReplacingPreCompositionSelection() {
        var editor = new TextEditorState();
        editor.InsertText("a", timestampMs: 100);
        editor.InsertText("b", timestampMs: 150);
        Assert.Equal(1, editor.UndoCount); // "ab" coalesced

        // Select "b" and replace via IME commit within coalesce window
        editor.SetSelection(1, 2);
        editor.UpdateComposition("nihao", cursorOffset: 5);
        Assert.True(editor.CommitComposition("你好", timestampMs: 200));
        Assert.Equal("a你好", editor.DisplayText.ToString());
        Assert.Equal(2, editor.UndoCount); // Never coalesces with prior "ab"

        // Single Undo restores "ab" with "b" selected
        Assert.True(editor.Undo());
        Assert.Equal("ab", editor.DisplayText.ToString());
        Assert.Equal(new TextSelection(1, 2), editor.Selection);

        Assert.True(editor.Redo());
        Assert.Equal("a你好", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(3), editor.Selection);
    }

    [Fact]
    public void CommitComposition_EmptyText_PreservesCollapsedAffinityAndDeletesNonEmptySelection() {
        var editor = new TextEditorState();
        editor.SetText("aaaaaabbbbbb");
        editor.InsertText("!", timestampMs: 50);
        Assert.True(editor.Undo());
        Assert.Equal(1, editor.RedoCount);
        editor.SetSelection(6, 6, CaretAffinity.Upstream);

        // Collapsed caret + empty commit is a net no-op: restores Upstream affinity without pushing undo or clearing redo
        Assert.True(editor.UpdateComposition("ni", cursorOffset: 2));
        var vBefore = editor.Version;
        var svBefore = editor.SelectionVersion;
        Assert.True(editor.CommitComposition(ReadOnlySpan<char>.Empty, timestampMs: 100));
        Assert.False(editor.Composition.IsActive);
        Assert.Equal("aaaaaabbbbbb", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(6, CaretAffinity.Upstream), editor.Selection);
        Assert.False(editor.CanUndo);
        Assert.Equal(1, editor.RedoCount);
        Assert.Equal(vBefore + 1, editor.Version);
        Assert.Equal(svBefore + 1, editor.SelectionVersion);

        // Non-empty pre-composition selection + empty commit deletes the selection and pushes one undo entry
        editor.SetSelection(12, 6, CaretAffinity.Upstream);
        Assert.True(editor.UpdateComposition("ni", cursorOffset: 2));
        Assert.True(editor.CommitComposition(ReadOnlySpan<char>.Empty, timestampMs: 200));
        Assert.False(editor.Composition.IsActive);
        Assert.Equal("aaaaaa", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(6, CaretAffinity.Downstream), editor.Selection);
        Assert.Equal(1, editor.UndoCount);
        Assert.Equal(0, editor.RedoCount);

        Assert.True(editor.Undo());
        Assert.Equal("aaaaaabbbbbb", editor.DisplayText.ToString());
        Assert.Equal(new TextSelection(12, 6, CaretAffinity.Upstream), editor.Selection);

        // Non-empty selection deletion causing cross-boundary cluster merge snaps caret and round-trips Undo/Redo
        editor.SetText("e\n\u0301");
        editor.SetSelection(1, 2);
        Assert.True(editor.UpdateComposition("ni", cursorOffset: 2));
        Assert.True(editor.CommitComposition(ReadOnlySpan<char>.Empty, timestampMs: 300));
        Assert.Equal("e\u0301", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);
        Assert.True(editor.Undo());
        Assert.Equal("e\n\u0301", editor.DisplayText.ToString());
        Assert.Equal(new TextSelection(1, 2), editor.Selection);
        Assert.True(editor.Redo());
        Assert.Equal("e\u0301", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);
    }

    [Fact]
    public void MaxLength_ExemptsPreeditAndEnforcesOnCommit() {
        var editor = new TextEditorState(new TextEditorOptions(
            SingleLine: true,
            MaxLength: 5,
            MaxLengthMode: TextLengthLimitMode.GraphemeClusters
        ));
        editor.SetText("今天天气"); // 4 clusters, 1 cluster remaining

        // Long Pinyin pre-edit is NOT truncated by MaxLength so IME remains usable near the limit
        Assert.True(editor.UpdateComposition("taiyang", cursorOffset: 7));
        Assert.Equal("今天天气taiyang", editor.DisplayText.ToString());

        // Commit enforces remaining 1-cluster budget
        Assert.True(editor.CommitComposition("太阳"));
        Assert.Equal("今天天气太", editor.DisplayText.ToString());
        Assert.False(editor.Composition.IsActive);

        // Non-empty commit rejected entirely by SingleLine or MaxLength restores pre-composition selection losslessly
        var singleLine = new TextEditorState(in TextEditorOptions.SingleLineDefault);
        singleLine.SetText("hello world");
        singleLine.SetSelection(6, 11); // "world"
        Assert.True(singleLine.UpdateComposition("ni", cursorOffset: 2));
        Assert.True(singleLine.CommitComposition("\r\n"));
        Assert.False(singleLine.Composition.IsActive);
        Assert.Equal("hello world", singleLine.DisplayText.ToString());
        Assert.Equal(new TextSelection(6, 11), singleLine.Selection);
        Assert.False(singleLine.CanUndo);

        var utf16Limited = new TextEditorState(new TextEditorOptions(
            MaxLength: 5,
            MaxLengthMode: TextLengthLimitMode.Utf16CodeUnits
        ));
        utf16Limited.SetText("abcde");
        utf16Limited.SetSelection(4, 5); // 1 UTF-16 code unit remaining
        Assert.True(utf16Limited.UpdateComposition("smile", cursorOffset: 5));
        Assert.True(utf16Limited.CommitComposition("😀")); // 2 UTF-16 code units -> rejected
        Assert.False(utf16Limited.Composition.IsActive);
        Assert.Equal("abcde", utf16Limited.DisplayText.ToString());
        Assert.Equal(new TextSelection(4, 5), utf16Limited.Selection);
        Assert.False(utf16Limited.CanUndo);
    }

    [Fact]
    public void GetImeTargetRect_TracksTargetClauseAcrossSoftWrappedLines() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var wrapOpts = new TextLayoutOptions(MaxWidth: 60f);
        var layout = new TextLayout();
        var editor = new TextEditorState();

        editor.SetText("aa ");
        // Pre-edit "bbbb cccc" wraps onto line 1:
        // Line 0: "aa " (0..3) + "bbbb " -> wait: "aa bbbb " is 80px > 60px -> Line 0: "aa " (0..3), Line 1: "bbbb " (3..8), Line 2: "cccc" (8..12)
        editor.UpdateComposition("bbbb cccc", cursorOffset: 9, targetStart: 5, targetLength: 4);
        layout.Build(editor.DisplayText, in Style16, in wrapOpts, in provider);

        var targetRect = editor.GetImeTargetRect(layout);
        var expectedLine2Rect = layout.GetCaretRect(3 + 5, CaretAffinity.Downstream);
        Assert.Equal(expectedLine2Rect, targetRect);
        Assert.True(targetRect.Y > layout.Lines[0].Top);

        // When TargetLength == 0, anchors to Start + CursorOffset
        editor.UpdateComposition("bbbb cccc", cursorOffset: 2, targetStart: 5, targetLength: 0);
        layout.Build(editor.DisplayText, in Style16, in wrapOpts, in provider);
        Assert.Equal(layout.GetCaretRect(3 + 2, CaretAffinity.Downstream), editor.GetImeTargetRect(layout));

        // When idle, returns current caret rect
        editor.CancelComposition();
        layout.Build(editor.DisplayText, in Style16, in wrapOpts, in provider);
        Assert.Equal(layout.GetCaretRect(editor.Selection.Active, editor.Selection.Affinity), editor.GetImeTargetRect(layout));
        Assert.Throws<ArgumentNullException>(() => editor.GetImeTargetRect(null!));
    }

    [Fact]
    public void ActiveComposition_FailFastOnDisallowedMutationsAndNavigationWithoutCorruption() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        var editor = new TextEditorState();
        editor.SetText("hello");
        editor.UpdateComposition("ni", cursorOffset: 2);
        layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);

        var expectedText = editor.DisplayText.ToString();
        var expectedComp = editor.Composition;

        Assert.Throws<InvalidOperationException>(() => editor.InsertText("x"));
        Assert.Throws<InvalidOperationException>(() => editor.Backspace());
        Assert.Throws<InvalidOperationException>(() => editor.Delete());
        Assert.Throws<InvalidOperationException>(() => editor.Undo());
        Assert.Throws<InvalidOperationException>(() => editor.Redo());
        Assert.Throws<InvalidOperationException>(() => editor.BeginEditGroup());
        Assert.Throws<InvalidOperationException>(() => editor.EndEditGroup());
        Assert.Throws<InvalidOperationException>(() => editor.SetText("reset"));
        Assert.Throws<InvalidOperationException>(() => editor.Clear());
        Assert.Throws<InvalidOperationException>(() => editor.ClearUndoHistory());
        Assert.Throws<InvalidOperationException>(() => editor.MoveLeft());
        Assert.Throws<InvalidOperationException>(() => editor.MoveRight());
        Assert.Throws<InvalidOperationException>(() => editor.MoveUp(layout));
        Assert.Throws<InvalidOperationException>(() => editor.MoveDown(layout));
        Assert.Throws<InvalidOperationException>(() => editor.MoveLineStart(layout));
        Assert.Throws<InvalidOperationException>(() => editor.MoveLineEnd(layout));
        Assert.Throws<InvalidOperationException>(() => editor.MoveDocumentStart());
        Assert.Throws<InvalidOperationException>(() => editor.MoveDocumentEnd());
        Assert.Throws<InvalidOperationException>(() => editor.SetSelection(0, 1));
        Assert.Throws<InvalidOperationException>(() => editor.SelectAll());
        Assert.Throws<InvalidOperationException>(() => editor.SelectWordAt(0));
        Assert.Throws<InvalidOperationException>(() => editor.SelectLineAt(layout, 0));
        Assert.Throws<InvalidOperationException>(() => editor.SetCaretFromPoint(layout, 5f, 5f));

        // Buffer and composition remain completely intact after Fail-Fast exceptions
        Assert.Equal(expectedText, editor.DisplayText.ToString());
        Assert.Equal(expectedComp, editor.Composition);

        // Open edit group also blocks IME calls Fail-Fast
        editor.CancelComposition();
        editor.BeginEditGroup();
        Assert.Throws<InvalidOperationException>(() => editor.UpdateComposition("ni", 2));
        Assert.Throws<InvalidOperationException>(() => editor.CommitComposition("你"));
        editor.EndEditGroup();
    }

    [Fact]
    public void ImeLifecycleAndTargetRect_SteadyStateZeroAllocations() {
        var provider = new MockFontProvider(defaultAdvance: 10f);
        var layout = new TextLayout();
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 16, MaxUndoCharBudget: 128));

        // Warm up all buffers (including undo ring pool to budget ceiling)
        editor.SetText("hello world");
        for (var i = 0; i < 32; i++) {
            editor.SetSelection(6, 11);
            editor.UpdateComposition("nihao", cursorOffset: 5, targetStart: 0, targetLength: 2);
            layout.Build(editor.DisplayText, in Style16, in TextLayoutOptions.Default, in provider);
            _ = editor.GetImeTargetRect(layout);
            editor.CommitComposition("world", timestampMs: i * 1000L);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 40; i++) {
            editor.SetSelection(6, 11);
            editor.UpdateComposition("ni", cursorOffset: 2, targetStart: 0, targetLength: 2);
            editor.UpdateComposition("nihao", cursorOffset: 5, targetStart: 2, targetLength: 3);
            _ = editor.GetImeTargetRect(layout);
            editor.CancelComposition();

            editor.SetSelection(6, 6, CaretAffinity.Upstream);
            editor.UpdateComposition("ni", cursorOffset: 2);
            editor.CommitComposition(ReadOnlySpan<char>.Empty, timestampMs: 100_000L + i * 2000L);

            editor.SetSelection(6, 11);
            editor.UpdateComposition("nihao", cursorOffset: 5, targetStart: 0, targetLength: 5);
            editor.CommitComposition("world", timestampMs: 100_000L + i * 2000L + 1000L);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }
}
