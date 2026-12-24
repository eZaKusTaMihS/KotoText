using KotoText.Tests.TestSupport;
using KotoText.Unicode;

namespace KotoText.Tests.Editing;

public sealed class EditingFuzzTests {
    private static readonly string[] BurstClusters = ["a", "b", " ", "e\u0301", "中", "😀", "👍🏽"];

    [Fact]
    public void TextEditorState_RandomOperations_PreserveSelectionBoundsOptionsImeAndUndoInvariants() {
        var sequences = FuzzSupport.GetIterations(80);
        var rng = FuzzSupport.CreateRandom(salt: 301);
        var provider = new MockFontProvider(defaultAdvance: 10f, wideAdvance: 20f);
        var layout = new TextLayout();
        var layoutStyle = new TextStyle(FontId.Default, 16f, new TextColor(255, 255, 255, 255));
        Span<char> copyBuf = stackalloc char[128];

        for (var seq = 0; seq < sequences; seq++) {
            var singleLine = rng.Next(2) == 0;
            var maxLength = rng.Next(3) switch { 0 => 0, 1 => 12, _ => 24 };
            var limitMode = rng.Next(2) == 0 ? TextLengthLimitMode.Utf16CodeUnits : TextLengthLimitMode.GraphemeClusters;
            var tightUndo = rng.Next(2) == 0;
            var options = new TextEditorOptions(
                SingleLine: singleLine,
                MaxLength: maxLength,
                MaxLengthMode: limitMode,
                MaxUndoSteps: tightUndo ? rng.Next(3, 10) : 256,
                MaxUndoCharBudget: tightUndo ? rng.Next(10, 48) : 320,
                CoalesceWindowMs: rng.Next(3) switch { 0 => 0, 1 => 50, _ => 500 }
            );

            var editor = new TextEditorState(in options);
            var initial = FuzzSupport.NextEditText(rng, 0, 10);
            editor.SetText(initial);
            var timeline = new List<string> { editor.DisplayText.ToString() };
            var timelinePos = 0;
            var ts = 100L;

            var steps = 45;
            for (var step = 0; step < steps; step++) {
                ts += rng.Next(4) switch { 0 => 10, 1 => 30, 2 => 100, _ => 1000 };
                var layoutOpts = rng.Next(4) switch {
                    0 => new TextLayoutOptions(MaxWidth: 35f, MaxLines: 2, Overflow: TextOverflow.Ellipsis),
                    1 => new TextLayoutOptions(MaxWidth: 55f),
                    _ => new TextLayoutOptions(MaxWidth: 75f)
                };
                var ctx = $"seed={FuzzSupport.BaseSeed} seq={seq} step={step} single={singleLine} maxLen={maxLength} mode={limitMode} tightUndo={tightUndo}";
                ulong vBefore = editor.Version, svBefore = editor.SelectionVersion;

                switch (rng.Next(17)) {
                    case 0 or 1 or 2: {
                        var insert = rng.Next(6) == 0 && !editor.IsEmpty
                            ? editor.DisplayText[..Math.Min(editor.Length, rng.Next(1, 5))]
                            : FuzzSupport.NextEditText(rng, 0, 4).AsSpan();
                        var changed = editor.InsertText(insert, ts);
                        AssertMutationVersions(editor, changed, vBefore, svBefore, ctx);
                        if (changed)
                            RecordTimeline(timeline, ref timelinePos, editor.DisplayText.ToString());
                        break;
                    }
                    case 3: {
                        var changed = editor.Backspace(byWord: rng.Next(3) == 0, timestampMs: ts);
                        AssertMutationVersions(editor, changed, vBefore, svBefore, ctx);
                        if (changed)
                            RecordTimeline(timeline, ref timelinePos, editor.DisplayText.ToString());
                        break;
                    }
                    case 4: {
                        var changed = editor.Delete(byWord: rng.Next(3) == 0, timestampMs: ts);
                        AssertMutationVersions(editor, changed, vBefore, svBefore, ctx);
                        if (changed)
                            RecordTimeline(timeline, ref timelinePos, editor.DisplayText.ToString());
                        break;
                    }
                    case 5: {
                        var moved = editor.MoveLeft(extendSelection: rng.Next(2) == 0, byWord: rng.Next(3) == 0);
                        AssertNavigationVersions(editor, moved, vBefore, svBefore, ctx);
                        break;
                    }
                    case 6: {
                        var moved = editor.MoveRight(extendSelection: rng.Next(2) == 0, byWord: rng.Next(3) == 0);
                        AssertNavigationVersions(editor, moved, vBefore, svBefore, ctx);
                        break;
                    }
                    case 7: {
                        layout.Build(editor.DisplayText, in layoutStyle, in layoutOpts, in provider);
                        var moved = rng.Next(2) == 0
                            ? editor.MoveUp(layout, extendSelection: rng.Next(2) == 0)
                            : editor.MoveDown(layout, extendSelection: rng.Next(2) == 0);
                        AssertNavigationVersions(editor, moved, vBefore, svBefore, ctx);
                        break;
                    }
                    case 8: {
                        layout.Build(editor.DisplayText, in layoutStyle, in layoutOpts, in provider);
                        switch (rng.Next(4)) {
                            case 0:
                                AssertNavigationVersions(editor, editor.MoveLineStart(layout, rng.Next(2) == 0), vBefore, svBefore, ctx);
                                break;
                            case 1:
                                AssertNavigationVersions(editor, editor.MoveLineEnd(layout, rng.Next(2) == 0), vBefore, svBefore, ctx);
                                break;
                            case 2:
                                AssertNavigationVersions(editor, editor.SelectLineAt(layout, rng.Next(-2, editor.Length + 3), rng.Next(2) == 0), vBefore, svBefore, ctx);
                                break;
                            default:
                                editor.SetCaretFromPoint(layout, rng.Next(-20, 120), rng.Next(-10, 80), rng.Next(2) == 0);
                                Assert.Equal(vBefore, editor.Version);
                                break;
                        }
                        break;
                    }
                    case 9: {
                        var moved = rng.Next(4) switch {
                            0 => editor.SelectAll(),
                            1 => editor.SelectWordAt(rng.Next(-2, editor.Length + 3)),
                            2 => editor.SetSelection(rng.Next(-2, editor.Length + 3), rng.Next(-2, editor.Length + 3)),
                            _ => rng.Next(2) == 0
                                ? editor.MoveDocumentStart(rng.Next(2) == 0)
                                : editor.MoveDocumentEnd(rng.Next(2) == 0)
                        };
                        AssertNavigationVersions(editor, moved, vBefore, svBefore, ctx);
                        break;
                    }
                    case 10: {
                        // IME session: update 1..3 times then cancel (explicit or empty/sanitized-empty pre-edit) or commit
                        if (rng.Next(6) == 0) {
                            // Idle commit without preceding UpdateComposition
                            var idleCommit = FuzzSupport.NextEditText(rng, 0, 3);
                            var changed = editor.CommitComposition(idleCommit, ts);
                            AssertMutationVersions(editor, changed, vBefore, svBefore, ctx);
                            if (changed)
                                RecordTimeline(timeline, ref timelinePos, editor.DisplayText.ToString());
                            break;
                        }

                        var beforeText = editor.DisplayText.ToString();
                        var beforeSel = editor.Selection;
                        int beforeUndoCount = editor.UndoCount, beforeRedoCount = editor.RedoCount;
                        var updates = rng.Next(1, 4);
                        for (var u = 0; u < updates; u++) {
                            var pre = FuzzSupport.NextEditText(rng, 1, 5);
                            editor.UpdateComposition(pre, rng.Next(-2, pre.Length + 3), rng.Next(-1, pre.Length + 1), rng.Next(0, pre.Length + 2));
                            AssertEditorInvariants(editor, in options, copyBuf, ctx + " (composing)");
                            layout.Build(editor.DisplayText, in layoutStyle, in layoutOpts, in provider);
                            var imeRect = editor.GetImeTargetRect(layout);
                            Assert.True(float.IsFinite(imeRect.X) && float.IsFinite(imeRect.Y), $"Invalid IME rect ({ctx})");
                        }

                        var endAction = rng.Next(3);
                        if (endAction == 0) {
                            editor.CancelComposition();
                            Assert.False(editor.Composition.IsActive, $"Composition still active after cancel ({ctx})");
                            Assert.Equal(beforeText, editor.DisplayText.ToString());
                            Assert.Equal(beforeSel, editor.Selection);
                        } else if (endAction == 1) {
                            // Empty or SingleLine-newline-only UpdateComposition must cancel losslessly
                            var cancelPre = singleLine && rng.Next(2) == 0 ? "\r\n\u2028" : "";
                            editor.UpdateComposition(cancelPre, 0);
                            Assert.False(editor.Composition.IsActive, $"Composition still active after empty pre-edit ({ctx})");
                            Assert.Equal(beforeText, editor.DisplayText.ToString());
                            Assert.Equal(beforeSel, editor.Selection);
                        } else {
                            var commit = FuzzSupport.NextEditText(rng, 0, 4);
                            editor.CommitComposition(commit, ts);
                            Assert.False(editor.Composition.IsActive, $"Composition still active after commit ({ctx})");
                            var didCommit = editor.UndoCount != beforeUndoCount
                                || editor.RedoCount != beforeRedoCount
                                || editor.Selection != beforeSel
                                || !editor.DisplayText.SequenceEqual(beforeText);
                            if (didCommit)
                                RecordTimeline(timeline, ref timelinePos, editor.DisplayText.ToString());
                        }
                        break;
                    }
                    case 11: {
                        // Atomic edit group: empty, flat, or nested depth 2
                        var nested = rng.Next(3) == 0;
                        var subOps = rng.Next(0, 4);
                        var anyMutated = false;
                        editor.BeginEditGroup();
                        if (nested)
                            editor.BeginEditGroup();
                        for (var k = 0; k < subOps; k++) {
                            var opChanged = rng.Next(2) == 0
                                ? editor.InsertText(FuzzSupport.NextEditText(rng, 0, 3), ts)
                                : editor.Backspace(timestampMs: ts);
                            anyMutated |= opChanged;
                        }

                        if (nested)
                            editor.EndEditGroup();
                        editor.EndEditGroup();
                        if (anyMutated)
                            RecordTimeline(timeline, ref timelinePos, editor.DisplayText.ToString());
                        break;
                    }
                    case 12: {
                        // Coalescing burst: sequential single-cluster typing, backspace, or delete within coalesce window
                        var burstKind = rng.Next(3);
                        var burstLen = rng.Next(3, 8);
                        for (var b = 0; b < burstLen; b++) {
                            ts += 5;
                            ulong bv = editor.Version, bsv = editor.SelectionVersion;
                            var changed = burstKind switch {
                                0 => editor.InsertText(BurstClusters[rng.Next(BurstClusters.Length)], ts),
                                1 => editor.Backspace(timestampMs: ts),
                                _ => editor.Delete(timestampMs: ts)
                            };
                            AssertMutationVersions(editor, changed, bv, bsv, ctx + $" (burst {b})");
                            if (changed)
                                RecordTimeline(timeline, ref timelinePos, editor.DisplayText.ToString());
                        }
                        break;
                    }
                    case 13: {
                        // Undo + immediate Redo round-trip must restore a real prior timeline state and be idempotent
                        var beforeUndoText = editor.DisplayText.ToString();
                        if (editor.Undo()) {
                            AssertMutationVersions(editor, changed: true, vBefore, svBefore, ctx);
                            var afterUndoText = editor.DisplayText.ToString();
                            var afterUndoSel = editor.Selection;
                            VerifyUndoTimeline(timeline, ref timelinePos, afterUndoText, ctx);
                            AssertEditorInvariants(editor, in options, copyBuf, ctx + " (after undo)");

                            Assert.True(editor.Redo(), $"Redo failed immediately after Undo ({ctx})");
                            var afterRedoText = editor.DisplayText.ToString();
                            var afterRedoSel = editor.Selection;
                            Assert.Equal(beforeUndoText, afterRedoText);
                            VerifyRedoTimeline(timeline, ref timelinePos, afterRedoText, ctx);

                            Assert.True(editor.Undo(), $"Second Undo failed ({ctx})");
                            Assert.Equal(afterUndoText, editor.DisplayText.ToString());
                            Assert.Equal(afterUndoSel, editor.Selection);
                            VerifyUndoTimeline(timeline, ref timelinePos, afterUndoText, ctx);

                            Assert.True(editor.Redo(), $"Second Redo failed ({ctx})");
                            Assert.Equal(afterRedoText, editor.DisplayText.ToString());
                            Assert.Equal(afterRedoSel, editor.Selection);
                            VerifyRedoTimeline(timeline, ref timelinePos, afterRedoText, ctx);
                        } else {
                            AssertMutationVersions(editor, changed: false, vBefore, svBefore, ctx);
                        }
                        break;
                    }
                    case 14: {
                        var undone = editor.Undo();
                        AssertMutationVersions(editor, undone, vBefore, svBefore, ctx);
                        if (undone)
                            VerifyUndoTimeline(timeline, ref timelinePos, editor.DisplayText.ToString(), ctx);
                        break;
                    }
                    case 15: {
                        var redone = editor.Redo();
                        AssertMutationVersions(editor, redone, vBefore, svBefore, ctx);
                        if (redone)
                            VerifyRedoTimeline(timeline, ref timelinePos, editor.DisplayText.ToString(), ctx);
                        break;
                    }
                    default:
                        editor.BreakUndoCoalescing();
                        Assert.Equal(vBefore, editor.Version);
                        Assert.Equal(svBefore, editor.SelectionVersion);
                        break;
                }

                AssertEditorInvariants(editor, in options, copyBuf, ctx);
            }

            // Full undo/redo consistency sweep on surviving history against real timeline
            var texts = new List<string> { editor.DisplayText.ToString() };
            while (editor.Undo()) {
                var current = editor.DisplayText.ToString();
                VerifyUndoTimeline(timeline, ref timelinePos, current, $"seed={FuzzSupport.BaseSeed} seq={seq} drain-undo");
                AssertEditorInvariants(editor, in options, copyBuf, $"seed={FuzzSupport.BaseSeed} seq={seq} drain-undo");
                texts.Add(current);
            }

            for (var i = texts.Count - 2; i >= 0; i--) {
                Assert.True(editor.Redo(), $"Drain redo stopped early at {i} (seed={FuzzSupport.BaseSeed} seq={seq})");
                var current = editor.DisplayText.ToString();
                Assert.Equal(texts[i], current);
                VerifyRedoTimeline(timeline, ref timelinePos, current, $"seed={FuzzSupport.BaseSeed} seq={seq} drain-redo-{i}");
                AssertEditorInvariants(editor, in options, copyBuf, $"seed={FuzzSupport.BaseSeed} seq={seq} drain-redo-{i}");
            }
        }
    }

