using System.Numerics;

namespace KotoText.Utils;

/// <summary>
/// Static key selector for generic span binary search without delegate dispatch or struct copies.
/// </summary>
internal interface IKeySelector<T, out TKey> {
    static abstract TKey GetKey(in T item);
}

internal static class SpanExtensions {
    extension<T>(ReadOnlySpan<T> span) {
        /// <summary>
        /// Reverse-order enumerable view yielding <see langword="ref readonly"/> elements.
        /// </summary>
        public ReverseEnumerable<T> Reversed => new(span);

        /// <summary>
        /// Returns the largest index in non-empty <paramref name="span"/> whose non-decreasing key is at most
        /// <paramref name="target"/>, or <c>0</c> if all keys exceed it.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int FindLastAtMost<TKey, TSelector>(TKey target, TSelector selector = default)
            where TKey : IComparisonOperators<TKey, TKey, bool>
            where TSelector : struct, IKeySelector<T, TKey> {
            _ = selector;
            int lo = 0, hi = span.Length - 1;
            while (lo < hi) {
                var mid = lo + ((hi - lo + 1) >> 1);
                if (TSelector.GetKey(in span[mid]) <= target) {
                    lo = mid;
                } else {
                    hi = mid - 1;
                }
            }

            return lo;
        }
    }

    public readonly ref struct ReverseEnumerable<T>(ReadOnlySpan<T> span) {
        private readonly ReadOnlySpan<T> _span = span;

        public ReverseEnumerator<T> GetEnumerator() => new(_span);
    }

    public ref struct ReverseEnumerator<T>(ReadOnlySpan<T> span) {
        private readonly ReadOnlySpan<T> _span = span;
        private int _index = span.Length;

        public ref readonly T Current => ref _span[_index];
        public bool MoveNext() => --_index >= 0;
    }
}
