namespace Torpor.Sessions.Flushing;

/// <summary>How a native statement returns its result, which decides how it is flushed before.</summary>
internal enum StatementKind
{
    /// <summary>A query read in full by the call: <c>List</c>, <c>UniqueResult</c>.</summary>
    Query = 0,

    /// <summary>A query read row by row by the caller: <c>AsyncEnumerable</c>.</summary>
    Stream = 1,

    /// <summary>A command that returns the rows it affected: <c>ExecuteUpdate</c>.</summary>
    Command = 2,
}
