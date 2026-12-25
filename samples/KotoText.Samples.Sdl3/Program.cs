using System.Globalization;
using SDL;

namespace KotoText.Samples.Sdl3;

internal static unsafe class Program {
    private static int Main(string[] args) {
        FontBank fonts;
        try {
            fonts = FontBank.LoadFonts(ParseFontArgs(args));
        } catch (Exception ex) {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        // Tell SDL3 we render inline pre-edit text via SDL_EVENT_TEXT_EDITING (must be set before SDL_Init),
        // while leaving the native OS candidate window enabled and anchored via SDL_SetTextInputArea.
        SDL3.SDL_SetHint(SDL3.SDL_HINT_IME_IMPLEMENTED_UI, "composition");

        if (!SDL3.SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_EVENTS)) {
            Console.Error.WriteLine($"SDL_Init failed: {SDL3.SDL_GetError()}");
            return 1;
        }

        try {
            using var app = SampleApp.TryCreate(fonts);
            if (app is null)
                return 1;
            app.Run();
            return 0;
        } finally {
            SDL3.SDL_Quit();
        }
    }

    private static string[] ParseFontArgs(string[] args) {
        List<string>? paths = null;
        for (var i = 0; i < args.Length - 1; i++) {
            if (args[i] == "--font") {
                paths ??= [];
                paths.Add(args[++i]);
            }
        }

        return paths is null ? [] : [.. paths];
    }

    private sealed class SampleApp : IDisposable {
        private const int LinkUserTag = 1;
        private const int LinkEggTarget = 8;
        private const int InitialWinW = 1180;
        private const int InitialWinH = 720;
        private const string InitialEditorText =
            "Type here with OS IME, double-click to select words, drag to select, use Ctrl+Z/Y to undo/redo, or edit after emoji 🚀✨.\n\n" +
            "我！讨厌、岛村在我不知道的地方笑！还有、和其他人牵手也是！只和我就好！我特别希望是和我在一起！\n\n" +
            "X  XX  X  X  ジャーいくぞ\n虎  火  人造  繊維  海女  振動  化繊";

        private static readonly TextColor BgCol = TextColor.FromRgba32(0x141416FF);
        private static readonly TextColor PanelBg = TextColor.FromRgba32(0x1C1C1FFF);
        private static readonly TextColor PanelBorder = TextColor.FromRgba32(0x2C2C32FF);
        private static readonly TextColor FocusBorder = TextColor.FromRgba32(0x585862FF);
        private static readonly TextColor ImeBorder = TextColor.FromRgba32(0xFBBF24A0);
        private static readonly TextColor StatusBg = TextColor.FromRgba32(0x111113FF);
        private static readonly TextColor StatusBorder = TextColor.FromRgba32(0x26262CFF);
        private static readonly TextColor HeaderText = TextColor.FromRgba32(0x73737DFF);
        private static readonly TextColor MutedText = TextColor.FromRgba32(0xA6A6B0FF);
        private static readonly TextColor BodyText = TextColor.FromRgba32(0xECECEFFF);
        private static readonly TextColor LinkText = TextColor.FromRgba32(0x60A5FAFF);
        private static readonly TextColor LinkHoverText = TextColor.FromRgba32(0x93C5FDFF);
        private static readonly TextColor EggText = TextColor.FromRgba32(0xFBBF24FF);
        private static readonly TextColor EggHoverText = TextColor.FromRgba32(0xFDE68AFF);
        private static readonly TextColor AccentGreen = TextColor.FromRgba32(0x4ADE80FF);
        private static readonly TextColor StrikeCol = TextColor.FromRgba32(0x8A8A96FF);
        private static readonly TextColor DividerIdle = TextColor.FromRgba32(0x36363EFF);
        private static readonly TextColor DividerActive = TextColor.FromRgba32(0x60A5FAFF);

        private readonly SDL_Window* _window;
        private readonly SDL_Renderer* _renderer;
        private readonly SDL_Cursor* _defaultCursor;
        private readonly SDL_Cursor* _resizeCursor;
        private readonly SDL_Cursor* _pointerCursor;
        private readonly SDL_Cursor* _textCursor;
        private readonly GlyphCache _glyphCache;
        private readonly FontMetricsProvider _provider;
        private readonly TextLayoutBuilder _richBuilder = new();
        private readonly TextLayout _richLayout = new();
        private readonly TextLayout _headerLayout = new();
        private readonly TextLayout _statusLayout = new();
        private readonly EditorBox _editorBox = new(InitialEditorText);

