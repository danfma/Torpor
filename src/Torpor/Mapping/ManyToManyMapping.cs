namespace Torpor.Mapping;

/// <summary>Fluent modifiers of a many-to-many collection backed by a join table (ADR-0035, Decision 1).</summary>
/// <typeparam name="TTarget">The target entity.</typeparam>
public sealed class ManyToManyMapping<TTarget>
    where TTarget : class
{
    private ManyToManyMapping() { }

    /// <summary>
    /// Sets an optional database schema for the join table. Without it, the join table is
    /// unqualified and resolved through the connection's search path. Forbidden on
    /// <see cref="Inverse"/>.
    /// </summary>
    /// <param name="name">The schema name, as a non-empty compile-time constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> Schema(string name) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Names the join table that stores links between the owner and target entities. Required on the
    /// owning side; forbidden on <see cref="Inverse"/>, which derives it from the owning field.
    /// </summary>
    /// <param name="name">The join table name, as a single unquoted compile-time constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> Table(string name) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Names the join table column(s) that hold the owner's key, in the owner's key-leaf order
    /// (ADR-0026). Required on the owning side; forbidden on <see cref="Inverse"/>.
    /// </summary>
    /// <param name="columns">The owner foreign-key column names, as compile-time constants.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> Key(params string[] columns) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Names the join table column(s) that hold the target's key, in the target's key-leaf order
    /// (ADR-0026), matching NHibernate's <c>ManyToMany</c> relation mapper. Required on the owning
    /// side; forbidden on <see cref="Inverse"/>.
    /// </summary>
    /// <param name="columns">The target foreign-key column names, as compile-time constants.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> ManyToMany(params string[] columns) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Names an explicit tenant discriminator column on the join table for
    /// <c>TenantIsolation.Column</c> (ADR-0035, Decision 4). Defaults to the owner's mapped tenant
    /// column when the owner is tenant-scoped. Cannot share a composite foreign-key leaf of a
    /// <c>TenantId</c>-mapped entity (ADR-0026), and is forbidden when both endpoints are global.
    /// </summary>
    /// <param name="column">The tenant column name, as a non-empty compile-time constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> TenantColumn(string column) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares the non-owning side of a bidirectional many-to-many association, naming the owning
    /// <c>ManyToMany</c> field on <typeparamref name="TTarget"/>. The generator derives the join
    /// table, schema, tenant column, and swapped key columns from that owning field and emits no
    /// join-table writes for this side.
    /// </summary>
    /// <param name="targetField">The target's owning <c>ManyToMany</c> field name, as a constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> Inverse(string targetField) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Loads the lazy collections of up to <paramref name="size"/> tracked owners in one joined
    /// statement when one of them is read (ADR-0017, ADR-0035). Defaults to 1 (no batching).
    /// </summary>
    /// <param name="size">The batch size, a compile-time constant of at least 1.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> BatchSize(int size) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Says whether a change to this owning collection's membership increments and checks the
    /// owner's version in a leading guard phase (ADR-0024, ADR-0035). Defaults to
    /// <see langword="true"/> on the owning side; forbidden on <see cref="Inverse"/>.
    /// </summary>
    /// <param name="enabled">Whether a membership change writes the owner's version; a compile-time constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> OptimisticLock(bool enabled) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Sets what the collection cascades at flush; defaults to <see cref="Cascade.None"/>.
    /// <see cref="Cascade.Persist"/> is allowed on the owning side only;
    /// <see cref="Cascade.Remove"/>, <see cref="Cascade.All"/>,
    /// <see cref="Cascade.DeleteOrphans"/>, and inverse <see cref="Cascade.Persist"/> are refused
    /// at compile time.
    /// </summary>
    /// <param name="styles">The cascade styles, as a compile-time constant.</param>
    /// <returns>The same collection, for further modifiers.</returns>
    public ManyToManyMapping<TTarget> Cascade(Cascade styles) => throw MappingIsCompiled.Error();
}
