namespace Torpor.Layout;

/// <summary>
/// The layout contract of the generated <c>LazyRef&lt;T, TId&gt;</c> (ADR-0008, Decision 2): what
/// <c>Torpor.Domain</c> writes into the domain assembly and what <c>Torpor.Generators</c> looks for,
/// reads and writes through <c>[UnsafeAccessor]</c>. One source, linked into both projects as a file
/// (never referenced across them: each ships as its own analyzer), so the two sides cannot drift.
/// </summary>
internal static class LazyRefLayout
{
    /// <summary>The simple name of the struct.</summary>
    public const string TypeName = "LazyRef";

    /// <summary>The number of type parameters of the struct: the target and its identifier.</summary>
    public const int Arity = 2;

    /// <summary>The CLR metadata name of the struct: its name and its arity (<see cref="Arity"/>, as a literal: an int cannot join a constant string).</summary>
    public const string MetadataName = TypeName + "`2";

    /// <summary>The namespace the struct is generated into, beside the root namespace of the domain.</summary>
    public const string NamespaceName = "LazyLoading";

    /// <summary>The private field that holds the loaded target.</summary>
    public const string ValueField = "_value";

    /// <summary>The private field that holds the foreign key.</summary>
    public const string IdField = "_id";

    /// <summary>The private field that tells whether the foreign key is set.</summary>
    public const string HasIdField = "_hasId";

    /// <summary>The private field that holds the session's loader.</summary>
    public const string LoaderField = "_loader";

    /// <summary>The public property that tells whether the reference is set.</summary>
    public const string HasValueProperty = "HasValue";

    /// <summary>The public property that tells whether the target instance is held.</summary>
    public const string IsLoadedProperty = "IsLoaded";

    /// <summary>The public property that gets the target, loading it on first access.</summary>
    public const string ValueProperty = "Value";

    /// <summary>The public property that reads the foreign key without loading.</summary>
    public const string IdProperty = "Id";
}
