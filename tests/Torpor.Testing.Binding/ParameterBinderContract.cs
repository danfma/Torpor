using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sql.Binding;

namespace Torpor.Testing.Binding;

// The `notnull` constraint is a nullability warning, not a guarantee: a caller that ignores it, or
// a generic caller whose own T is unconstrained, still reaches the binder with a Nullable<X>.
#pragma warning disable CS8714

/// <summary>
/// The port contract of <see cref="IParameterBinder"/> that every adapter honours (ADR-0006,
/// Decision 4): its <c>T</c> is the provider type, never a <see cref="Nullable{T}"/>, so
/// <c>Add&lt;T&gt;</c> and <c>AddNull&lt;T&gt;</c> reject a <c>Nullable&lt;X&gt;</c> with
/// <see cref="ArgumentException"/> (not its <see cref="ArgumentNullException"/> subclass, even for
/// a null value) and bind nothing. An adapter's suite inherits it with <c>[InheritsTests]</c>.
/// </summary>
public abstract class ParameterBinderContract
{
    /// <summary>Gets the adapter's binder.</summary>
    protected abstract IParameterBinder Binder { get; }

    /// <summary>Creates an empty parameter collection of the adapter's driver.</summary>
    /// <returns>The collection.</returns>
    protected abstract DbParameterCollection NewParameters();

    [Test]
    public async Task AddBindsTheUnderlyingType()
    {
        var parameters = NewParameters();

        Binder.Add(parameters, 42);
        Binder.AddNull<int>(parameters);

        await Assert.That(parameters.Count).IsEqualTo(2);
    }

    [Test]
    public async Task AddRejectsANullableValue()
    {
        await AssertRejected(parameters => Binder.Add<int?>(parameters, 42));
        await AssertRejected(parameters => Binder.Add<Guid?>(parameters, Guid.Empty));
        await AssertRejected(parameters => Binder.Add<DateTime?>(parameters, DateTime.UnixEpoch));
        await AssertRejected(parameters => Binder.Add<decimal?>(parameters, 9.5m));
    }

    [Test]
    public async Task AddRejectsANullNullable()
    {
        await AssertRejected(parameters => Binder.Add<int?>(parameters, null));
        await AssertRejected(parameters => Binder.Add<Guid?>(parameters, null));
    }

    [Test]
    public async Task AddNullRejectsANullable()
    {
        await AssertRejected(parameters => Binder.AddNull<int?>(parameters));
        await AssertRejected(parameters => Binder.AddNull<Guid?>(parameters));
        await AssertRejected(parameters => Binder.AddNull<DateTime?>(parameters));
        await AssertRejected(parameters => Binder.AddNull<decimal?>(parameters));
    }

    [Test]
    public async Task AddArrayBindsOneParameterWhateverTheLength()
    {
        var parameters = NewParameters();

        Binder.AddArray(parameters, new[] { Guid.Empty, Guid.NewGuid(), Guid.NewGuid() });
        Binder.AddArray(parameters, Array.Empty<int>());

        await Assert.That(parameters.Count).IsEqualTo(2);
    }

    [Test]
    public async Task AddArrayRejectsANullArrayAndNullParameters()
    {
        await Assert
            .That(() => Binder.AddArray<int>(NewParameters(), null!))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Binder.AddArray(null!, Array.Empty<int>()))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AddWithDatabaseTypeBindsOneParameterWithAndWithoutAValue()
    {
        var parameters = NewParameters();

        Binder.AddWithDatabaseType(parameters, "Draft", "order_status");
        Binder.AddNullWithDatabaseType(parameters, "order_status");

        await Assert.That(parameters.Count).IsEqualTo(2);
    }

    [Test]
    public async Task AddArrayWithDatabaseTypeBindsOneParameterForTheWholeArray()
    {
        var parameters = NewParameters();

        Binder.AddArrayWithDatabaseType(parameters, ["Draft", null], "order_status");
        Binder.AddArrayWithDatabaseType(parameters, [], "order_status");
        Binder.AddNullWithDatabaseType(parameters, "order_status[]");

        await Assert.That(parameters.Count).IsEqualTo(3);
    }

    [Test]
    public async Task AddArrayWithDatabaseTypeRejectsANullArrayAnUnnamedTypeAndNullParameters()
    {
        await Assert
            .That(() => Binder.AddArrayWithDatabaseType(NewParameters(), null!, "order_status"))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => Binder.AddArrayWithDatabaseType(NewParameters(), [], " "))
            .Throws<ArgumentException>();

        await Assert
            .That(() => Binder.AddArrayWithDatabaseType(null!, [], "order_status"))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AddWithDatabaseTypeRejectsANullValueAnUnnamedTypeAndNullParameters()
    {
        await Assert
            .That(() => Binder.AddWithDatabaseType(NewParameters(), null!, "order_status"))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Binder.AddWithDatabaseType(NewParameters(), "Draft", " "))
            .Throws<ArgumentException>();
        await Assert
            .That(() => Binder.AddNullWithDatabaseType(NewParameters(), ""))
            .Throws<ArgumentException>();
        await Assert
            .That(() => Binder.AddWithDatabaseType(null!, "Draft", "order_status"))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Binder.AddNullWithDatabaseType(null!, "order_status"))
            .Throws<ArgumentNullException>();
    }

    private async Task AssertRejected(Action<DbParameterCollection> bind)
    {
        var parameters = NewParameters();

        await Assert.That(() => bind(parameters)).ThrowsExactly<ArgumentException>();
        await Assert.That(parameters.Count).IsEqualTo(0);
    }
}
