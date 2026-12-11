using System;
using System.Data;
using Torpor.Diagnostics;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// A factory of <see cref="Note"/> sessions over the scripted driver, whose commands keep their
/// parameters, observed with the options a test picks (ADR-0028).
/// </summary>
internal sealed class ObservedNotes
{
    public ObservedNotes(
        SessionDiagnostics? diagnostics = null,
        bool batches = false,
        PlaceholderStyle placeholders = PlaceholderStyle.Positional,
        WriteBatching? writeBatching = null
    )
    {
        Driver = new ScriptedDriver
        {
            SupportsBatches = batches,
            CreateParameters = static () => new ListParameters(),
        };

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new ValueBinder(placeholders),
            new ScriptedDataSource(Driver)
        );

        Factory = SessionFactory.Create(
            provider with
            {
                WriteBatching = writeBatching ?? provider.WriteBatching,
            },
            static catalog =>
            {
                catalog.Add<NotePersistence, Note, int, NoteSnapshot>();
                catalog.Add<StampPersistence, Stamp, int, StampSnapshot>();
            },
            TenantIsolation.None,
            diagnostics ?? SessionDiagnostics.None
        );
    }

    public ScriptedDriver Driver { get; }

    public SessionFactory Factory { get; }

    /// <summary>Makes every read return one note row.</summary>
    public void ReturnsNote(int id, string text, int version = 0) =>
        Driver.ReaderFor = _ => Row(id, text, version);

    private static DataTableReader Row(int id, string text, int version)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("text", typeof(string));
        table.Columns.Add("version", typeof(int));
        table.Rows.Add(id, text, version);

        return table.CreateDataReader();
    }
}
