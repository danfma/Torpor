using System;
using System.Text.Json;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Tests.Conversion.Documents;
using Torpor.Tests.Conversion.Fakes;

namespace Torpor.Tests.Conversion;

/// <summary>
/// JSON documents through System.Text.Json metadata (ADR-0027): the runtime that generated code and
/// the registry share, and what the registry does with a registered document type.
/// </summary>
public sealed class JsonbConversionTests
{
    private const string GalleryJson =
        """{"title":"Trip","pictures":[{"file":"a.png","sizes":[1,2,3]},{"file":"b.png","sizes":[]}]}""";

    [Test]
    public async Task ADocumentSerializesThroughItsMetadataWithNestedArrays()
    {
        var gallery = SampleGallery();

        var json = JsonbDocuments.Serialize(gallery, DocumentsJsonContext.Default.Gallery);

        await Assert.That(json).IsEqualTo(GalleryJson);
    }

    [Test]
    public async Task ADocumentDeserializesThroughItsMetadata()
    {
        var gallery = JsonbDocuments.Deserialize(
            GalleryJson,
            DocumentsJsonContext.Default.Gallery,
            "galleries.pictures"
        );

        await Assert.That(gallery.Title).IsEqualTo("Trip");
        await Assert.That(gallery.Pictures.Count).IsEqualTo(2);
        await Assert.That(string.Join(",", gallery.Pictures[0].Sizes)).IsEqualTo("1,2,3");
    }