        private int _outW;
        private int _outH;
        private float _pixelDensity = 1f;
        private float _uiScale = 1f;
        private float _wrapRatio = 0.78f;
        private LayoutRegions _regions;
        private bool _running = true;
        private bool _restoreEditorFocus;
        private bool _draggingDivider;
        private bool _linkHovered;
        private int _linkClicks;
        private bool _richDirty = true;
        private long _lastBuildAlloc;
        private ulong _lastImeVersion = ulong.MaxValue;
        private ulong _lastImeSelVersion = ulong.MaxValue;
        private SDL_Cursor* _activeCursor;

        private SampleApp(SDL_Window* window, SDL_Renderer* renderer, FontBank fonts) {
            _window = window;
            _renderer = renderer;
            _defaultCursor = SDL3.SDL_CreateSystemCursor(SDL_SystemCursor.SDL_SYSTEM_CURSOR_DEFAULT);
            _resizeCursor = SDL3.SDL_CreateSystemCursor(SDL_SystemCursor.SDL_SYSTEM_CURSOR_EW_RESIZE);
            _pointerCursor = SDL3.SDL_CreateSystemCursor(SDL_SystemCursor.SDL_SYSTEM_CURSOR_POINTER);
            _textCursor = SDL3.SDL_CreateSystemCursor(SDL_SystemCursor.SDL_SYSTEM_CURSOR_TEXT);
            _glyphCache = new GlyphCache(renderer, fonts);
            _provider = new FontMetricsProvider(fonts);

            RefreshWindowMetrics();
            EnsureEditorLayout();
            _editorBox.SetFocus(_window, focused: true, SDL3.SDL_GetTicks(), _pixelDensity);
        }

        public static SampleApp? TryCreate(FontBank fonts) {
            const SDL_WindowFlags flags =
                SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY;
            SDL_Window* window = null;
            SDL_Renderer* renderer = null;
            if (!SDL3.SDL_CreateWindowAndRenderer("KotoText SDL3 Sample", InitialWinW, InitialWinH, flags, &window, &renderer)) {
                Console.Error.WriteLine($"SDL_CreateWindowAndRenderer failed: {SDL3.SDL_GetError()}");
                return null;
            }

            SDL3.SDL_SetRenderVSync(renderer, 1);
            SDL3.SDL_SetRenderDrawBlendMode(renderer, SDL_BlendMode.SDL_BLENDMODE_BLEND);
            return new SampleApp(window, renderer, fonts);
        }

        public void Run() {
            while (_running) {
                ProcessEvents();
                UpdateLayouts();
                RenderFrame();
            }
        }

        public void Dispose() {
            _glyphCache.Dispose();
            if (_defaultCursor is not null) SDL3.SDL_DestroyCursor(_defaultCursor);
            if (_resizeCursor is not null) SDL3.SDL_DestroyCursor(_resizeCursor);
            if (_pointerCursor is not null) SDL3.SDL_DestroyCursor(_pointerCursor);
            if (_textCursor is not null) SDL3.SDL_DestroyCursor(_textCursor);
            SDL3.SDL_DestroyRenderer(_renderer);
            SDL3.SDL_DestroyWindow(_window);
        }

        private void ProcessEvents() {
            SDL_Event e;
            if (!SDL3.SDL_WaitEventTimeout(&e, 16))
                return;
            do {
                DispatchEvent(in e, SDL3.SDL_GetTicks());
            } while (_running && SDL3.SDL_PollEvent(&e));
        }

        private void DispatchEvent(in SDL_Event e, ulong nowMs) {
            switch ((SDL_EventType)e.type) {
                case SDL_EventType.SDL_EVENT_QUIT:
                    _running = false;
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_RESIZED:
                case SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
                case SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED:
                    RefreshWindowMetrics();
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
                    if (_restoreEditorFocus) {
                        _restoreEditorFocus = false;
                        EnsureEditorLayout();
                        _editorBox.SetFocus(_window, focused: true, nowMs, _pixelDensity);
                    }
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                    _restoreEditorFocus = _editorBox.IsFocused;
                    _editorBox.SetFocus(_window, focused: false, nowMs, _pixelDensity);
                    break;
                case SDL_EventType.SDL_EVENT_KEY_DOWN:
                    EnsureEditorLayout();
                    _editorBox.HandleKeyDown(in e.key, nowMs);
                    break;
                case SDL_EventType.SDL_EVENT_TEXT_EDITING:
                    _editorBox.HandleTextEditing(in e.edit, nowMs);
                    break;
                case SDL_EventType.SDL_EVENT_TEXT_INPUT:
                    _editorBox.HandleTextInput(in e.text, nowMs);
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN when e.button.button == SDL3.SDL_BUTTON_LEFT:
                    HandleLeftMouseDown(in e.button, nowMs);
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP when e.button.button == SDL3.SDL_BUTTON_LEFT:
                    _draggingDivider = false;
                    _editorBox.HandleMouseUp();
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                    HandleMouseMove(in e.motion);
                    break;
            }
        }

