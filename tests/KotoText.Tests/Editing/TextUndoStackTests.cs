namespace KotoText.Tests.Editing;

public sealed class TextUndoStackTests {
    [Fact]
    public void ProgressiveGrowth_BeyondInitialCapacities_RoundTripsExactHistory() {
        var stack = new TextUndoStack(maxSteps: 64, maxCharBudget: 4096, coalesceWindowMs: 800);
        const int steps = 40; // Exceeds InitialOpsCapacity (16) and InitialPoolCapacity (256)

        for (var i = 0; i < steps; i++) {
            var payload = $"item_{i:D2}_payload";
            var delta = new TextEditDelta(
                index: i * 10,
                deleted: ReadOnlySpan<char>.Empty,
                inserted: payload,
                beforeSelection: TextSelection.Collapsed(i * 10),
                afterSelection: TextSelection.Collapsed(i * 10 + payload.Length),
                coalesce: CoalesceMode.None,
                timestampMs: i * 1000L
            );
            Assert.True(stack.Push(in delta));
        }

        Assert.Equal(steps, stack.UndoCount);
        Assert.Equal(0, stack.RedoCount);

        for (var i = steps - 1; i >= 0; i--) {
            Assert.True(stack.TryPopUndo(out var op));
            Assert.Equal(i * 10, op.Index);
            Assert.Equal($"item_{i:D2}_payload", stack.GetInserted(in op).ToString());
            Assert.True(stack.GetDeleted(in op).IsEmpty);
        }

        Assert.False(stack.CanUndo);
        Assert.Equal(steps, stack.RedoCount);

        for (var i = 0; i < steps; i++) {
            Assert.True(stack.TryPopRedo(out var op));
            Assert.Equal($"item_{i:D2}_payload", stack.GetInserted(in op).ToString());
        }

        Assert.Equal(steps, stack.UndoCount);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void RingPoolWrap_TailResidentAndWrappedEntries_EvictsClockwiseWithoutCorruption() {
        // Budget = 20 chars:
        // Op0: 6 chars [0..6)   ("AAAAAA")
        // Op1: 6 chars [6..12)  ("BBBBBB")
        // Op2: 6 chars [12..18) ("CCCCCC") -> poolTail = 18
        // Op3: 5 chars -> wraps to [0..5) ("DDDDD"), evicts Op0 ([0..6)), keeps Op1 [6..12) and Op2 [12..18)
        // Op4: 7 chars -> [5..12) ("EEEEEEE"), evicts Op1 ([6..12)), keeps Op2 [12..18) and Op3 [0..5)
        // Now pool has: Oldest=Op2 [12..18), Op3 [0..5), Op4 [5..12), poolTail=12.
        // Op5: 10 chars -> 12+10=22 > 20 -> wraps to [0..10)!
        // Must FIRST evict tail-resident Op2 [12..18), THEN evict prefix Op3 [0..5) & Op4 [5..12)!
        var stack = new TextUndoStack(maxSteps: 16, maxCharBudget: 20, coalesceWindowMs: 0);

        PushInsert(stack, 0, "AAAAAA");
        PushInsert(stack, 6, "BBBBBB");
        PushInsert(stack, 12, "CCCCCC");
        PushInsert(stack, 18, "DDDDD");
        PushInsert(stack, 23, "EEEEEEE");

        Assert.Equal(3, stack.UndoCount);

        PushInsert(stack, 30, "0123456789");
        Assert.Equal(1, stack.UndoCount);
        Assert.True(stack.TryPopUndo(out var top));
        Assert.Equal("0123456789", stack.GetInserted(in top).ToString());
        Assert.False(stack.TryPopUndo(out _));
    }

    [Fact]
    public void RingPoolWrap_MaxUndoStepsFifoEviction_KeepsNewestEntriesIntact() {
        var stack = new TextUndoStack(maxSteps: 3, maxCharBudget: 256, coalesceWindowMs: 0);

        for (var i = 0; i < 10; i++)
            PushInsert(stack, i, $"{i}");

        Assert.Equal(3, stack.UndoCount);
        for (var i = 9; i >= 7; i--) {
            Assert.True(stack.TryPopUndo(out var op));
            Assert.Equal($"{i}", stack.GetInserted(in op).ToString());
        }

        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void ReplaceOperation_DeletedAndInsertedSlicesAreDistinctAndExact() {
        var stack = new TextUndoStack(maxSteps: 16, maxCharBudget: 256, coalesceWindowMs: 800);
        var replace = new TextEditDelta(
            index: 2,
            deleted: "old_val",
            inserted: "NEW_VALUE",
            beforeSelection: new TextSelection(2, 9),
            afterSelection: TextSelection.Collapsed(11)
        );

        Assert.True(stack.Push(in replace));
        Assert.True(stack.TryPopUndo(out var op));
        Assert.Equal("old_val", stack.GetDeleted(in op).ToString());
        Assert.Equal("NEW_VALUE", stack.GetInserted(in op).ToString());

        Assert.True(stack.TryPopRedo(out var redone));
        Assert.Equal("old_val", stack.GetDeleted(in redone).ToString());
        Assert.Equal("NEW_VALUE", stack.GetInserted(in redone).ToString());
    }

    [Fact]
    public void Coalescing_InsertDeleteBackspace_RespectsBoundariesTimeWindowAndBreaks() {
        var stack = new TextUndoStack(maxSteps: 32, maxCharBudget: 512, coalesceWindowMs: 800);

        // 1. Insert coalesces "hi " then splits at "go" after whitespace
        PushInsert(stack, 0, "h", CoalesceMode.Insert, 100);
        PushInsert(stack, 1, "i", CoalesceMode.Insert, 200);
        PushInsert(stack, 2, " ", CoalesceMode.Insert, 300);
        Assert.Equal(1, stack.UndoCount);

        PushInsert(stack, 3, "g", CoalesceMode.Insert, 400);
        PushInsert(stack, 4, "o", CoalesceMode.Insert, 500);
        Assert.Equal(2, stack.UndoCount);

        // 2. Gap equal to coalesceWindowMs still merges; strictly exceeding starts a new entry
        PushInsert(stack, 5, "!", CoalesceMode.Insert, 1300);
        Assert.Equal(2, stack.UndoCount);
        PushInsert(stack, 6, ".", CoalesceMode.Insert, 2101);
        Assert.Equal(3, stack.UndoCount);

        // 3. Explicit BreakCoalescing splits adjacent inserts
        stack.BreakCoalescing();
        PushInsert(stack, 7, "?", CoalesceMode.Insert, 2200);
        Assert.Equal(4, stack.UndoCount);

        // 4. Forward Delete coalesces in forward order ("ab")
        PushDelete(stack, 0, "a", CoalesceMode.Delete, 2300);
        PushDelete(stack, 0, "b", CoalesceMode.Delete, 2400);
        Assert.Equal(5, stack.UndoCount);

        // 5. Backspace coalesces in logical order ("xy" when deleting 'y' then 'x')
        PushDelete(stack, 4, "y", CoalesceMode.Backspace, 2500);
        PushDelete(stack, 3, "x", CoalesceMode.Backspace, 2600);
        Assert.Equal(6, stack.UndoCount);

        Assert.True(stack.TryPopUndo(out var bsOp));
        Assert.Equal(3, bsOp.Index);
        Assert.Equal("xy", stack.GetDeleted(in bsOp).ToString());

        Assert.True(stack.TryPopUndo(out var delOp));
        Assert.Equal(0, delOp.Index);
        Assert.Equal("ab", stack.GetDeleted(in delOp).ToString());

        // Redoing marks the redone op non-coalesceable
        Assert.True(stack.TryPopRedo(out _));
        Assert.True(stack.TryPopRedo(out _));
        PushDelete(stack, 2, "z", CoalesceMode.Backspace, 2650);
        Assert.Equal(7, stack.UndoCount);
    }

    [Fact]
    public void Coalescing_AtPoolCeilingWithoutTailRoom_FallsBackToFreshEntryAtZero() {
        // Pool starts at min(300, max(len, 256)) = 256, ceiling = 300.
        // Fill 255 chars then coalesce a delta that exceeds 300 after GrowPool -> falls back cleanly to a fresh op.
        var stack = new TextUndoStack(maxSteps: 16, maxCharBudget: 300, coalesceWindowMs: 800);

        PushInsert(stack, 0, new string('a', 200), CoalesceMode.None, 0);
        PushInsert(stack, 200, new string('b', 55), CoalesceMode.Insert, 100);
        Assert.Equal(2, stack.UndoCount);

        // 255 + 50 = 305 > 300 -> GrowPool reaches 300, still lacks tail room -> falls back to Push -> wraps cleanly
        PushInsert(stack, 255, new string('c', 50), CoalesceMode.Insert, 200);
        Assert.Equal(2, stack.UndoCount);

        Assert.True(stack.TryPopUndo(out var opC));
        Assert.Equal(50, opC.InsertedLength);
        Assert.Equal(new string('c', 50), stack.GetInserted(in opC).ToString());

        Assert.True(stack.TryPopUndo(out var opB));
        Assert.Equal(55, opB.InsertedLength);
        Assert.Equal(new string('b', 55), stack.GetInserted(in opB).ToString());
    }

    [Fact]
    public void NestedEditGroups_UndoRedoAtomically_AndEvictWholeGroupOrInvalidateOnOverflow() {
        var stack = new TextUndoStack(maxSteps: 4, maxCharBudget: 64, coalesceWindowMs: 800);

        stack.BeginEditGroup();
        stack.BeginEditGroup(); // nested
        PushInsert(stack, 0, "a", CoalesceMode.Insert, 10);
        PushInsert(stack, 1, "b", CoalesceMode.Insert, 20);
        stack.EndEditGroup();
        Assert.True(stack.IsInEditGroup);
        stack.EndEditGroup();
        Assert.False(stack.IsInEditGroup);

        // Ops inside group never coalesce and share one GroupId
        Assert.Equal(2, stack.UndoCount);
        Assert.True(stack.TryPopUndo(out var second));
        Assert.True(second.GroupId > 0);
        Assert.True(stack.TryPopUndo(out var first, second.GroupId));
        Assert.Equal(second.GroupId, first.GroupId);
        Assert.False(stack.TryPopUndo(out _));

        // Redo group atomically
        Assert.True(stack.TryPopRedo(out var r1));
        Assert.True(stack.TryPopRedo(out var r2, r1.GroupId));
        Assert.Equal("a", stack.GetInserted(in r1).ToString());
        Assert.Equal("b", stack.GetInserted(in r2).ToString());

        // Evicting oldest op inside a stored group evicts the entire group atomically
        PushInsert(stack, 2, "c", CoalesceMode.None, 30);
        PushInsert(stack, 3, "d", CoalesceMode.None, 40);
        Assert.Equal(4, stack.UndoCount); // [g1:a, g1:b, c, d]
        PushInsert(stack, 4, "e", CoalesceMode.None, 50); // Evicts BOTH g1:a and g1:b!
        Assert.Equal(3, stack.UndoCount); // [c, d, e]

        // Active group exceeding maxSteps clears history and stays invalidated until closed
        stack.BeginEditGroup();
        for (var i = 0; i < 6; i++)
            PushInsert(stack, i, $"{i}");
        stack.EndEditGroup();
        Assert.Equal(0, stack.UndoCount);

        // Unmatched EndEditGroup fails fast
        Assert.Throws<InvalidOperationException>(() => stack.EndEditGroup());
    }

    [Fact]
    public void DisabledOrOversizedEdit_HandlesCleanlyWithoutDesync() {
        var disabled = new TextUndoStack(maxSteps: 0, maxCharBudget: 128, coalesceWindowMs: 800);
        Assert.False(disabled.IsEnabled);
        Assert.False(PushInsert(disabled, 0, "abc"));
        Assert.False(disabled.CanUndo);

        var small = new TextUndoStack(maxSteps: 8, maxCharBudget: 4, coalesceWindowMs: 800);
        Assert.True(PushInsert(small, 0, "ab"));
        Assert.Equal(1, small.UndoCount);
        // Oversized op clears prior history to prevent desynchronized Undo
        Assert.False(PushInsert(small, 2, "12345"));
        Assert.Equal(0, small.UndoCount);
    }

    [Fact]
    public void SteadyStateRingWrapAndCoalesce_ZeroAllocations() {
        var stack = new TextUndoStack(maxSteps: 16, maxCharBudget: 64, coalesceWindowMs: 800);

        // Warm up ops and pool to full budget ceiling
        for (var i = 0; i < 64; i++)
            PushInsert(stack, i, "abcd", CoalesceMode.None, i * 1000L);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) {
            PushInsert(stack, 0, "x", CoalesceMode.Insert, 100_000L + i * 10L);
            PushInsert(stack, 1, "y", CoalesceMode.Insert, 100_005L + i * 10L);
            stack.BreakCoalescing();
            PushDelete(stack, 1, "y", CoalesceMode.Backspace, 100_006L + i * 10L);
            PushDelete(stack, 0, "x", CoalesceMode.Backspace, 100_007L + i * 10L);
            Assert.True(stack.TryPopUndo(out _));
            Assert.True(stack.TryPopRedo(out _));
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void SteadyStateWithLargeCharBudget_ReusesRingPrefixWithoutGrowingPool() {
        var stack = new TextUndoStack(maxSteps: 16, maxCharBudget: 262_144, coalesceWindowMs: 800);

        // Warm up past maxSteps (16) and initial pool size (256) so both push and coalesce wrap around prefix
        for (var i = 0; i < 300; i++) {
            var t = i * 2000L;
            Assert.True(PushInsert(stack, 0, "a", CoalesceMode.Insert, t));
            Assert.True(PushInsert(stack, 1, "b", CoalesceMode.Insert, t + 50));
            Assert.True(PushDelete(stack, 1, "b", CoalesceMode.Backspace, t + 1000));
            Assert.True(PushDelete(stack, 0, "a", CoalesceMode.Backspace, t + 1050));
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) {
            var t = 1_000_000L + i * 2000L;
            Assert.True(PushInsert(stack, 0, "x", CoalesceMode.Insert, t));
            Assert.True(PushInsert(stack, 1, "y", CoalesceMode.Insert, t + 50));
            Assert.True(PushDelete(stack, 1, "y", CoalesceMode.Backspace, t + 1000));
            Assert.True(PushDelete(stack, 0, "x", CoalesceMode.Backspace, t + 1050));
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(16, stack.UndoCount);

        // Verify all 16 surviving wrapped entries remain intact across Undo
        for (var i = 0; i < 8; i++) {
            Assert.True(stack.TryPopUndo(out var bs));
            Assert.Equal("xy", stack.GetDeleted(in bs).ToString());
            Assert.True(stack.TryPopUndo(out var ins));
            Assert.Equal("xy", stack.GetInserted(in ins).ToString());
        }

        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void GrowPoolWhenWrapped_PreservesAllSurvivingEntriesWithoutPrematureEviction() {
        var stack = new TextUndoStack(maxSteps: 16, maxCharBudget: 1000, coalesceWindowMs: 0);

        // Fill 256-char initial pool, evict prefix via step cap, wrap to 0, then push a 600-char op
        var smallStepStack = new TextUndoStack(maxSteps: 3, maxCharBudget: 1000, coalesceWindowMs: 0);
        Assert.True(PushInsert(smallStepStack, 0, new string('a', 100)));
        Assert.True(PushInsert(smallStepStack, 100, new string('b', 140))); // [100..240)
        Assert.True(PushInsert(smallStepStack, 240, new string('c', 10)));  // [240..250)
        // Evicts 'a' [0..100) via maxSteps=3; [0..20) is free -> wraps 'd' to [0..20), leaving wrapped pool (active = 170)
        Assert.True(PushInsert(smallStepStack, 250, new string('d', 20)));
        // Evicts 'b' [100..240) via maxSteps=3 -> active = 'c'(10) + 'd'(20) = 30; now push 600 chars
        Assert.True(PushInsert(smallStepStack, 270, new string('e', 600)));

        Assert.Equal(3, smallStepStack.UndoCount);
        Assert.True(smallStepStack.TryPopUndo(out var e));
        Assert.Equal(new string('e', 600), smallStepStack.GetInserted(in e).ToString());
        Assert.True(smallStepStack.TryPopUndo(out var d));
        Assert.Equal(new string('d', 20), smallStepStack.GetInserted(in d).ToString());
        Assert.True(smallStepStack.TryPopUndo(out var c));
        Assert.Equal(new string('c', 10), smallStepStack.GetInserted(in c).ToString());

        // Also verify wrapped growth when no maxSteps eviction occurs (pool still below _maxCharBudget)
        Assert.True(PushInsert(stack, 0, new string('p', 200)));
        Assert.True(PushInsert(stack, 200, new string('q', 50)));
        Assert.True(PushInsert(stack, 250, new string('r', 600)));
        Assert.Equal(3, stack.UndoCount);
    }

    [Fact]
    public void Coalescing_LongContextDependentInsertBurst_RemainsLinearAndPreservesWhitespaceRules() {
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
        Assert.True(sw.ElapsedMilliseconds < 500, $"Expected linear coalesced insert burst, took {sw.ElapsedMilliseconds} ms.");

        // GB9b Prepend + Space ("\u0600 ") is a 2-char non-whitespace cluster (coalesces with 'a'),
        // whereas standalone BMP/ideographic spaces (" " / "\u3000") split before non-whitespace 'a'.
        var wsStack = new TextUndoStack(maxSteps: 16, maxCharBudget: 128, coalesceWindowMs: 800);
        Assert.True(PushInsert(wsStack, 0, "\u0600 ", CoalesceMode.Insert, 100));
        Assert.True(PushInsert(wsStack, 2, "a", CoalesceMode.Insert, 150));
        Assert.Equal(1, wsStack.UndoCount);
        Assert.True(PushInsert(wsStack, 3, "\u3000", CoalesceMode.Insert, 200));
        Assert.Equal(1, wsStack.UndoCount);
        Assert.True(PushInsert(wsStack, 4, "b", CoalesceMode.Insert, 250));
        Assert.Equal(2, wsStack.UndoCount);
    }

    [Fact]
    public void Coalescing_LongBackspaceBurst_RemainsLinearRoundTripsAndZeroAllocInSteadyState() {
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
        Assert.True(sw.ElapsedMilliseconds < 250, $"Expected linear coalesced backspace burst, took {sw.ElapsedMilliseconds} ms.");

        // Tight wrapped ring-pool backspace burst must preserve exact slice order and allocate 0 B in steady state
        var stack = new TextUndoStack(maxSteps: 8, maxCharBudget: 32, coalesceWindowMs: 800);
        for (var round = 0; round < 20; round++) {
            var t = round * 5000L;
            Assert.True(PushInsert(stack, 0, "01234567", CoalesceMode.None, t));
            for (var k = 7; k >= 0; k--)
                Assert.True(PushDelete(stack, k, ((char)('0' + k)).ToString(), CoalesceMode.Backspace, t + 100 + (7 - k) * 10L));
        }

        var beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 50; round++) {
            var t = 500_000L + round * 5000L;
            Assert.True(PushInsert(stack, 0, "abcdefgh", CoalesceMode.None, t));
            for (var k = 7; k >= 0; k--)
                Assert.True(PushDelete(stack, k, "abcdefgh".AsSpan(k, 1), CoalesceMode.Backspace, t + 100 + (7 - k) * 10L));
            Assert.True(stack.TryPopUndo(out var bsOp));
            Assert.True(stack.GetDeleted(in bsOp).SequenceEqual("abcdefgh"));
            Assert.True(stack.TryPopRedo(out _));
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeAlloc);
    }

    [Fact]
    public void Coalescing_WrappedFullPoolBackspaceBurst_RemainsLinearExactAndZeroAlloc() {
        const int count = 16_000;
        var stack = new TextUndoStack(maxSteps: count + 10, maxCharBudget: count + 4, coalesceWindowMs: 800);

        // Fill pool to ceiling with 1-char ops and wrap top so 1-char entries sit directly ahead of _poolTail
        for (var i = 0; i < count + 2; i++)
            Assert.True(PushInsert(stack, i, "a", CoalesceMode.None, 0));
        Assert.True(PushInsert(stack, 0, "123", CoalesceMode.None, 0));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        long ts = 100;
        var burstLen = count - 4;
        for (var i = 0; i < burstLen; i++) {
            ts += 5;
            var pos = burstLen - 1 - i;
            var ch = (char)('a' + pos % 26);
            ReadOnlySpan<char> del = [ch];
            Assert.True(PushDelete(stack, pos, del, CoalesceMode.Backspace, ts));
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
        sw.Stop();

        Assert.Equal(0L, allocated);
        Assert.True(sw.ElapsedMilliseconds < 100, $"Expected linear wrapped-pool backspace burst, took {sw.ElapsedMilliseconds} ms.");
        Assert.True(stack.TryPopUndo(out var op));
        Assert.Equal(0, op.Index);
        var deleted = stack.GetDeleted(in op);
        Assert.Equal(burstLen, deleted.Length);
        for (var i = 0; i < burstLen; i++)
            Assert.Equal((char)('a' + i % 26), deleted[i]);

        // Below-ceiling wrapped pool where GrowPool(needed) clamps to maxCharBudget preserves all surviving entries
        var clampedGrow = new TextUndoStack(maxSteps: 4, maxCharBudget: 300, coalesceWindowMs: 800);
        Assert.True(PushInsert(clampedGrow, 0, new string('a', 100), CoalesceMode.None, 0));   // [0..100)
        Assert.True(PushInsert(clampedGrow, 100, new string('b', 140), CoalesceMode.None, 10)); // [100..240)
        Assert.True(PushInsert(clampedGrow, 240, new string('c', 10), CoalesceMode.None, 20));  // [240..250)
        Assert.True(PushInsert(clampedGrow, 250, new string('d', 5), CoalesceMode.None, 30));   // [250..255), Pool.Length == 256
        // Evicts 'a' via maxSteps=4 and wraps Backspace into [0..98) without growing (active=253, Oldest=100 >= _poolTail=98)
        Assert.True(PushDelete(clampedGrow, 400, new string('x', 98), CoalesceMode.Backspace, 100));
        // needed=49 -> active+1=254 <= 300 < active+49=302 -> GrowPool(49) clamps to 300 and preserves all 4 entries
        Assert.True(PushDelete(clampedGrow, 399, "y", CoalesceMode.Backspace, 110));
        Assert.Equal(4, clampedGrow.UndoCount);
        Assert.True(clampedGrow.TryPopUndo(out var grownBs));
        Assert.Equal("y" + new string('x', 98), clampedGrow.GetDeleted(in grownBs).ToString());
        Assert.True(clampedGrow.TryPopUndo(out var dOp));
        Assert.Equal("ddddd", clampedGrow.GetInserted(in dOp).ToString());
        Assert.True(clampedGrow.TryPopUndo(out var cOp));
        Assert.Equal(new string('c', 10), clampedGrow.GetInserted(in cOp).ToString());
        Assert.True(clampedGrow.TryPopUndo(out var bOp));
        Assert.Equal(new string('b', 140), clampedGrow.GetInserted(in bOp).ToString());
    }

    private static bool PushInsert(
        TextUndoStack stack,
        int index,
        ReadOnlySpan<char> text,
        CoalesceMode coalesce = CoalesceMode.None,
        long timestampMs = 0
    ) {
        var delta = new TextEditDelta(
            index,
            ReadOnlySpan<char>.Empty,
            text,
            TextSelection.Collapsed(index),
            TextSelection.Collapsed(index + text.Length),
            coalesce,
            timestampMs
        );
        return stack.Push(in delta);
    }

    private static bool PushDelete(
        TextUndoStack stack,
        int index,
        ReadOnlySpan<char> deleted,
        CoalesceMode coalesce = CoalesceMode.None,
        long timestampMs = 0
    ) {
        var delta = new TextEditDelta(
            index,
            deleted,
            ReadOnlySpan<char>.Empty,
            TextSelection.Collapsed(index + deleted.Length),
            TextSelection.Collapsed(index),
            coalesce,
            timestampMs
        );
        return stack.Push(in delta);
    }
}
