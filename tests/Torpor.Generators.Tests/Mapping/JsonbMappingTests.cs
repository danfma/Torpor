using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// A JSON document column (ADR-0027): <c>AsJsonb</c> reads the System.Text.Json metadata from
/// syntax, binds the serialized text as <c>jsonb</c>, snapshots the serialized text, registers the
/// document by its metadata and emits no criteria descriptor. TORP0120 refuses unsupported
/// storage, TORP0121 an unreadable metadata expression.
/// </summary>
public sealed class JsonbMappingTests
{
    private const string Domain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System;
        using System.Collections.Generic;

        namespace Shop;

        public sealed class Preferences
        {
            public string Theme { get; set; } = "";

            public List<string> Tags { get; set; } = [];
        }

        public readonly record struct Pin(int X, int Y);

        public readonly record struct Place(Pin Corner, int Z);

        public readonly struct Frame
        {
            public readonly int Width;
        }

        public sealed class Profile
        {
            private Guid _id;
            private Guid _owner;
            private string _name = "";
            private Preferences _preferences = new();
            private Preferences? _draft;
            private Pin _pin;
            private Pin? _lastPin;
            private Frame _frame;
            private DayOfWeek _day;
            private Pin _tenantPin;
            private Place _place;
            private string[] _tags = [];
            private List<string> _labels = [];
            private int[] _counts = [];
            private object _any = new();
            private int?[] _scores = [];
            private List<Guid?> _owners = [];
            private DateTime?[] _dates = [];

            public Preferences Settings { get; set; } = new();
        }

        public sealed class Folder
        {
            private Guid _id;
            private Preferences _preferences = new();
            private Pin _pin;
        }
        """;

    // A hand-written context stands for the one System.Text.Json generates, which this generator
    // cannot see (source generators do not read each other's output).
    private const string Context = """
        using System;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;
        using Shop;

        namespace Shop.Persistence;

        public sealed partial class AppJsonContext : JsonSerializerContext
        {
            private AppJsonContext() : base(null) { }

            public static AppJsonContext Default { get; } = new();

            // What System.Text.Json generates is nullable-oblivious, so it fits a nullable field.
        #nullable disable
            public JsonTypeInfo<Preferences> Preferences { get; } =
                JsonTypeInfo.CreateJsonTypeInfo<Preferences>(new JsonSerializerOptions());

            public JsonTypeInfo<Pin> Pin { get; } =
                JsonTypeInfo.CreateJsonTypeInfo<Pin>(new JsonSerializerOptions());

            public JsonTypeInfo<Pin?> NullablePin { get; } =
                JsonTypeInfo.CreateJsonTypeInfo<Pin?>(new JsonSerializerOptions());

            public JsonTypeInfo<Frame> Frame { get; } =
                JsonTypeInfo.CreateJsonTypeInfo<Frame>(new JsonSerializerOptions());

            public JsonTypeInfo<DayOfWeek> Day { get; } =
                JsonTypeInfo.CreateJsonTypeInfo<DayOfWeek>(new JsonSerializerOptions());

            public JsonTypeInfo<string> Text { get; } =
                JsonTypeInfo.CreateJsonTypeInfo<string>(new JsonSerializerOptions());
        #nullable restore

            protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

            public override JsonTypeInfo? GetTypeInfo(Type type) => null;
        }

        public static class Documents
        {
            public static JsonTypeInfo<Preferences> Preferences { get; } =
                AppJsonContext.Default.Preferences;

            public static JsonTypeInfo<Pin> Pin { get; } = AppJsonContext.Default.Pin;
        }

        """;

    // The part System.Text.Json would complete: no Default, nothing for the generator to bind.
    private const string GeneratedContext = """
        using System.Text.Json.Serialization;
        using Shop;

        namespace Shop.Persistence;

