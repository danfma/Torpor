using System;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// An entry for a type that cannot be a parameter, a scalar or a projection member: every use
/// throws <see cref="InvalidOperationException"/>, before any I/O where the caller checks with
/// <see cref="ValueConversion{T}.EnsureUsable"/> first. The mappings that registered it stay valid.
/// </summary>
internal abstract class RejectedConversion<T> : ValueConversion<T>
{
    /// <summary>Gets why <typeparamref name="T"/> cannot be used.</summary>
    protected abstract string Reason { get; }

    public sealed override T Read(DbDataReader reader, int ordinal) => throw Rejection(null);

    public sealed override void Bind(ParameterSink sink, T value) => throw Rejection(null);

    public sealed override void BindNull(ParameterSink sink) => throw Rejection(null);

    public sealed override void EnsureUsable(string? memberName) => throw Rejection(memberName);

    private InvalidOperationException Rejection(string? memberName) =>
        new(memberName is null ? Reason : $"Member '{memberName}': {Reason}");
}
