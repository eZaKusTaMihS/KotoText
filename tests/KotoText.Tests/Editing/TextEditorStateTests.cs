using KotoText.Unicode;

namespace KotoText.Tests.Editing;

public sealed class TextEditorStateTests {
    [Fact]
    public void SetTextClearAndCopySelection() {
        var editor = new TextEditorState();
        Assert.True(editor.IsEmpty);
        Assert.Equal(0UL, editor.Version);
        Assert.Equal(0UL, editor.SelectionVersion);

        editor.SetText("Hello world");
        Assert.Equal("Hello world", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(11), editor.Selection);
        Assert.Equal(1UL, editor.Version);
        Assert.Equal(1UL, editor.SelectionVersion);
        Assert.False(editor.CanUndo);

        editor.SetSelection(0, 5);
        Assert.Equal("Hello", editor.SelectedText.ToString());
        Assert.Equal(1UL, editor.Version); // Pure selection change does not bump Version
        Assert.Equal(2UL, editor.SelectionVersion);

        Span<char> dst = stackalloc char[3];
        Assert.Equal(3, editor.CopySelection(dst));
        Assert.Equal("Hel", dst.ToString());

        editor.Clear();
        Assert.True(editor.IsEmpty);
        Assert.Equal(TextSelection.Collapsed(0), editor.Selection);
        Assert.Equal(2UL, editor.Version);
    }

    [Fact]
    public void SingleLine_StripsMandatoryBreaks() {
        // Break-only input is rejected without altering selection or Version.
        var editor = new TextEditorState(in TextEditorOptions.SingleLineDefault);
        editor.SetText("a\tb \r\nc\nd\re\vf\fg\u0085h\u2028i\u2029j");
        Assert.Equal("a\tb cdefghij", editor.DisplayText.ToString());

        editor.SetSelection(4, 8); // "cdef"
        var vBefore = editor.Version;
        Assert.False(editor.InsertText("\r\n\n\r\v\f\u0085\u2028\u2029"));
        Assert.Equal("a\tb cdefghij", editor.DisplayText.ToString());
        Assert.Equal(new TextSelection(4, 8), editor.Selection);
        Assert.Equal(vBefore, editor.Version);

        // Explicit empty span still deletes the selection
        Assert.True(editor.InsertText(ReadOnlySpan<char>.Empty));
        Assert.Equal("a\tb ghij", editor.DisplayText.ToString());

        // Horizontal whitespace (\t and space) is preserved on insert too
        Assert.True(editor.InsertText(" \t"));
        Assert.Equal("a\tb  \tghij", editor.DisplayText.ToString());
    }

    [Fact]
    public void MaxLength_Utf16AndClusterModes() {
        // UTF-16 code units mode: budget 3 cannot fit a 2-unit surrogate pair after 2 ASCII chars
        var utf16Editor = new TextEditorState(new TextEditorOptions(
            MaxLength: 3,
            MaxLengthMode: TextLengthLimitMode.Utf16CodeUnits
        ));
        utf16Editor.InsertText("ab😀");
        Assert.Equal("ab", utf16Editor.DisplayText.ToString());

        // Grapheme cluster mode (enum default 0): ZWJ family (11 UTF-16 code units) counts as 1 cluster
        Assert.Equal(TextLengthLimitMode.GraphemeClusters, default);
        var clusterEditor = new TextEditorState(new TextEditorOptions(
            MaxLength: 3,
            MaxLengthMode: TextLengthLimitMode.GraphemeClusters
        ));
        clusterEditor.InsertText("a👨‍👩‍👧‍👦e\u0301Z");
        Assert.Equal("a👨‍👩‍👧‍👦e\u0301", clusterEditor.DisplayText.ToString());

        // At limit with empty selection -> no-op
        var v = clusterEditor.Version;
        Assert.False(clusterEditor.InsertText("X"));
        Assert.Equal(v, clusterEditor.Version);

        // Replacing middle cluster frees 1 cluster slot
        clusterEditor.SetSelection(1, 12); // "👨‍👩‍👧‍👦"
        Assert.True(clusterEditor.InsertText("🇯🇵Q"));
        Assert.Equal("a🇯🇵e\u0301", clusterEditor.DisplayText.ToString());
    }

    [Fact]
    public void InsertText_SelfAliasingSlices() {
        // Slices backed by the editor's own buffer must be copied safely before mutation.
        var editor = new TextEditorState();
        editor.SetText("Hello");
        editor.SetSelection(0, 5);
        Assert.True(editor.InsertText(editor.SelectedText));
        Assert.Equal("Hello", editor.DisplayText.ToString());

        editor.SetSelection(5, 5);
        Assert.True(editor.InsertText(editor.DisplayText));
        Assert.Equal("HelloHello", editor.DisplayText.ToString());
    }

