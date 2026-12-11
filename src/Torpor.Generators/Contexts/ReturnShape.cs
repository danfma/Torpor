namespace Torpor.Generators.Contexts;

/// <summary>The result a query method's return type asks for (ADR-0023, Decision 4).</summary>
internal enum ReturnShape
{
    /// <summary>A type no repository query produces.</summary>
    Unsupported,

    /// <summary><c>ValueTask&lt;IList&lt;T&gt;&gt;</c>: every row.</summary>
    List,

    /// <summary><c>ValueTask&lt;T?&gt;</c>: zero or one row.</summary>
    Optional,

    /// <summary><c>ValueTask&lt;T&gt;</c>: exactly one row.</summary>
    Single,

    /// <summary><c>ValueTask&lt;T&gt;</c> declared where nullable reference types are disabled: neither of the two above.</summary>
    Oblivious,

    /// <summary><c>ValueTask&lt;long&gt;</c>: the number of rows.</summary>
    Count,

    /// <summary><c>ValueTask&lt;bool&gt;</c>: whether a row exists.</summary>
    Exists,

    /// <summary><c>ValueTask</c>: no result; a statement that runs and discards its count.</summary>
    None,
}
