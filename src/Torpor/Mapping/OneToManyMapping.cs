namespace Torpor.Mapping;

/// <summary>Fluent modifiers of a one-to-many collection (ADR-0009, Decision 1).</summary>
/// <typeparam name="TChild">The member entity.</typeparam>
public sealed class OneToManyMapping<TChild>
    where TChild : class
{
    private OneToManyMapping() { }

    /// <summary>
    /// Names the column of the child's table that holds this entity's key, and makes the collection
    /// own it (ADR-0019; NHibernate's <c>key column</c> of a unidirectional one-to-many, always
    /// <c>not-null</c> and <c>update="false"</c>). The column is not a member of the child: the child's
    /// mapping does not mention it and the child needs no reference to this entity. The child's
    /// <c>INSERT</c> carries the key, it is never updated, and removing a child from the collection
    /// deletes it, so the collection requires <c>Cascade(Cascade.All | Cascade.DeleteOrphans)</c>.
    /// Exclusive with <see cref="Inverse"/>; one of the two is required.
    /// </summary>
    /// <param name="columns">
    /// The column names, as literals or constants; no column of the child may have one. An owner with a
    /// composite key (ADR-0026) names one column per leaf of its key, in key order; a column the child
    /// maps itself (its own <c>tenant_id</c> key leaf) is shared: the child writes it, and the
    /// collection only loads by it. At least one column must be the collection's own.
    /// </param>
    /// <returns>The same collection, for further modifiers.</returns>
    public OneToManyMapping<TChild> Key(params string[] columns) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Names the field of the child that holds the key: the child's own <c>ManyToOne</c> back to this
    /// entity (the bidirectional option). The key column comes from that mapping, so the two cannot
    /// disagree. Exclusive with <see cref="Key"/>; one of the two is required.
    /// </summary>
    /// <param name="childField">The child's <c>ManyToOne</c> field name, as a literal or constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public OneToManyMapping<TChild> Inverse(string childField) => throw MappingIsCompiled.Error();

    /// <summary>Sets what the collection cascades at the flush; by default <see cref="Cascade.None"/>.</summary>
    /// <param name="styles">The styles, as a compile-time constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public OneToManyMapping<TChild> Cascade(Cascade styles) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Loads the lazy collections of up to <paramref name="size"/> owners the session tracks in one
    /// statement when one of them is read (NHibernate's <c>BatchSize</c>; ADR-0017). By default 1: no
    /// batching. A data source that binds arrays is required once a batch holds more than one owner.
    /// </summary>
    /// <param name="size">The batch size, a compile-time constant of at least 1.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public OneToManyMapping<TChild> BatchSize(int size) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Says whether a change of this collection's membership increments and checks the version of the
    /// entity that owns it (NHibernate's <c>optimistic-lock</c> of a collection; ADR-0024). By default
    /// <see langword="true"/>: adding, removing or clearing members of a loaded, versioned owner
    /// writes the owner's version, in a guard sent before the rest of the flush, so two transactions
    /// that change the same aggregate conflict (<see cref="Torpor.Sessions.StaleObjectStateException"/>)
    /// instead of deadlocking on its children. <see langword="false"/> restores the behaviour of
    /// not touching the owner for this collection; the owner's own changes still increment its
    /// version. On an unversioned owner the setting has no effect.
    /// </summary>
    /// <remarks>
    /// For an owner versioned by PostgreSQL's <c>xmin</c>, which cannot be assigned, the guard writes
    /// the first key column to itself (<c>SET "id" = "id"</c>), which makes the database write a new
    /// row version. PostgreSQL sees the key unchanged, so the guard takes the no-key row lock (other
    /// transactions still insert rows that reference the owner) and fires no foreign-key cascade. It
    /// is a real <c>UPDATE</c>: row-level <c>UPDATE</c> triggers fire for it, an <c>UPDATE OF</c> the
    /// key trigger fires, and a role whose column-level <c>UPDATE</c> privilege excludes the key cannot
    /// send it.
    /// </remarks>
    /// <param name="enabled">Whether a membership change writes the owner's version; a compile-time constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public OneToManyMapping<TChild> OptimisticLock(bool enabled) => throw MappingIsCompiled.Error();
}
