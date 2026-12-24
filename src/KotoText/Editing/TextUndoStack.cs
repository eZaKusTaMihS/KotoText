using System.Diagnostics;
using KotoText.Unicode;

namespace KotoText;

/// <summary>
/// Stack-only mutation payload passed to <see cref="TextUndoStack.Push"/>.
/// </summary>
internal readonly ref struct TextEditDelta(
    int index,
    ReadOnlySpan<char> deleted,
    ReadOnlySpan<char> inserted,
    TextSelection beforeSelection,
    TextSelection afterSelection,
    CoalesceMode coalesce = CoalesceMode.None,
    long timestampMs = 0
) {
    public readonly int Index = index;
    public readonly ReadOnlySpan<char> Deleted = deleted;
    public readonly ReadOnlySpan<char> Inserted = inserted;
    public readonly TextSelection BeforeSelection = beforeSelection;
    public readonly TextSelection AfterSelection = afterSelection;
    public readonly CoalesceMode Coalesce = coalesce;
    public readonly long TimestampMs = timestampMs;

    public int TotalLength => Deleted.Length + Inserted.Length;
}

/// <summary>
/// Bounded undo/redo stack storing contiguous <c>[Deleted | Inserted]</c> slices in a tail-wrapping ring pool.
/// </summary>
internal sealed class TextUndoStack(int maxSteps, int maxCharBudget, long coalesceWindowMs) {
    private const int InitialOpsCapacity = 16;
    private const int InitialPoolCapacity = 256;

    private readonly int _maxSteps = Math.Max(0, maxSteps);
    private readonly int _maxCharBudget = Math.Max(0, maxCharBudget);
    private readonly long _coalesceWindowMs = Math.Max(0, coalesceWindowMs);

    private TextEditOperation[]? _ops;
    private char[]? _pool;
    private int _opHead;
    private int _poolTail;
    private int _groupDepth;
    private int _activeGroupId; // 0 = ungrouped, > 0 = healthy open group, -1 = open group overflowed budget
    private int _nextGroupId = 1;

    private TextEditOperation[] Ops => _ops!;
    private char[] Pool => _pool!;
    private ref TextEditOperation NextRedo => ref this[UndoCount];
    private ref TextEditOperation Oldest => ref Ops[_opHead];
    private ref TextEditOperation Top => ref this[UndoCount - 1];

    public int RedoCount { get; private set; }
    public int UndoCount { get; private set; }

    public bool CanRedo => RedoCount > 0;
    public bool CanUndo => UndoCount > 0;
    public bool IsEnabled => _maxSteps > 0 && _maxCharBudget > 0;
    public bool IsInEditGroup => _groupDepth > 0;