    [Test]
    public async Task TheJsonNullIsRefusedNamingTheColumn()
    {
        await Assert
            .That(() =>
                JsonbDocuments.Deserialize(
                    "null",
                    DocumentsJsonContext.Default.Gallery,
                    "galleries.pictures"
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("galleries.pictures")
            .And.WithMessageContaining("null");
    }

    [Test]
    public async Task TheJsonNullIsRefusedNamingTheColumnForAStructDocumentToo()
    {
        await Assert
            .That(() =>
                JsonbDocuments.Deserialize(
                    "null",
                    DocumentsJsonContext.Default.Coordinates,
                    "galleries.coordinates"
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("galleries.coordinates")
            .And.WithMessageContaining("null");
    }

    [Test]
    public async Task MalformedJsonPropagatesTheJsonException()
    {
        await Assert
            .That(() =>
                JsonbDocuments.Deserialize(
                    "{\"title\":",
                    DocumentsJsonContext.Default.Gallery,
                    "galleries.pictures"
                )
            )
            .Throws<JsonException>();
    }

    [Test]
    public async Task AnAbsentDocumentHasNoSnapshotText()
    {
        await Assert
            .That(
                JsonbDocuments.SerializeOrNull((Gallery?)null, DocumentsJsonContext.Default.Gallery)
            )
            .IsNull();
        await Assert
            .That(
                JsonbDocuments.SerializeOrNull(
                    (Coordinates?)null,
                    DocumentsJsonContext.Default.Coordinates
                )
            )
            .IsNull();
        await Assert
            .That(
                JsonbDocuments.SerializeOrNull(
                    SampleGallery(),
                    DocumentsJsonContext.Default.Gallery
                )
            )
            .IsEqualTo(GalleryJson);
        await Assert
            .That(
                JsonbDocuments.SerializeOrNull(
                    (Coordinates?)new Coordinates(1, 2),
                    DocumentsJsonContext.Default.Coordinates
                )
            )
            .IsEqualTo("""{"latitude":1,"longitude":2}""");
    }

    [Test]
    public async Task AClassDocumentReadsThroughTheRegistryWithTheTextGetter()
    {
        var conversions = Conversions(catalog =>
            catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.Gallery)
        );

        var reader = new ColumnReader(GalleryJson);

        var gallery = conversions.Read<Gallery>(reader, 0);

        await Assert.That(gallery.Title).IsEqualTo("Trip");
        await Assert.That(string.Join("|", reader.Calls)).IsEqualTo("GetString(0)");
    }

    [Test]
    public async Task AClassDocumentBindsAsJsonbAndItsNullAsATypedNull()
    {
        var conversions = Conversions(catalog =>
            catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.Gallery)
        );

        var binder = new RecordingBinder();

        conversions.Bind(binder.Sink(), SampleGallery());
        conversions.Bind<Gallery?>(binder.Sink(), null);

        await Assert
            .That(string.Join("|", binder.Calls))
            .IsEqualTo($"AddWithDatabaseType({GalleryJson},jsonb)|AddNullWithDatabaseType(jsonb)");
    }

    [Test]
    public async Task AStructDocumentAndItsNullableReadAndBindThroughTheRegistry()
    {
        var conversions = Conversions(catalog =>
            catalog.AddJsonbStructConversion(DocumentsJsonContext.Default.Coordinates)
        );

        var binder = new RecordingBinder();

        var present = conversions.Read<Coordinates>(
            new ColumnReader("""{"latitude":1,"longitude":2}"""),
            0
        );
        var lifted = conversions.Read<Coordinates?>(
            new ColumnReader("""{"latitude":3,"longitude":4}"""),
            0
        );
        var absent = conversions.Read<Coordinates?>(new ColumnReader(DBNull.Value), 0);

        conversions.Bind(binder.Sink(), new Coordinates(1, 2));
        conversions.BindNullable(binder.Sink(), (Coordinates?)null);

        await Assert.That(present).IsEqualTo(new Coordinates(1, 2));
        await Assert.That(lifted).IsEqualTo(new Coordinates(3, 4));
        await Assert.That(absent).IsNull();
        await Assert
            .That(string.Join("|", binder.Calls))
            .IsEqualTo(
                """AddWithDatabaseType({"latitude":1,"longitude":2},jsonb)|AddNullWithDatabaseType(jsonb)"""
            );
    }

    [Test]
    public async Task TheSameMetadataRegisteredTwiceIsOneClaim()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.Gallery);
            catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.Gallery);
        });

        await Assert
            .That(conversions.Read<Gallery>(new ColumnReader(GalleryJson), 0).Title)
            .IsEqualTo("Trip");
    }

    [Test]
    public async Task DifferentMetadataForOneDocumentTypeIsAmbiguous()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.Gallery);
            catalog.AddJsonbClassConversion(OtherDocumentsJsonContext.Default.Gallery);
        });

        await Assert
            .That(() => conversions.Read<Gallery>(new ColumnReader(GalleryJson), 0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous")
            .And.WithMessageContaining(nameof(DocumentsJsonContext))
            .And.WithMessageContaining(nameof(OtherDocumentsJsonContext));
    }

    [Test]
    public async Task AHandWrittenConverterForTheSameTypeIsAmbiguousWithTheMetadata()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.Gallery);
            catalog.AddClassConversion<Gallery, string, GalleryTextConverter>();
        });

        await Assert
            .That(() => conversions.Read<Gallery>(new ColumnReader(GalleryJson), 0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous")
            .And.WithMessageContaining(nameof(GalleryTextConverter));
    }

    [Test]
    public async Task ADocumentTypeThatIsAProviderTypeIsRejected()
    {
        var catalog = new MappingCatalog();

        await Assert
            .That(() => catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.String))
            .Throws<ArgumentException>()
            .WithMessageContaining("System.String")
            .And.WithMessageContaining("provider type");
    }

    [Test]
    public async Task TypesTheDriverOrTorporAlreadyBindsAreRejectedAsDocuments()
    {
        var catalog = new MappingCatalog();

        await Assert
            .That(() => catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.StringArray))
            .Throws<ArgumentException>()
            .WithMessageContaining("collection of a provider type");
        await Assert
            .That(() => catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.ListString))
            .Throws<ArgumentException>()
            .WithMessageContaining("collection of a provider type");
        await Assert
            .That(() =>
                catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.NullableInt32Array)
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("collection of a provider type");
        await Assert
            .That(() =>
                catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.ListNullableGuid)
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("collection of a provider type");
        await Assert
            .That(() => catalog.AddJsonbClassConversion(DocumentsJsonContext.Default.Object))
            .Throws<ArgumentException>()
            .WithMessageContaining("object");
        await Assert
            .That(() => catalog.AddJsonbStructConversion(DocumentsJsonContext.Default.DayOfWeek))
            .Throws<ArgumentException>()
            .WithMessageContaining("enum");
    }

    [Test]
    public async Task TheSameStructMetadataRegisteredTwiceIsOneClaim()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddJsonbStructConversion(DocumentsJsonContext.Default.Coordinates);
            catalog.AddJsonbStructConversion(DocumentsJsonContext.Default.Coordinates);
        });

        var json = """{"latitude":1,"longitude":2}""";

        await Assert
            .That(conversions.Read<Coordinates>(new ColumnReader(json), 0))
            .IsEqualTo(new Coordinates(1, 2));
        await Assert
            .That(conversions.Read<Coordinates?>(new ColumnReader(json), 0))
            .IsEqualTo(new Coordinates(1, 2));
    }

    [Test]
    public async Task ADocumentTypeNobodyRegisteredFallsThroughToTheDriversTypedRead()
    {
        var conversions = Conversions(_ => { });

        await Assert
            .That(() => conversions.Read<Gallery>(new ColumnReader(GalleryJson), 0))
            .Throws<InvalidCastException>();
    }

    private static Gallery SampleGallery() =>
        new()
        {
            Title = "Trip",
            Pictures =
            [
                new Picture { File = "a.png", Sizes = [1, 2, 3] },
                new Picture { File = "b.png", Sizes = [] },
            ],
        };

    private static ValueConversions Conversions(Action<MappingCatalog> register)
    {
        var catalog = new MappingCatalog();

        register(catalog);

        return catalog.BuildConversions();
    }

    private sealed class GalleryTextConverter : IValueConverter<Gallery, string>
    {
        public static string ToProvider(Gallery value) => value.Title;

        public static Gallery FromProvider(string value) => new() { Title = value };
    }
}
