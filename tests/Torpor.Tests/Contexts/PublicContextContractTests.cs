using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Contexts;

/// <summary>
/// What a generated context derives from and what a user writes to declare one (ADR-0023,
/// Decisions 1 and 2). Generated code is compiled against these members, so the lists change only
/// with a break marked <c>!</c>.
/// </summary>
public sealed class PublicContextContractTests
{
    [Test]
    public async Task TheContextBaseForwardsOnlyTheUnitOfWork()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(SessionContext))))
            .IsEqualTo(
                "SessionContext.ISession Session { get; } | "
                    + "SessionContext.ISessionTransaction BeginTransaction() | "
                    + "SessionContext.ValueTask FlushAsync(CancellationToken) | "
                    + "SessionContext.ValueTask<ISessionTransaction> BeginTransactionAsync(CancellationToken) | "
                    + "SessionContext.Void Flush()"
            );
    }

    [Test]
    public async Task TheContextBaseIsAbstractAndBuiltOnlyByASubclass()
    {
        var constructors = typeof(SessionContext).GetConstructors(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        );

        await Assert.That(typeof(SessionContext).IsAbstract).IsTrue();

        await Assert
            .That(
                string.Join(
                    " | ",
                    constructors.Select(constructor =>
                        $"{(constructor.IsFamily ? "protected" : "other")}({string.Join(", ", constructor.GetParameters().Select(parameter => parameter.ParameterType.Name))})"
                    )
                )
            )
            .IsEqualTo("protected(ISession)");
    }

    [Test]
    public async Task TheAggregateAttributeNamesAnEntityAndItsTwoOverrides()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(AggregateAttribute))))
            .IsEqualTo(
                "AggregateAttribute..ctor(Type) | "
                    + "AggregateAttribute.String? Property { get; set; } | "
                    + "AggregateAttribute.String? Repository { get; set; } | "
                    + "AggregateAttribute.Type Entity { get; }"
            );
    }

    [Test]
    public async Task TheAggregateAttributeIsRepeatedOnAClassAndNotInherited()
    {
        var usage = typeof(AggregateAttribute).GetCustomAttribute<AttributeUsageAttribute>()!;

        await Assert.That(usage.ValidOn).IsEqualTo(AttributeTargets.Class);
        await Assert.That(usage.AllowMultiple).IsTrue();
        await Assert.That(usage.Inherited).IsFalse();
    }
}
