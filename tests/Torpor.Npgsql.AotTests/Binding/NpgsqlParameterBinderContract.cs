using System.Data.Common;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Sql.Binding;
using Torpor.Testing.Binding;

namespace Torpor.Npgsql.AotTests.Binding;

/// <summary>The <see cref="IParameterBinder"/> port contract, applied to <see cref="NpgsqlParameterBinder"/> as Native AOT.</summary>
[InheritsTests]
public sealed class NpgsqlParameterBinderContract : ParameterBinderContract
{
    protected override IParameterBinder Binder => NpgsqlParameterBinder.Instance;

    protected override DbParameterCollection NewParameters() => new NpgsqlCommand().Parameters;
}