    [Fact]
    public void TextUndoStack_TightRingPoolFuzz_MatchesReferenceReplay() {
        var sequences = FuzzSupport.GetIterations(120);
        var rng = FuzzSupport.CreateRandom(salt: 302);

        for (var seq = 0; seq < sequences; seq++) {
            var maxSteps = rng.Next(2, 14);
            // Cover both tight sub-initial-pool budgets (6..47) and budgets straddling InitialPoolCapacity (256) to stress GrowPool
            var straddleInitialPool = rng.Next(5) < 2;
            var maxBudget = straddleInitialPool ? rng.Next(260, 420) : rng.Next(6, 48);
            var window = rng.Next(3) switch { 0 => 0L, 1 => 50L, _ => 500L };
            var stack = new TextUndoStack(maxSteps, maxBudget, window);
            var buffer = FuzzSupport.NextEditText(rng, 2, 12);
            // Store monotonic state IDs inside TextEditDelta's opaque BeforeSelection/AfterSelection
            // so Undo/Redo verify exact historical buffer payloads (catching ring-pool Deleted/Inserted corruption).
            var historyById = new List<string> { buffer };
            var currentStateId = 0;
            var ts = 0L;

            for (var step = 0; step < 65; step++) {
                ts += rng.Next(3) switch { 0 => 10, 1 => 40, _ => 600 };
                var ctx = $"seed={FuzzSupport.BaseSeed} seq={seq} step={step} maxSteps={maxSteps} maxBudget={maxBudget}";
                var opKind = rng.Next(13);

                if (opKind < 5) {
                    var start = rng.Next(0, buffer.Length + 1);
                    var maxDel = Math.Min(straddleInitialPool && rng.Next(4) == 0 ? 40 : 6, buffer.Length - start);
                    var delLen = rng.Next(0, maxDel + 1);
                    var ins = straddleInitialPool && rng.Next(4) == 0
                        ? new string((char)('a' + rng.Next(26)), rng.Next(20, 70))
                        : FuzzSupport.NextEditText(rng, 0, 5);
                    if (delLen == 0 && ins.Length == 0)
                        continue;

                    var mode = CoalesceMode.None;
                    if (delLen == 0 && ins.Length == 1)
                        mode = CoalesceMode.Insert;
                    else if (ins.Length == 0 && delLen == 1)
                        mode = rng.Next(2) == 0 ? CoalesceMode.Delete : CoalesceMode.Backspace;

                    ApplyTrackedPush(stack, start, delLen, ins, mode, ts, ref buffer, historyById, ref currentStateId);
                } else if (opKind is 5 or 6) {
                    // Sequential coalescing burst (insert / backspace / delete) that stresses TryCoalesce, relocation, and pool wrap
                    var burstKind = rng.Next(3);
                    var burstLen = rng.Next(3, 12);
                    var pos = rng.Next(0, buffer.Length + 1);
                    for (var b = 0; b < burstLen; b++) {
                        ts += 5;
                        if (burstKind == 0) {
                            var ch = BurstClusters[rng.Next(BurstClusters.Length)];
                            ApplyTrackedPush(stack, pos, 0, ch, CoalesceMode.Insert, ts, ref buffer, historyById, ref currentStateId);
                            pos += ch.Length;
                        } else if (burstKind == 1) {
                            if (pos <= 0)
                                break;
                            pos--;
                            ApplyTrackedPush(stack, pos, 1, "", CoalesceMode.Backspace, ts, ref buffer, historyById, ref currentStateId);
                        } else {
                            if (pos >= buffer.Length)
                                break;
                            ApplyTrackedPush(stack, pos, 1, "", CoalesceMode.Delete, ts, ref buffer, historyById, ref currentStateId);
                        }
                    }
                } else if (opKind == 7) {
                    // Flat, nested (depth 2), or empty edit group
                    var nested = rng.Next(3) == 0;
                    var sub = rng.Next(0, 5);
                    stack.BeginEditGroup();
                    if (nested)
                        stack.BeginEditGroup();
                    for (var k = 0; k < sub; k++) {
                        var start = rng.Next(0, buffer.Length + 1);
                        var delLen = rng.Next(0, Math.Min(3, buffer.Length - start) + 1);
                        var ins = FuzzSupport.NextEditText(rng, 0, 3);
                        if (delLen == 0 && ins.Length == 0)
                            continue;
                        ApplyTrackedPush(stack, start, delLen, ins, CoalesceMode.None, ts, ref buffer, historyById, ref currentStateId);
                    }

                    if (nested)
                        stack.EndEditGroup();
                    stack.EndEditGroup();
                } else if (opKind == 8) {
                    var expectedAfter = buffer;
                    var expectedId = currentStateId;
                    if (TryUndoGroup(stack, ref buffer, historyById, ref currentStateId, ctx)) {
                        Assert.True(TryRedoGroup(stack, ref buffer, historyById, ref currentStateId, ctx), $"Redo failed after undo ({ctx})");
                        Assert.Equal(expectedAfter, buffer);
                        Assert.Equal(expectedId, currentStateId);
                    }
                } else if (opKind == 9) {
                    TryUndoGroup(stack, ref buffer, historyById, ref currentStateId, ctx);
                } else if (opKind == 10) {
                    TryRedoGroup(stack, ref buffer, historyById, ref currentStateId, ctx);
                } else {
                    stack.BreakCoalescing();
                }

                Assert.True(stack.UndoCount <= maxSteps, $"UndoCount {stack.UndoCount} > maxSteps {maxSteps} ({ctx})");
                Assert.Equal(stack.UndoCount > 0, stack.CanUndo);
                Assert.Equal(stack.RedoCount > 0, stack.CanRedo);
                Assert.Equal(historyById[currentStateId], buffer);
            }

            // Drain undo and verify every popped state matches its exact recorded historical snapshot and replays cleanly
            var drainCtx = $"seed={FuzzSupport.BaseSeed} seq={seq} drain";
            var history = new List<(string Text, int StateId)> { (buffer, currentStateId) };
            while (TryUndoGroup(stack, ref buffer, historyById, ref currentStateId, drainCtx))
                history.Add((buffer, currentStateId));
            for (var i = history.Count - 2; i >= 0; i--) {
                Assert.True(TryRedoGroup(stack, ref buffer, historyById, ref currentStateId, drainCtx));
                Assert.Equal(history[i].Text, buffer);
                Assert.Equal(history[i].StateId, currentStateId);
            }
        }
    }