        private void HandleLeftMouseDown(in SDL_MouseButtonEvent button, ulong nowMs) {
            var mx = button.x * _pixelDensity;
            var my = button.y * _pixelDensity;
            if (_regions.DividerHit.Contains(mx, my)) {
                _draggingDivider = true;
                return;
            }

            if (_regions.RightPanel.Contains(mx, my)) {
                var shift = (SDL3.SDL_GetModState() & SDL_Keymod.SDL_KMOD_SHIFT) != 0;
                EnsureEditorLayout();
                _editorBox.SetFocus(_window, focused: true, nowMs, _pixelDensity);
                _editorBox.HandleMouseDown(_window, mx, my, button.clicks, shift, nowMs, in _provider);
                return;
            }

            _restoreEditorFocus = false;
            _editorBox.SetFocus(_window, focused: false, nowMs, _pixelDensity);
            if (IsLinkHit(mx, my) && _linkClicks < LinkEggTarget) {
                _linkClicks++;
                _richDirty = true;
            }
        }

        private void HandleMouseMove(in SDL_MouseMotionEvent motion) {
            var mx = motion.x * _pixelDensity;
            var my = motion.y * _pixelDensity;
            if (_draggingDivider) {
                var minW = 110f * _uiScale;
                var maxW = MathF.Max(minW, _regions.LeftContent.W);
                _wrapRatio = Math.Clamp(mx - _regions.LeftContent.X, minW, maxW) / maxW;
                _regions = ComputeRegions(_outW, _outH, _uiScale, _wrapRatio);
                _richDirty = true;
            } else {
                EnsureEditorLayout();
                _editorBox.HandleMouseMove(mx, my);
                var hovered = IsLinkHit(mx, my);
                if (hovered != _linkHovered) {
                    _linkHovered = hovered;
                    _richDirty = true;
                }
            }

            UpdateCursor(mx, my);
        }

        private void UpdateLayouts() {
            EnsureRichLayout();
            EnsureEditorLayout();
            var editor = _editorBox.Editor;
            if (_lastImeVersion != editor.Version || _lastImeSelVersion != editor.SelectionVersion) {
                _editorBox.UpdateOsImeArea(_window, _pixelDensity);
                _lastImeVersion = editor.Version;
                _lastImeSelVersion = editor.SelectionVersion;
            }
        }

        private void RenderFrame() {
            SDL3.SDL_SetRenderDrawColor(_renderer, BgCol.R, BgCol.G, BgCol.B, BgCol.A);
            SDL3.SDL_RenderClear(_renderer);

            DrawPanel(_regions.LeftPanel, "Rich Text Layout", PanelBorder);
            var rightBorder = _editorBox.Editor.Composition.IsActive
                ? ImeBorder
                : _editorBox.IsFocused ? FocusBorder : PanelBorder;
            DrawPanel(_regions.RightPanel, "Text Editor", rightBorder);

            var leftClip = _regions.LeftContent.ToClipRect();
            SDL3.SDL_SetRenderClipRect(_renderer, &leftClip);
            TextRenderer.DrawLayout(_renderer, _glyphCache, _richLayout, _regions.LeftContent.X, _regions.LeftContent.Y);
            SDL3.SDL_SetRenderClipRect(_renderer, null);

            TextRenderer.FillRect(
                _renderer,
                _regions.LeftContent.X + _regions.WrapWidth,
                _regions.LeftContent.Y,
                MathF.Max(2f, 2.5f * _uiScale),
                _regions.LeftContent.H,
                _draggingDivider ? DividerActive : DividerIdle
            );

            var rightClip = _regions.RightContent.ToClipRect();
            SDL3.SDL_SetRenderClipRect(_renderer, &rightClip);
            _editorBox.Render(_renderer, _glyphCache, SDL3.SDL_GetTicks(), _uiScale);
            SDL3.SDL_SetRenderClipRect(_renderer, null);

            TextRenderer.FillRect(_renderer, _regions.StatusBar.X, _regions.StatusBar.Y, _regions.StatusBar.W, _regions.StatusBar.H, StatusBg);
            TextRenderer.FillRect(_renderer, _regions.StatusBar.X, _regions.StatusBar.Y, _regions.StatusBar.W, 1f, StatusBorder);
            DrawStatusBar();

            SDL3.SDL_RenderPresent(_renderer);
        }

