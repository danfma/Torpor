using System.Collections.Generic;
using Torpor.Samples.Tests.Contract;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// The parameters of a <see cref="FakeCommand"/> or a <see cref="FakeBatchCommand"/>, as
/// <see cref="FakeBinder"/> bound them.
/// </summary>
internal sealed class FakeParameters : InertParameters
{
    private readonly List<BoundParameter> _bound = [];

    public override int Count => _bound.Count;

    public IReadOnlyList<BoundParameter> Bound => _bound;

    public void Bind(BoundParameter parameter) => _bound.Add(parameter);
}
