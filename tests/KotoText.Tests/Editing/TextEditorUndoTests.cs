namespace KotoText.Tests.Editing;

public sealed class TextEditorUndoTests {
    [Fact]
    public void History_MultiStepRoundTrip() {
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 64, MaxUndoCharBudget: 4096, CoalesceWindowMs: 800));
        const int steps = 40;
        var snapshots = new List<(string Text, TextSelection Selection)>(steps + 1) {
            (editor.DisplayText.ToString(), editor.Selection)
        };

        for (var i = 0; i < steps; i++) {
            var payload = $"item_{i:D2}_payload";
            Assert.True(editor.InsertText(payload, timestampMs: i * 1000L));
            snapshots.Add((editor.DisplayText.ToString(), editor.Selection));
        }

        Assert.Equal(steps, editor.UndoCount);
        Assert.Equal(0, editor.RedoCount);

        for (var i = steps - 1; i >= 0; i--) {
            Assert.True(editor.Undo());
            Assert.Equal(snapshots[i].Text, editor.DisplayText.ToString());
            Assert.Equal(snapshots[i].Selection, editor.Selection);
        }

        Assert.False(editor.CanUndo);
        Assert.Equal(steps, editor.RedoCount);

        for (var i = 1; i <= steps; i++) {
            Assert.True(editor.Redo());
            Assert.Equal(snapshots[i].Text, editor.DisplayText.ToString());
            Assert.Equal(snapshots[i].Selection, editor.Selection);
        }

        Assert.Equal(steps, editor.UndoCount);
        Assert.False(editor.CanRedo);

        // Surviving steps whose combined size fits within MaxUndoCharBudget remain intact across FIFO eviction
        var tightStepEditor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 3, MaxUndoCharBudget: 1000, CoalesceWindowMs: 0));
        Assert.True(tightStepEditor.InsertText(new string('a', 100)));
        Assert.True(tightStepEditor.InsertText(new string('b', 140)));
        var afterB = tightStepEditor.DisplayText.ToString();
        Assert.True(tightStepEditor.InsertText(new string('c', 10)));
        var afterC = tightStepEditor.DisplayText.ToString();
        Assert.True(tightStepEditor.InsertText(new string('d', 20)));
        var afterD = tightStepEditor.DisplayText.ToString();
        Assert.True(tightStepEditor.InsertText(new string('e', 600)));
        var afterE = tightStepEditor.DisplayText.ToString();

        Assert.Equal(3, tightStepEditor.UndoCount);
        Assert.True(tightStepEditor.Undo());
        Assert.Equal(afterD, tightStepEditor.DisplayText.ToString());
        Assert.True(tightStepEditor.Undo());
        Assert.Equal(afterC, tightStepEditor.DisplayText.ToString());
        Assert.True(tightStepEditor.Undo());
        Assert.Equal(afterB, tightStepEditor.DisplayText.ToString());
        Assert.False(tightStepEditor.Undo());

        Assert.True(tightStepEditor.Redo());
        Assert.True(tightStepEditor.Redo());
        Assert.True(tightStepEditor.Redo());
        Assert.Equal(afterE, tightStepEditor.DisplayText.ToString());
    }

    [Fact]
    public void CharBudget_EvictsOldestEntries() {
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 16, MaxUndoCharBudget: 20, CoalesceWindowMs: 0));
        string[] edits = ["AAAAAA", "BBBBBB", "CCCCCC", "DDDDD", "EEEEEEE", "0123456789"];
        var snapshots = new List<string>(edits.Length + 1) { "" };

        foreach (var edit in edits) {
            Assert.True(editor.InsertText(edit));
            snapshots.Add(editor.DisplayText.ToString());
        }

        Assert.True(editor.CanUndo);
        Assert.True(editor.UndoCount < edits.Length);

        // Draining Undo reverts newest edits in exact reverse order without corruption
        var idx = snapshots.Count - 1;
        while (editor.Undo()) {
            idx--;
            Assert.Equal(snapshots[idx], editor.DisplayText.ToString());
        }

        Assert.True(idx < snapshots.Count - 1);
        Assert.True(idx > 0);

        while (editor.Redo()) {
            idx++;
            Assert.Equal(snapshots[idx], editor.DisplayText.ToString());
        }

        Assert.Equal(snapshots.Count - 1, idx);
        Assert.Equal(snapshots[^1], editor.DisplayText.ToString());

        // Coalescing edits across the MaxUndoCharBudget ceiling preserves exact undo/redo round-trips
        var nearCeiling = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 16, MaxUndoCharBudget: 258, CoalesceWindowMs: 800));
        Assert.True(nearCeiling.InsertText(new string('a', 200), timestampMs: 0));
        for (var i = 0; i < 110; i++)
            Assert.True(nearCeiling.InsertText("👍🏽", timestampMs: 100 + i * 5L));

        var finalText = nearCeiling.DisplayText.ToString();
        var visited = new List<string> { finalText };
        while (nearCeiling.Undo()) {
            var current = nearCeiling.DisplayText.ToString();
            Assert.True(current.Length < visited[^1].Length);
            Assert.StartsWith(current, finalText, StringComparison.Ordinal);
            visited.Add(current);
        }

        Assert.True(visited.Count > 1);
        for (var i = visited.Count - 2; i >= 0; i--) {
            Assert.True(nearCeiling.Redo());
            Assert.Equal(visited[i], nearCeiling.DisplayText.ToString());
        }
    }

    [Fact]
    public void MaxUndoSteps_FifoEviction() {
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 3, MaxUndoCharBudget: 256, CoalesceWindowMs: 0));

        for (var i = 0; i < 10; i++)
            Assert.True(editor.InsertText($"{i}"));

        Assert.Equal(3, editor.UndoCount);
        Assert.True(editor.Undo());
        Assert.Equal("012345678", editor.DisplayText.ToString());
        Assert.True(editor.Undo());
        Assert.Equal("01234567", editor.DisplayText.ToString());
        Assert.True(editor.Undo());
        Assert.Equal("0123456", editor.DisplayText.ToString());
        Assert.False(editor.CanUndo);
        Assert.False(editor.Undo());

        for (var i = 0; i < 3; i++)
            Assert.True(editor.Redo());
        Assert.Equal("0123456789", editor.DisplayText.ToString());
    }

    [Fact]
    public void ReplaceSelection_RoundTrip() {
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 16, MaxUndoCharBudget: 256, CoalesceWindowMs: 800));
        editor.SetText("xxold_valyy");
        editor.SetSelection(2, 9);

        Assert.True(editor.InsertText("NEW_VALUE"));
        Assert.Equal("xxNEW_VALUEyy", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(11), editor.Selection);

        Assert.True(editor.Undo());
        Assert.Equal("xxold_valyy", editor.DisplayText.ToString());
        Assert.Equal(new TextSelection(2, 9), editor.Selection);

        Assert.True(editor.Redo());
        Assert.Equal("xxNEW_VALUEyy", editor.DisplayText.ToString());
        Assert.Equal(TextSelection.Collapsed(11), editor.Selection);
    }

    [Fact]
    public void Coalescing_RulesAndBoundaries() {
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 32, MaxUndoCharBudget: 512, CoalesceWindowMs: 800));

        // 1. Insert coalesces "hi " then splits at "go" after ASCII space, and splits again after ideographic space
        Assert.True(editor.InsertText("h", timestampMs: 100));
        Assert.True(editor.InsertText("i", timestampMs: 200));
        Assert.True(editor.InsertText(" ", timestampMs: 300));
        Assert.Equal(1, editor.UndoCount);

        Assert.True(editor.InsertText("g", timestampMs: 400));
        Assert.True(editor.InsertText("o", timestampMs: 500));
        Assert.True(editor.InsertText("\u3000", timestampMs: 600));
        Assert.Equal(2, editor.UndoCount);

        Assert.True(editor.InsertText("!", timestampMs: 700));
        Assert.Equal(3, editor.UndoCount);

        // 2. Gap equal to CoalesceWindowMs still merges; strictly exceeding starts a new entry
        Assert.True(editor.InsertText("?", timestampMs: 1500));
        Assert.Equal(3, editor.UndoCount);
        Assert.True(editor.InsertText(".", timestampMs: 2301));
        Assert.Equal(4, editor.UndoCount);

        // 3. Explicit BreakUndoCoalescing splits adjacent inserts
        editor.BreakUndoCoalescing();
        Assert.True(editor.InsertText(",", timestampMs: 2400));
        Assert.Equal(5, editor.UndoCount);

        // 4. Forward Delete coalesces in forward order ("hi")
        editor.SetSelection(0, 0);
        Assert.True(editor.Delete(timestampMs: 2500));
        Assert.True(editor.Delete(timestampMs: 2600));
        Assert.Equal(6, editor.UndoCount);

        // 5. Backspace coalesces in logical order (".,")
        editor.MoveDocumentEnd();
        Assert.True(editor.Backspace(timestampMs: 2700));
        Assert.True(editor.Backspace(timestampMs: 2800));
        Assert.Equal(7, editor.UndoCount);
        Assert.Equal(" go\u3000!?", editor.DisplayText.ToString());

        Assert.True(editor.Undo());
        Assert.Equal(" go\u3000!?.,", editor.DisplayText.ToString());
        Assert.True(editor.Undo());
        Assert.Equal("hi go\u3000!?.,", editor.DisplayText.ToString());

        // Redoing marks the redone entry non-coalesceable
        Assert.True(editor.Redo());
        Assert.True(editor.Redo());
        Assert.True(editor.Backspace(timestampMs: 2850));
        Assert.Equal(8, editor.UndoCount);

        // GB9b Prepend + Space forms a 2-char non-whitespace cluster, so a following insert still coalesces
        Assert.True(editor.InsertText("\u0600 ", timestampMs: 2900));
        Assert.True(editor.InsertText("a", timestampMs: 2950));
        Assert.Equal(9, editor.UndoCount);
    }

    [Fact]
    public void EditGroups_NestedEvictionAndOverflow() {
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 4, MaxUndoCharBudget: 64, CoalesceWindowMs: 800));

        editor.BeginEditGroup();
        editor.BeginEditGroup(); // nested
        Assert.True(editor.InsertText("a", timestampMs: 10));
        Assert.True(editor.InsertText("b", timestampMs: 20));
        editor.EndEditGroup();
        Assert.Throws<InvalidOperationException>(() => editor.Undo()); // outer group still open
        editor.EndEditGroup();

        // Nested group undoes and redoes atomically in one step
        Assert.True(editor.Undo());
        Assert.Equal("", editor.DisplayText.ToString());
        Assert.False(editor.CanUndo);

        Assert.True(editor.Redo());
        Assert.Equal("ab", editor.DisplayText.ToString());
        Assert.False(editor.CanRedo);

        // Evicting a stored group never leaves a partial half-group behind
        Assert.True(editor.InsertText("c", timestampMs: 1000));
        Assert.True(editor.InsertText("d", timestampMs: 2000));
        Assert.True(editor.InsertText("e", timestampMs: 3000));
        while (editor.Undo())
            Assert.NotEqual("a", editor.DisplayText.ToString());
        while (editor.Redo()) { }

        Assert.True(editor.InsertText("f", timestampMs: 4000));
        Assert.True(editor.Undo());
        Assert.Equal("abcde", editor.DisplayText.ToString());
        Assert.True(editor.Undo());
        Assert.Equal("abcd", editor.DisplayText.ToString());
        Assert.True(editor.Undo());
        Assert.Equal("abc", editor.DisplayText.ToString());
        Assert.True(editor.Undo());
        Assert.Equal("ab", editor.DisplayText.ToString());
        Assert.False(editor.Undo());

        // Active group exceeding MaxUndoSteps clears history and stays invalidated until closed
        editor.BeginEditGroup();
        for (var i = 0; i < 6; i++)
            Assert.True(editor.InsertText($"{i}", timestampMs: 10_000 + i * 1000L));
        editor.EndEditGroup();
        Assert.False(editor.CanUndo);
        Assert.Equal(0, editor.UndoCount);

        // Unmatched EndEditGroup fails fast
        Assert.Throws<InvalidOperationException>(editor.EndEditGroup);
    }

    [Fact]
    public void DisabledAndOversizedEdits() {
        var disabledBySteps = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 0, MaxUndoCharBudget: 128, CoalesceWindowMs: 800));
        Assert.True(disabledBySteps.InsertText("abc"));
        Assert.Equal("abc", disabledBySteps.DisplayText.ToString());
        Assert.False(disabledBySteps.CanUndo);
        Assert.Equal(0, disabledBySteps.UndoCount);

        var disabledByBudget = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 8, MaxUndoCharBudget: 0, CoalesceWindowMs: 800));
        Assert.True(disabledByBudget.InsertText("abc"));
        Assert.False(disabledByBudget.CanUndo);
        Assert.Equal(0, disabledByBudget.UndoCount);

        var small = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 8, MaxUndoCharBudget: 4, CoalesceWindowMs: 800));
        Assert.True(small.InsertText("ab"));
        Assert.Equal(1, small.UndoCount);

        // Oversized edit clears prior history to prevent desynchronized Undo
        Assert.True(small.InsertText("12345"));
        Assert.Equal("ab12345", small.DisplayText.ToString());
        Assert.False(small.CanUndo);
        Assert.Equal(0, small.UndoCount);

        Assert.True(small.InsertText("z"));
        Assert.True(small.Undo());
        Assert.Equal("ab12345", small.DisplayText.ToString());
    }

    [Fact]
    public void ClearUndoHistory_PreservesState() {
        var editor = new TextEditorState();
        Assert.True(editor.InsertText("abc", timestampMs: 0));
        Assert.True(editor.InsertText("def", timestampMs: 2000));
        Assert.True(editor.Undo());
        editor.SetSelection(1, 3);

        var version = editor.Version;
        var selectionVersion = editor.SelectionVersion;
        var selection = editor.Selection;
        Assert.Equal(1, editor.UndoCount);
        Assert.Equal(1, editor.RedoCount);

        editor.ClearUndoHistory();

        Assert.False(editor.CanUndo);
        Assert.False(editor.CanRedo);
        Assert.Equal(0, editor.UndoCount);
        Assert.Equal(0, editor.RedoCount);
        Assert.Equal("abc", editor.DisplayText.ToString());
        Assert.Equal(selection, editor.Selection);
        Assert.Equal(version, editor.Version);
        Assert.Equal(selectionVersion, editor.SelectionVersion);

        // Subsequent edits resume recording undo history cleanly
        Assert.True(editor.InsertText("Z", timestampMs: 4000));
        Assert.Equal("aZ", editor.DisplayText.ToString());
        Assert.Equal(1, editor.UndoCount);
        Assert.True(editor.Undo());
        Assert.Equal("abc", editor.DisplayText.ToString());
        Assert.Equal(selection, editor.Selection);
    }

    [Fact]
    public void SteadyState_ZeroAllocations() {
        var editor = new TextEditorState(new TextEditorOptions(MaxUndoSteps: 16, MaxUndoCharBudget: 64, CoalesceWindowMs: 800));
        editor.SetText("seed");

        // Warm up text buffer and undo pool to full budget ceiling
        for (var i = 0; i < 32; i++) {
            var t = i * 2000L;
            editor.MoveDocumentEnd();
            editor.InsertText("1234", t);
            editor.InsertText("x", t + 10);
            editor.InsertText("y", t + 20);
            editor.BreakUndoCoalescing();
            editor.Backspace(timestampMs: t + 30);
            editor.Backspace(timestampMs: t + 40);
            editor.SetSelection(4, 8);
            editor.Delete(timestampMs: t + 50);
            Assert.True(editor.Undo());
            Assert.True(editor.Redo());
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) {
            var t = 100_000L + i * 2000L;
            editor.MoveDocumentEnd();
            editor.InsertText("1234", t);
            editor.InsertText("x", t + 10);
            editor.InsertText("y", t + 20);
            editor.BreakUndoCoalescing();
            editor.Backspace(timestampMs: t + 30);
            editor.Backspace(timestampMs: t + 40);
            editor.SetSelection(4, 8);
            editor.Delete(timestampMs: t + 50);
            Assert.True(editor.Undo());
            Assert.True(editor.Redo());
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal("seed", editor.DisplayText.ToString());
    }

    [Fact]
    public void Coalescing_LongInsertBurst() {
        // Long RI flag and Indic conjunct bursts must coalesce in linear time with 0 B allocated.
        const int clusterCount = 8000;
        var editor = new TextEditorState(new TextEditorOptions(
            MaxUndoSteps: 16,
            MaxUndoCharBudget: 65_536,
            CoalesceWindowMs: 800
        ));

        // Pre-warm JIT and text/undo pool capacity to steady-state ceiling
        var warmText = new string('a', clusterCount * 4 + 16);
        editor.SetText(warmText);
        editor.SelectAll();
        Assert.True(editor.InsertText("x", timestampMs: 10));
        editor.Clear();
        Assert.True(editor.InsertText("🇯🇵", timestampMs: 20));
        Assert.True(editor.InsertText("🇯🇵", timestampMs: 25));
        Assert.True(editor.Undo());
        Assert.True(editor.Redo());
        editor.Clear();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var beforeAlloc = GC.GetAllocatedBytesForCurrentThread();

        long ts = 100;
        for (var i = 0; i < clusterCount; i++) {
            ts += 5;
            editor.InsertText("🇯🇵", ts);
        }

        var flagUndoCount = editor.UndoCount;
        var flagLenAfterInsert = editor.Length;
        var undone = editor.Undo();
        var flagLenAfterUndo = editor.Length;
        var redone = editor.Redo();
        var flagLenAfterRedo = editor.Length;

        editor.Clear();
        for (var i = 0; i < clusterCount; i++) {
            ts += 5;
            editor.InsertText("\u0915\u093C", ts);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
        sw.Stop();

        Assert.Equal(1, flagUndoCount);
        Assert.Equal(clusterCount * 4, flagLenAfterInsert);
        Assert.True(undone);
        Assert.Equal(0, flagLenAfterUndo);
        Assert.True(redone);
        Assert.Equal(clusterCount * 4, flagLenAfterRedo);
        Assert.Equal(1, editor.UndoCount);
        Assert.Equal(clusterCount * 2, editor.Length);
        Assert.Equal(0L, allocated);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"Expected linear coalesced insert burst, took {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void Coalescing_LongBackspaceBurst() {
        // Large coalesced backspace bursts must remain linear and round-trip Undo/Redo.
        const int count = 40_000;
        var text = string.Create(count, 0, static (span, _) => {
            for (var i = 0; i < span.Length; i++)
                span[i] = (char)('a' + i % 26);
        });
        var editor = new TextEditorState(new TextEditorOptions(
            MaxUndoSteps: 16,
            MaxUndoCharBudget: 262_144,
            CoalesceWindowMs: 800
        ));

        // Warm up JIT and backing buffers
        editor.SetText(text);
        long ts = 100;
        for (var i = 0; i < 64; i++) {
            ts += 5;
            editor.Backspace(timestampMs: ts);
        }

        Assert.True(editor.Undo());
        editor.SetText(text);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < count; i++) {
            ts += 5;
            Assert.True(editor.Backspace(timestampMs: ts));
        }

        sw.Stop();
        Assert.True(editor.IsEmpty);
        Assert.Equal(1, editor.UndoCount);
        Assert.True(editor.Undo());
        Assert.Equal(text, editor.DisplayText.ToString());
        Assert.True(editor.Redo());
        Assert.True(editor.IsEmpty);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"Expected linear coalesced backspace burst, took {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void Coalescing_WrappedBackspaceBurst() {
        const int count = 16_000;
        var text = string.Create(count - 4, 0, static (span, _) => {
            for (var i = 0; i < span.Length; i++)
                span[i] = (char)('a' + i % 26);
        });
        var editor = new TextEditorState(new TextEditorOptions(
            MaxUndoSteps: count + 16,
            MaxUndoCharBudget: count + 4,
            CoalesceWindowMs: 800
        ));

        // Warm up coalesced Backspace JIT path before filling the undo pool
        Assert.True(editor.InsertText("ab", timestampMs: 0));
        Assert.True(editor.Backspace(timestampMs: 10));
        Assert.True(editor.Backspace(timestampMs: 15));
        editor.Clear();

        // Fill text buffer and undo pool past its budget ceiling with 1-char edits so the burst wraps over live entries
        for (var i = 0; i < 6; i++) {
            Assert.True(editor.InsertText("x", timestampMs: 0));
            editor.BreakUndoCoalescing();
        }

        for (var i = 0; i < 6; i++) {
            Assert.True(editor.Backspace(timestampMs: 0));
            editor.BreakUndoCoalescing();
        }

        for (var i = 0; i < text.Length; i++) {
            Assert.True(editor.InsertText(text.AsSpan(i, 1), timestampMs: 0));
            editor.BreakUndoCoalescing();
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        long ts = 100;
        for (var i = 0; i < text.Length; i++) {
            ts += 5;
            Assert.True(editor.Backspace(timestampMs: ts));
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
        sw.Stop();

        Assert.Equal(0L, allocated);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"Expected linear wrapped-pool backspace burst, took {sw.ElapsedMilliseconds} ms.");
        Assert.True(editor.IsEmpty);
        Assert.True(editor.Undo());
        Assert.Equal(text, editor.DisplayText.ToString());
        Assert.True(editor.Redo());
        Assert.True(editor.IsEmpty);
    }
}
