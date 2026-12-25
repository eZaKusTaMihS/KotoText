using System.Runtime.InteropServices;
using System.Text.Unicode;
using SDL;

namespace KotoText.Samples.Sdl3;

internal sealed unsafe class EditorBox {
    private const float BaseFontSize = 13.5f;
    private const float BaseLineSpacing = 4f;
    private static readonly TextColor TextCol = TextColor.FromRgba32(0xECECEFFF);
    private static readonly TextColor PreEditCol = TextColor.FromRgba32(0xA6A6B0FF);
    private static readonly TextColor ClauseCol = TextColor.FromRgba32(0xFBBF24FF);
    private static readonly TextColor SelectionFill = TextColor.FromRgba32(0x60A5FA4A);
    private static readonly TextColor ImeClauseFill = TextColor.FromRgba32(0xFBBF2428);
    private static readonly TextColor CaretCol = TextColor.FromRgba32(0x60A5FAFF);
    private static readonly TextColor ImeCaretCol = TextColor.FromRgba32(0xFBBF24FF);

    private readonly TextLayoutBuilder _builder = new();

    private ulong _lastLayoutVersion = ulong.MaxValue;
    private float _cachedWidth = -1f;
    private float _cachedScale = -1f;
    private float _originX;
    private float _originY;
    private bool _dragging;
    private ulong _caretResetMs;

    public TextEditorState Editor { get; } = new(TextEditorOptions.Default);
    public TextLayout Layout { get; } = new();
    public bool IsFocused { get; private set; }

    public EditorBox(string initialText) => Editor.SetText(initialText);

    public void SetFocus(SDL_Window* window, bool focused, ulong nowMs, float pixelDensity) {
        if (IsFocused == focused)
            return;
        if (!focused && Editor.Composition.IsActive)
            FinishCompositionBeforeAction(window, nowMs);
        IsFocused = focused;
        _dragging = false;
        if (focused) {
            _caretResetMs = nowMs;
            SDL3.SDL_StartTextInput(window);
            UpdateOsImeArea(window, pixelDensity);
        } else {
            SDL3.SDL_StopTextInput(window);
        }
    }

    public void EnsureLayout(float originX, float originY, float contentWidthPx, float uiScale, in FontMetricsProvider provider) {
        _originX = originX;
        _originY = originY;
        contentWidthPx = MathF.Max(1f, contentWidthPx);
        if (_lastLayoutVersion == Editor.Version
            && MathF.Abs(contentWidthPx - _cachedWidth) < 0.5f
            && MathF.Abs(uiScale - _cachedScale) < 1e-4f) {
            return;
        }

        _lastLayoutVersion = Editor.Version;
        _cachedWidth = contentWidthPx;
        _cachedScale = uiScale;
        var fontSize = FontBank.QuantizePixelSize(BaseFontSize * uiScale);
        var opts = TextLayoutOptions.Default with {
            MaxWidth = contentWidthPx,
            LineSpacing = MathF.Round(BaseLineSpacing * uiScale),
            Wrapping = TextWrapping.WrapWithOverflow
        };
        var body = new TextStyle(FontId.Default, fontSize, TextCol);
        if (Editor.Composition.IsActive)
            BuildCompositionLayout(in body, in opts, in provider);
        else
            Layout.Build(Editor.DisplayText, in body, in opts, in provider);
    }

    public void HandleKeyDown(in SDL_KeyboardEvent key, ulong nowMs) {
        if (!IsFocused || Editor.Composition.IsActive)
            return;
        var shift = (key.mod & SDL_Keymod.SDL_KMOD_SHIFT) != 0;
        var primaryMod = OperatingSystem.IsMacOS() ? SDL_Keymod.SDL_KMOD_GUI : SDL_Keymod.SDL_KMOD_CTRL;
        var ctrl = (key.mod & primaryMod) != 0;
        var ts = (long)nowMs;
        var acted = ctrl ? HandleCtrlKey(key.key, shift, ts) : HandlePlainKey(key.key, shift, ts);
        if (acted)
            _caretResetMs = nowMs;
    }

    public void HandleTextEditing(in SDL_TextEditingEvent edit, ulong nowMs) {
        if (!IsFocused)
            return;
        Span<char> stackBuf = stackalloc char[512];
        var utf16 = DecodeUtf8(edit.text, stackBuf);
        if (utf16.IsEmpty) {
            Editor.CancelComposition();
            _caretResetMs = nowMs;
            return;
        }

        var (cursorOffset, targetStart, targetLength) = MapEditingOffsets(utf16, edit.start, edit.length);
        Editor.UpdateComposition(utf16, cursorOffset, targetStart, targetLength);
        _caretResetMs = nowMs;
    }

    public void HandleTextInput(in SDL_TextInputEvent input, ulong nowMs) {
        if (!IsFocused)
            return;
        Span<char> stackBuf = stackalloc char[512];
        var utf16 = DecodeUtf8(input.text, stackBuf);
        if (utf16.IsEmpty)
            return;
        Editor.CommitComposition(utf16, (long)nowMs);
        _caretResetMs = nowMs;
    }

