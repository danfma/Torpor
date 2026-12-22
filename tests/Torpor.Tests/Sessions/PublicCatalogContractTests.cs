using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The generated <c>TorporMappings.AddTo</c> calls <see cref="MappingCatalog"/>, so its public
/// members are a binary contract with generated code (ADR-0006, Decision 7): this list changes only
/// with a break marked <c>!</c>. <c>EnumColumns</c> is the one member an application's migrations read
/// (ADR-0021, Decision 9).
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
                    + "MappingCatalog.IReadOnlyList<EnumColumnDefinition> EnumColumns { get; } | "
                    + "MappingCatalog.Void Add() | "
                    + "MappingCatalog.Void AddClassConversion() | "
                    + "MappingCatalog.Void AddComponent() | "
                    + "MappingCatalog.Void AddEnumColumn(EnumColumnDefinition) | "
                    + "MappingCatalog.Void AddEnumConversion(String) | "
                    + "MappingCatalog.Void AddJsonbClassConversion(JsonTypeInfo<TDocument>) | "
                    + "MappingCatalog.Void AddJsonbStructConversion(JsonTypeInfo<TDocument>) | "
                    + "MappingCatalog.Void AddNativeEnumConversion(String, String) | "
                    + "MappingCatalog.Void AddStructConversion() | "
                    + "MappingCatalog.Void AddSubclass() | "
                    + "MappingCatalog.Void AddSubclass(DiscriminatorFilter)"
            );
    }

    [Test]
    public async Task EachRegistrationKeepsItsArityAndConstraints()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.GenericSignaturesOf(typeof(MappingCatalog))))
            .IsEqualTo(
                "MappingCatalog.Add<TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>, "
                    + "TEntity : class, TId : IEquatable<TId>, TSnapshot : struct>() | "
                    + "MappingCatalog.AddClassConversion<TDomain : class, TProvider, "
                    + "TConverter : IValueConverter<TDomain, TProvider>>() | "
                    + "MappingCatalog.AddComponent<TComponent : struct>() | "
                    + "MappingCatalog.AddEnumConversion<TEnum : struct, Enum, TProvider, "
                    + "TConverter : IValueConverter<TEnum, TProvider>>(String) | "
                    + "MappingCatalog.AddJsonbClassConversion<TDocument : class>(JsonTypeInfo<TDocument>) | "
                    + "MappingCatalog.AddJsonbStructConversion<TDocument : struct>(JsonTypeInfo<TDocument>) | "
                    + "MappingCatalog.AddNativeEnumConversion<TEnum : struct, Enum, "
                    + "TConverter : IValueConverter<TEnum, String>>(String, String) | "
                    + "MappingCatalog.AddStructConversion<TDomain : struct, TProvider, "
                    + "TConverter : IValueConverter<TDomain, TProvider>>() | "
                    + "MappingCatalog.AddSubclass<TRoot : class, TSub : class, TRoot>() | "
                    + "MappingCatalog.AddSubclass<TRoot : class, TSub : class, TRoot>(DiscriminatorFilter)"
            );
    }
}
