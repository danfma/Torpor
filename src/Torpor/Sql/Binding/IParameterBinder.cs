using System.Data.Common;

namespace Torpor.Sql.Binding;

/// <summary>
/// Adds typed values to the parameter collection of a command, or of one command of a batch, as
/// driver parameters. Implementations are generic all the way down so a value never boxes before
/// the driver; a driver without generic parameters boxes inside its own binder and documents it
/// there.
/// </summary>
/// <remarks>
/// It binds into a <see cref="DbParameterCollection"/> rather than a <see cref="DbCommand"/>, so
/// one path serves both a <see cref="DbCommand"/> and a <see cref="DbBatchCommand"/>, whose
/// collections share that type. Placeholders number the parameters of one collection only.
/// </remarks>
public interface IParameterBinder
{
    /// <summary>Gets the placeholder style the driver understands.</summary>
    PlaceholderStyle Placeholders { get; }

    /// <summary>Appends a parameter holding <paramref name="value"/>.</summary>
    /// <typeparam name="T">The provider type of the value; never nullable.</typeparam>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    /// <param name="value">The value.</param>
    void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull;

    /// <summary>Appends a NULL parameter for a column of provider type <typeparamref name="T"/>.</summary>
    /// <remarks>
    /// The NULL is typed when the driver can type it from <typeparamref name="T"/>; otherwise it may
    /// stay untyped: every placeholder of the entity statements is assigned to or compared with a
    /// column, a context from which the database infers the type. Each binder documents its strategy.
    /// </remarks>
    /// <typeparam name="T">The provider type of the column the NULL is written to; never nullable.</typeparam>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    void AddNull<T>(DbParameterCollection parameters)
        where T : notnull;

    /// <summary>Appends one parameter holding an array of provider values.</summary>
    /// <remarks>
    /// The statement compares a column with the array (<see cref="Syntax.InArrayPredicate"/>). The
    /// binder owns <paramref name="values"/> afterwards: the caller does not change it.
    /// </remarks>
    /// <typeparam name="T">The provider type of an element; never nullable.</typeparam>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    /// <param name="values">The elements; an empty array matches nothing.</param>
    void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull;
}