    [Fact]
    public void WordBoundaryUtils_RandomPoisonText_RespectsClusterBoundariesAndProgresses() {
        var iterations = FuzzSupport.GetIterations(350);
        var rng = FuzzSupport.CreateRandom(salt: 303);

        for (var iter = 0; iter < iterations; iter++) {
            var text = FuzzSupport.NextUnicodeText(rng, 0, 24);
            var span = text.AsSpan();
            var ctx = $"seed={FuzzSupport.BaseSeed} iter={iter} text=\"{FuzzSupport.EscapeForMessage(span)}\"";
            var boundaries = FuzzSupport.CollectClusterBoundaries(span);

            // Out-of-bounds clamping
            Assert.Equal(0, WordBoundaryUtils.AlignToClusterStart(span, -3));
            Assert.Equal(span.Length, WordBoundaryUtils.AlignToClusterStart(span, span.Length + 3));
            Assert.Equal(0, WordBoundaryUtils.AlignToClusterEnd(span, -3));
            Assert.Equal(span.Length, WordBoundaryUtils.AlignToClusterEnd(span, span.Length + 3));
            Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(span, -3));
            Assert.Equal(WordBoundaryUtils.GetPrevWordStart(span, span.Length), WordBoundaryUtils.GetPrevWordStart(span, span.Length + 3));
            Assert.Equal(WordBoundaryUtils.GetNextWordEnd(span, 0), WordBoundaryUtils.GetNextWordEnd(span, -3));
            Assert.Equal(span.Length, WordBoundaryUtils.GetNextWordEnd(span, span.Length + 3));

            for (var i = 0; i <= span.Length; i++) {
                var alignStart = WordBoundaryUtils.AlignToClusterStart(span, i);
                var alignEnd = WordBoundaryUtils.AlignToClusterEnd(span, i);
                Assert.True(boundaries.Contains(alignStart), $"AlignToClusterStart({i})={alignStart} off boundary ({ctx})");
                Assert.True(boundaries.Contains(alignEnd), $"AlignToClusterEnd({i})={alignEnd} off boundary ({ctx})");
                Assert.True(alignStart <= i && i <= alignEnd, $"Align bounds invalid for {i}: [{alignStart}, {alignEnd}] ({ctx})");
                if (boundaries.Contains(i))
                    Assert.True(alignStart == i && alignEnd == i, $"Boundary index {i} shifted to [{alignStart}, {alignEnd}] ({ctx})");

                var prev = WordBoundaryUtils.GetPrevWordStart(span, i);
                Assert.True(boundaries.Contains(prev), $"GetPrevWordStart({i})={prev} off cluster boundary ({ctx})");
                if (i == 0)
                    Assert.Equal(0, prev);
                else
                    Assert.True(prev < i, $"GetPrevWordStart({i})={prev} failed to advance backward ({ctx})");

                var next = WordBoundaryUtils.GetNextWordEnd(span, i);
                Assert.True(boundaries.Contains(next), $"GetNextWordEnd({i})={next} off cluster boundary ({ctx})");
                if (i == span.Length)
                    Assert.Equal(span.Length, next);
                else
                    Assert.True(next > i, $"GetNextWordEnd({i})={next} failed to advance forward ({ctx})");

                var (ws, we) = WordBoundaryUtils.GetWordRangeAt(span, i);
                Assert.True(
                    ws >= 0 && ws <= we && we <= span.Length
                    && boundaries.Contains(ws) && boundaries.Contains(we),
                    $"GetWordRangeAt({i})=({ws},{we}) invalid ({ctx})"
                );
                if (ws < we) {
                    Assert.False(
                        span[ws..we].ContainsAny(LineBreakTable.MandatoryBreaks),
                        $"GetWordRangeAt({i})=({ws},{we}) crossed mandatory line break ({ctx})"
                    );
                    for (var j = ws; j < we; j++) {
                        var inner = WordBoundaryUtils.GetWordRangeAt(span, j);
                        Assert.True(
                            inner == (ws, we),
                            $"GetWordRangeAt({j})={inner} != enclosing range ({ws},{we}) ({ctx})"
                        );
                    }
                }
            }
        }
    }

    private static void ApplyTrackedPush(
        TextUndoStack stack,
        int start,
        int delLen,
        string ins,
        CoalesceMode mode,
        long timestampMs,
        ref string buffer,
        List<string> historyById,
        ref int currentStateId
    ) {
        var nextStateId = historyById.Count;
        var beforeSel = TextSelection.Collapsed(currentStateId);
        var afterSel = TextSelection.Collapsed(nextStateId);
        var delta = new TextEditDelta(start, buffer.AsSpan(start, delLen), ins, beforeSel, afterSel, mode, timestampMs);
        stack.Push(in delta);
        buffer = string.Concat(buffer.AsSpan(0, start), ins, buffer.AsSpan(start + delLen));
        historyById.Add(buffer);
        currentStateId = nextStateId;
    }

    private static void AssertEditorInvariants(
        TextEditorState editor,
        in TextEditorOptions options,
        Span<char> copyBuf,
        string ctx
    ) {
        var span = editor.DisplayText;
        var boundaries = FuzzSupport.CollectClusterBoundaries(span);

        Assert.True(
            editor.Selection.Anchor >= 0 && editor.Selection.Anchor <= span.Length
            && editor.Selection.Active >= 0 && editor.Selection.Active <= span.Length,
            $"Selection out of bounds {editor.Selection} len={span.Length} ({ctx})"
        );
        if (!editor.Composition.IsActive) {
            Assert.True(
                boundaries.Contains(editor.Selection.Anchor) && boundaries.Contains(editor.Selection.Active),
                $"Selection split grapheme cluster: {editor.Selection} ({ctx})"
            );
        }

        if (editor.Composition.IsActive || editor.Selection.IsEmpty) {
            Assert.True(editor.SelectedText.IsEmpty, $"SelectedText non-empty while composing/collapsed ({ctx})");
            Assert.Equal(0, editor.CopySelection(copyBuf));
        } else {
            var expectedSel = span.Slice(editor.Selection.Start, editor.Selection.Length);
            Assert.True(editor.SelectedText.SequenceEqual(expectedSel), $"SelectedText mismatch ({ctx})");
            var copied = editor.CopySelection(copyBuf);
            var expectedCopied = Math.Min(expectedSel.Length, copyBuf.Length);
            Assert.Equal(expectedCopied, copied);
            Assert.True(copyBuf[..copied].SequenceEqual(expectedSel[..expectedCopied]), $"CopySelection mismatch ({ctx})");
        }

        if (options.SingleLine)
            Assert.False(span.ContainsAny(LineBreakTable.MandatoryBreaks), $"SingleLine contains mandatory break ({ctx})");

        if (options.MaxLength > 0 && !editor.Composition.IsActive) {
            var count = options.MaxLengthMode is TextLengthLimitMode.Utf16CodeUnits
                ? span.Length
                : boundaries.Count - 1;
            Assert.True(count <= options.MaxLength, $"Length {count} > MaxLength {options.MaxLength} ({ctx})");
        }

        if (editor.Composition.IsActive) {
            var c = editor.Composition;
            Assert.True(c.Start >= 0 && c.Length > 0 && c.Start + c.Length <= span.Length, $"Invalid composition span {c} ({ctx})");
            Assert.True(c.CursorOffset >= 0 && c.CursorOffset <= c.Length, $"Invalid composition cursor {c} ({ctx})");
            Assert.True(c.TargetStart >= 0 && c.TargetLength >= 0 && c.TargetStart + c.TargetLength <= c.Length, $"Invalid composition target {c} ({ctx})");
            var compBounds = FuzzSupport.CollectClusterBoundaries(span.Slice(c.Start, c.Length));
            Assert.True(compBounds.Contains(c.CursorOffset), $"Composition CursorOffset {c.CursorOffset} split pre-edit cluster ({ctx})");
            Assert.True(
                compBounds.Contains(c.TargetStart) && compBounds.Contains(c.TargetStart + c.TargetLength),
                $"Composition target [{c.TargetStart}..{c.TargetStart + c.TargetLength}) split pre-edit cluster ({ctx})"
            );
            Assert.Equal(TextSelection.Collapsed(c.Start + c.CursorOffset), editor.Selection);
        }
    }

    private static void AssertMutationVersions(
        TextEditorState editor,
        bool changed,
        ulong versionBefore,
        ulong selectionVersionBefore,
        string ctx
    ) {
        if (changed) {
            Assert.True(editor.Version > versionBefore, $"Mutating op returned true without incrementing Version ({ctx})");
            Assert.True(editor.SelectionVersion > selectionVersionBefore, $"Mutating op returned true without incrementing SelectionVersion ({ctx})");
        } else {
            Assert.Equal(versionBefore, editor.Version);
            Assert.Equal(selectionVersionBefore, editor.SelectionVersion);
        }
    }

    private static void AssertNavigationVersions(
        TextEditorState editor,
        bool moved,
        ulong versionBefore,
        ulong selectionVersionBefore,
        string ctx
    ) {
        Assert.True(editor.Version == versionBefore, $"Navigation/selection op unexpectedly incremented Version ({ctx})");
        if (moved)
            Assert.True(editor.SelectionVersion > selectionVersionBefore, $"Navigation op returned true without incrementing SelectionVersion ({ctx})");
        else
            Assert.Equal(selectionVersionBefore, editor.SelectionVersion);
    }

    private static void RecordTimeline(List<string> timeline, ref int pos, string nextText) {
        var tail = pos + 1;
        if (tail < timeline.Count)
            timeline.RemoveRange(tail, timeline.Count - tail);
        timeline.Add(nextText);
        pos++;
    }

    private static bool TryRedoGroup(
        TextUndoStack stack,
        ref string buffer,
        List<string> historyById,
        ref int currentStateId,
        string ctx
    ) {
        if (!stack.TryPopRedo(out var op))
            return false;
        do {
            var inserted = stack.GetInserted(in op);
            buffer = string.Concat(buffer.AsSpan(0, op.Index), inserted, buffer.AsSpan(op.Index + op.DeletedLength));
            var targetId = op.AfterSelection.Active;
            Assert.True(
                targetId > currentStateId && targetId < historyById.Count,
                $"Redo target stateId {targetId} invalid from {currentStateId} ({ctx})"
            );
            Assert.Equal(historyById[targetId], buffer);
            currentStateId = targetId;
        } while (op.GroupId != 0 && stack.TryPopRedo(out op, op.GroupId));

        return true;
    }

    private static bool TryUndoGroup(
        TextUndoStack stack,
        ref string buffer,
        List<string> historyById,
        ref int currentStateId,
        string ctx
    ) {
        if (!stack.TryPopUndo(out var op))
            return false;
        do {
            var deleted = stack.GetDeleted(in op);
            buffer = string.Concat(buffer.AsSpan(0, op.Index), deleted, buffer.AsSpan(op.Index + op.InsertedLength));
            var targetId = op.BeforeSelection.Active;
            Assert.True(
                targetId >= 0 && targetId < currentStateId,
                $"Undo target stateId {targetId} invalid from {currentStateId} ({ctx})"
            );
            Assert.Equal(historyById[targetId], buffer);
            currentStateId = targetId;
        } while (op.GroupId != 0 && stack.TryPopUndo(out op, op.GroupId));

        return true;
    }

    private static void VerifyRedoTimeline(List<string> timeline, ref int pos, string actual, string ctx) {
        for (var k = pos + 1; k < timeline.Count; k++) {
            if (timeline[k] == actual) {
                pos = k;
                return;
            }
        }

        Assert.Fail($"Redo produced text \"{FuzzSupport.EscapeForMessage(actual)}\" absent after timeline[{pos}] ({ctx})");
    }

    private static void VerifyUndoTimeline(List<string> timeline, ref int pos, string actual, string ctx) {
        for (var k = pos - 1; k >= 0; k--) {
            if (timeline[k] == actual) {
                pos = k;
                return;
            }
        }

        Assert.Fail($"Undo produced text \"{FuzzSupport.EscapeForMessage(actual)}\" absent before timeline[{pos}] ({ctx})");
    }
}
