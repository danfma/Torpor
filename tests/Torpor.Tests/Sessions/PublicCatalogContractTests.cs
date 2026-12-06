using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The generated <c>TorporMappings.AddTo</c> calls <see cref="MappingCatalog"/>, so its public
/// members are a binary contract with generated code (ADR-0006, Decision 7): this list changes only
/// with a break marked <c>!</c>.
/// </summary>
public sealed class PublicCatalogContractTests
{
    [Test]
    public async Task MappingCatalogExposesOnlyWhatGeneratedCodeCalls()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(MappingCatalog))))
            .IsEqualTo(
                "MappingCatalog..ctor() | "
                    + "MappingCatalog.Void Add() | "
                    + "MappingCatalog.Void AddClassConversion() | "
                    + "MappingCatalog.Void AddComponent() | "
                    + "MappingCatalog.Void AddStructConversion()"
            );
    }

    [Test]
    public async Task EachRegistrationKeepsItsTypeParameters()
    {
        var methods = typeof(MappingCatalog)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(method =>
                $"{method.Name}<{string.Join(", ", method.GetGenericArguments().Select(type => type.Name))}>"
            )
            .Order(StringComparer.Ordinal);

        await Assert
            .That(string.Join(" | ", methods))
            .IsEqualTo(
                "Add<TPersistence, TEntity, TId, TSnapshot> | "
                    + "AddClassConversion<TDomain, TProvider, TConverter> | "
                    + "AddComponent<TComponent> | "
                    + "AddStructConversion<TDomain, TProvider, TConverter>"
            );
    }
}
