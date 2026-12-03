using System.Data.Common;

namespace Torpor.Sql.Binding;

/// <summary>
/// Adds typed values to a command as driver parameters. Implementations are generic all the way
/// down so a value never boxes before the driver; a driver without generic parameters boxes inside
/// its own binder and documents it there.
/// </summary>
public interface IParameterBinder
{
    /// <summary>Gets the placeholder style the driver understands.</summary>
    PlaceholderStyle Placeholders { get; }

    /// <summary>Appends a parameter holding <paramref name="value"/>.</summary>
    /// <typeparam name="T">The provider type of the value; never nullable.</typeparam>
    /// <param name="command">The command receiving the parameter, in placeholder order.</param>
    /// <param name="value">The value.</param>
    void Add<T>(DbCommand command, T value)
        where T : notnull;

    /// <summary>Appends a NULL parameter for a column of provider type <typeparamref name="T"/>.</summary>
    /// <remarks>
    /// The NULL is typed when the driver can type it from <typeparamref name="T"/>; otherwise it may
    /// stay untyped, and the dialect guarantees a column context (see <see cref="Dialects.ISqlDialect"/>)
    /// from which the database infers the type. Each binder documents its strategy.
    /// </remarks>
    /// <typeparam name="T">The provider type of the column the NULL is written to; never nullable.</typeparam>
    /// <param name="command">The command receiving the parameter, in placeholder order.</param>
    void AddNull<T>(DbCommand command)
        where T : notnull;
}
