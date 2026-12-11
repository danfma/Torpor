namespace Torpor.Sql;

/// <summary>What a <see cref="MappedName"/> stands for.</summary>
internal enum MappedNameKind
{
    /// <summary>Nothing: <c>default(MappedName)</c>.</summary>
    None = 0,

    /// <summary>The table of an entity.</summary>
    Table,

    /// <summary>One column.</summary>
    Column,

    /// <summary>Every column, in shape order.</summary>
    Columns,
}