    public void HandleMouseDown(
        SDL_Window* window,
        float pxX,
        float pxY,
        byte clicks,
        bool shift,
        ulong nowMs,
        in FontMetricsProvider provider
    ) {
        if (Editor.Composition.IsActive) {
            FinishCompositionBeforeAction(window, nowMs);
            EnsureLayout(_originX, _originY, _cachedWidth, _cachedScale, in provider);
        }

        var lx = pxX - _originX;
        var ly = pxY - _originY;
        switch (clicks) {
            case >= 3:
                Editor.SelectLineAt(Layout, Layout.HitTest(lx, ly).CharIndex);
                _dragging = false;
                break;
            case 2:
                Editor.SelectWordAt(Layout.HitTest(lx, ly).CharIndex);
                _dragging = false;
                break;
            default:
                Editor.SetCaretFromPoint(Layout, lx, ly, extendSelection: shift);
                _dragging = true;
                break;
        }

        _caretResetMs = nowMs;
    }

    public void HandleMouseMove(float pxX, float pxY) {
        if (!_dragging || Editor.Composition.IsActive)
            return;
        Editor.SetCaretFromPoint(Layout, pxX - _originX, pxY - _originY, extendSelection: true);
    }

    public void HandleMouseUp() => _dragging = false;

    public void UpdateOsImeArea(SDL_Window* window, float pixelDensity) {
        if (!IsFocused)
            return;
        var invDensity = pixelDensity > 0f ? 1f / pixelDensity : 1f;
        var anchor = Editor.GetImeTargetRect(Layout, caretWidth: 2f);
        var area = new SDL_Rect {
            x = (int)MathF.Floor((_originX + anchor.X) * invDensity),
            y = (int)MathF.Floor((_originY + anchor.Y) * invDensity),
            w = Math.Max(1, (int)MathF.Ceiling(anchor.Width * invDensity)),
            h = Math.Max(1, (int)MathF.Ceiling(anchor.Height * invDensity))
        };
        SDL3.SDL_SetTextInputArea(window, &area, cursor: 0);
    }

    public void Render(SDL_Renderer* renderer, GlyphCache cache, ulong nowMs, float uiScale) {
        Span<TextRect> rectBuf = stackalloc TextRect[64];
        var highlightCount = 0;
        var highlightColor = default(TextColor);
        var comp = Editor.Composition;
        var sel = Editor.Selection;
        if (!Layout.Lines.IsEmpty) {
            if (!comp.IsActive && !sel.IsEmpty) {
                highlightCount = Layout.GetSelectionRects(sel.Start, sel.End, rectBuf);
                highlightColor = SelectionFill;
            } else if (comp is { IsActive: true, TargetLength: > 0 }) {
                var s = comp.Start + comp.TargetStart;
                highlightCount = Layout.GetSelectionRects(s, s + comp.TargetLength, rectBuf);
                highlightColor = ImeClauseFill;
            }
        }

        TextRect? caret = null;
        var caretCol = comp.IsActive ? ImeCaretCol : CaretCol;
        if (IsFocused && (comp.IsActive || (nowMs - _caretResetMs) % 1060UL < 580UL))
            caret = Layout.GetCaretRect(sel.Active, sel.Affinity, MathF.Max(1.5f, 1.8f * uiScale));
        TextRenderer.DrawLayout(renderer, cache, Layout, _originX, _originY, rectBuf[..highlightCount], highlightColor, caret, caretCol);
    }

    private void BuildCompositionLayout(in TextStyle body, in TextLayoutOptions opts, in FontMetricsProvider provider) {
        var text = Editor.DisplayText;
        var comp = Editor.Composition;
        var preStyle = body with { Color = PreEditCol, Decorations = TextDecorations.Underline };
        var clauseStyle = body with { Color = ClauseCol, Decorations = TextDecorations.Underline };

        _builder.Clear();
        if (comp.Start > 0)
            _builder.Append(text[..comp.Start], in body);

        var pre = text.Slice(comp.Start, comp.Length);
        if (comp.TargetLength > 0) {
            if (comp.TargetStart > 0)
                _builder.Append(pre[..comp.TargetStart], in preStyle);
            _builder.Append(pre.Slice(comp.TargetStart, comp.TargetLength), in clauseStyle);
            var after = comp.TargetStart + comp.TargetLength;
            if (after < pre.Length)
                _builder.Append(pre[after..], in preStyle);
        } else {
            _builder.Append(pre, in preStyle);
        }

        if (comp.End < text.Length)
            _builder.Append(text[comp.End..], in body);

        // Pass body as emptyStyle so an empty buffer still keeps a valid caret height.
        Layout.Build(_builder, in body, in opts, in provider);
    }

