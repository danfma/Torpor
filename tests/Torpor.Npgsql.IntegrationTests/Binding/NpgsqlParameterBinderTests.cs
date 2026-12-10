using System;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Torpor.Npgsql.Binding;

namespace Torpor.Npgsql.IntegrationTests.Binding;

// The `notnull` constraint is a nullability warning, not a guarantee: a caller that ignores it, or
// a generic caller whose own T is unconstrained, still reaches the binder with a Nullable<X>.
#pragma warning disable CS8714

/// <summary>
/// The parameter each path of <see cref="NpgsqlParameterBinder"/> builds, without a database. What
/// PostgreSQL makes of those parameters is asserted by the scenarios.
/// </summary>
public sealed class NpgsqlParameterBinderTests
{
    [Test]
    public async Task AValueBindsAGenericParameterHoldingIt()
    {
        var parameters = new NpgsqlCommand().Parameters;

        NpgsqlParameterBinder.Instance.Add(parameters, 42);

        await Assert.That(parameters[0]).IsTypeOf<NpgsqlParameter<int>>();
        await Assert.That(((NpgsqlParameter<int>)parameters[0]).TypedValue).IsEqualTo(42);
    }

    [Test]
    public async Task ANullOfAReferenceTypeBindsAGenericParameterWithoutAValue()
    {
        var parameters = new NpgsqlCommand().Parameters;

        NpgsqlParameterBinder.Instance.AddNull<string>(parameters);

        await Assert.That(parameters[0]).IsTypeOf<NpgsqlParameter<string>>();
        await Assert.That(((NpgsqlParameter<string>)parameters[0]).TypedValue).IsNull();
    }

    [Test]
    public async Task ANullOfAValueTypeInTheTableBindsItsNpgsqlDbType()
    {
        var parameters = new NpgsqlCommand().Parameters;

        NpgsqlParameterBinder.Instance.AddNull<int>(parameters);

        await Assert.That(parameters[0]).IsTypeOf<NpgsqlParameter>();
        await Assert.That(parameters[0].Value).IsEqualTo(DBNull.Value);
        await Assert.That(parameters[0].NpgsqlDbType).IsEqualTo(NpgsqlDbType.Integer);
    }

    [Test]
    public async Task ANullOfAValueTypeOutsideTheTableStaysUntyped()
    {
        var parameters = new NpgsqlCommand().Parameters;

        NpgsqlParameterBinder.Instance.AddNull<DateTime>(parameters);

        await Assert.That(parameters[0]).IsTypeOf<NpgsqlParameter>();
        await Assert.That(parameters[0].Value).IsEqualTo(DBNull.Value);
        await Assert.That(parameters[0].NpgsqlDbType).IsEqualTo(NpgsqlDbType.Unknown);
    }

    [Test]
    public async Task ADatabaseTypedValueBindsAStringParameterNamingItsType()
    {
        var parameters = new NpgsqlCommand().Parameters;

        NpgsqlParameterBinder.Instance.AddWithDatabaseType(
            parameters,
            "Draft",
            "billing.order_status"
        );

        var parameter = await Assert.That(parameters[0]).IsTypeOf<NpgsqlParameter<string>>();

        await Assert.That(((NpgsqlParameter<string>)parameters[0]).TypedValue).IsEqualTo("Draft");
        await Assert.That(parameters[0].DataTypeName).IsEqualTo("billing.order_status");
    }

    [Test]
    public async Task ADatabaseTypedNullBindsAStringParameterNamingItsTypeWithoutAValue()
    {
        var parameters = new NpgsqlCommand().Parameters;

        NpgsqlParameterBinder.Instance.AddNullWithDatabaseType(parameters, "order_status");

        await Assert.That(parameters[0]).IsTypeOf<NpgsqlParameter<string>>();
        await Assert.That(((NpgsqlParameter<string>)parameters[0]).TypedValue).IsNull();
        await Assert.That(parameters[0].DataTypeName).IsEqualTo("order_status");
    }

    [Test]
    public async Task AddRejectsANullableValueType()
    {
        var parameters = new NpgsqlCommand().Parameters;

        await Assert
            .That(() => NpgsqlParameterBinder.Instance.Add<int?>(parameters, 42))
            .Throws<ArgumentException>()
            .WithMessageContaining("Add<Int32>");

        await Assert.That(parameters.Count).IsEqualTo(0);
    }

    [Test]
    public async Task AddRejectsANullNullableBeforeItsNullCheck()
    {
        var parameters = new NpgsqlCommand().Parameters;

        // Not ArgumentNullException ("bind a NULL with AddNull<T>"), which would send the caller to
        // AddNull<int?>: the Nullable<X> check runs first and names AddNull<Int32>.
        await Assert
            .That(() => NpgsqlParameterBinder.Instance.Add<int?>(parameters, null))
            .ThrowsExactly<ArgumentException>()
            .WithMessageContaining("AddNull<Int32>");
    }

    [Test]
    public async Task AddNullRejectsANullableValueType()
    {
        var parameters = new NpgsqlCommand().Parameters;

        await Assert
            .That(() => NpgsqlParameterBinder.Instance.AddNull<int?>(parameters))
            .Throws<ArgumentException>()
            .WithMessageContaining("AddNull<Int32>");

        await Assert.That(parameters.Count).IsEqualTo(0);
    }
}
