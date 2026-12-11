namespace Torpor.Mapping;

/// <summary>Fluent modifiers of a many-to-one reference (ADR-0008, Decision 1).</summary>
/// <typeparam name="TTarget">The target entity; annotate it <c>?</c> for a nullable reference.</typeparam>
/// <typeparam name="TId">The identifier type of the target.</typeparam>
public sealed class ReferenceMapping<TTarget, TId>
    where TTarget : class?
    where TId : notnull
{
    private ReferenceMapping() { }

    /// <summary>
    /// Sets the foreign key column; by default it is the member name in snake_case followed by
    /// <c>_id</c> (<c>_customer</c> gives <c>customer_id</c>).
    /// </summary>
    /// <param name="name">Column name, as a literal or constant.</param>
    /// <returns>The same reference, for further modifiers.</returns>
    public ReferenceMapping<TTarget, TId> Column(string name) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares that the member holds only the key (ADR-0022, Decision 3): a field of type
    /// <typeparamref name="TId"/> (<c>TId?</c> when the target is annotated <c>?</c>), the association's
    /// only member. Torpor still ranks the flush by the edge, names the criteria column and lets a
    /// collection's <c>Inverse</c> name the field; it can neither initialize nor fetch it, and no
    /// reference type is needed. Load the target with <c>GetAsync</c> and the key.
    /// </summary>
    /// <returns>The same reference, for further modifiers.</returns>
    public ReferenceMapping<TTarget, TId> KeyOnly() => throw MappingIsCompiled.Error();
}
