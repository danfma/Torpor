using System;
using System.Data.Common;
using Torpor.Sql.Binding;
using Torpor.Testing.Kernel;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>One column of a hand-written table: how it is read, bound and compared.</summary>
/// <param name="Name">The column name.</param>
/// <param name="Type">The provider type.</param>
/// <param name="DeclaredBy">The type whose instances have the column.</param>
/// <param name="Get">Reads the member, boxed: test code only.</param>
/// <param name="Load">Writes the member from a row.</param>
/// <param name="Bind">Binds the member as a parameter.</param>
internal sealed record TableColumn<TEntity>(
    string Name,
    Type Type,
    Type DeclaredBy,
    Func<TEntity, object?> Get,
    Action<TEntity, DbDataReader, int> Load,
    Action<TEntity, ParameterSink> Bind
)
    where TEntity : class;

/// <summary>The column factories of the test tables.</summary>
internal static class TableColumns
{
    public static TableColumn<TEntity> Value<TEntity, TOwner, TValue>(
        string name,
        Func<TOwner, TValue> get,
        Action<TOwner, TValue> set
    )
        where TEntity : class
        where TOwner : class, TEntity
        where TValue : notnull =>
        new(
            name,
            typeof(TValue),
            typeof(TOwner),
            entity => get((TOwner)entity),
            (entity, reader, ordinal) => set((TOwner)entity, reader.GetFieldValue<TValue>(ordinal)),
            (entity, sink) => sink.Add(get((TOwner)entity))
        );

    public static TableColumn<TEntity> OptionalKey<TEntity, TOwner>(
        string name,
        Func<TOwner, Guid?> get,
        Action<TOwner, Guid?> set
    )
        where TEntity : class
        where TOwner : class, TEntity =>
        new(
            name,
            typeof(Guid),
            typeof(TOwner),
            entity => get((TOwner)entity),
            (entity, reader, ordinal) =>
                set((TOwner)entity, reader.IsDBNull(ordinal) ? null : reader.GetGuid(ordinal)),
            (entity, sink) =>
            {
                if (get((TOwner)entity) is { } key)
                {
                    sink.Add(key);
                }
                else
                {
                    sink.AddNull<Guid>();
                }
            }
        );

    public static TableColumn<TEntity> Reference<TEntity, TOwner, TTarget>(
        string name,
        Func<TOwner, Reference<TTarget, Guid>> get,
        Action<TOwner, Reference<TTarget, Guid>> set
    )
        where TEntity : class
        where TOwner : class, TEntity
        where TTarget : class, IIdentified<Guid> =>
        OptionalKey<TEntity, TOwner>(
            name,
            entity => get(entity) is { HasValue: true } held ? held.Key : null,
            (entity, key) =>
                set(entity, key is { } present ? (Reference<TTarget, Guid>)present : default)
        );
}