        private void DrawPanel(PanelRect panel, string title, TextColor border) {
            TextRenderer.FillRect(_renderer, panel.X, panel.Y, panel.W, panel.H, PanelBg);
            TextRenderer.StrokeRect(_renderer, panel.X, panel.Y, panel.W, panel.H, border);
            var headerStyle = new TextStyle(FontId.Default, FontBank.QuantizePixelSize(12f * _uiScale), HeaderText);
            var headerOpts = TextLayoutOptions.Default with {
                MaxWidth = MathF.Max(1f, panel.W - 24f * _uiScale),
                MaxLines = 1,
                Overflow = TextOverflow.Ellipsis
            };
            _headerLayout.Build(title, in headerStyle, in headerOpts, in _provider);
            TextRenderer.DrawLayout(_renderer, _glyphCache, _headerLayout, panel.X + 12f * _uiScale, panel.Y + 10f * _uiScale);
        }

        private void DrawStatusBar() {
            Span<char> buf = stackalloc char[256];
            var bar = _regions.StatusBar;
            var sel = _editorBox.Editor.Selection;
            var aff = sel.Affinity == CaretAffinity.Upstream ? "Up" : "Down";
            var ime = _editorBox.Editor.Composition.IsActive ? "Composing" : "Idle";
            buf.TryWrite(
                CultureInfo.InvariantCulture,
                $"MaxWidth: {_regions.WrapWidth:F0}px  |  Lines: {_richLayout.Lines.Length}  Glyphs: {_richLayout.Glyphs.Length}  |  Build alloc: {_lastBuildAlloc} B  |  Caret: ({sel.Active}, {aff})  |  IME: {ime}",
                out var len
            );

            var style = new TextStyle(FontId.Default, FontBank.QuantizePixelSize(12f * _uiScale), MutedText);
            var opts = TextLayoutOptions.Default with {
                MaxWidth = MathF.Max(1f, bar.W - 24f * _uiScale),
                MaxLines = 1,
                Overflow = TextOverflow.Ellipsis
            };
            _statusLayout.Build(buf[..len], in style, in opts, in _provider);
            TextRenderer.DrawLayout(_renderer, _glyphCache, _statusLayout, bar.X + 12f * _uiScale, bar.Y + (bar.H - _statusLayout.Bounds.Height) * 0.5f);
        }

        private void EnsureEditorLayout() =>
            _editorBox.EnsureLayout(_regions.RightContent.X, _regions.RightContent.Y, _regions.RightContent.W, _uiScale, in _provider);

        private void EnsureRichLayout() {
            if (!_richDirty)
                return;
            var before = GC.GetAllocatedBytesForCurrentThread();
            RebuildRichText();
            _lastBuildAlloc = GC.GetAllocatedBytesForCurrentThread() - before;
            _richDirty = false;
        }

        private bool IsLinkHit(float mx, float my) {
            if (!_regions.LeftContent.Contains(mx, my))
                return false;
            EnsureRichLayout();
            return _richLayout.HitTest(mx - _regions.LeftContent.X, my - _regions.LeftContent.Y) is { IsInsideText: true, UserTag: LinkUserTag };
        }

        private void RebuildRichText() {
            var fontSize = FontBank.QuantizePixelSize(13.5f * _uiScale);
            var smallSize = FontBank.QuantizePixelSize(11.5f * _uiScale);
            var body = new TextStyle(FontId.Default, fontSize, BodyText);
            var eggUnlocked = _linkClicks >= LinkEggTarget;
            var link = body with {
                Color = eggUnlocked
                    ? _linkHovered ? EggHoverText : EggText
                    : _linkHovered ? LinkHoverText : LinkText,
                Decorations = TextDecorations.Underline,
                UserTag = LinkUserTag
            };
            var accent = body with { Color = AccentGreen };
            var struck = body with { Color = StrikeCol, Decorations = TextDecorations.Strikethrough };
            var note = new TextStyle(FontId.Default, smallSize, MutedText);

            var badgeSize = MathF.Round(13f * _uiScale);
            var badgeBlue = new InlineObject(Id: 1, Width: badgeSize, Height: badgeSize, Alignment: InlineVerticalAlignment.Center);
            var badgeAmber = new InlineObject(Id: 2, Width: badgeSize, Height: badgeSize, Alignment: InlineVerticalAlignment.Center);

            var opts = TextLayoutOptions.Default with {
                MaxWidth = _regions.WrapWidth,
                MaxLines = 12,
                LineSpacing = MathF.Round(4f * _uiScale),
                Overflow = TextOverflow.Ellipsis
            };

            Span<char> clicksBuf = stackalloc char[16];
            clicksBuf.TryWrite(CultureInfo.InvariantCulture, $" ({_linkClicks}/{LinkEggTarget})", out var clicksLen);
            var linkLabel = eggUnlocked ? "ガールズフィスト!!!!" : "Click this HitTest link";

            _richBuilder.Clear();
            _richBuilder.AppendInline(in badgeBlue, in body)
                .Append(" KotoText ", in accent)
                .Append("supports Unicode 18.0 UAX #14 wrapping across English, ", in body)
                .Append("中文标点禁则（例如句号、括号不会落到行首）", in body)
                .Append(" and 日本語テキスト.\n\n", in body)
                .Append("Decorations merge across runs: ", in body)
                .Append("legacy fallback", in struck)
                .Append(" -> ", in body)
                .AppendInline(in badgeAmber, in body)
                .Append(" ", in body)
                .Append(linkLabel, in link)
                .Append(clicksBuf[..clicksLen], in note)
                .Append("\n\nDrag the vertical handle to narrow MaxWidth: once lines exceed MaxLines = 12, KotoText truncates with an ellipsis while keeping rebuild allocations at 0 B.", in note);

            _richLayout.Build(_richBuilder, in opts, in _provider);
        }

