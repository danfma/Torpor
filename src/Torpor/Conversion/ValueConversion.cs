using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// One entry of <see cref="ValueConversions"/>: what a session factory does with values of one
/// type in a parameter or a single column. The untyped part lets the builder handle entries of any
/// type in one array.
/// </summary>
internal abstract class ValueConversion
{
    /// <summary>Gets the type this entry converts, whose slot it occupies.</summary>
    public abstract Type Type { get; }

    /// <summary>Gets the slot of <see cref="Type"/>.</summary>
    public abstract int Slot { get; }

    /// <summary>Gets what registered this entry, for messages.</summary>
    public abstract string Registration { get; }

    /// <summary>
    /// Whether <paramref name="other"/> is the same registration: same entry kind and same type
    /// arguments, so the same (type, provider, converter), or the same component. An entry that
    /// holds an instance (JSON metadata, ADR-0027) also compares the instance.
    /// </summary>
    public virtual bool IsSameRegistrationAs(ValueConversion other) => GetType() == other.GetType();

    /// <summary>Creates the entry of this entry's type that rejects every use, naming every registration.</summary>
    /// <param name="registrations">The distinct registrations of this type; at least two.</param>
    /// <returns>The ambiguous entry.</returns>
    public abstract ValueConversion AmbiguousWith(IReadOnlyList<ValueConversion> registrations);
}

/// <summary>The typed part of an entry: read a column, bind a value or a NULL.</summary>
/// <typeparam name="T">The type the entry converts.</typeparam>
internal abstract class ValueConversion<T> : ValueConversion
{
    public sealed override Type Type => typeof(T);

    public sealed override int Slot => ValueSlot<T>.Index;

    /// <summary>Reads one column. A nullable struct asks for NULL first.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <param name="ordinal">The column.</param>
    /// <returns>The value.</returns>
    public abstract T Read(DbDataReader reader, int ordinal);

    /// <summary>Binds <paramref name="value"/>, or its typed NULL when it is null.</summary>
    /// <param name="sink">The parameters receiving it.</param>
    /// <param name="value">The value.</param>
    public abstract void Bind(ParameterSink sink, T value);

    /// <summary>Binds the NULL of <typeparamref name="T"/>, typed with its provider type.</summary>
    /// <param name="sink">The parameters receiving it.</param>
    public abstract void BindNull(ParameterSink sink);

    /// <summary>Throws when <typeparamref name="T"/> cannot be used at all; by default it can.</summary>
    /// <param name="memberName">The projection member that reads it, or null for a scalar.</param>
    public virtual void EnsureUsable(string? memberName) { }

    public sealed override ValueConversion AmbiguousWith(
        IReadOnlyList<ValueConversion> registrations
    ) => new AmbiguousConversion<T>(registrations);
}
