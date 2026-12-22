using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;

namespace Torpor.Tests.Sessions;

/// <summary>
/// Guards a Native AOT crash the JIT cannot show: a generic method of the tracker that is reached
/// through a generic virtual call gets its dictionary at run time, where a generic static member of
/// the persistence may resolve to a null code pointer.
/// </summary>
public class TrackerRowDispatchTests
{
    private const byte Call = 0x28;
    private const int TokenSize = 4;

    // The table of a generic method instantiation, in the high byte of its token (ECMA-335, II.22.29).
    private const int MethodSpecTable = 0x2B;

    private static readonly Type Tracker = typeof(EntityTracker<,,,,>);

    [Test]
    public async Task GenericRowReadsAreCalledFromNonGenericTrackerMethodsOnly()
    {
        var callers = TrackerMethods()
            .SelectMany(method => RowCallsOf(method).Select(called => (method, called)))
            .ToArray();

        await Assert
            .That(
                callers
                    .Where(call => IsGeneric(call.method))
                    .Select(call => $"{call.method.Name} calls {call.called.Name}")
            )
            .IsEmpty();

        // Without a match in the non-generic methods, the scan itself would be broken.
        await Assert.That(callers.Any(call => !IsGeneric(call.method))).IsTrue();
    }

    /// <summary>A lambda of a generic method is a plain method of a nested type that adds its type parameters.</summary>
    private static bool IsGeneric(MethodInfo method) =>
        method.IsGenericMethod
        || method.DeclaringType!.GetGenericArguments().Length
            > Tracker.GetGenericArguments().Length;

    /// <summary>The methods of the tracker and of its nested types, compiler-generated ones included.</summary>
    private static MethodInfo[] TrackerMethods() =>
        Tracker
            .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .Prepend(Tracker)
            .SelectMany(type =>
                type.GetMethods(
                    BindingFlags.Instance
                        | BindingFlags.Static
                        | BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.DeclaredOnly
                )
            )
            .ToArray();

    /// <summary>The generic methods of the persistence, or of the reader that calls it, a method calls.</summary>
    private static IEnumerable<MethodBase> RowCallsOf(MethodInfo method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];

        for (var offset = 0; offset + TokenSize < il.Length; offset++)
        {
            if (il[offset] != Call)
            {
                continue;
            }

            var token = BitConverter.ToInt32(il, offset + 1);

            if (token >>> 24 != MethodSpecTable)
            {
                continue;
            }

            var called = method.Module.ResolveMethod(
                token,
                method.DeclaringType!.GetGenericArguments(),
                method.IsGenericMethod ? method.GetGenericArguments() : null
            )!;

            if (ReadsRows(called.DeclaringType))
            {
                yield return called;
            }
        }
    }

    private static bool ReadsRows(Type? declaring) =>
        declaring is { IsGenericType: true }
        && (
            declaring.GetGenericTypeDefinition() == typeof(IEntityPersistence<,,>)
            || declaring.GetGenericTypeDefinition() == typeof(EntityReader<,,,,>)
        );
}
