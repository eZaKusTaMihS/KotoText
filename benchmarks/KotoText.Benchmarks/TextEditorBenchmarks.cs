using BenchmarkDotNet.Attributes;

namespace KotoText.Benchmarks;

[MemoryDiagnoser]
public class TextEditorBenchmarks {
    private TextEditorState _typingEditor = null!;
    private TextEditorState _undoEditor = null!;
    private TextEditorState _ringWrapEditor = null!;
    private TextEditorState _imeCancelEditor = null!;
    private TextEditorState _imeCommitEditor = null!;
    private long _timestampMs = 1_000;

    [GlobalSetup]
    public void GlobalSetup() {
        _typingEditor = new TextEditorState();
        _typingEditor.SetText(BenchCorpus.EnglishParagraph);
        // Warm up past MaxUndoSteps (128) so _ops and ring _pool reach steady-state capacity with 0 B allocation.
        for (var i = 0; i < 80; i++)
            Burst_Type16_Backspace16_Core(_typingEditor);

        _undoEditor = new TextEditorState();
        _undoEditor.SetText(BenchCorpus.EnglishParagraph);
        for (var i = 0; i < 4; i++)
            Insert4_Undo_Redo_Undo_Core(_undoEditor);
        _undoEditor.ClearUndoHistory();

        var tightOpts = new TextEditorOptions(
            MaxUndoSteps: 16,
            MaxUndoCharBudget: 256,
            CoalesceWindowMs: 800
        );
        _ringWrapEditor = new TextEditorState(in tightOpts);
        _ringWrapEditor.SetText(BenchCorpus.EnglishParagraph);
        // Fill pool to ceiling (256 chars) so every benchmark invoke triggers active tail-wrapping and FIFO eviction.
        for (var i = 0; i < 4; i++)
            RingPoolWrap_Replace16_Core(_ringWrapEditor);

        _imeCancelEditor = new TextEditorState();
        _imeCancelEditor.SetText(BenchCorpus.CjkMixedParagraph);
        _imeCancelEditor.SetSelection(_imeCancelEditor.Length - 6, _imeCancelEditor.Length);
        ImeSession_Update4_Cancel_Core(_imeCancelEditor);

        _imeCommitEditor = new TextEditorState();
        _imeCommitEditor.SetText(BenchCorpus.CjkMixedParagraph);
        ImeSession_Update4_Commit_Undo_Core(_imeCommitEditor);
        _imeCommitEditor.ClearUndoHistory();
    }

    [Benchmark]
    public int Typing_Coalesced16_AndBackspace16() => Burst_Type16_Backspace16_Core(_typingEditor);

    [Benchmark]
    public int Edit_Insert4_Undo_Redo_Undo() => Insert4_Undo_Redo_Undo_Core(_undoEditor);

    [Benchmark]
    public int UndoPool_FullRingWrap_Replace16() => RingPoolWrap_Replace16_Core(_ringWrapEditor);

    [Benchmark]
    public int Ime_Update4_AndCancel_WithSelection() => ImeSession_Update4_Cancel_Core(_imeCancelEditor);

    [Benchmark]
    public int Ime_Update4_Commit_AndUndo() => ImeSession_Update4_Commit_Undo_Core(_imeCommitEditor);

    private int Burst_Type16_Backspace16_Core(TextEditorState editor) {
        var ts = _timestampMs += 2_000;
        const string chars = "abcdefghijklmnop";
        for (var i = 0; i < chars.Length; i++) {
            ts += 20;
            editor.InsertText(chars.AsSpan(i, 1), ts);
        }

        ts += 20;
        for (var i = 0; i < chars.Length; i++) {
            ts += 20;
            editor.Backspace(timestampMs: ts);
        }

        return editor.Length;
    }

    private int Insert4_Undo_Redo_Undo_Core(TextEditorState editor) {
        var ts = _timestampMs;
        for (var i = 0; i < 4; i++) {
            ts += 1_000;
            editor.InsertText("word ", ts);
        }

        _timestampMs = ts;
        for (var i = 0; i < 4; i++)
            editor.Undo();
        for (var i = 0; i < 4; i++)
            editor.Redo();
        for (var i = 0; i < 4; i++)
            editor.Undo();
        return editor.Length;
    }

    private int RingPoolWrap_Replace16_Core(TextEditorState editor) {
        var ts = _timestampMs;
        var len = editor.Length;
        for (var i = 0; i < 16; i++) {
            ts += 1_000;
            editor.SetSelection(len - 8, len);
            editor.InsertText((i & 1) == 0 ? "12345678" : "abcdefgh", ts);
        }

        _timestampMs = ts;
        return editor.UndoCount;
    }

    private static int ImeSession_Update4_Cancel_Core(TextEditorState editor) {
        editor.UpdateComposition("n", cursorOffset: 1, targetStart: 0, targetLength: 1);
        editor.UpdateComposition("ni", cursorOffset: 2, targetStart: 0, targetLength: 2);
        editor.UpdateComposition("niha", cursorOffset: 4, targetStart: 2, targetLength: 2);
        editor.UpdateComposition("nihao", cursorOffset: 5, targetStart: 2, targetLength: 3);
        editor.CancelComposition();
        return editor.Length;
    }

    private int ImeSession_Update4_Commit_Undo_Core(TextEditorState editor) {
        var ts = _timestampMs += 1_000;
        editor.UpdateComposition("n", cursorOffset: 1, targetStart: 0, targetLength: 1);
        editor.UpdateComposition("ni", cursorOffset: 2, targetStart: 0, targetLength: 2);
        editor.UpdateComposition("niha", cursorOffset: 4, targetStart: 2, targetLength: 2);
        editor.UpdateComposition("nihao", cursorOffset: 5, targetStart: 2, targetLength: 3);
        editor.CommitComposition("你好", ts);
        editor.Undo();
        return editor.Length;
    }
}
