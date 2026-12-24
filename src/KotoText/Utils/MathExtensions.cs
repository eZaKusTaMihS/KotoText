using System.Numerics;

namespace KotoText.Utils;

internal static class MathExtensions {
    extension<T>(T x) where T : IBinaryFloatingPointIeee754<T> {
        /// <summary>
        /// Returns whether this value is finite and greater than <c>0</c>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsFiniteAndPositive() => T.IsFinite(x) && x > T.Zero;

        /// <summary>
        /// Returns whether this value is finite and at least <c>0</c>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsFiniteAndNonNegative() => T.IsFinite(x) && x >= T.Zero;
    }
}
