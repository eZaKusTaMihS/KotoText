namespace KotoText;

/// <summary>
/// Coalescing direction for a recorded undo entry.
/// </summary>
internal enum CoalesceMode : byte { None, Insert, Delete, Backspace }

/// <summary>
/// Undo/redo record pointing to one contiguous <c>[Deleted | Inserted]</c> slice in <see cref="TextUndoStack"/>.
/// </summary>
internal readonly record struct TextEditOperation(
    long TimestampMs,
    int Index,
    int PoolOffset,
    int DeletedLength,
    int InsertedLength,
    int GroupId,
    TextSelection BeforeSelection,
    TextSelection AfterSelection,
    CoalesceMode Coalesce
) {
    public int InsertedOffset => PoolOffset + DeletedLength;
    public int TotalPoolLength => DeletedLength + InsertedLength;
    public int PoolEnd => PoolOffset + TotalPoolLength;
}