    private bool CopySelectionToClipboard() {
        var selected = Editor.SelectedText;
        if (selected.IsEmpty)
            return false;
        SDL3.SDL_SetClipboardText(new string(selected));
        return true;
    }

    private void FinishCompositionBeforeAction(SDL_Window* window, ulong nowMs) {
        var c = Editor.Composition;
        if (!c.IsActive)
            return;
        Editor.CommitComposition(Editor.DisplayText.Slice(c.Start, c.Length), (long)nowMs);
        SDL3.SDL_ClearComposition(window);
    }

    private bool HandleCtrlKey(SDL_Keycode key, bool shift, long ts) => key switch {
        SDL_Keycode.SDLK_A => Editor.SelectAll(),
        SDL_Keycode.SDLK_C => CopySelectionToClipboard() && false,
        SDL_Keycode.SDLK_X => CopySelectionToClipboard() && Editor.Delete(timestampMs: ts),
        SDL_Keycode.SDLK_V => PasteClipboard(ts),
        SDL_Keycode.SDLK_Z => shift ? Editor.Redo() : Editor.Undo(),
        SDL_Keycode.SDLK_Y => Editor.Redo(),
        SDL_Keycode.SDLK_LEFT => Editor.MoveLeft(shift, byWord: true),
        SDL_Keycode.SDLK_RIGHT => Editor.MoveRight(shift, byWord: true),
        SDL_Keycode.SDLK_HOME => Editor.MoveDocumentStart(shift),
        SDL_Keycode.SDLK_END => Editor.MoveDocumentEnd(shift),
        SDL_Keycode.SDLK_BACKSPACE => Editor.Backspace(byWord: true, timestampMs: ts),
        SDL_Keycode.SDLK_DELETE => Editor.Delete(byWord: true, timestampMs: ts),
        _ => false
    };

    private bool HandlePlainKey(SDL_Keycode key, bool shift, long ts) => key switch {
        SDL_Keycode.SDLK_LEFT => Editor.MoveLeft(shift),
        SDL_Keycode.SDLK_RIGHT => Editor.MoveRight(shift),
        SDL_Keycode.SDLK_UP => Editor.MoveUp(Layout, shift),
        SDL_Keycode.SDLK_DOWN => Editor.MoveDown(Layout, shift),
        SDL_Keycode.SDLK_HOME => Editor.MoveLineStart(Layout, shift),
        SDL_Keycode.SDLK_END => Editor.MoveLineEnd(Layout, shift),
        SDL_Keycode.SDLK_BACKSPACE => Editor.Backspace(timestampMs: ts),
        SDL_Keycode.SDLK_DELETE => Editor.Delete(timestampMs: ts),
        SDL_Keycode.SDLK_RETURN or SDL_Keycode.SDLK_KP_ENTER => Editor.InsertText("\n", ts),
        SDL_Keycode.SDLK_TAB => Editor.InsertText("\t", ts),
        _ => false
    };

    private bool PasteClipboard(long ts) {
        var clip = SDL3.SDL_GetClipboardText();
        return !string.IsNullOrEmpty(clip) && Editor.InsertText(clip, ts);
    }

    private static int CodePointOffsetToUtf16Index(ReadOnlySpan<char> utf16, int cpOffset) {
        var i = 0;
        var cp = 0;
        while (i < utf16.Length && cp < cpOffset) {
            i += char.IsHighSurrogate(utf16[i]) && i + 1 < utf16.Length && char.IsLowSurrogate(utf16[i + 1]) ? 2 : 1;
            cp++;
        }

        return i;
    }

    private static ReadOnlySpan<char> DecodeUtf8(byte* ptr, Span<char> stackBuf) {
        if (ptr is null)
            return ReadOnlySpan<char>.Empty;
        var utf8 = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(ptr);
        if (utf8.IsEmpty)
            return ReadOnlySpan<char>.Empty;
        var status = Utf8.ToUtf16(utf8, stackBuf, out _, out var written, replaceInvalidSequences: true);
        if (status == System.Buffers.OperationStatus.Done)
            return stackBuf[..written];
        var heapBuf = new char[utf8.Length];
        Utf8.ToUtf16(utf8, heapBuf, out _, out written, replaceInvalidSequences: true);
        return heapBuf.AsSpan(0, written);
    }

    /// <summary>SDL reports edit start/length in Unicode code points; convert to UTF-16 indices for KotoText.</summary>
    private static (int CursorOffset, int TargetStart, int TargetLength) MapEditingOffsets(
        ReadOnlySpan<char> utf16,
        int start,
        int length
    ) {
        if (start < 0)
            return (utf16.Length, 0, 0);
        var targetStart = CodePointOffsetToUtf16Index(utf16, start);
        if (length <= 0)
            return (targetStart, targetStart, 0);
        var targetEnd = CodePointOffsetToUtf16Index(utf16, start + length);
        return (targetEnd, targetStart, targetEnd - targetStart);
    }
}
