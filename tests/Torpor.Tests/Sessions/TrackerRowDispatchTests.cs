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
    private const byte Prefix = 0xFE;
    private const byte Constrained = 0x16;
    private const byte Call = 0x28;
    private const int TokenSize = 4;
    private const int PrefixSize = 2 + TokenSize;

    private static readonly Type Tracker = typeof(EntityTracker<,,,,>);

    [Test]
    public async Task GenericPersistenceMembersAreCalledFromNonGenericTrackerMethodsOnly()
    {
        var callers = TrackerMethods()
            .SelectMany(method => PersistenceCallsOf(method).Select(called => (method, called)))
            .ToArray();

        await Assert
            .That(
                callers
                    .Where(call => call.method.IsGenericMethod)
                    .Select(call => $"{call.method.Name} calls {call.called.Name}")
            )
            .IsEmpty();

        // Without a match in the non-generic methods, the scan itself would be broken.
        await Assert.That(callers.Any(call => !call.method.IsGenericMethod)).IsTrue();
    }

    private static MethodInfo[] TrackerMethods() =>
        Tracker.GetMethods(
            BindingFlags.Instance
                | BindingFlags.Static
                | BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly
        );

    /// <summary>The generic static members of the persistence a method calls: <c>constrained. TPersistence call</c>.</summary>
    private static IEnumerable<MethodBase> PersistenceCallsOf(MethodInfo method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];

        for (var offset = 0; offset + PrefixSize + 1 + TokenSize <= il.Length; offset++)
        {
            if (
                il[offset] != Prefix
                || il[offset + 1] != Constrained
                || il[offset + PrefixSize] != Call
            )
            {
                continue;
            }

            var called = method.Module.ResolveMethod(
                BitConverter.ToInt32(il, offset + PrefixSize + 1),
                Tracker.GetGenericArguments(),
                method.GetGenericArguments()
            )!;

            if (
                called.IsGenericMethod
                && called.DeclaringType is { IsGenericType: true } declaring
                && declaring.GetGenericTypeDefinition() == typeof(IEntityPersistence<,,>)
            )
            {
                yield return called;
            }
        }
    }
}
