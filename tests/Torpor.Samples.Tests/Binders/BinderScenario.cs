using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Samples.Tests.Sessions;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Binders;

/// <summary>A session over the fake database with the binder domain registered, and the SQL its tests expect (ADR-0024).</summary>
internal static class BinderScenario
{
    public const string GuardBinder =
        "UPDATE \"binders\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3";

    public const string UpdateBinderAfterGuard =
        "UPDATE \"binders\" SET \"name\" = $1 WHERE \"id\" = $2";

    public const string UpdateBinderChecked =
        "UPDATE \"binders\" SET \"name\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4";

    public const string InsertTag =
        "INSERT INTO \"tags\" (\"id\", \"text\", \"binder_id\") VALUES ($1, $2, $3)";

    public const string DeleteTag = "DELETE FROM \"tags\" WHERE \"id\" = $1";

    public const string InsertNote =
        "INSERT INTO \"notes\" (\"id\", \"text\", \"binder_id\") VALUES ($1, $2, $3)";

    public const string DeleteBinder =
        "DELETE FROM \"binders\" WHERE \"id\" = $1 AND \"version\" = $2";

    public const string GuardSheet =
        "UPDATE \"sheets\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3";

    public const string InsertMark =
        "INSERT INTO \"marks\" (\"id\", \"text\", \"sheet_id\") VALUES ($1, $2, $3)";

    public const string InsertSheet =
        "INSERT INTO \"sheets\" (\"id\", \"text\", \"version\", \"binder_id\") VALUES ($1, $2, $3, $4)";

    public const string SelectTagsOfBinder =
        "SELECT \"id\", \"text\" FROM \"tags\" WHERE \"binder_id\" = $1";

    public const string SelectSheetsOfBinder =
        "SELECT \"id\", \"text\", \"version\" FROM \"sheets\" WHERE \"binder_id\" = $1";

    public static readonly Guid BinderId = Guid.Parse("c0000000-0000-0000-0000-000000000001");

    public static readonly Guid OtherBinderId = Guid.Parse("c0000000-0000-0000-0000-000000000002");

    public static SessionScenario Open() => new(register: Register);

    public static Guid Id(int number) => new($"d0000000-0000-0000-0000-{number:D12}");

    public static (string Name, object? Value)[] BinderRow(Guid id, int version) =>
        [("id", id), ("name", "Main"), ("stamp", ""), ("version", version)];

    public static (string Name, object? Value)[] TagRow(Guid id, string text) =>
        [("id", id), ("text", text)];

    public static (string Name, object? Value)[] SheetRow(Guid id, int version) =>
        [("id", id), ("text", "page"), ("version", version)];

    public static List<string> Written(SessionScenario scenario) =>
        [.. Writes(scenario).Select(command => command.Sql)];

    public static List<ExecutedCommand> Writes(SessionScenario scenario) =>
        [
            .. scenario.Database.Commands.Where(command =>
                !command.Sql.StartsWith("SELECT", StringComparison.Ordinal)
            ),
        ];

    private static void Register(MappingCatalog catalog)
    {
        catalog.Add<BinderPersistence, Binder, Guid, BinderSnapshot>();
        catalog.Add<SheetPersistence, Sheet, Guid, SheetSnapshot>();
        catalog.Add<MarkPersistence, Mark, Guid, MarkSnapshot>();
        catalog.Add<TagPersistence, Tag, Guid, TagSnapshot>();
        catalog.Add<NotePersistence, Note, Guid, NoteSnapshot>();
    }
}
