using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>A <c>[Query]</c> over an entity whose identifier has two fields.</summary>
public sealed class TextQueryCompositeKeyTests
{
    private const string Domain = """
        using System;
        using Torpor.Contexts;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public readonly record struct SeatKey(int Row, int Number);

        public sealed class Seat
        {
            private SeatKey _id;
            private string _label = "";

            private Seat() { }
        }

        public sealed class SeatMapping : ClassMapping<Seat>
        {
            public SeatMapping()
            {
                Table("seats");

                ComponentAsId<SeatKey>("_id", key =>
                {
                    key.Property(k => k.Row);
                    key.Property(k => k.Number);
                });

                Field<string>("_label");
            }
        }

        [Aggregate(typeof(Seat))]
        public sealed partial class Hall;
        """;

    [Test]
    public async Task AFieldOfTheIdentifierIsAColumn()
    {
        var run = Run("s.Id.Row == row");
        var generated = string.Join("\n", run.Run.GeneratedTrees.Select(tree => tree.ToString()));

        await Assert.That(ContextHarness.ErrorsOf(run.Output)).IsEqualTo("");
        await Assert.That(generated).Contains(".IdRow.Eq(@row)");
    }

    [Test]
    public async Task TheWholeIdentifierIsToldItsFields()
    {
        var run = Run("s.Id == row");
        var diagnostic = run.Delivered.Single(found => found.Id == "TORP0082");

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .Contains("s.Id.Row, s.Id.Number");
    }

    private static ContextRun Run(string condition) =>
        ContextHarness.Run(
            Domain,
            $$""""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            public sealed partial class Hall
            {
                public sealed partial class SeatRepository
                {
                    [Query("""from s in Seats where {{condition}} select s""")]
                    public partial ValueTask<IList<Seat>> Find(int row);
                }
            }
            """"
        );
}
