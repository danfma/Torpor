using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Stateless;
using Torpor.Sessions.Tracking;

namespace Torpor.Tests.Sessions;

/// <summary>
/// Guards a Native AOT crash the JIT cannot show: a generic method of the tracker or of the
/// stateless reader that is reached through a generic virtual call gets its dictionary at run time,
/// where a generic static member of the persistence may resolve to a null code pointer.
/// </summary>
public class TrackerRowDispatchTests
{
    private const byte Call = 0x28;
    private const byte CallVirtual = 0x6F;
    private const byte Prefix = 0xFE;
    private const byte LoadFunction = 0x06;
    private const int TokenSize = 4;

    // The table of a generic method instantiation, in the high byte of its token (ECMA-335, II.22.29).
    private const int MethodSpecTable = 0x2B;

    private static readonly Type Tracker = typeof(EntityTracker<,,,,>);

    private static readonly Type StatelessReader = typeof(UntrackedEntities<,,,,>);

    [Test]
    public async Task GenericRowReadsAreCalledFromNonGenericTrackerMethodsOnly()
    {
        var callers = RowCallersOf(Tracker);

        await Assert
            .That(
                callers
                    .Where(call => IsGeneric(Tracker, call.method))
                    .Select(call => $"{call.method.Name} calls {call.called.Name}")
            )
            .IsEmpty();

        // Without a match in the non-generic methods, the scan itself would be broken.
        await Assert.That(callers.Any(call => !IsGeneric(Tracker, call.method))).IsTrue();
    }

    [Test]
    public async Task GenericRowHelpersOfTheStatelessReaderAreCalledFromNonGenericMethodsOnly()
    {
        var helpers = RowCallersOf(StatelessReader)
            .Where(call => IsGeneric(StatelessReader, call.method))
            .Select(call => call.method)
            .Distinct()
            .ToArray();

        var callers = MethodsOf(StatelessReader)
            .SelectMany(method => MethodsUsedBy(method).Select(used => (method, used)))
            .Where(use => helpers.Any(helper => IsSameMethod(helper, use.used)))
            .ToArray();

        await Assert
            .That(
                callers
                    .Where(call => IsGeneric(StatelessReader, call.method))
                    .Select(call => $"{call.method.Name} calls {call.used.Name}")
            )
            .IsEmpty();

        // The reader has such a helper, and the scan sees who calls it.
        await Assert.That(callers).IsNotEmpty();
    }

    private static (MethodInfo method, MethodBase called)[] RowCallersOf(Type type) =>
        MethodsOf(type)
            .SelectMany(method =>
                MethodsUsedBy(method)
                    .Where(used => ReadsRows(used.DeclaringType))
                    .Select(used => (method, used))
            )
            .ToArray();

    private static bool IsSameMethod(MethodInfo method, MethodBase used) =>
        method.MetadataToken == used.MetadataToken && method.Module == used.Module;

    /// <summary>A lambda of a generic method is a plain method of a nested type that adds its type parameters.</summary>
    private static bool IsGeneric(Type type, MethodInfo method) =>
        method.IsGenericMethod
        || method.DeclaringType!.GetGenericArguments().Length > type.GetGenericArguments().Length;

    /// <summary>The methods of a type and of its nested types, compiler-generated ones included.</summary>
    private static MethodInfo[] MethodsOf(Type type) =>
        type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .Prepend(type)
            .SelectMany(declaring =>
                declaring.GetMethods(
                    BindingFlags.Instance
                        | BindingFlags.Static
                        | BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.DeclaredOnly
                )
            )
            .ToArray();

    /// <summary>The generic methods a method calls or takes a delegate of.</summary>
    private static IEnumerable<MethodBase> MethodsUsedBy(MethodInfo method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];

        for (var offset = 0; offset + TokenSize < il.Length; offset++)
        {
            var isLoad = il[offset] == LoadFunction && offset > 0 && il[offset - 1] == Prefix;

            if (il[offset] is not (Call or CallVirtual) && !isLoad)
            {
                continue;
            }

            var token = BitConverter.ToInt32(il, offset + 1);

            if (token >>> 24 != MethodSpecTable)
            {
                continue;
            }

            yield return method.Module.ResolveMethod(
                token,
                method.DeclaringType!.GetGenericArguments(),
                method.IsGenericMethod ? method.GetGenericArguments() : null
            )!;
        }
    }

    private static bool ReadsRows(Type? declaring) =>
        declaring is { IsGenericType: true }
        && (
            declaring.GetGenericTypeDefinition() == typeof(IEntityPersistence<,,>)
            || declaring.GetGenericTypeDefinition() == typeof(EntityReader<,,,,>)
        );
}
