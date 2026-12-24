namespace KotoText;

public sealed partial class TextLayout {
    /// <summary>
    /// Stored 1:1 with <see cref="_glyphs"/> so Stage 4 can split runs across skipped tabs or soft hyphens.
    /// </summary>
    private readonly record struct GlyphSpan(int TextStart, int InputRunIndex, byte TextLength, bool IsSynthesized);

    /// <summary>
    /// Kept separate from <see cref="_glyphs"/> so inline objects do not appear in public <see cref="Glyphs"/>,
    /// then merged in visual order in Stage 4.
    /// </summary>
    private readonly record struct InlinePlacement(int CharIndex, int InputRunIndex, float X);

    /// <summary>
    /// Buffer watermarks saved at soft breaks so width overflow rewinds by truncation instead of subtracting kerning or tab widths.
    /// </summary>
    private readonly record struct LineBreakSnapshot(
        int CharPos,
        int BreakIndex,
        int RunIndex,
        int TrimmedTextEnd,
        int GlyphCount,
        int InlineCount,
        int ClusterCount,
        float TrimmedWidth,
        float FullWidth,
        LineVerticalMetrics Vertical,
        bool HasNegativeShift,
        bool Valid
    );

    private readonly record struct ResolvedRunMetrics(
        float Ascent,
        float Descent,
        float LineGap,
        float BaseLineHeight,
        float TabAdvance,
        float UnderlinePos,
        float UnderlineThickness,
        float StrikethroughPos,
        float StrikethroughThickness
    );

    private struct GlyphPen {
        public float X;
        public float PrevClusterX;
        public float PrevLetterSpacing;
        public FontId PrevFont;
        public float PrevFontSize;
        public uint PrevGlyph;
        public bool HasSpacingPredecessor;

        public static GlyphPen At(float x) => new() { X = x, PrevClusterX = x };

        public void ApplyLetterSpacing() {
            if (HasSpacingPredecessor && PrevLetterSpacing != 0f)
                X = MathF.Max(PrevClusterX, X + PrevLetterSpacing);
        }

        public void MarkCluster(float clusterX, float letterSpacing) {
            HasSpacingPredecessor = true;
            PrevClusterX = clusterX;
            PrevLetterSpacing = float.IsFinite(letterSpacing) ? letterSpacing : 0f;
        }

        public void ResetAtTabStop(float tabX) {
            X = tabX;
            PrevClusterX = tabX;
            PrevLetterSpacing = 0f;
            HasSpacingPredecessor = false;
            ResetKerning();
        }

        public void ResetKerning() {
            PrevFont = default;
            PrevFontSize = 0f;
            PrevGlyph = 0;
        }
    }

    private struct LineCursorState {
        public int LineTextStart;
        public int LineTextEnd;
        public int TrimmedTextEnd;
        public int LineClusterStart;
        public int LastFontRunIdx;
        public float TrimmedWidth;
        public float FullWidth;
        public GlyphPen Pen;
        public LineVerticalMetrics Vertical;
        public bool HasClusterOnLine;
        public bool HasNegativeShift;

        public static LineCursorState StartNewLine(int textStart, int clusterStart) => new() {
            LineTextStart = textStart,
            LineTextEnd = textStart,
            TrimmedTextEnd = textStart,
            LineClusterStart = clusterStart,
            LastFontRunIdx = -1
        };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AddFontOnce(int runIdx, in ResolvedRunMetrics rm) {
            if (LastFontRunIdx == runIdx)
                return;
            LastFontRunIdx = runIdx;
            Vertical.AddFont(in rm);
        }

        public void RestoreFrom(in LineBreakSnapshot snap) {
            LineTextEnd = snap.CharPos;
            TrimmedTextEnd = snap.TrimmedTextEnd;
            TrimmedWidth = snap.TrimmedWidth;
            FullWidth = snap.FullWidth;
            Vertical = snap.Vertical;
            HasNegativeShift = snap.HasNegativeShift;
        }
    }

    /// <summary>
    /// Snapshotted in <see cref="LineBreakSnapshot"/> so metrics from rewound clusters do not leak into the committed line.
    /// </summary>
    private struct LineVerticalMetrics {
        public float MaxAscent;
        public float MinDescent;
        public float MaxLineGap;
        public float MaxFontBaseHeight;
        public float MaxBoxHeight;
        public bool HasMetrics;

        public void AddFont(in ResolvedRunMetrics rm) {
            if (!HasMetrics) {
                MaxAscent = rm.Ascent;
                MinDescent = rm.Descent;
                MaxLineGap = rm.LineGap;
                MaxFontBaseHeight = rm.BaseLineHeight;
                HasMetrics = true;
                return;
            }

            MaxAscent = Math.Max(MaxAscent, rm.Ascent);
            MinDescent = Math.Min(MinDescent, rm.Descent);
            MaxLineGap = Math.Max(MaxLineGap, rm.LineGap);
            MaxFontBaseHeight = Math.Max(MaxFontBaseHeight, rm.BaseLineHeight);
        }

        /// <summary>
        /// Positive <see cref="InlineObject.BaselineOffset"/> shifts downward below the baseline, expanding descent.
        /// </summary>
        public void AddInline(in InlineObject obj) {
            var h = obj.Height;
            if (obj.Alignment is InlineVerticalAlignment.Baseline) {
                var offset = obj.BaselineOffset;
                MaxAscent = MathF.Max(MaxAscent, MathF.Max(0f, h - offset));
                MinDescent = MathF.Min(MinDescent, -MathF.Max(0f, offset));
            } else {
                MaxBoxHeight = MathF.Max(MaxBoxHeight, h);
            }
        }

        public readonly float ComputeLineHeight(in TextLayoutOptions options, out float halfLeading) {
            var naturalHeight = MaxAscent - MinDescent + MaxLineGap;
            var fontHeight = ExceedsLimit(naturalHeight, MaxFontBaseHeight) ? naturalHeight : MaxFontBaseHeight;
            var baseHeight = MathF.Max(fontHeight, MaxBoxHeight);
            var clampedBase = float.IsFinite(baseHeight) ? MathF.Max(1f, baseHeight) : 1f;
            var lineHeight = ApplyLineHeightOptions(clampedBase, in options);
            halfLeading = (lineHeight - clampedBase) * 0.5f;
            return lineHeight;
        }
    }
}