        private void RefreshWindowMetrics() {
            int w = InitialWinW, h = InitialWinH;
            SDL3.SDL_GetCurrentRenderOutputSize(_renderer, &w, &h);
            _outW = Math.Max(1, w);
            _outH = Math.Max(1, h);

            var density = SDL3.SDL_GetWindowPixelDensity(_window);
            _pixelDensity = density > 0f ? density : 1f;

            var display = SDL3.SDL_GetWindowDisplayScale(_window);
            _uiScale = display > 0f ? display : _pixelDensity;

            _regions = ComputeRegions(_outW, _outH, _uiScale, _wrapRatio);
            _richDirty = true;
            _lastImeVersion = ulong.MaxValue;
        }

        private void UpdateCursor(float mx, float my) {
            var desired = _draggingDivider || _regions.DividerHit.Contains(mx, my)
                ? _resizeCursor
                : _linkHovered
                    ? _pointerCursor
                    : _regions.RightPanel.Contains(mx, my)
                        ? _textCursor
                        : _defaultCursor;
            if (desired == _activeCursor)
                return;
            SDL3.SDL_SetCursor(desired);
            _activeCursor = desired;
        }

        private static LayoutRegions ComputeRegions(int outW, int outH, float uiScale, float wrapRatio) {
            var pad = 16f * uiScale;
            var gap = 14f * uiScale;
            var statusH = 34f * uiScale;
            var headerH = 34f * uiScale;
            var panelH = MathF.Max(60f, outH - pad * 2f - statusH - gap * 0.5f);
            var panelW = MathF.Max(160f, (outW - pad * 2f - gap) * 0.5f);

            var leftPanel = new PanelRect(pad, pad, panelW, panelH);
            var rightPanel = leftPanel with { X = pad + panelW + gap };
            var leftContent = new PanelRect(
                leftPanel.X + 14f * uiScale,
                leftPanel.Y + headerH,
                MathF.Max(40f, leftPanel.W - 28f * uiScale),
                MathF.Max(40f, leftPanel.H - headerH - 12f * uiScale)
            );
            var rightContent = leftContent with { X = rightPanel.X + 14f * uiScale };

            var wrapWidth = Math.Clamp(leftContent.W * wrapRatio, MathF.Min(110f * uiScale, leftContent.W), leftContent.W);
            var hitHalf = 8f * uiScale;
            var dividerHit = leftContent with { X = leftContent.X + wrapWidth - hitHalf, W = hitHalf * 2f };
            var statusBar = new PanelRect(0f, outH - statusH, outW, statusH);
            return new LayoutRegions(leftPanel, rightPanel, leftContent, rightContent, dividerHit, statusBar, wrapWidth);
        }

        private readonly record struct PanelRect(float X, float Y, float W, float H) {
            public bool Contains(float px, float py) => px >= X && px <= X + W && py >= Y && py <= Y + H;

            public SDL_Rect ToClipRect() => new() {
                x = (int)MathF.Floor(X),
                y = (int)MathF.Floor(Y),
                w = Math.Max(0, (int)MathF.Ceiling(W)),
                h = Math.Max(0, (int)MathF.Ceiling(H))
            };
        }

        private readonly record struct LayoutRegions(
            PanelRect LeftPanel,
            PanelRect RightPanel,
            PanelRect LeftContent,
            PanelRect RightContent,
            PanelRect DividerHit,
            PanelRect StatusBar,
            float WrapWidth
        );
    }
}
