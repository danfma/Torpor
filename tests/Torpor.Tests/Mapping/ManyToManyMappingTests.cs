using System;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Mapping;

namespace Torpor.Tests.Mapping;

/// <summary>Verifies the compiled-only DSL surface of <see cref="ManyToManyMapping{TTarget}"/> (ADR-0035).</summary>
public sealed class ManyToManyMappingTests
{
    private sealed class Tag;

    [Test]
    public async Task IsSealedWithPrivateConstructorOnly()
    {
        var type = typeof(ManyToManyMapping<Tag>);
        var constructors = type.GetConstructors(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        );

        await Assert.That(type.IsSealed).IsTrue();
        await Assert.That(constructors).Count().IsEqualTo(1);
        await Assert.That(constructors[0].IsPrivate).IsTrue();
    }

    [Test]
    public async Task AllFluentMethodsThrowMappingIsCompiledError()
    {
        var type = typeof(ManyToManyMapping<Tag>);
        var instance = Activator.CreateInstance(type, nonPublic: true)!;

        (string Name, object?[] Arguments)[] calls =
        [
            ("Schema", ["catalog"]),
            ("Table", ["course_tags"]),
            ("Key", [new[] { "course_id" }]),
            ("ManyToMany", [new[] { "tag_id" }]),
            ("TenantColumn", ["tenant_id"]),
            ("Inverse", ["_courses"]),
            ("BatchSize", [16]),
            ("OptimisticLock", [true]),
            ("Cascade", [Cascade.Persist]),
        ];

        foreach (var (name, arguments) in calls)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public);

            await Assert.That(method).IsNotNull();
            await Assert.That(method!.ReturnType).IsEqualTo(type);

            var exception = await Assert
                .That(() => method.Invoke(instance, arguments))
                .Throws<TargetInvocationException>();

            await Assert.That(exception!.InnerException).IsTypeOf<NotSupportedException>();
        }
    }
}