    [Fact]
    public void ClusterMerge_AcrossEditBoundary() {
        // Inserting base 'e' before combining acute '\u0301' forms one cluster "e\u0301" (0..2)
        var editor = new TextEditorState();
        editor.SetText("\u0301");
        editor.SetSelection(0, 0);
        Assert.True(editor.InsertText("e"));
        Assert.Equal("e\u0301", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);

        Assert.True(editor.Undo());
        Assert.Equal("\u0301", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(0), editor.Selection);

        Assert.True(editor.Redo());
        Assert.Equal("e\u0301", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);

        // Backspacing '\n' in "e\n\u0301" merges 'e' + '\u0301' -> caret snaps off mid-cluster index 1
        editor.SetText("e\n\u0301");
        editor.SetSelection(2, 2);
        Assert.True(editor.Backspace());
        Assert.Equal("e\u0301", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);

        Assert.True(editor.Undo());
        Assert.Equal("e\n\u0301", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);

        Assert.True(editor.Redo());
        Assert.Equal("e\u0301", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(2), editor.Selection);
    }

    [Fact]
    public void BackspaceDeleteAndEditGroups() {
        var editor = new TextEditorState();
        editor.InsertText("h", timestampMs: 100);
        editor.InsertText("i", timestampMs: 200);
        editor.InsertText(" ", timestampMs: 300);
        editor.InsertText("🇯🇵", timestampMs: 400);
        Assert.Equal("hi 🇯🇵", editor.DisplayText.ToString());
        Assert.Equal(2, editor.UndoCount); // "hi " coalesced; "🇯🇵" split after space

        // Single Backspace deletes entire flag cluster (4 UTF-16 code units)
        Assert.True(editor.Backspace(timestampMs: 500));
        Assert.Equal("hi ", editor.DisplayText.ToString());

        Assert.True(editor.Undo());
        Assert.Equal("hi 🇯🇵", editor.DisplayText.ToString());
        Assert.True(editor.Redo());
        Assert.Equal("hi ", editor.DisplayText.ToString());

        // Word-wise Backspace & Delete
        editor.SetText("alpha beta gamma");
        editor.SetSelection(16, 16);
        Assert.True(editor.Backspace(byWord: true));
        Assert.Equal("alpha beta ", editor.DisplayText.ToString());

        editor.SetSelection(0, 0);
        Assert.True(editor.Delete(byWord: true));
        Assert.Equal(" beta ", editor.DisplayText.ToString());

        // Edit group bundles multiple mutations into one atomic undo/redo
        editor.BeginEditGroup();
        editor.InsertText("X");
        editor.MoveDocumentEnd();
        editor.InsertText("Y");
        Assert.Throws<InvalidOperationException>(() => editor.Undo());
        Assert.Throws<InvalidOperationException>(() => editor.Redo());
        Assert.Throws<InvalidOperationException>(() => editor.SetText("blocked"));
        Assert.Throws<InvalidOperationException>(editor.Clear);
        Assert.Throws<InvalidOperationException>(editor.ClearUndoHistory);
        editor.EndEditGroup();

        Assert.Equal("X beta Y", editor.DisplayText.ToString());
        Assert.True(editor.Undo());
        Assert.Equal(" beta ", editor.DisplayText.ToString());
        Assert.True(editor.Redo());
        Assert.Equal("X beta Y", editor.DisplayText.ToString());
    }

