using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Conversion;

namespace Torpor.Tests.Conversion;

/// <summary>
/// The hand-written collection list of <see cref="ProviderTypes"/> (written out for Native AOT)
/// stays in step with the provider types: every provider type, and the nullable of every value
/// provider type, has an array and an <see cref="IEnumerable{T}"/> recognized as a collection of it.
/// </summary>
public sealed class ProviderTypesTests
{
    public static IEnumerable<Func<Type>> Elements() =>
        ProviderTypes
            .All.Concat(
                ProviderTypes
                    .All.Where(type => type.IsValueType)
                    .Select(type => typeof(Nullable<>).MakeGenericType(type))
            )
            .Select(type => (Func<Type>)(() => type));

    [Test]
    [MethodDataSource(nameof(Elements))]
    public async Task EveryProviderElementMakesACollectionOfAProviderType(Type element)
    {
        await Assert.That(ProviderTypes.ContainsElementsOf(element.MakeArrayType())).IsTrue();
        await Assert
            .That(ProviderTypes.ContainsElementsOf(typeof(List<>).MakeGenericType(element)))
            .IsTrue();
    }

    [Test]
    public async Task ACollectionOfAnythingElseIsNot()
    {
        await Assert.That(ProviderTypes.ContainsElementsOf(typeof(Uri[]))).IsFalse();
        await Assert.That(ProviderTypes.ContainsElementsOf(typeof(List<object>))).IsFalse();
        await Assert.That(ProviderTypes.ContainsElementsOf(typeof(int?[][]))).IsFalse();
        await Assert.That(ProviderTypes.ContainsElementsOf(typeof(List<ushort>))).IsFalse();
    }

    [Test]
    public async Task TheListHoldsTheNineteenTypesOfTheAdrs()
    {
        await Assert.That(ProviderTypes.All.Count).IsEqualTo(19);
        await Assert.That(ProviderTypes.Contains(typeof(uint))).IsTrue();
        await Assert.That(ProviderTypes.Contains(typeof(ushort))).IsFalse();
    }
}