        [JsonSerializable(typeof(Pin))]
        [JsonSerializable(typeof(Pin?))]
        [JsonSerializable(typeof(Pin), TypeInfoPropertyName = "Corner")]
        [JsonSerializable(typeof(Preferences))]
        [JsonSerializable(typeof(System.DayOfWeek))]
        public sealed partial class GeneratedJsonContext : JsonSerializerContext { }
        """;

    private const string AllKinds = """
        Property(profile => profile.Settings).Column("settings").AsJsonb(AppJsonContext.Default.Preferences);
        Field<Preferences>("_preferences").AsJsonb(AppJsonContext.Default.Preferences);
        Field<Preferences?>("_draft").AsJsonb(AppJsonContext.Default.Preferences);
        Field<Pin>("_pin").AsJsonb(AppJsonContext.Default.Pin);
        Field<Pin?>("_lastPin").AsJsonb(AppJsonContext.Default.Pin);
        """;

    [Test]
    public async Task EveryKindOfDocumentIsEmittedWithNoDiagnosticAndCompiles()
    {
        var (run, output) = Run(With(AllKinds));

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task ADocumentIsBoundAsSerializedTextNamingJsonb()
    {
        var persistence = PersistenceOf(AllKinds);
        var insert = Between(persistence, ".BindInsert(", ".BindUpdate(");

        await Assert
            .That(insert)
            .Contains(
                "sink.AddWithDatabaseType(global::Torpor.Conversion.JsonbDocuments.Serialize("
                    + "Accessors.Preferences(entity) ?? throw"
            );

        await Assert
            .That(insert)
            .Contains(
                "global::Shop.Persistence.AppJsonContext.Default.Preferences), global::Torpor.Conversion.JsonbDocuments.DatabaseType);"
            );

        await Assert
            .That(insert)
            .Contains(
                "sink.AddWithDatabaseType(global::Torpor.Conversion.JsonbDocuments.Serialize(value4, "
            );

        await Assert
            .That(insert)
            .Contains(
                "sink.AddNullWithDatabaseType(global::Torpor.Conversion.JsonbDocuments.DatabaseType);"
            );
        await Assert.That(insert).DoesNotContain("sink.Add<global::Shop.Preferences>");
    }

    [Test]
    public async Task ADocumentIsDescribedForSchemaValidationAsTextBoundAsJsonb()
    {
        var persistence = PersistenceOf(AllKinds);

        await Assert
            .That(persistence)
            .Contains(
                "new global::Torpor.Sql.ColumnDefinition(\"settings\", typeof(string), false, global::Torpor.Conversion.JsonbDocuments.DatabaseType),"
            );
        await Assert
            .That(persistence)
            .Contains(
                "new global::Torpor.Sql.ColumnDefinition(\"draft\", typeof(string), true, global::Torpor.Conversion.JsonbDocuments.DatabaseType),"
            );
        await Assert
            .That(persistence)
            .Contains(
                "new global::Torpor.Sql.ColumnDefinition(\"last_pin\", typeof(string), true, global::Torpor.Conversion.JsonbDocuments.DatabaseType),"
            );
    }

    [Test]
    public async Task ANonNullableDocumentThatIsNullAtRunTimeIsRefusedNamingTheColumn()
    {
        var insert = Between(PersistenceOf(AllKinds), ".BindInsert(", ".BindUpdate(");

        await Assert
            .That(insert)
            .Contains("?? throw new global::System.InvalidOperationException(");
        await Assert.That(insert).Contains("is null but not nullable");
    }

    [Test]
    public async Task ADocumentIsReadAsTextAndDeserializedThroughItsMetadata()
    {
        var hydrate = Between(PersistenceOf(AllKinds), ".Hydrate<", ".MatchesRowVersion<");

        await Assert
            .That(hydrate)
            .Contains(
                "global::Torpor.Conversion.JsonbDocuments.Deserialize(reader.GetString(ordinal"
            );

        await Assert
            .That(hydrate)
            .Contains(
                "global::Shop.Persistence.AppJsonContext.Default.Preferences, \"profiles.preferences\")"
            );

        await Assert.That(hydrate).DoesNotContain("GetFieldValue<global::Shop.Preferences>");
    }

    [Test]
    public async Task ADocumentsSnapshotIsItsCapturedUtf8BytesNotTheDocument()
    {
        var persistence = PersistenceOf(AllKinds);
        var snapshot = Between(persistence, "struct ProfileSnapshot", "class ProfilePersistence");

        await Assert
            .That(snapshot)
            .Contains("public global::Torpor.Conversion.JsonbSnapshot Preferences { get; }");
        await Assert
            .That(snapshot)
            .Contains("public global::Torpor.Conversion.JsonbSnapshot Draft { get; }");
        await Assert
            .That(snapshot)
            .Contains("public global::Torpor.Conversion.JsonbSnapshot Pin { get; }");
        await Assert
            .That(snapshot)
            .Contains("public global::Torpor.Conversion.JsonbSnapshot LastPin { get; }");
        await Assert.That(snapshot).DoesNotContain("global::Shop.Preferences Preferences");

        var capture = Between(persistence, ".Capture(", ".IdOf(");

        await Assert
            .That(capture)
            .Contains("JsonbDocuments.CaptureOrNull(Accessors.Preferences(entity)");
        await Assert.That(capture).Contains("JsonbDocuments.CaptureOrNull(Accessors.Draft(entity)");
        await Assert.That(capture).Contains("JsonbDocuments.Capture(Accessors.Pin(entity)");
        await Assert
            .That(capture)
            .Contains("JsonbDocuments.CaptureOrNull(Accessors.LastPin(entity)");
    }

    [Test]
    public async Task TheDirtyCheckComparesTheCapturedUtf8Bytes()
    {
        var changes = Between(PersistenceOf(AllKinds), ".Changes(", ".BindId(");

        await Assert
            .That(changes)
            .Contains(
                "!global::Torpor.Conversion.JsonbDocuments.MatchesOrNull("
                    + "Accessors.Preferences(entity), "
            );
        await Assert
            .That(changes)
            .Contains(
                "!global::Torpor.Conversion.JsonbDocuments.MatchesOrNull("
                    + "Accessors.Draft(entity), "
            );
        await Assert
            .That(changes)
            .Contains("!global::Torpor.Conversion.JsonbDocuments.Matches(Accessors.Pin(entity), ");
        await Assert
            .That(changes)
            .Contains(
                "!global::Torpor.Conversion.JsonbDocuments.MatchesOrNull("
                    + "Accessors.LastPin(entity), "
            );
        await Assert.That(changes).DoesNotContain("EqualityComparer<global::Shop.Preferences");
        await Assert
            .That(changes)
            .DoesNotContain("EqualityComparer<global::Torpor.Conversion.JsonbSnapshot");
    }

    [Test]
    public async Task AStructDocumentWithoutEquatableDoesNotBoxBecauseItsSnapshotIsText()
    {
        var (run, output) = Run(
            With("Field<Frame>(\"_frame\").AsJsonb(AppJsonContext.Default.Frame);")
        );

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task TypedCriteriaDescriptorsAreEmittedForDocuments()
    {
        var (run, _) = Run(With(AllKinds));

        var columns = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("ProfileMapping.Columns.g.cs", StringComparison.Ordinal)
            )
            .ToString();

        await Assert.That(columns).Contains("Name");
        await Assert.That(columns).Contains("Settings_Shop_PreferencesJsonColumn Settings");
        await Assert.That(columns).Contains("Preferences_Shop_PreferencesJsonColumn Preferences");
        await Assert.That(columns).Contains("Draft_Shop_PreferencesJsonColumn Draft");
        await Assert.That(columns).Contains("Pin_Shop_PinJsonColumn Pin");
        await Assert.That(columns).Contains("LastPin_Shop_PinJsonColumn LastPin");
    }

    [Test]
    public async Task EachDocumentIsRegisteredOnceByItsMetadata()
    {
        var (run, _) = Run(With(AllKinds), SecondMapping);

        var registry = RegistryOf(run);

        await Assert
            .That(registry)
            .Contains(
                "catalog.AddJsonbClassConversion(global::Shop.Persistence.AppJsonContext.Default.Preferences);"
            );

        await Assert
            .That(registry)
            .Contains(
                "catalog.AddJsonbStructConversion(global::Shop.Persistence.AppJsonContext.Default.Pin);"
            );

        await Assert.That(Count(registry, "AddJsonbClassConversion")).IsEqualTo(1);
        await Assert.That(Count(registry, "AddJsonbStructConversion")).IsEqualTo(1);
    }

    [Test]
    public async Task AStaticMemberOfTypeJsonTypeInfoIsAcceptedAsMetadata()
    {
        var (run, output) = Run(
            With("Field<Preferences>(\"_preferences\").AsJsonb(Documents.Preferences);")
        );

        await Assert
            .That(
                run.Diagnostics.Where(d => !d.Descriptor.CustomTags.Contains("NonBlocking"))
                    .Select(d => d.Id)
            )
            .IsEmpty();
        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0211"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();

        await Assert
            .That(
                PersistenceOf(
                    "Field<Preferences>(\"_preferences\").AsJsonb(Documents.Preferences);"
                )
            )
            .Contains("global::Shop.Persistence.Documents.Preferences");
    }

    [Test]
    public async Task ContextMembersThatDoNotExistYetAreReadFromSyntaxAndNeverExecuted()
    {
        const string declaration =
            "Field<Preferences>(\"_preferences\").AsJsonb(GeneratedJsonContext.Default.Preferences);";

        var (run, _) = Run(GeneratedContext, With(declaration));

        var persistence = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("ProfileMapping.g.cs", StringComparison.Ordinal)
            )
            .ToString();

        await Assert.That(Ids(run)).IsEmpty();

        await Assert
            .That(persistence)
            .Contains("global::Shop.Persistence.GeneratedJsonContext.Default.Preferences");
    }

    [Test]
    [Arguments(
        "Field<Pin?>(\"_lastPin\").AsJsonb(GeneratedJsonContext.Default.Pin);",
        "AddJsonbStructConversion"
    )]
    [Arguments(
        "Field<Pin>(\"_pin\").AsJsonb(GeneratedJsonContext.Default.Pin);",
        "AddJsonbStructConversion"
    )]
    [Arguments(
        "Field<Preferences?>(\"_draft\").AsJsonb(GeneratedJsonContext.Default.Preferences);",
        "AddJsonbClassConversion"
    )]
    public async Task EveryFieldShapeIsReadWhenItsMetadataIsNotGeneratedYet(
        string declaration,
        string registration
    )
    {
        var (run, _) = Run(GeneratedContext, With(declaration));

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(RegistryOf(run)).Contains(registration);
    }

    [Test]
    public async Task AQualifiedContextIsEmittedWithGlobalQualification()
    {
        const string declaration =
            "Field<Preferences>(\"_preferences\").AsJsonb(Shop.Persistence.AppJsonContext.Default.Preferences);";

        await Assert
            .That(PersistenceOf(declaration))
            .Contains("global::Shop.Persistence.AppJsonContext.Default.Preferences");
    }

    [Test]
    [Arguments(
        "Field<Preferences>(\"_preferences\").ConvertedBy<PreferencesConverter, string>().AsJsonb(AppJsonContext.Default.Preferences);"
    )]
    [Arguments(
        "Field<Preferences>(\"_preferences\").AsJsonb(AppJsonContext.Default.Preferences).ConvertedBy<PreferencesConverter, string>();"
    )]
    public async Task JsonbCombinedWithAConverterIsRefusedInEitherOrderNamingBoth(
        string declaration
    )
    {
        var (run, _) = Run(With(declaration, withConverter: true));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0120"], CollectionOrdering.Matching);
        await Assert
            .That(Message(run))
            .IsEqualTo("'_preferences' cannot be stored as jsonb: " + JsonbWithConverter);
    }

    [Test]
    public async Task JsonbOnAMemberStoredAsAnEnumIsRefusedNamingTheStorage()
    {
        var (run, _) = Run(
            With("Field<DayOfWeek>(\"_day\").AsString().AsJsonb(AppJsonContext.Default.Day);")
        );

        await Assert.That(Ids(run)).Contains("TORP0120");
        await Assert.That(Message(run)).Contains("it is already stored by AsString");
    }

    private const string OnlyFieldsAndProperties =
        "only a Field or a Property member can be a document, not an identifier, a tenant, a component field or a reference";

    [Test]
    public async Task JsonbOnAnIdentifierIsRefused()
    {
        var (run, _) = Run(
            WithId("Id<Pin>(\"_pin\").AsJsonb(AppJsonContext.Default.Pin)", extra: "")
        );

        await Assert.That(Ids(run)).Contains("TORP0120");
        await Assert.That(Message(run)).Contains(OnlyFieldsAndProperties);
    }

    [Test]
    public async Task JsonbOnATenantIsRefused()
    {
        var (run, _) = Run(
            With("TenantId<Pin>(\"_tenantPin\").AsJsonb(AppJsonContext.Default.Pin);")
        );

        await Assert.That(Ids(run)).Contains("TORP0120");
        await Assert.That(Message(run)).Contains(OnlyFieldsAndProperties);
    }

    [Test]
    public async Task JsonbOnAComponentFieldIsRefused()
    {
        var (run, _) = Run(
            With(
                """
                Component<Place>("_place", place =>
                {
                    place.Property(value => value.Corner).AsJsonb(AppJsonContext.Default.Pin);
                    place.Property(value => value.Z);
                });
                """
            )
        );

        await Assert.That(Ids(run)).Contains("TORP0120");
        await Assert.That(Message(run)).Contains(OnlyFieldsAndProperties);
    }

    [Test]
    [Arguments("Field<string[]>(\"_tags\")", "string[] is a collection of a provider type")]
    [Arguments(
        "Field<System.Collections.Generic.List<string>>(\"_labels\")",
        "System.Collections.Generic.List<string> is a collection of a provider type"
    )]
    [Arguments("Field<int[]>(\"_counts\")", "int[] is a collection of a provider type")]
    [Arguments("Field<int?[]>(\"_scores\")", "int?[] is a collection of a provider type")]
    [Arguments(
        "Field<System.Collections.Generic.List<Guid?>>(\"_owners\")",
        "System.Collections.Generic.List<System.Guid?> is a collection of a provider type"
    )]
    [Arguments(
        "Field<DateTime?[]>(\"_dates\")",
        "System.DateTime?[] is a collection of a provider type"
    )]
    [Arguments("Field<object>(\"_any\")", "object names no document type")]
    [Arguments("Field<DayOfWeek>(\"_day\")", "System.DayOfWeek is an enum")]
    public async Task ATypeTheDriverOrTorporAlreadyBindsIsRefusedAsADocument(
        string member,
        string reason
    )
    {
        var (run, _) = Run(With(member + ".AsJsonb(AppJsonContext.Default.Anything);"));

        await Assert.That(Ids(run)).Contains("TORP0120");
        await Assert.That(Message(run)).Contains(reason);
    }

    [Test]
    [Arguments(
        "Field<DayOfWeek>(\"_day\").AsString().AsJsonb(GeneratedJsonContext.Default.DayOfWeek);"
    )]
    [Arguments(
        "Field<DayOfWeek>(\"_day\").AsJsonb(GeneratedJsonContext.Default.DayOfWeek).AsString();"
    )]
    public async Task JsonbAndAnEnumStorageAreOneDiagnosticInEitherOrder(string declaration)
    {
        var (run, _) = Run(GeneratedContext, With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0120"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("Field<Pin>(\"_pin\")", "Pin", "pin_col")]
    [Arguments("Field<Pin?>(\"_lastPin\")", "Pin", "last_pin_col")]
    [Arguments("Field<Preferences>(\"_preferences\")", "Preferences", "prefs_col")]
    [Arguments("Field<Preferences?>(\"_draft\")", "Preferences", "draft_col")]
    public async Task AModifierAfterAsJsonbBindsWhenTheMetadataIsNotGeneratedYet(
        string member,
        string metadata,
        string column
    )
    {
        var (run, _) = Run(
            GeneratedContext,
            With($"{member}.AsJsonb(GeneratedJsonContext.Default.{metadata}).Column(\"{column}\");")
        );

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(PersistenceIn(run)).Contains($"\"{column}\"");
    }

    [Test]
    public async Task ConvertedByAfterAsJsonbIsRefusedWhenTheMetadataIsNotGeneratedYet()
    {
        var (run, _) = Run(
            GeneratedContext,
            With(
                "Field<Preferences>(\"_preferences\").AsJsonb(GeneratedJsonContext.Default.Preferences).ConvertedBy<PreferencesConverter, string>();",
                withConverter: true
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0120"], CollectionOrdering.Matching);
        await Assert.That(Message(run)).Contains(JsonbWithConverter);
    }

    [Test]
    public async Task AContextGeneratedCodeCannotSeeIsRefusedSayingSo()
    {
        var (run, _) = Run(
            With(
                "Field<Preferences>(\"_preferences\").AsJsonb(HiddenContext.Default.Preferences);",
                members: """
                [System.Text.Json.Serialization.JsonSerializable(typeof(Preferences))]
                private sealed partial class HiddenContext
                    : System.Text.Json.Serialization.JsonSerializerContext { }
                """
            )
        );

        await Assert.That(Ids(run)).Contains("TORP0121");
        await Assert.That(Message(run)).Contains("is not visible to generated code");
    }

    [Test]
    public async Task ADocumentTypeGeneratedCodeCannotSeeIsReportedOnce()
    {
        var (run, _) = Run(
            With(
                "Field<Shielded>(\"_shielded\").AsJsonb(AppJsonContext.Default.Shielded);",
                members: "protected sealed class Shielded { }"
            )
        );

        await Assert.That(Ids(run).Count(id => id == "TORP0017")).IsEqualTo(1);
    }

    [Test]
    public async Task ADocumentTypeThatIsAProviderTypeIsRefused()
    {
        var (run, _) = Run(
            With("Field<string>(\"_name\").Column(\"label\").AsJsonb(AppJsonContext.Default.Text);")
        );

        await Assert.That(Ids(run)).Contains("TORP0120");
        await Assert.That(Message(run)).Contains("string is a provider type");
    }

    [Test]
    public async Task ANullableMetadataOnANullableStructFieldIsRefusedWhenItBinds()
    {
        var (run, _) = Run(
            With("Field<Pin?>(\"_lastPin\").AsJsonb(AppJsonContext.Default.NullablePin);")
        );

        await Assert.That(Ids(run)).Contains("TORP0121");
        await Assert.That(Message(run)).Contains("not of Shop.Pin");
    }

    [Test]
    public async Task ANullableMetadataOnANullableStructFieldIsRefusedByTheContextsAttributes()
    {
        var (run, _) = Run(
            GeneratedContext,
            With("Field<Pin?>(\"_lastPin\").AsJsonb(GeneratedJsonContext.Default.NullablePin);")
        );

        await Assert.That(Ids(run)).Contains("TORP0121");
        await Assert.That(Message(run)).Contains("not of Shop.Pin");
    }

    [Test]
    public async Task AMemberNamedByTheContextsAttributesForTheDocumentIsAccepted()
    {
        var (run, _) = Run(
            GeneratedContext,
            With("Field<Pin>(\"_pin\").AsJsonb(GeneratedJsonContext.Default.Pin);")
        );

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    public async Task AMemberRenamedByTheContextToAnotherTypeIsRefused()
    {
        var (run, _) = Run(
            GeneratedContext,
            With(
                "Field<Preferences>(\"_preferences\").AsJsonb(GeneratedJsonContext.Default.Corner);"
            )
        );

        await Assert.That(Ids(run)).Contains("TORP0121");
    }

    [Test]
    [Arguments(
        "var local = AppJsonContext.Default.Preferences; Field<Preferences>(\"_preferences\").AsJsonb(local);"
    )]
    [Arguments("Field<Preferences>(\"_preferences\").AsJsonb(Make());")]
    [Arguments("Field<Preferences>(\"_preferences\").AsJsonb(Other().Preferences);")]
    [Arguments(
        "Field<Preferences>(\"_preferences\").AsJsonb(AppJsonContext.Default.Preferences ?? AppJsonContext.Default.Preferences);"
    )]
    [Arguments("Field<Preferences>(\"_preferences\").AsJsonb(AppJsonContext.Preferences);")]
    [Arguments("Field<Preferences>(\"_preferences\").AsJsonb(null!);")]
    public async Task AMetadataExpressionThatCannotBeReadIsRefused(string declaration)
    {
        var (run, _) = Run(With(declaration, members: UnreadableHelpers));

        await Assert.That(Ids(run)).Contains("TORP0121");
        await Assert.That(Ids(run)).DoesNotContain("CS8785");
    }

    [Test]
    public async Task AMetadataOfAnotherDocumentTypeIsRefusedWhenItBinds()
    {
        var (run, _) = Run(
            With(
                "Field<Pin>(\"_pin\").AsJsonb(Documents.Pin);\nField<Preferences>(\"_preferences\").AsJsonb(Documents.Pin);"
            )
        );

        await Assert.That(Ids(run)).Contains("TORP0121");
    }

    [Test]
    [Arguments("Field<Preferences>(\"_preferences\").AsJsonb()")]
    [Arguments("Field<Preferences>(\"_preferences\").AsJsonb(")]
    [Arguments("Field<Preferences>(\"_preferences\").AsJsonb(AppJsonContext.Default.")]
    [Arguments("Field<Preferences>(\"_preferences\").AsJsonb(,)")]
    public async Task HalfTypedInputNeverCrashesTheGenerator(string declaration)
    {
        var (run, _) = Run(With(declaration + ";"));

        await Assert.That(Ids(run)).DoesNotContain("CS8785");
    }

    [Test]
    public async Task ARefusedMappingStillLeavesGeneratedOutputThatCompiles()
    {
        var (run, output) = Run(
            With(
                "Field<Preferences>(\"_preferences\").AsJsonb(Other().Preferences);",
                members: UnreadableHelpers
            )
        );

        await Assert.That(Ids(run)).Contains("TORP0121");
        await Assert
            .That(
                Problems(output)
                    .Where(problem => problem.Contains(".g.cs", StringComparison.Ordinal))
            )
            .IsEmpty();
    }

    private const string JsonbWithConverter =
        "ConvertedBy cannot be combined with AsJsonb, whose metadata is the document's only conversion";

    private const string UnreadableHelpers = """
        private static System.Text.Json.Serialization.Metadata.JsonTypeInfo<Preferences> Make() =>
            AppJsonContext.Default.Preferences;

