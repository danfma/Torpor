using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Torpor.Sessions;
using TUnit.Assertions.Enums;
using static Torpor.Tests.Sessions.SchemaCreation.ScriptedSchema;

namespace Torpor.Tests.Sessions.SchemaCreation;

/// <summary>
/// The script does not depend on the order a process first used its entity types in (ADR-0040,
/// Decision 7). An entity's slot is fixed at first use, so the two orders need two processes: this
/// test runs its own assembly twice.
/// </summary>
public sealed class SchemaCreationProcessTests
{
    private const string OrderVariable = "TORPOR_SCHEMA_SCRIPT_ORDER";
    private const string OutputVariable = "TORPOR_SCHEMA_SCRIPT_OUTPUT";
    private const string Forward = "forward";

    [Test]
    public async Task TwoProcessesThatFirstUseTheTypesInOppositeOrdersWriteTheSameBytes()
    {
        var directory = Directory.CreateTempSubdirectory("torpor-schema-");

        try
        {
            var forward = await RunAsync(Forward, Path.Combine(directory.FullName, "forward"));
            var backward = await RunAsync("backward", Path.Combine(directory.FullName, "backward"));

            // The slots differ, so the two catalogs list the entities in different orders.
            await Assert.That(backward.FirstSlotIsLower).IsNotEqualTo(forward.FirstSlotIsLower);

            await Assert
                .That(backward.Script)
                .IsEquivalentTo(forward.Script, CollectionOrdering.Matching);

            await Assert.That(forward.Script).IsNotEmpty();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>The body of one of the two processes; only the test above runs it.</summary>
    [Test]
    [Explicit]
    public async Task WriteTheScriptInOneOrder()
    {
        var order = Environment.GetEnvironmentVariable(OrderVariable);
        var output = Environment.GetEnvironmentVariable(OutputVariable)!;
        var declarations = (Action[])[DeclareWalnut, DeclareChestnut];

        if (order != Forward)
        {
            Array.Reverse(declarations);
        }

        foreach (var declare in declarations)
        {
            declare();
        }

        var registrations =
            order == Forward
                ? new Action<MappingCatalog>[] { RegisterWalnut, RegisterChestnut }
                : [RegisterChestnut, RegisterWalnut];

        await File.WriteAllTextAsync(output, Script(registrations).ToString());

        await File.WriteAllTextAsync(
            output + ".slots",
            (EntitySlot<Walnut>.Index < EntitySlot<Chestnut>.Index).ToString()
        );
    }

    private static async Task<(byte[] Script, bool FirstSlotIsLower)> RunAsync(
        string order,
        string output
    )
    {
        var host = Environment.ProcessPath!;

        var start = new ProcessStartInfo(host)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        if (Path.GetFileNameWithoutExtension(host) == "dotnet")
        {
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Torpor.Tests.dll"));
        }

        start.ArgumentList.Add("--treenode-filter");

        start.ArgumentList.Add(
            $"/*/*/{nameof(SchemaCreationProcessTests)}/{nameof(WriteTheScriptInOneOrder)}"
        );

        start.ArgumentList.Add("--results-directory");
        start.ArgumentList.Add(output + ".results");
        start.Environment[OrderVariable] = order;
        start.Environment[OutputVariable] = output;

        using var process = Process.Start(start)!;
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();

        await Assert
            .That(process.ExitCode)
            .IsEqualTo(0)
            .Because(await standardOutput + await standardError);

        return (
            await File.ReadAllBytesAsync(output),
            bool.Parse(await File.ReadAllTextAsync(output + ".slots"))
        );
    }

    // Not inlined, so the JIT cannot fix a slot before the method that asks for it runs.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DeclareWalnut() =>
        Declare<Walnut>("nuts", [Column<Guid>("id"), Column<string>("shell")]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DeclareChestnut() =>
        Declare<Chestnut>("nuts", [Column<Guid>("id"), Column<int>("weight")]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterWalnut(MappingCatalog catalog) => Register<Walnut>(catalog);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterChestnut(MappingCatalog catalog) => Register<Chestnut>(catalog);

    private sealed class Walnut;

    private sealed class Chestnut;
}
