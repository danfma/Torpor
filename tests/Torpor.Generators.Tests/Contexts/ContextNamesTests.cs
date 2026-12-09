using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Generators.Contexts;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The names the generator keeps of the runtime's context API, held against the runtime itself:
/// the generator cannot reference it, so it keeps a copy.
/// </summary>
public sealed class ContextNamesTests
{
    private const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    [Test]
    public async Task TheMembersOfEveryContextAreThoseOfSessionContextAndOfObject()
    {
        var expected = MembersOf(typeof(SessionContext))
            .Concat(MembersOf(typeof(object)))
            .Distinct()
            .Order(StringComparer.Ordinal);

        await Assert
            .That(string.Join(", ", ContextNames.ContextMembers.Order(StringComparer.Ordinal)))
            .IsEqualTo(string.Join(", ", expected));
    }

    [Test]
    public async Task TheRuntimeTypesAreNamedAsTheyAreDeclared()
    {
        await Assert
            .That(ContextNames.AggregateAttribute)
            .IsEqualTo(typeof(AggregateAttribute).FullName);

        await Assert
            .That(ContextNames.SessionContext)
            .IsEqualTo("global::" + typeof(SessionContext).FullName);

        await Assert.That(ContextNames.Session).IsEqualTo("global::" + typeof(ISession).FullName);

        await Assert.That(ContextNames.SessionIdentity).IsEqualTo(typeof(ISession).FullName);

        await Assert
            .That(ContextNames.Association + "`1")
            .IsEqualTo("global::" + typeof(Association<>).FullName);

        await Assert
            .That(ContextNames.AssociationIdentity)
            .IsEqualTo(typeof(Association<>).FullName);

        await Assert
            .That(ContextNames.Criteria + "`1")
            .IsEqualTo("global::" + typeof(ICriteria<>).FullName);

        await Assert.That(ContextNames.SessionProperty).IsEqualTo(nameof(SessionContext.Session));

        await Assert
            .That(ContextNames.PropertyArgument)
            .IsEqualTo(nameof(AggregateAttribute.Property));

        await Assert
            .That(ContextNames.RepositoryArgument)
            .IsEqualTo(nameof(AggregateAttribute.Repository));
    }

    /// <summary>
    /// The names a derived class sees among the members a type declares: public and protected
    /// ones, constructors and property accessors left out.
    /// </summary>
    private static string[] MembersOf(Type type) =>
        [
            .. type.GetMembers(Declared)
                .Where(member => member is not ConstructorInfo)
                .Where(member => member is not MethodBase { IsSpecialName: true })
                .Where(IsVisibleToADerivedClass)
                .Select(member => member.Name),
        ];

    private static bool IsVisibleToADerivedClass(MemberInfo member) =>
        member switch
        {
            MethodBase method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly,
            PropertyInfo property => property.GetMethod is { } getter
                && (getter.IsPublic || getter.IsFamily || getter.IsFamilyOrAssembly),
            FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
            _ => false,
        };
}