    private ref TextEditOperation this[int index] {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            Debug.Assert(index >= 0 && index < Ops.Length);
            var idx = _opHead + index;
            var cap = Ops.Length;
            return ref Ops[idx >= cap ? idx - cap : idx];
        }
    }

    /// <summary>
    /// Marks the top undo entry ineligible for further coalescing.
    /// </summary>
    public void BreakCoalescing() {
        if (UndoCount <= 0)
            return;
        Top = Top with { Coalesce = CoalesceMode.None };
    }

    /// <summary>
    /// Starts or nests an edit group so enclosed pushes undo and redo together.
    /// </summary>
    public void BeginEditGroup() {
        if (_groupDepth == 0) {
            _activeGroupId = _nextGroupId++;
            if (_nextGroupId <= 0)
                _nextGroupId = 1;
            BreakCoalescing();
        }

        _groupDepth++;
    }

    /// <summary>
    /// Discards stored history and resets edit-group state while keeping allocated backing arrays.
    /// </summary>
    public void Clear() {
        _opHead = 0;
        UndoCount = 0;
        RedoCount = 0;
        _poolTail = 0;
        _groupDepth = 0;
        _activeGroupId = 0;
        AssertPoolInvariants();
    }

    /// <summary>
    /// Closes the innermost edit group; throws if none is open.
    /// </summary>
    public void EndEditGroup() {
        if (_groupDepth <= 0)
            throw new InvalidOperationException("No active edit group to end.");
        if (--_groupDepth == 0)
            _activeGroupId = 0;
    }

    /// <summary>
    /// Returns the deleted-text slice stored for <paramref name="op"/>.
    /// </summary>
    public ReadOnlySpan<char> GetDeleted(in TextEditOperation op) =>
        op.DeletedLength > 0 ? Pool.AsSpan(op.PoolOffset, op.DeletedLength) : ReadOnlySpan<char>.Empty;

    /// <summary>
    /// Returns the inserted-text slice stored for <paramref name="op"/>.
    /// </summary>
    public ReadOnlySpan<char> GetInserted(in TextEditOperation op) =>
        op.InsertedLength > 0 ? Pool.AsSpan(op.InsertedOffset, op.InsertedLength) : ReadOnlySpan<char>.Empty;

    /// <summary>
    /// Records <paramref name="edit"/> (coalescing with the top entry when eligible); returns <see langword="false"/>
    /// if undo is disabled, the active group overflowed, or the edit exceeds budget.
    /// </summary>
    public bool Push(in TextEditDelta edit) {
        var totalLen = edit.TotalLength;
        Debug.Assert(totalLen > 0);
        if (!IsEnabled || _activeGroupId < 0)
            return false;
        if (edit.Coalesce is not CoalesceMode.None && TryCoalesce(in edit)) {
            AssertPoolInvariants();
            return true;
        }
        DiscardRedo();
        if (totalLen > _maxCharBudget || !EnsureOpSlot() || !TryAllocatePool(totalLen, out var offset)) {
            InvalidateHistory();
            return false;
        }

        ReadOnlySpan<char> deleted = edit.Deleted, inserted = edit.Inserted;
        deleted.CopyTo(Pool.AsSpan(offset, deleted.Length));
        inserted.CopyTo(Pool.AsSpan(offset + deleted.Length, inserted.Length));
        this[UndoCount++] = new TextEditOperation(
            TimestampMs: edit.TimestampMs,
            Index: edit.Index,
            PoolOffset: offset,
            DeletedLength: deleted.Length,
            InsertedLength: inserted.Length,
            GroupId: _activeGroupId,
            BeforeSelection: edit.BeforeSelection,
            AfterSelection: edit.AfterSelection,
            Coalesce: _groupDepth == 0 ? edit.Coalesce : CoalesceMode.None
        );
        AssertPoolInvariants();
        return true;
    }

    /// <summary>
    /// Pops the next redo entry back onto the undo stack, stopping when <paramref name="requiredGroupId"/> does not match.
    /// </summary>
    public bool TryPopRedo(out TextEditOperation op, int requiredGroupId = 0) {
        if (RedoCount <= 0 || requiredGroupId != 0 && requiredGroupId != NextRedo.GroupId) {
            op = default;
            return false;
        }

        NextRedo = NextRedo with { Coalesce = CoalesceMode.None };
        op = NextRedo;
        UndoCount++;
        RedoCount--;
        AssertPoolInvariants();
        return true;
    }

    /// <summary>
    /// Pops the top undo entry onto the redo stack, stopping when <paramref name="requiredGroupId"/> does not match.
    /// </summary>
    public bool TryPopUndo(out TextEditOperation op, int requiredGroupId = 0) {
        if (UndoCount <= 0 || requiredGroupId != 0 && requiredGroupId != Top.GroupId) {
            op = default;
            return false;
        }

        op = Top;
        UndoCount--;
        RedoCount++;
        AssertPoolInvariants();
        return true;
    }

    /// <summary>
    /// Replaces the top entry's post-edit selection after cluster-boundary snapping adjusts the caret.
    /// </summary>
    public void UpdateLastAfterSelection(TextSelection afterSelection) {
        if (UndoCount <= 0) return;
        Top = Top with { AfterSelection = afterSelection };
    }

    /// <summary>
    /// Debug-only invariant check: active pool slices do not overlap, wrap at most once, and end at <see cref="_poolTail"/>.
    /// </summary>
    [Conditional("DEBUG")]
    private void AssertPoolInvariants(bool forceFullScan = false) {
        Debug.Assert(_groupDepth >= 0);
        Debug.Assert(_groupDepth == 0 ? _activeGroupId == 0 : _activeGroupId != 0);
        Debug.Assert(UndoCount >= 0 && RedoCount >= 0);
        var totalCount = UndoCount + RedoCount;
        Debug.Assert(totalCount <= _maxSteps);
        if (totalCount == 0) {
            Debug.Assert(_poolTail == 0);
            return;
        }

        Debug.Assert(_ops is not null && _pool is not null);
        Debug.Assert(totalCount <= _ops.Length);
        Debug.Assert(_pool.Length <= _maxCharBudget);

        ref readonly var first = ref this[0];
        ref readonly var last = ref this[totalCount - 1];
        Debug.Assert(last.PoolEnd == _poolTail);
        AssertValidEntry(in first, _pool.Length);
        AssertValidEntry(in last, _pool.Length);

        if (totalCount > 1) {
            Debug.Assert(last.PoolOffset >= first.PoolEnd || last.PoolEnd <= first.PoolOffset);
            ref readonly var prev = ref this[totalCount - 2];
            AssertValidEntry(in prev, _pool.Length);
            Debug.Assert(
                prev.PoolEnd <= last.PoolOffset
                || (last.PoolOffset < prev.PoolOffset && last.PoolEnd <= first.PoolOffset)
            );
        }

        if (!forceFullScan && totalCount > 256)
            return;

        var wraps = 0;
        var activeChars = first.TotalPoolLength;
        for (var i = 1; i < totalCount; i++) {
            ref readonly var prev = ref this[i - 1];
            ref readonly var curr = ref this[i];
            AssertValidEntry(in curr, _pool.Length);
            activeChars += curr.TotalPoolLength;
            if (curr.PoolOffset >= prev.PoolEnd)
                continue;
            Debug.Assert(curr.PoolOffset < prev.PoolOffset);
            wraps++;
        }

        Debug.Assert(wraps <= 1);
        Debug.Assert(wraps == 0 || last.PoolEnd <= first.PoolOffset);
        Debug.Assert(activeChars <= _pool.Length);

        static void AssertValidEntry(in TextEditOperation op, int poolLength) {
            Debug.Assert(op.DeletedLength >= 0 && op.InsertedLength >= 0 && op.TotalPoolLength > 0);
            Debug.Assert(op.PoolOffset >= 0 && op.PoolEnd <= poolLength);
        }
    }

    private bool CanCoalesceWithTop(in TextEditDelta edit) {
        ref readonly var top = ref Top;
        ReadOnlySpan<char> deleted = edit.Deleted, inserted = edit.Inserted;
        return edit.Coalesce switch {
            CoalesceMode.Insert =>
                deleted.IsEmpty
                && !inserted.IsEmpty
                && edit.Index == top.Index + top.InsertedLength
                && (IsWhitespaceCluster(inserted) || !EndsWithWhitespace(GetInserted(in top))),
            CoalesceMode.Delete =>
                inserted.IsEmpty
                && !deleted.IsEmpty
                && edit.Index == top.Index,
            CoalesceMode.Backspace =>
                inserted.IsEmpty
                && !deleted.IsEmpty
                && edit.Index + deleted.Length == top.Index,
            _ => false
        };
    }

    private void DiscardRedo() {
        if (RedoCount == 0)
            return;
        RedoCount = 0;
        _poolTail = UndoCount > 0 ? Top.PoolEnd : 0;
        AssertPoolInvariants();
    }

    private bool EnsureOpSlot() {
        if (_ops is null || (UndoCount == Ops.Length && UndoCount < _maxSteps)) {
            GrowOps();
            return true;
        }

        return UndoCount < _maxSteps || EvictOldest();
    }

    private bool EvictPoolRange(int start, int end, int minKeep = 0) {
        while (UndoCount > minKeep) {
            if (Oldest.PoolOffset >= end || Oldest.PoolEnd <= start)
                break;
            if (!EvictOldest())
                return false;
        }

        return true;
    }

    /// <summary>
    /// Evicts whole edit groups together; returns <see langword="false"/> rather than evicting an open group.
    /// </summary>
    private bool EvictOldest() {
        Debug.Assert(UndoCount > 0);
        var groupId = Oldest.GroupId;
        if (groupId != 0 && groupId == _activeGroupId)
            return false;
        do {
            _opHead = _opHead + 1 == Ops.Length ? 0 : _opHead + 1;
            UndoCount--;
        } while (groupId != 0 && UndoCount > 0 && Oldest.GroupId == groupId);

        if (UndoCount == 0)
            _poolTail = 0;
        AssertPoolInvariants();
        return true;
    }

    private void GrowOps() {
        var newCap = Math.Min(_maxSteps, _ops is null ? InitialOpsCapacity : _ops.Length * 2);
        var newOps = new TextEditOperation[newCap];
        for (var i = 0; i < UndoCount; i++)
            newOps[i] = this[i];
        _ops = newOps;
        _opHead = 0;
    }

    private void GrowPool(int additionalLength) {
        var activeChars = 0;
        for (var i = 0; i < UndoCount; i++)
            activeChars += this[i].TotalPoolLength;
        var newCap = (int)Math.Min(
            _maxCharBudget,
            Math.Max((long)activeChars + additionalLength, (long)Pool.Length * 2)
        );
        var newPool = new char[newCap];
        var writePos = 0;
        for (var i = 0; i < UndoCount; i++) {
            ref var op = ref this[i];
            var len = op.TotalPoolLength;
            _pool.AsSpan(op.PoolOffset, len).CopyTo(newPool.AsSpan(writePos, len));
            op = op with { PoolOffset = writePos };
            writePos += len;
        }

        _pool = newPool;
        _poolTail = writePos;
        AssertPoolInvariants(forceFullScan: true);
    }

    /// <summary>
    /// Marks an open group as overflowed (<c>-1</c>) so remaining edits in that group are skipped until it closes.
    /// </summary>
    private void InvalidateHistory() {
        _opHead = _poolTail = RedoCount = UndoCount = 0;
        if (_groupDepth > 0)
            _activeGroupId = -1;
        AssertPoolInvariants();
    }

    /// <summary>
    /// Keeps every entry as one contiguous slice by wrapping to offset <c>0</c> when the tail lacks room.
    /// </summary>
    private bool TryAllocatePool(int length, out int offset) {
        offset = 0;
        if (_pool is null) {
            _pool = new char[Math.Min(_maxCharBudget, Math.Max(length, InitialPoolCapacity))];
            _poolTail = length;
            return true;
        }

        if (_poolTail + length <= Pool.Length) {
            if (UndoCount == 0 || Oldest.PoolOffset < _poolTail || _poolTail + length <= Oldest.PoolOffset) {
                offset = _poolTail;
                _poolTail = offset + length;
                return true;
            }
        } else if (UndoCount == 0 ? length <= Pool.Length : Oldest.PoolOffset < _poolTail && length <= Oldest.PoolOffset) {
            // Tail lacks room, but prefix [0..length) is free; wrap without eviction or growth.
            _poolTail = length;
            return true;
        }

        if (Pool.Length < _maxCharBudget)
            GrowPool(length);
        if (_poolTail + length <= Pool.Length) {
            offset = _poolTail;
            if (!EvictPoolRange(offset, offset + length))
                return false;
            _poolTail = offset + length;
            return true;
        }

        // Tail-wrap to 0: clear tail slack [poolTail..Length), then prefix [0..length), preserving circular order.
        if (!EvictPoolRange(_poolTail, Pool.Length) || !EvictPoolRange(0, length))
            return false;
        _poolTail = length;
        return true;
    }

    /// <summary>
    /// Extends the top entry in place while the pool tail or free prefix can absorb it; returns <see langword="false"/>
    /// at budget ceiling so the caller falls back to a fresh entry.
    /// </summary>
    private bool TryCoalesce(in TextEditDelta edit) {
        if (RedoCount != 0 || UndoCount == 0 || _groupDepth != 0 || _coalesceWindowMs <= 0)
            return false;
        ref var top = ref Top;
        var coalesce = edit.Coalesce;
        if (top.Coalesce != coalesce)
            return false;
        var timestampMs = edit.TimestampMs;
        if (timestampMs < top.TimestampMs || timestampMs - top.TimestampMs > _coalesceWindowMs)
            return false;
        if (!CanCoalesceWithTop(in edit))
            return false;
        var extra = coalesce is CoalesceMode.Insert ? edit.Inserted : edit.Deleted;
        var oldLen = top.TotalPoolLength;
        var newLen = oldLen + extra.Length;
        if (newLen > _maxCharBudget)
            return false;

        if (coalesce is CoalesceMode.Backspace) {
            var leftBound = UndoCount > 1 && this[UndoCount - 2].PoolEnd <= top.PoolOffset
                ? this[UndoCount - 2].PoolEnd
                : 0;
            if (top.PoolOffset - leftBound >= extra.Length) {
                var newOffset = top.PoolOffset - extra.Length;
                extra.CopyTo(Pool.AsSpan(newOffset));
                top = top with {
                    Index = edit.Index,
                    PoolOffset = newOffset,
                    DeletedLength = newLen,
                    AfterSelection = edit.AfterSelection,
                    TimestampMs = timestampMs
                };
                return true;
            }
        }

        var relocated = false;
        if (_poolTail + extra.Length > Pool.Length) {
            var canRelocateToZero = UndoCount == 1
                ? newLen <= Pool.Length
                : Oldest.PoolOffset < top.PoolOffset && newLen <= Oldest.PoolOffset;
            if (canRelocateToZero) {
                var freeLimit = UndoCount == 1 ? Pool.Length : Oldest.PoolOffset;
                var spare = coalesce is CoalesceMode.Backspace ? Math.Min(oldLen, freeLimit - newLen) : 0;
                var dstOffset = coalesce is CoalesceMode.Backspace ? spare + extra.Length : 0;
                Pool.AsSpan(top.PoolOffset, oldLen).CopyTo(Pool.AsSpan(dstOffset));
                extra.CopyTo(Pool.AsSpan(coalesce is CoalesceMode.Backspace ? spare : oldLen));
                top = top with { PoolOffset = spare };
                _poolTail = spare + newLen;
                relocated = true;
            } else {
                if (Pool.Length >= _maxCharBudget)
                    return false;
                GrowPool(extra.Length);
                if (_poolTail + extra.Length > Pool.Length)
                    return false;
            }
        } else if (UndoCount > 1 && Oldest.PoolOffset >= _poolTail) {
            var needed = coalesce is CoalesceMode.Backspace
                ? Math.Min(Math.Max(extra.Length, (oldLen + 1) >> 1), Pool.Length - _poolTail)
                : extra.Length;
            if (_poolTail + needed > Oldest.PoolOffset) {
                if (Pool.Length < _maxCharBudget) {
                    GrowPool(needed);
                    if (_poolTail + extra.Length > Pool.Length)
                        return false;
                } else {
                    EvictPoolRange(_poolTail, _poolTail + needed, minKeep: 1);
                }
            }
        }

        if (!relocated) {
            if (coalesce is CoalesceMode.Backspace) {
                var freeRight = UndoCount == 1 || Oldest.PoolOffset < _poolTail
                    ? Pool.Length - _poolTail
                    : Oldest.PoolOffset - _poolTail;
                var shift = Math.Min(Math.Max(extra.Length, oldLen), freeRight);
                var newOffset = top.PoolOffset + shift - extra.Length;
                Pool.AsSpan(top.PoolOffset, oldLen).CopyTo(Pool.AsSpan(top.PoolOffset + shift));
                extra.CopyTo(Pool.AsSpan(newOffset));
                top = top with { PoolOffset = newOffset };
                _poolTail += shift;
            } else {
                extra.CopyTo(Pool.AsSpan(_poolTail));
                _poolTail += extra.Length;
            }
        }

        top = coalesce switch {
            CoalesceMode.Insert => top with {
                InsertedLength = newLen,
                AfterSelection = edit.AfterSelection,
                TimestampMs = timestampMs
            },
            CoalesceMode.Delete => top with {
                DeletedLength = newLen,
                AfterSelection = edit.AfterSelection,
                TimestampMs = timestampMs
            },
            _ => top with {
                Index = edit.Index,
                DeletedLength = newLen,
                AfterSelection = edit.AfterSelection,
                TimestampMs = timestampMs
            }
        };
        return true;
    }

    private static bool EndsWithWhitespace(ReadOnlySpan<char> span) =>
        !span.IsEmpty
        && WordCategoryTable.IsWhitespace(span[^1])
        && GraphemeUtils.GetPrevClusterStart(span, span.Length) == span.Length - 1;

    private static bool IsWhitespaceCluster(ReadOnlySpan<char> cluster) =>
        cluster.Length == 1 && WordCategoryTable.IsWhitespace(cluster[0]);
}
