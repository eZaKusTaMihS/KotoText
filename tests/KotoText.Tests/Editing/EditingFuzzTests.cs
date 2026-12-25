using System.Buffers;
using KotoText.Tests.TestSupport;

namespace KotoText.Tests.Editing;

public sealed class EditingFuzzTests {
    private static readonly string[] BurstClusters = ["a", "b", " ", "e\u0301", "中", "😀", "👍🏽", "👨‍👩‍👧‍👦"];
    private static readonly SearchValues<char> MandatoryBreaks = SearchValues.Create("\n\v\f\r\u0085\u2028\u2029");

    [Fact]
    public void TextEditorState_RandomOperations() {
        // Fuzzes edits, navigation, IME, edit groups, and undo/redo under randomized options.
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
            var session = new RandomOpsSession(editor, layout, options, layoutStyle, provider, rng, copyBuf);

            const int steps = 45;
            for (var step = 0; step < steps; step++) {
                session.AdvanceTime(rng.Next(4) switch { 0 => 10, 1 => 30, 2 => 100, _ => 1000 });
                var layoutOpts = rng.Next(4) switch {
                    0 => new TextLayoutOptions(MaxWidth: 35f, MaxLines: 2, Overflow: TextOverflow.Ellipsis),
                    1 => new TextLayoutOptions(MaxWidth: 55f),
                    _ => new TextLayoutOptions(MaxWidth: 75f)
                };
                var ctx = $"seed={FuzzSupport.BaseSeed} seq={seq} step={step} single={singleLine} maxLen={maxLength} mode={limitMode} tightUndo={tightUndo}";

                session.RunStep(in layoutOpts, ctx);
                AssertEditorInvariants(editor, in options, copyBuf, ctx);
            }

            session.DrainAndVerify(seq);
        }
    }

    [Fact]
    public void TextEditorState_TightUndoBudget() {
        // Fuzzes undo ring wrap, pool clamping, coalescing bursts, and edit groups against timeline replay.
        var sequences = FuzzSupport.GetIterations(120);
        var rng = FuzzSupport.CreateRandom(salt: 302);
        Span<char> copyBuf = stackalloc char[128];

        for (var seq = 0; seq < sequences; seq++) {
            var maxSteps = rng.Next(2, 14);
            // Cover both tight budgets (6..47) and budgets (257..419) that force undo pool growth and clamping
            var straddleInitialPool = rng.Next(5) < 2;
            var maxBudget = straddleInitialPool ? rng.Next(257, 420) : rng.Next(6, 48);
            var window = rng.Next(3) switch { 0 => 0L, 1 => 50L, _ => 500L };
            var options = new TextEditorOptions(
                MaxUndoSteps: maxSteps,
                MaxUndoCharBudget: maxBudget,
                CoalesceWindowMs: window
            );
            var editor = new TextEditorState(in options);
            editor.SetText(FuzzSupport.NextEditText(rng, 2, 12));
            var session = new TightUndoSession(editor, options, straddleInitialPool, rng, copyBuf);

            for (var step = 0; step < 65; step++) {
                session.AdvanceTime(rng.Next(3) switch { 0 => 10, 1 => 40, _ => 600 });
                var ctx = $"seed={FuzzSupport.BaseSeed} seq={seq} step={step} maxSteps={maxSteps} maxBudget={maxBudget}";

                session.RunStep(ctx);
                Assert.True(editor.UndoCount <= maxSteps, $"UndoCount {editor.UndoCount} > maxSteps {maxSteps} ({ctx})");
                Assert.Equal(editor.UndoCount > 0, editor.CanUndo);
                Assert.Equal(editor.RedoCount > 0, editor.CanRedo);
                AssertEditorInvariants(editor, in options, copyBuf, ctx);
            }

            session.DrainAndVerify(seq);
        }
    }

    [Fact]
    public void WordBoundaryUtils_RandomText() {
        // Verifies out-of-bounds clamping, cluster alignment, and monotonic progress across random Unicode text.
        var iterations = FuzzSupport.GetIterations(350);
        var rng = FuzzSupport.CreateRandom(salt: 303);

        for (var iter = 0; iter < iterations; iter++) {
            var text = FuzzSupport.NextUnicodeText(rng, 0, 24);
            var span = text.AsSpan();
            var ctx = $"seed={FuzzSupport.BaseSeed} iter={iter} text=\"{FuzzSupport.EscapeForMessage(span)}\"";
            var boundaries = FuzzSupport.CollectClusterBoundaries(span);

            // Out-of-bounds clamping
            Assert.Equal(0, WordBoundaryUtils.GetPrevWordStart(span, -3));
            Assert.Equal(WordBoundaryUtils.GetPrevWordStart(span, span.Length), WordBoundaryUtils.GetPrevWordStart(span, span.Length + 3));
            Assert.Equal(WordBoundaryUtils.GetNextWordEnd(span, 0), WordBoundaryUtils.GetNextWordEnd(span, -3));
            Assert.Equal(span.Length, WordBoundaryUtils.GetNextWordEnd(span, span.Length + 3));

            for (var i = 0; i <= span.Length; i++) {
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
                        span[ws..we].ContainsAny(MandatoryBreaks),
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
            Assert.False(span.ContainsAny(MandatoryBreaks), $"SingleLine contains mandatory break ({ctx})");

        if (options.MaxLength > 0 && !editor.Composition.IsActive) {
            var count = options.MaxLengthMode is TextLengthLimitMode.Utf16CodeUnits
                ? span.Length
                : boundaries.Count - 1;
            Assert.True(count <= options.MaxLength, $"Length {count} > MaxLength {options.MaxLength} ({ctx})");
        }

        if (editor.Composition.IsActive) {
            var c = editor.Composition;
            Assert.True(c is { Start: >= 0, Length: > 0 } && c.Start + c.Length <= span.Length, $"Invalid composition span {c} ({ctx})");
            Assert.True(c.CursorOffset >= 0 && c.CursorOffset <= c.Length, $"Invalid composition cursor {c} ({ctx})");
            Assert.True(c is { TargetStart: >= 0, TargetLength: >= 0 } && c.TargetStart + c.TargetLength <= c.Length, $"Invalid composition target {c} ({ctx})");
            var compBounds = FuzzSupport.CollectClusterBoundaries(span.Slice(c.Start, c.Length));
            Assert.True(compBounds.Contains(c.CursorOffset), $"Composition CursorOffset {c.CursorOffset} split pre-edit cluster ({ctx})");
            Assert.True(
                compBounds.Contains(c.TargetStart) && compBounds.Contains(c.TargetStart + c.TargetLength),
                $"Composition target [{c.TargetStart}..{c.TargetStart + c.TargetLength}) split pre-edit cluster ({ctx})"
            );
            Assert.Equal(TextSelection.Collapsed(c.Start + c.CursorOffset), editor.Selection);
        }
    }

    private static void AssertMutationVersions(TextEditorState editor, bool changed, in StepState before, string ctx) {
        if (changed) {
            Assert.True(editor.Version > before.Version, $"Mutating op returned true without incrementing Version ({ctx})");
            if (editor.Selection != before.Selection) {
                Assert.True(
                    editor.SelectionVersion > before.SelectionVersion,
                    $"Mutating op changed Selection without incrementing SelectionVersion ({ctx})"
                );
            } else {
                Assert.True(
                    editor.SelectionVersion >= before.SelectionVersion,
                    $"Mutating op decremented SelectionVersion ({ctx})"
                );
            }
        } else {
            Assert.Equal(before.Version, editor.Version);
            Assert.Equal(before.SelectionVersion, editor.SelectionVersion);
        }
    }

    private static void AssertNavigationVersions(TextEditorState editor, bool moved, in StepState before, string ctx) {
        if (moved) {
            Assert.True(editor.Version == before.Version, $"Navigation/selection op unexpectedly incremented Version ({ctx})");
            Assert.True(editor.SelectionVersion > before.SelectionVersion, $"Navigation op returned true without incrementing SelectionVersion ({ctx})");
        } else {
            Assert.Equal(before.Version, editor.Version);
            Assert.Equal(before.SelectionVersion, editor.SelectionVersion);
        }
    }

    private static void RecordTimeline(
        List<TimelineEntry> timeline,
        ref int pos,
        string beforeText,
        TextSelection beforeSelection,
        string afterText,
        TextSelection afterSelection
    ) {
        if (pos < timeline.Count)
            timeline.RemoveRange(pos, timeline.Count - pos);
        timeline.Add(new TimelineEntry(beforeText, beforeSelection, afterText, afterSelection));
        pos++;
    }

    private static void VerifyRedoTimeline(
        List<TimelineEntry> timeline,
        ref int pos,
        string actualText,
        TextSelection actualSelection,
        string ctx
    ) {
        for (var k = pos; k < timeline.Count; k++) {
            var entry = timeline[k];
            if (entry.AfterText == actualText && entry.AfterSelection == actualSelection) {
                pos = k + 1;
                return;
            }
        }

        Assert.Fail($"Redo produced (\"{FuzzSupport.EscapeForMessage(actualText)}\", {actualSelection}) absent at/after timeline[{pos}] ({ctx})");
    }

    private static void VerifyUndoTimeline(
        List<TimelineEntry> timeline,
        ref int pos,
        string actualText,
        TextSelection actualSelection,
        string ctx
    ) {
        for (var k = pos - 1; k >= 0; k--) {
            var entry = timeline[k];
            if (entry.BeforeText == actualText && entry.BeforeSelection == actualSelection) {
                pos = k;
                return;
            }
        }

        Assert.Fail($"Undo produced (\"{FuzzSupport.EscapeForMessage(actualText)}\", {actualSelection}) absent before timeline[{pos}] ({ctx})");
    }

    private ref struct RandomOpsSession(
        TextEditorState editor,
        TextLayout layout,
        TextEditorOptions options,
        TextStyle layoutStyle,
        MockFontProvider provider,
        Random rng,
        Span<char> copyBuf
    ) {
        private readonly Span<char> _copyBuf = copyBuf;
        private readonly List<TimelineEntry> _timeline = [];
        private int _timelinePos;
        private long _ts = 100L;

        public void AdvanceTime(long deltaMs) => _ts += deltaMs;

        public void RunStep(in TextLayoutOptions layoutOpts, string ctx) {
            var before = new StepState(editor.Version, editor.SelectionVersion, editor.Selection);
            switch (rng.Next(17)) {
                case 0 or 1 or 2:
                    RunInsert(in before, ctx);
                    break;
                case 3:
                    RunDelete(isBackspace: true, in before, ctx);
                    break;
                case 4:
                    RunDelete(isBackspace: false, in before, ctx);
                    break;
                case 5:
                    AssertNavigationVersions(editor, editor.MoveLeft(extendSelection: rng.Next(2) == 0, byWord: rng.Next(3) == 0), in before, ctx);
                    break;
                case 6:
                    AssertNavigationVersions(editor, editor.MoveRight(extendSelection: rng.Next(2) == 0, byWord: rng.Next(3) == 0), in before, ctx);
                    break;
                case 7:
                    RunVerticalMove(in layoutOpts, in before, ctx);
                    break;
                case 8:
                    RunLayoutNavigation(in layoutOpts, in before, ctx);
                    break;
                case 9:
                    RunSelectionMove(in before, ctx);
                    break;
                case 10:
                    RunImeSession(in layoutOpts, in before, ctx);
                    break;
                case 11:
                    RunEditGroup();
                    break;
                case 12:
                    RunCoalescingBurst(ctx);
                    break;
                case 13:
                    RunUndoRedoRoundTrip(in before, ctx);
                    break;
                case 14: {
                    var undone = editor.Undo();
                    AssertMutationVersions(editor, undone, in before, ctx);
                    if (undone)
                        VerifyUndoTimeline(_timeline, ref _timelinePos, editor.DisplayText.ToString(), editor.Selection, ctx);
                    break;
                }
                case 15: {
                    var redone = editor.Redo();
                    AssertMutationVersions(editor, redone, in before, ctx);
                    if (redone)
                        VerifyRedoTimeline(_timeline, ref _timelinePos, editor.DisplayText.ToString(), editor.Selection, ctx);
                    break;
                }
                default:
                    editor.BreakUndoCoalescing();
                    Assert.Equal(before.Version, editor.Version);
                    Assert.Equal(before.SelectionVersion, editor.SelectionVersion);
                    break;
            }
        }

        public void DrainAndVerify(int seq) {
            var texts = new List<string> { editor.DisplayText.ToString() };
            while (editor.Undo()) {
                var current = editor.DisplayText.ToString();
                VerifyUndoTimeline(_timeline, ref _timelinePos, current, editor.Selection, $"seed={FuzzSupport.BaseSeed} seq={seq} drain-undo");
                AssertEditorInvariants(editor, in options, _copyBuf, $"seed={FuzzSupport.BaseSeed} seq={seq} drain-undo");
                texts.Add(current);
            }

            for (var i = texts.Count - 2; i >= 0; i--) {
                Assert.True(editor.Redo(), $"Drain redo stopped early at {i} (seed={FuzzSupport.BaseSeed} seq={seq})");
                var current = editor.DisplayText.ToString();
                Assert.Equal(texts[i], current);
                VerifyRedoTimeline(_timeline, ref _timelinePos, current, editor.Selection, $"seed={FuzzSupport.BaseSeed} seq={seq} drain-redo-{i}");
                AssertEditorInvariants(editor, in options, _copyBuf, $"seed={FuzzSupport.BaseSeed} seq={seq} drain-redo-{i}");
            }
        }

        private void RunCoalescingBurst(string ctx) {
            var burstKind = rng.Next(3);
            var burstLen = rng.Next(3, 8);
            for (var b = 0; b < burstLen; b++) {
                _ts += 5;
                var beforeText = editor.DisplayText.ToString();
                var before = new StepState(editor.Version, editor.SelectionVersion, editor.Selection);
                var changed = burstKind switch {
                    0 => editor.InsertText(BurstClusters[rng.Next(BurstClusters.Length)], _ts),
                    1 => editor.Backspace(timestampMs: _ts),
                    _ => editor.Delete(timestampMs: _ts)
                };
                AssertMutationVersions(editor, changed, in before, ctx + $" (burst {b})");
                if (changed)
                    RecordTimeline(_timeline, ref _timelinePos, beforeText, before.Selection, editor.DisplayText.ToString(), editor.Selection);
            }
        }

        private void RunDelete(bool isBackspace, in StepState before, string ctx) {
            var beforeText = editor.DisplayText.ToString();
            var byWord = rng.Next(3) == 0;
            var changed = isBackspace
                ? editor.Backspace(byWord: byWord, timestampMs: _ts)
                : editor.Delete(byWord: byWord, timestampMs: _ts);
            AssertMutationVersions(editor, changed, in before, ctx);
            if (changed)
                RecordTimeline(_timeline, ref _timelinePos, beforeText, before.Selection, editor.DisplayText.ToString(), editor.Selection);
        }

        private void RunEditGroup() {
            var nested = rng.Next(3) == 0;
            var subOps = rng.Next(0, 4);
            var anyMutated = false;
            var beforeGroupText = editor.DisplayText.ToString();
            var beforeGroupSel = editor.Selection;
            editor.BeginEditGroup();
            if (nested)
                editor.BeginEditGroup();
            for (var k = 0; k < subOps; k++) {
                var opChanged = rng.Next(2) == 0
                    ? editor.InsertText(FuzzSupport.NextEditText(rng, 0, 3), _ts)
                    : editor.Backspace(timestampMs: _ts);
                anyMutated |= opChanged;
            }

            if (nested)
                editor.EndEditGroup();
            editor.EndEditGroup();
            if (anyMutated)
                RecordTimeline(_timeline, ref _timelinePos, beforeGroupText, beforeGroupSel, editor.DisplayText.ToString(), editor.Selection);
        }

        private void RunImeSession(in TextLayoutOptions layoutOpts, in StepState before, string ctx) {
            var beforeText = editor.DisplayText.ToString();
            if (rng.Next(6) == 0) {
                // Idle commit without preceding UpdateComposition
                var idleCommit = FuzzSupport.NextEditText(rng, 0, 3);
                var changed = editor.CommitComposition(idleCommit, _ts);
                AssertMutationVersions(editor, changed, in before, ctx);
                if (changed)
                    RecordTimeline(_timeline, ref _timelinePos, beforeText, before.Selection, editor.DisplayText.ToString(), editor.Selection);
                return;
            }

            var beforeSel = editor.Selection;
            int beforeUndoCount = editor.UndoCount, beforeRedoCount = editor.RedoCount;
            var updates = rng.Next(1, 4);
            for (var u = 0; u < updates; u++) {
                var pre = FuzzSupport.NextEditText(rng, 1, 5);
                editor.UpdateComposition(pre, rng.Next(-2, pre.Length + 3), rng.Next(-1, pre.Length + 1), rng.Next(0, pre.Length + 2));
                AssertEditorInvariants(editor, in options, _copyBuf, ctx + " (composing)");
                layout.Build(editor.DisplayText, in layoutStyle, in layoutOpts, in provider);
                var imeRect = editor.GetImeTargetRect(layout);
                Assert.True(float.IsFinite(imeRect.X) && float.IsFinite(imeRect.Y), $"Invalid IME rect ({ctx})");
            }

            switch (rng.Next(3)) {
                case 0:
                    editor.CancelComposition();
                    Assert.False(editor.Composition.IsActive, $"Composition still active after cancel ({ctx})");
                    Assert.Equal(beforeText, editor.DisplayText.ToString());
                    Assert.Equal(beforeSel, editor.Selection);
                    break;
                case 1: {
                    // Empty or SingleLine-newline-only UpdateComposition must cancel losslessly
                    var cancelPre = options.SingleLine && rng.Next(2) == 0 ? "\r\n\u2028" : "";
                    editor.UpdateComposition(cancelPre, 0);
                    Assert.False(editor.Composition.IsActive, $"Composition still active after empty pre-edit ({ctx})");
                    Assert.Equal(beforeText, editor.DisplayText.ToString());
                    Assert.Equal(beforeSel, editor.Selection);
                    break;
                }
                default: {
                    var commit = FuzzSupport.NextEditText(rng, 0, 4);
                    editor.CommitComposition(commit, _ts);
                    Assert.False(editor.Composition.IsActive, $"Composition still active after commit ({ctx})");
                    var didCommit = editor.UndoCount != beforeUndoCount
                        || editor.RedoCount != beforeRedoCount
                        || editor.Selection != beforeSel
                        || !editor.DisplayText.SequenceEqual(beforeText);
                    if (didCommit)
                        RecordTimeline(_timeline, ref _timelinePos, beforeText, beforeSel, editor.DisplayText.ToString(), editor.Selection);
                    break;
                }
            }
        }

        private void RunInsert(in StepState before, string ctx) {
            var beforeText = editor.DisplayText.ToString();
            var insert = rng.Next(6) == 0 && !editor.IsEmpty
                ? editor.DisplayText[..Math.Min(editor.Length, rng.Next(1, 5))]
                : FuzzSupport.NextEditText(rng, 0, 4).AsSpan();
            var changed = editor.InsertText(insert, _ts);
            AssertMutationVersions(editor, changed, in before, ctx);
            if (changed)
                RecordTimeline(_timeline, ref _timelinePos, beforeText, before.Selection, editor.DisplayText.ToString(), editor.Selection);
        }

        private void RunLayoutNavigation(in TextLayoutOptions layoutOpts, in StepState before, string ctx) {
            layout.Build(editor.DisplayText, in layoutStyle, in layoutOpts, in provider);
            switch (rng.Next(4)) {
                case 0:
                    AssertNavigationVersions(editor, editor.MoveLineStart(layout, rng.Next(2) == 0), in before, ctx);
                    break;
                case 1:
                    AssertNavigationVersions(editor, editor.MoveLineEnd(layout, rng.Next(2) == 0), in before, ctx);
                    break;
                case 2:
                    AssertNavigationVersions(editor, editor.SelectLineAt(layout, rng.Next(-2, editor.Length + 3), rng.Next(2) == 0), in before, ctx);
                    break;
                default:
                    editor.SetCaretFromPoint(layout, rng.Next(-20, 120), rng.Next(-10, 80), rng.Next(2) == 0);
                    Assert.Equal(before.Version, editor.Version);
                    break;
            }
        }

        private void RunSelectionMove(in StepState before, string ctx) {
            var moved = rng.Next(4) switch {
                0 => editor.SelectAll(),
                1 => editor.SelectWordAt(rng.Next(-2, editor.Length + 3)),
                2 => editor.SetSelection(rng.Next(-2, editor.Length + 3), rng.Next(-2, editor.Length + 3)),
                _ => rng.Next(2) == 0
                    ? editor.MoveDocumentStart(rng.Next(2) == 0)
                    : editor.MoveDocumentEnd(rng.Next(2) == 0)
            };
            AssertNavigationVersions(editor, moved, in before, ctx);
        }

        private void RunUndoRedoRoundTrip(in StepState before, string ctx) {
            var beforeUndoText = editor.DisplayText.ToString();
            if (!editor.Undo()) {
                AssertMutationVersions(editor, changed: false, in before, ctx);
                return;
            }

            AssertMutationVersions(editor, changed: true, in before, ctx);
            var afterUndoText = editor.DisplayText.ToString();
            var afterUndoSel = editor.Selection;
            VerifyUndoTimeline(_timeline, ref _timelinePos, afterUndoText, afterUndoSel, ctx);
            AssertEditorInvariants(editor, in options, _copyBuf, ctx + " (after undo)");

            Assert.True(editor.Redo(), $"Redo failed immediately after Undo ({ctx})");
            var afterRedoText = editor.DisplayText.ToString();
            var afterRedoSel = editor.Selection;
            Assert.Equal(beforeUndoText, afterRedoText);
            VerifyRedoTimeline(_timeline, ref _timelinePos, afterRedoText, afterRedoSel, ctx);

            Assert.True(editor.Undo(), $"Second Undo failed ({ctx})");
            Assert.Equal(afterUndoText, editor.DisplayText.ToString());
            Assert.Equal(afterUndoSel, editor.Selection);
            VerifyUndoTimeline(_timeline, ref _timelinePos, afterUndoText, afterUndoSel, ctx);

            Assert.True(editor.Redo(), $"Second Redo failed ({ctx})");
            Assert.Equal(afterRedoText, editor.DisplayText.ToString());
            Assert.Equal(afterRedoSel, editor.Selection);
            VerifyRedoTimeline(_timeline, ref _timelinePos, afterRedoText, afterRedoSel, ctx);
        }

        private void RunVerticalMove(in TextLayoutOptions layoutOpts, in StepState before, string ctx) {
            layout.Build(editor.DisplayText, in layoutStyle, in layoutOpts, in provider);
            var moved = rng.Next(2) == 0
                ? editor.MoveUp(layout, extendSelection: rng.Next(2) == 0)
                : editor.MoveDown(layout, extendSelection: rng.Next(2) == 0);
            AssertNavigationVersions(editor, moved, in before, ctx);
        }
    }

    private readonly record struct StepState(ulong Version, ulong SelectionVersion, TextSelection Selection);

    private ref struct TightUndoSession(
        TextEditorState editor,
        TextEditorOptions options,
        bool straddleInitialPool,
        Random rng,
        Span<char> copyBuf
    ) {
        private readonly Span<char> _copyBuf = copyBuf;
        private readonly List<TimelineEntry> _timeline = [];
        private int _timelinePos;
        private long _ts;

        public void AdvanceTime(long deltaMs) => _ts += deltaMs;

        public void RunStep(string ctx) {
            switch (rng.Next(13)) {
                case < 5:
                    RunRandomEdit();
                    break;
                case 5 or 6:
                    RunCoalescingBurst();
                    break;
                case 7:
                    RunEditGroup();
                    break;
                case 8:
                    RunUndoRedoCheck(ctx);
                    break;
                case 9: {
                    int undoBefore = editor.UndoCount, redoBefore = editor.RedoCount;
                    if (editor.Undo()) {
                        Assert.True(editor.UndoCount < undoBefore && editor.RedoCount > redoBefore, $"Undo counts did not advance ({ctx})");
                        Assert.Equal(undoBefore + redoBefore, editor.UndoCount + editor.RedoCount);
                        VerifyUndoTimeline(_timeline, ref _timelinePos, editor.DisplayText.ToString(), editor.Selection, ctx);
                    }
                    break;
                }
                case 10: {
                    int undoBefore = editor.UndoCount, redoBefore = editor.RedoCount;
                    if (editor.Redo()) {
                        Assert.True(editor.UndoCount > undoBefore && editor.RedoCount < redoBefore, $"Redo counts did not advance ({ctx})");
                        Assert.Equal(undoBefore + redoBefore, editor.UndoCount + editor.RedoCount);
                        VerifyRedoTimeline(_timeline, ref _timelinePos, editor.DisplayText.ToString(), editor.Selection, ctx);
                    }
                    break;
                }
                default:
                    editor.BreakUndoCoalescing();
                    break;
            }
        }

        public void DrainAndVerify(int seq) {
            var drainCtx = $"seed={FuzzSupport.BaseSeed} seq={seq} drain";
            int undoBeforeDrain = editor.UndoCount, redoBeforeDrain = editor.RedoCount;
            var texts = new List<string> { editor.DisplayText.ToString() };
            while (editor.Undo()) {
                var current = editor.DisplayText.ToString();
                VerifyUndoTimeline(_timeline, ref _timelinePos, current, editor.Selection, drainCtx);
                AssertEditorInvariants(editor, in options, _copyBuf, drainCtx);
                texts.Add(current);
            }

            Assert.Equal(0, editor.UndoCount);
            Assert.Equal(undoBeforeDrain + redoBeforeDrain, editor.RedoCount);

            for (var i = texts.Count - 2; i >= 0; i--) {
                Assert.True(editor.Redo(), $"Drain redo stopped early at {i} ({drainCtx})");
                var current = editor.DisplayText.ToString();
                Assert.Equal(texts[i], current);
                VerifyRedoTimeline(_timeline, ref _timelinePos, current, editor.Selection, drainCtx);
                AssertEditorInvariants(editor, in options, _copyBuf, drainCtx);
            }

            Assert.Equal(undoBeforeDrain, editor.UndoCount);
            Assert.Equal(redoBeforeDrain, editor.RedoCount);
        }

        private void RunCoalescingBurst() {
            var burstKind = rng.Next(3);
            var burstLen = straddleInitialPool && rng.Next(2) == 0 ? rng.Next(12, 48) : rng.Next(3, 12);
            var pos = rng.Next(0, editor.Length + 1);
            editor.SetSelection(pos, pos);
            for (var b = 0; b < burstLen; b++) {
                _ts += 5;
                var beforeText = editor.DisplayText.ToString();
                var beforeSel = editor.Selection;
                var changed = burstKind switch {
                    0 => editor.InsertText(BurstClusters[rng.Next(BurstClusters.Length)], _ts),
                    1 => editor.Backspace(timestampMs: _ts),
                    _ => editor.Delete(timestampMs: _ts)
                };
                if (changed)
                    RecordTimeline(_timeline, ref _timelinePos, beforeText, beforeSel, editor.DisplayText.ToString(), editor.Selection);
                else if (burstKind != 0)
                    break;
            }
        }

        private void RunEditGroup() {
            var nested = rng.Next(3) == 0;
            var sub = rng.Next(0, 5);
            var anyMutated = false;
            var beforeGroupText = "";
            var beforeGroupSel = default(TextSelection);
            var afterGroupSel = default(TextSelection);

            editor.BeginEditGroup();
            if (nested)
                editor.BeginEditGroup();
            for (var k = 0; k < sub; k++) {
                if (TryRunEditGroupSubOp(out var subBeforeText, out var subBeforeSel)) {
                    if (!anyMutated) {
                        beforeGroupText = subBeforeText;
                        beforeGroupSel = subBeforeSel;
                        anyMutated = true;
                    }

                    afterGroupSel = editor.Selection;
                }
            }

            if (nested)
                editor.EndEditGroup();
            editor.EndEditGroup();
            if (anyMutated)
                RecordTimeline(_timeline, ref _timelinePos, beforeGroupText, beforeGroupSel, editor.DisplayText.ToString(), afterGroupSel);
        }

        private void RunRandomEdit() {
            var start = rng.Next(0, editor.Length + 1);
            var maxDel = Math.Min(straddleInitialPool && rng.Next(4) == 0 ? 40 : 6, editor.Length - start);
            var delLen = rng.Next(0, maxDel + 1);
            if (rng.Next(4) == 0) {
                editor.SetSelection(start, start + delLen);
                var beforeText = editor.DisplayText.ToString();
                var beforeSel = editor.Selection;
                var changed = rng.Next(2) == 0
                    ? editor.Backspace(timestampMs: _ts)
                    : editor.Delete(timestampMs: _ts);
                if (changed)
                    RecordTimeline(_timeline, ref _timelinePos, beforeText, beforeSel, editor.DisplayText.ToString(), editor.Selection);
                return;
            }

            var ins = straddleInitialPool && rng.Next(4) == 0
                ? new string((char)('a' + rng.Next(26)), rng.Next(20, 70))
                : FuzzSupport.NextEditText(rng, 0, 5);
            if (delLen == 0 && ins.Length == 0)
                return;
            editor.SetSelection(start, start + delLen);
            var insertBeforeText = editor.DisplayText.ToString();
            var insertBeforeSel = editor.Selection;
            if (editor.InsertText(ins, _ts))
                RecordTimeline(_timeline, ref _timelinePos, insertBeforeText, insertBeforeSel, editor.DisplayText.ToString(), editor.Selection);
        }

        private void RunUndoRedoCheck(string ctx) {
            var expectedAfter = editor.DisplayText.ToString();
            int undoBefore = editor.UndoCount, redoBefore = editor.RedoCount;
            if (!editor.Undo())
                return;

            Assert.True(editor.UndoCount < undoBefore && editor.RedoCount > redoBefore, $"Undo counts did not advance ({ctx})");
            Assert.Equal(undoBefore + redoBefore, editor.UndoCount + editor.RedoCount);
            VerifyUndoTimeline(_timeline, ref _timelinePos, editor.DisplayText.ToString(), editor.Selection, ctx);
            Assert.True(editor.Redo(), $"Redo failed after undo ({ctx})");
            Assert.Equal(undoBefore, editor.UndoCount);
            Assert.Equal(redoBefore, editor.RedoCount);
            Assert.Equal(expectedAfter, editor.DisplayText.ToString());
            VerifyRedoTimeline(_timeline, ref _timelinePos, editor.DisplayText.ToString(), editor.Selection, ctx);
        }

        private bool TryRunEditGroupSubOp(out string beforeText, out TextSelection beforeSel) {
            var start = rng.Next(0, editor.Length + 1);
            var maxDel = Math.Min(straddleInitialPool && rng.Next(4) == 0 ? 24 : 3, editor.Length - start);
            var delLen = rng.Next(0, maxDel + 1);
            if (delLen == 0 && rng.Next(3) == 0) {
                editor.SetSelection(start, start);
                beforeText = editor.DisplayText.ToString();
                beforeSel = editor.Selection;
                return rng.Next(2) == 0
                    ? editor.Backspace(timestampMs: _ts)
                    : editor.Delete(timestampMs: _ts);
            }

            var ins = straddleInitialPool && rng.Next(5) == 0
                ? new string((char)('a' + rng.Next(26)), rng.Next(20, 50))
                : FuzzSupport.NextEditText(rng, 0, 3);
            if (delLen == 0 && ins.Length == 0) {
                beforeText = "";
                beforeSel = default;
                return false;
            }

            editor.SetSelection(start, start + delLen);
            beforeText = editor.DisplayText.ToString();
            beforeSel = editor.Selection;
            return editor.InsertText(ins, _ts);
        }
    }

    private readonly record struct TimelineEntry(
        string BeforeText,
        TextSelection BeforeSelection,
        string AfterText,
        TextSelection AfterSelection
    );
}
