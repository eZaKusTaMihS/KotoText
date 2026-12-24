using System.Diagnostics;

namespace KotoText.Utils;

/// <summary>
/// Reusable growable array buffer that retains capacity across <see cref="Clear"/> calls.
/// </summary>
internal struct ValueBuffer<T> {
    private const int DefaultCapacity = 16;

    private T[]? _items;

    public int Count { get; private set; }
    public readonly bool IsEmpty => Count == 0;

    public readonly ref T Last {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            Debug.Assert(Count > 0);
            return ref _items![Count - 1];
        }
    }

    public readonly ref T this[int index] {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            Debug.Assert((uint)index < (uint)Count);
            return ref _items![index];
        }
    }

    public readonly Span<T>.Enumerator GetEnumerator() => AsSpan().GetEnumerator();
    public readonly Span<T> AsSpan() => _items.AsSpan(0, Count);
    public readonly ReadOnlySpan<T> AsReadOnlySpan() => _items.AsSpan(0, Count);
    public readonly Span<T> Slice(int start, int length) => AsSpan().Slice(start, length);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(in T item) {
        var items = _items;
        var count = Count;
        if (items is not null && (uint)count < (uint)items.Length) {
            Count = count + 1;
            items[count] = item;
        } else {
            AddWithResize(in item);
        }
    }

    public void Append(ReadOnlySpan<T> source) {
        if (source.IsEmpty) return;
        int count = Count, required = count + source.Length;
        if (_items is null || required > _items.Length)
            Grow(required);
        source.CopyTo(_items.AsSpan(count));
        Count = required;
    }

    public void Clear() {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && Count > 0)
            AsSpan().Clear();
        Count = 0;
    }

    public void EnsureCapacity(int capacity) {
        if (capacity > 0 && (_items is null || capacity > _items.Length))
            Grow(capacity);
    }

    /// <summary>
    /// Replaces <c>[index, index + length)</c> in place with <paramref name="replacement"/>;
    /// caller must ensure <paramref name="replacement"/> does not alias this buffer.
    /// </summary>
    public void Replace(int index, int length, ReadOnlySpan<T> replacement) {
        Debug.Assert((uint)index <= (uint)Count);
        Debug.Assert(length >= 0 && index + length <= Count);
        int count = Count, replaceLen = replacement.Length, newCount = count - length + replaceLen;
        if (newCount == count) {
            replacement.CopyTo(_items.AsSpan(index));
            return;
        }

        var tailStart = index + length;
        var tailCount = count - tailStart;
        if (_items is null || newCount > _items.Length) {
            var cap = Math.Max(newCount, _items is null ? DefaultCapacity : _items.Length * 2);
            var newItems = new T[cap];
            if (index > 0)
                _items.AsSpan(0, index).CopyTo(newItems);
            replacement.CopyTo(newItems.AsSpan(index));
            if (tailCount > 0)
                _items.AsSpan(tailStart, tailCount).CopyTo(newItems.AsSpan(index + replaceLen));
            _items = newItems;
            Count = newCount;
            return;
        }

        if (tailCount > 0)
            _items.AsSpan(tailStart, tailCount).CopyTo(_items.AsSpan(index + replaceLen));
        replacement.CopyTo(_items.AsSpan(index));
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && newCount < count)
            _items.AsSpan(newCount, count - newCount).Clear();
        Count = newCount;
    }

    public void Truncate(int count) {
        var newCount = Math.Clamp(count, 0, Count);
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && newCount < Count)
            AsSpan()[newCount..Count].Clear();
        Count = newCount;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AddWithResize(in T item) {
        var count = Count;
        Grow(count + 1);
        Count = count + 1;
        _items![count] = item;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Grow(int required) {
        var cap = Math.Max(required, _items is null ? DefaultCapacity : _items.Length * 2);
        var newItems = new T[cap];
        if (Count > 0)
            AsSpan().CopyTo(newItems);
        _items = newItems;
    }
}
