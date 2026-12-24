using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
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
    // The first byte of a two-byte operation code (ECMA-335, III.1.2.1).
    private const byte Prefix = 0xFE;

    // The table of a generic method instantiation, in the high byte of its token (ECMA-335, II.22.29).
    private const int MethodSpecTable = 0x2B;

    private static readonly Type Tracker = typeof(EntityTracker<,,,,>);

    private static readonly Type StatelessReader = typeof(UntrackedEntities<,,,,>);

    // The other tracking types that take the persistence; add a new one here. EntityReader is not
    // one: its generic methods are among those the guard restricts the callers of.
    private static readonly Type[] TrackingCollaborators =
    [
        typeof(EntityAdmission<,,,,>),
        typeof(ColumnOwnership<,,,>),
        typeof(EntityWriter<,,,,>),
        typeof(EntryInsert<,,,,>),
        typeof(PendingWriteSearch<,,,>),
    ];

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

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
    public async Task GenericMethodsOfTheTrackingCollaboratorsCallNoRowReads()
    {
        var calls = TrackingCollaborators.SelectMany(type =>
            RowCallersOf(type)
                .Where(call => IsGeneric(type, call.method))
                .Select(call => $"{type.Name}.{call.method.Name} calls {call.called.Name}")
        );

        await Assert.That(calls).IsEmpty();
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
        var offset = 0;

        // One instruction at a time: an operand byte may look like a call.
        while (offset < il.Length)
        {
            var value = il[offset++];

            var code = OpCodesByValue[
                value == Prefix ? unchecked((short)((Prefix << 8) | il[offset++])) : value
            ];

            var operand = offset;

            offset += OperandSize(code.OperandType, il, operand);

            var isLoad = code == OpCodes.Ldftn || code == OpCodes.Ldvirtftn;

            if (code != OpCodes.Call && code != OpCodes.Callvirt && !isLoad)
            {
                continue;
            }

            var token = BitConverter.ToInt32(il, operand);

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

    private static int OperandSize(OperandType type, byte[] il, int operand) =>
        type switch
        {
            OperandType.InlineNone => 0,
            OperandType.ShortInlineBrTarget
            or OperandType.ShortInlineI
            or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, operand)),
            _ => 4,
        };

    private static bool ReadsRows(Type? declaring) =>
        declaring is { IsGenericType: true }
        && (
            declaring.GetGenericTypeDefinition() == typeof(IEntityPersistence<,,>)
            || declaring.GetGenericTypeDefinition() == typeof(EntityReader<,,,,>)
        );
}