    [Fact]
    public void SteadyState_ZeroAllocations() {
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 32, MaxUndoCharBudget: 256));

        // Warm up _text, _scratch, and undo ring buffers
        editor.SetText(new string('a', 64));
        for (var i = 0; i < 40; i++) {
            editor.InsertText("x", timestampMs: i * 1000L);
            editor.Backspace(timestampMs: i * 1000L + 500L);
        }

        editor.SetSelection(0, 10);
        Span<char> copyDst = stackalloc char[16];
        editor.CopySelection(copyDst);
        editor.SetSelection(editor.Length, editor.Length);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 50; i++) {
            var t = 100_000L + i * 2000L;
            editor.InsertText("b", timestampMs: t);
            editor.InsertText("c", timestampMs: t + 50);
            editor.Backspace(timestampMs: t + 1000);
            editor.MoveLeft();
            editor.Delete(timestampMs: t + 1500);
            editor.Undo();
            editor.Redo();
            editor.SetSelection(0, 8);
            editor.CopySelection(copyDst);
            editor.SetSelection(editor.Length, editor.Length);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void DefaultOptions_SteadyStateZeroAllocations() {
        var editor = new TextEditorState();
        editor.SetText(new string('a', 64));

        // Warm up past default MaxUndoSteps (128) so undo ring wraps under default MaxUndoCharBudget (262_144)
        for (var i = 0; i < 200; i++) {
            var t = i * 3000L;
            editor.InsertText("x", timestampMs: t);
            editor.InsertText("y", timestampMs: t + 50);
            editor.Backspace(timestampMs: t + 1000);
            editor.Backspace(timestampMs: t + 1050);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 500; i++) {
            var t = 1_000_000L + i * 3000L;
            editor.InsertText("b", timestampMs: t);
            editor.InsertText("c", timestampMs: t + 50);
            editor.Backspace(timestampMs: t + 1000);
            editor.Backspace(timestampMs: t + 1050);
            editor.Undo();
            editor.Redo();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(TextEditorOptions.Default.MaxUndoSteps, editor.UndoCount);
    }

    [Fact]
    public void InsertBeforeNewline_LinearAndZeroAlloc() {
        // Repeated RI flags and Indic conjuncts inserted before '\n' must stay linear and allocate 0 B.
        const int clusterCount = 8000;
        var editor = new TextEditorState(new TextEditorOptions(
            MaxUndoSteps: 16,
            MaxUndoCharBudget: 65_536,
            CoalesceWindowMs: 800
        ));

        // Warm up buffers to steady-state capacity
        editor.SetText(new string('a', clusterCount * 4 + 16));
        editor.SelectAll();
        Assert.True(editor.InsertText("x", timestampMs: 10));
        editor.SetText("\n");
        editor.SetSelection(0, 0);
        Assert.True(editor.InsertText("🇯🇵", timestampMs: 20));
        Assert.True(editor.InsertText("\u0915\u093C", timestampMs: 25));
        editor.SetText("\n");
        editor.SetSelection(0, 0);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        long ts = 100;
        for (var i = 0; i < clusterCount; i++) {
            ts += 5;
            Assert.True(editor.InsertText("🇯🇵", ts));
        }

        var flagLen = editor.Length;
        editor.SetText("\n");
        editor.SetSelection(0, 0);
        for (var i = 0; i < clusterCount; i++) {
            ts += 5;
            Assert.True(editor.InsertText("\u0915\u093C", ts));
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
        sw.Stop();

        Assert.Equal(clusterCount * 4 + 1, flagLen);
        Assert.Equal(clusterCount * 2 + 1, editor.Length);
        Assert.Equal(TextSelection.Collapsed(clusterCount * 2), editor.Selection);
        Assert.Equal(0L, allocated);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"Expected linear insert before newline, took {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void MaxLength_SurrogateControlSeams() {
        // Lone surrogates fusing into supplementary Control (U+E0001 = \uDB40\uDC01) split Prepend + Extend into 3 clusters.
        var delEditor = new TextEditorState(new TextEditorOptions(
            MaxLength: 3,
            MaxLengthMode: TextLengthLimitMode.GraphemeClusters
        ));
        Assert.True(delEditor.InsertText("\u0600\uDB40"));
        Assert.True(delEditor.InsertText("x"));
        Assert.True(delEditor.InsertText("\uDC01\u0301"));
        delEditor.SetSelection(2, 3);
        Assert.True(delEditor.Backspace()); // "\u0600\uDB40\uDC01\u0301" = 3 clusters ([\u0600][U+E0001][\u0301])
        delEditor.MoveDocumentEnd();
        Assert.False(delEditor.InsertText("a"));
        Assert.Equal("\u0600\uDB40\uDC01\u0301", delEditor.DisplayText.ToString());

        // InsertText (right seam, left seam, supplementary Prepend/Extend seam) and CommitComposition must never exceed MaxLength.
        var seamEditor = new TextEditorState(new TextEditorOptions(
            MaxLength: 2,
            MaxLengthMode: TextLengthLimitMode.GraphemeClusters
        ));
        seamEditor.SetText("\u0600\uDB40");
        Assert.False(seamEditor.InsertText("\uDC01\u0301"));
        Assert.Equal("\u0600\uDB40", seamEditor.DisplayText.ToString());

        seamEditor.SetText("\uDC01\u0301");
        seamEditor.SetSelection(0, 0);
        Assert.False(seamEditor.InsertText("\u0600\uDB40"));
        Assert.Equal("\uDC01\u0301", seamEditor.DisplayText.ToString());

        seamEditor.SetText("\uD804\uDCBD\uDB40"); // U+110BD (supplementary Prepend) + \uDB40
        Assert.False(seamEditor.InsertText("\uDC01\uDB40\uDD00")); // \uDC01 + U+E0100 (supplementary Extend)
        Assert.Equal("\uD804\uDCBD\uDB40", seamEditor.DisplayText.ToString());

        seamEditor.SetText("\u0600\uDB40");
        Assert.True(seamEditor.UpdateComposition("ni", 2));
        Assert.True(seamEditor.CommitComposition("\uDC01\u0301"));
        Assert.False(seamEditor.Composition.IsActive);
        Assert.Equal("\u0600\uDB40", seamEditor.DisplayText.ToString());

        // Seam replacement must succeed, replace 'x', and never leave the buffer above MaxLength grapheme clusters.
        var replaceSeam = new TextEditorState(new TextEditorOptions(
            MaxLength: 4,
            MaxLengthMode: TextLengthLimitMode.GraphemeClusters
        ));
        replaceSeam.SetText("\u0600\uDB40x\uDC01\u0301");
        replaceSeam.SetSelection(2, 3);
        Assert.True(replaceSeam.InsertText("\uDC01\u0301\u0600\uDB40"));
        Assert.False(replaceSeam.DisplayText.Contains('x'));
        Assert.True(CountClusters(replaceSeam.DisplayText) <= 4);
    }

    private static int CountClusters(ReadOnlySpan<char> text) {
        int count = 0, pos = 0;
        while (pos < text.Length) {
            pos += GraphemeUtils.GetNextClusterLength(text, pos);
            count++;
        }

        return count;
    }
}
