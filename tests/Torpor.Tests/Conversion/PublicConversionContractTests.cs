using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Conversion;

/// <summary>
/// <see cref="ValueConversions"/> is a binary contract with generated projection code (ADR-0006,
/// Decision 7): this list changes only with a break marked <c>!</c>.
/// </summary>
public sealed class PublicConversionContractTests
{
    [Test]
    public async Task TheNamespaceExportsOnlyTheConverterTheRegistryJsonbDocumentsAndJsonbSnapshot()
    {
        var exported = typeof(ValueConversions)
            .Assembly.GetExportedTypes()
            .Where(type => type.Namespace == "Torpor.Conversion")
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal);

        await Assert
            .That(string.Join(",", exported))
            .IsEqualTo("IValueConverter`2,JsonbDocuments,JsonbSnapshot,ValueConversions");

        var browsable = typeof(JsonbSnapshot).GetCustomAttribute<EditorBrowsableAttribute>();

        await Assert.That(browsable).IsNotNull();
        await Assert.That(browsable!.State).IsEqualTo(EditorBrowsableState.Never);
    }

    [Test]
    public async Task ValueConversionsExposesOnlyTheCallsOfGeneratedCode()
    {
        // NullabilityInfoContext reports the unconstrained T that Read returns as nullable.
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(ValueConversions))))
            .IsEqualTo(
                "ValueConversions.T? Read(DbDataReader, Int32) | "
                    + "ValueConversions.Void EnsureReadable(String)"
            );
    }

    [Test]
    public async Task ValueConversionsKeepsTheArityAndConstraintsGeneratedCodeCompiledAgainst()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.GenericSignaturesOf(typeof(ValueConversions))))
            .IsEqualTo(
                "ValueConversions.EnsureReadable<T>(String) | "
                    + "ValueConversions.Read<T>(DbDataReader, Int32)"
            );
    }

    [Test]
    public async Task OnlyTorporCreatesTheRegistry()
    {
        await Assert.That(typeof(ValueConversions).GetConstructors()).IsEmpty();
        await Assert.That(typeof(ValueConversions).IsSealed).IsTrue();
    }
}
