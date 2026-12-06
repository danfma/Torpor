using System.Data.Common;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Sql.Binding;
using Torpor.Testing.Binding;

namespace Torpor.Npgsql.IntegrationTests.Binding;

/// <summary>The <see cref="IParameterBinder"/> port contract, applied to <see cref="NpgsqlParameterBinder"/> under JIT.</summary>
[InheritsTests]
public sealed class NpgsqlParameterBinderContract : ParameterBinderContract
{
    protected override IParameterBinder Binder => NpgsqlParameterBinder.Instance;

    protected override DbParameterCollection NewParameters() => new NpgsqlCommand().Parameters;
}