        private static AppJsonContext Other() => AppJsonContext.Default;
        """;

    private const string SecondMapping = """
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class FolderMapping : ClassMapping<Folder>
        {
            public FolderMapping()
            {
                Table("folders");
                Id<System.Guid>("_id");
                Field<Preferences>("_preferences").AsJsonb(AppJsonContext.Default.Preferences);
                Field<Pin>("_pin").AsJsonb(AppJsonContext.Default.Pin);
            }
        }
        """;

    private static string With(
        string declarations,
        bool withConverter = false,
        string members = ""
    ) => $$"""
        using System;
        using Shop;
        using Torpor.Conversion;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        {{(withConverter ? ConverterSource : "")}}

        public sealed class ProfileMapping : ClassMapping<Profile>
        {
            public ProfileMapping()
            {
                Table("profiles");
                Id<Guid>("_id");
                Field<string>("_name");
                {{declarations}}
            }

            {{members}}
        }
        """;

    private const string ConverterSource = """
        public sealed class PreferencesConverter : IValueConverter<Preferences, string>
        {
            public static string ToProvider(Preferences value) => value.Theme;

            public static Preferences FromProvider(string value) => new() { Theme = value };
        }
        """;

    private static string WithId(string id, string extra) => $$"""
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class ProfileMapping : ClassMapping<Profile>
        {
            public ProfileMapping()
            {
                Table("profiles");
                {{id}};
                Field<string>("_name");
                {{extra}}
            }
        }
        """;

    private static string PersistenceOf(string declarations, string members = "")
    {
        var (run, _) = Run(With(declarations, members: members));

        return run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("ProfileMapping.g.cs", StringComparison.Ordinal)
            )
            .ToString();
    }

    private static string PersistenceIn(GeneratorDriverRunResult run) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("ProfileMapping.g.cs", StringComparison.Ordinal)
            )
            .ToString();

    private static string RegistryOf(GeneratorDriverRunResult run) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("TorporMappings.g.cs", StringComparison.Ordinal)
            )
            .ToString();

    private static int Count(string text, string value) =>
        text.Split(value, StringSplitOptions.None).Length - 1;

    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        var to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);

        return source[from..to];
    }

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(params string[] mappings)
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(domain, [Context, .. mappings]),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static string Message(GeneratorDriverRunResult run) =>
        string.Join(
            "\n",
            run.Diagnostics.Select(diagnostic =>
                diagnostic.GetMessage(CultureInfo.InvariantCulture)
            )
        );
}
