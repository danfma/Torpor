using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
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

    [Test]
    public async Task CaptureAndMatchesHandleNullNonNullMutationAndRevert()
    {
        var gallery = SampleGallery();
        var captured = JsonbDocuments.Capture(gallery, DocumentsJsonContext.Default.Gallery);

        var nullSnapshot = JsonbDocuments.CaptureOrNull(
            (Gallery?)null,
            DocumentsJsonContext.Default.Gallery
        );

        await Assert.That(nullSnapshot).IsEqualTo(default(JsonbSnapshot));
        await Assert
            .That(
                JsonbDocuments.MatchesOrNull(
                    (Gallery?)null,
                    DocumentsJsonContext.Default.Gallery,
                    nullSnapshot
                )
            )
            .IsTrue();
        await Assert
            .That(
                JsonbDocuments.MatchesOrNull(
                    gallery,
                    DocumentsJsonContext.Default.Gallery,
                    nullSnapshot
                )
            )
            .IsFalse();
        await Assert
            .That(
                JsonbDocuments.MatchesOrNull(
                    (Gallery?)null,
                    DocumentsJsonContext.Default.Gallery,
                    captured
                )
            )
            .IsFalse();
        await Assert
            .That(JsonbDocuments.Matches(gallery, DocumentsJsonContext.Default.Gallery, default))
            .IsFalse();
        await Assert
            .That(JsonbDocuments.Matches(gallery, DocumentsJsonContext.Default.Gallery, captured))
            .IsTrue();

        gallery.Pictures[0].Sizes[0] = 99;

        await Assert
            .That(JsonbDocuments.Matches(gallery, DocumentsJsonContext.Default.Gallery, captured))
            .IsFalse();

        gallery.Pictures[0].Sizes[0] = 1;

        await Assert
            .That(JsonbDocuments.Matches(gallery, DocumentsJsonContext.Default.Gallery, captured))
            .IsTrue();
    }

    [Test]
    public async Task CaptureAndMatchesHandleStructAndNullableStructDocuments()
    {
        var coordinates = new Coordinates(1, 2);

        var snapshot = JsonbDocuments.Capture(
            coordinates,
            DocumentsJsonContext.Default.Coordinates
        );

        var absent = JsonbDocuments.CaptureOrNull(
            (Coordinates?)null,
            DocumentsJsonContext.Default.Coordinates
        );

        var present = JsonbDocuments.CaptureOrNull(
            (Coordinates?)coordinates,
            DocumentsJsonContext.Default.Coordinates
        );

        var emptyBytes = new JsonbSnapshot([]);

        await Assert.That(absent).IsEqualTo(default(JsonbSnapshot));
        await Assert.That(emptyBytes != default).IsTrue();
        await Assert.That(emptyBytes.Equals(default)).IsFalse();
        await Assert.That(present).IsEqualTo(snapshot);
        await Assert.That(present.Equals((object)snapshot)).IsTrue();
        await Assert.That(present.Equals((object)absent)).IsFalse();
        await Assert.That(present.Equals("not a snapshot")).IsFalse();
        await Assert.That(present.Equals(null)).IsFalse();
        await Assert.That(present.GetHashCode()).IsEqualTo(snapshot.GetHashCode());
        await Assert.That(absent == default).IsTrue();
        await Assert.That(present != absent).IsTrue();
        await Assert
            .That(
                JsonbDocuments.Matches(
                    coordinates,
                    DocumentsJsonContext.Default.Coordinates,
                    snapshot
                )
            )
            .IsTrue();
        await Assert
            .That(
                JsonbDocuments.Matches(
                    new Coordinates(1, 3),
                    DocumentsJsonContext.Default.Coordinates,
                    snapshot
                )
            )
            .IsFalse();
        await Assert
            .That(
                JsonbDocuments.MatchesOrNull(
                    (Coordinates?)null,
                    DocumentsJsonContext.Default.Coordinates,
                    absent
                )
            )
            .IsTrue();
        await Assert
            .That(
                JsonbDocuments.MatchesOrNull(
                    (Coordinates?)coordinates,
                    DocumentsJsonContext.Default.Coordinates,
                    absent
                )
            )
            .IsFalse();
        await Assert
            .That(
                JsonbDocuments.MatchesOrNull(
                    (Coordinates?)null,
                    DocumentsJsonContext.Default.Coordinates,
                    present
                )
            )
            .IsFalse();
        await Assert
            .That(
                JsonbDocuments.MatchesOrNull(
                    (Coordinates?)coordinates,
                    DocumentsJsonContext.Default.Coordinates,
                    present
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task AnOversizedDocumentComparesCorrectlyAndIsNotRetainedPerThread()
    {
        // Execute all [ThreadStatic] capacity checks synchronously on one thread before any await.
        var small = SampleGallery();
        var smallSnapshot = JsonbDocuments.Capture(small, DocumentsJsonContext.Default.Gallery);

        var smallMatches = JsonbDocuments.Matches(
            small,
            DocumentsJsonContext.Default.Gallery,
            smallSnapshot
        );

        var warmedCapacity = JsonbDocuments.RetainedBufferCapacityForTests;

        var large = new Gallery { Title = new string('x', 80 * 1024) };
        var largeSnapshot = JsonbDocuments.Capture(large, DocumentsJsonContext.Default.Gallery);
        var capacityAfterLargeCapture = JsonbDocuments.RetainedBufferCapacityForTests;

        var largeMatchesInitial = JsonbDocuments.Matches(
            large,
            DocumentsJsonContext.Default.Gallery,
            largeSnapshot
        );

        large.Title = new string('y', 80 * 1024);

        var largeMatchesMutated = JsonbDocuments.Matches(
            large,
            DocumentsJsonContext.Default.Gallery,
            largeSnapshot
        );

        large.Title = new string('x', 80 * 1024);

        var largeMatchesReverted = JsonbDocuments.Matches(
            large,
            DocumentsJsonContext.Default.Gallery,
            largeSnapshot
        );

        var capacityAfterLargeMatches = JsonbDocuments.RetainedBufferCapacityForTests;

        await Assert.That(smallMatches).IsTrue();
        await Assert.That(warmedCapacity).IsGreaterThan(0);
        await Assert.That(warmedCapacity).IsLessThanOrEqualTo(65536);
        await Assert.That(capacityAfterLargeCapture).IsEqualTo(0);
        await Assert.That(largeMatchesInitial).IsTrue();
        await Assert.That(largeMatchesMutated).IsFalse();
        await Assert.That(largeMatchesReverted).IsTrue();
        await Assert.That(capacityAfterLargeMatches).IsEqualTo(0);
    }

    [Test]
    public async Task ReentrantConverterCallsDoNotCorruptTheOuterBuffer()
    {
        var inner = SampleGallery();
        var innerSnapshot = JsonbDocuments.Capture(inner, DocumentsJsonContext.Default.Gallery);
        var options = new JsonSerializerOptions { TypeInfoResolver = DocumentsJsonContext.Default };

        var typeInfo = JsonMetadataServices.CreateValueInfo<ReentrantEnvelope>(
            options,
            new ReentrantEnvelopeConverter()
        );

        var envelope = new ReentrantEnvelope("outer", inner, innerSnapshot);
        var snapshot = JsonbDocuments.Capture(envelope, typeInfo);

        await Assert.That(JsonbDocuments.Matches(envelope, typeInfo, snapshot)).IsTrue();

        inner.Title = "changed";

        await Assert.That(JsonbDocuments.Matches(envelope, typeInfo, snapshot)).IsFalse();

        inner.Title = "Trip";

        await Assert.That(JsonbDocuments.Matches(envelope, typeInfo, snapshot)).IsTrue();
    }

    [Test]
    public async Task AThrowingConverterLeavesTheScratchWriterReusable()
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = DocumentsJsonContext.Default };

        var failing = JsonMetadataServices.CreateValueInfo<ThrowingPayload>(
            options,
            new ThrowingPayloadConverter(oversized: false)
        );

        var oversizedFailing = JsonMetadataServices.CreateValueInfo<ThrowingPayload>(
            options,
            new ThrowingPayloadConverter(oversized: true)
        );

        var gallery = SampleGallery();
        var snapshot = JsonbDocuments.Capture(gallery, DocumentsJsonContext.Default.Gallery);
        Exception? oversizedError = null;

        try
        {
            JsonbDocuments.Capture(new ThrowingPayload(), oversizedFailing);
        }
        catch (InvalidOperationException exception)
        {
            oversizedError = exception;
        }

        // Capture [ThreadStatic] capacity synchronously before any await.
        var capacityAfterOversizedThrow = JsonbDocuments.RetainedBufferCapacityForTests;

        var matchesAfterOversizedThrow = JsonbDocuments.Matches(
            gallery,
            DocumentsJsonContext.Default.Gallery,
            snapshot
        );

        await Assert
            .That(() => JsonbDocuments.Capture(new ThrowingPayload(), failing))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("boom");
        await Assert
            .That(() => JsonbDocuments.Matches(new ThrowingPayload(), failing, snapshot))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("boom");
        await Assert.That(oversizedError).IsNotNull();
        await Assert.That(oversizedError!.Message).Contains("boom");
        await Assert.That(capacityAfterOversizedThrow).IsEqualTo(0);
        await Assert.That(matchesAfterOversizedThrow).IsTrue();
        await Assert
            .That(JsonbDocuments.Matches(gallery, DocumentsJsonContext.Default.Gallery, snapshot))
            .IsTrue();
    }

    [Test]
    public async Task SnapshotSerializationMatchesSerializeAcrossWriterOptions()
    {
        var value = new Coordinates(10, 20);
        var gallery = SampleGallery();

        var indentedOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            TypeInfoResolver = DocumentsJsonContext.Default,
        };

        var customIndentOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            IndentCharacter = '\t',
            IndentSize = 1,
            NewLine = "\r\n",
            TypeInfoResolver = DocumentsJsonContext.Default,
        };

        var relaxedOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = DocumentsJsonContext.Default,
        };

        var shallowOptions = new JsonSerializerOptions
        {
            MaxDepth = 1,
            TypeInfoResolver = DocumentsJsonContext.Default,
        };

        var indentedTypeInfo = JsonMetadataServices.CreateValueInfo<Coordinates>(
            indentedOptions,
            new CoordinatesJsonConverter()
        );

        var customIndentTypeInfo = JsonMetadataServices.CreateValueInfo<Coordinates>(
            customIndentOptions,
            new CoordinatesJsonConverter()
        );

        var relaxedTypeInfo = JsonMetadataServices.CreateValueInfo<string>(
            relaxedOptions,
            new EscapedTextConverter()
        );

        var shallowTypeInfo = JsonMetadataServices.CreateValueInfo<string>(
            shallowOptions,
            new NestedObjectConverter()
        );

        var defaultSnap = JsonbDocuments.Capture(value, DocumentsJsonContext.Default.Coordinates);
        var indentedSnap = JsonbDocuments.Capture(value, indentedTypeInfo);
        var customIndentSnap = JsonbDocuments.Capture(value, customIndentTypeInfo);
        var relaxedSnap = JsonbDocuments.Capture("a+b", relaxedTypeInfo);

        await Assert
            .That(Encoding.UTF8.GetString(defaultSnap.Utf8!))
            .IsEqualTo(JsonbDocuments.Serialize(value, DocumentsJsonContext.Default.Coordinates));
        await Assert
            .That(Encoding.UTF8.GetString(indentedSnap.Utf8!))
            .IsEqualTo(JsonbDocuments.Serialize(value, indentedTypeInfo))
            .And.Contains("\n  \"latitude\": 10");
        await Assert
            .That(Encoding.UTF8.GetString(customIndentSnap.Utf8!))
            .IsEqualTo(JsonbDocuments.Serialize(value, customIndentTypeInfo))
            .And.IsEqualTo("{\r\n\t\"latitude\": 10,\r\n\t\"longitude\": 20\r\n}");
        await Assert
            .That(Encoding.UTF8.GetString(relaxedSnap.Utf8!))
            .IsEqualTo(JsonbDocuments.Serialize("a+b", relaxedTypeInfo))
            .And.IsEqualTo("\"a+b\"");
        await Assert
            .That(() => JsonbDocuments.Capture("deep", shallowTypeInfo))
            .Throws<JsonException>()
            .WithInnerException()
            .WithMessageContaining("maximum allowed depth of 1");
        await Assert
            .That(
                JsonbDocuments.Matches(value, DocumentsJsonContext.Default.Coordinates, defaultSnap)
            )
            .IsTrue();
        await Assert.That(JsonbDocuments.Matches(value, indentedTypeInfo, indentedSnap)).IsTrue();
        await Assert
            .That(JsonbDocuments.Matches(value, customIndentTypeInfo, customIndentSnap))
            .IsTrue();
        await Assert.That(JsonbDocuments.Matches("a+b", relaxedTypeInfo, relaxedSnap)).IsTrue();
        await Assert
            .That(
                JsonbDocuments.Matches(
                    gallery,
                    DocumentsJsonContext.Default.Gallery,
                    JsonbDocuments.Capture(gallery, DocumentsJsonContext.Default.Gallery)
                )
            )
            .IsTrue();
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

    private sealed record ReentrantEnvelope(string Tag, Gallery Inner, JsonbSnapshot InnerSnapshot);

    private sealed class ReentrantEnvelopeConverter : JsonConverter<ReentrantEnvelope>
    {
        public override ReentrantEnvelope Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => throw new NotSupportedException();

        public override void Write(
            Utf8JsonWriter writer,
            ReentrantEnvelope value,
            JsonSerializerOptions options
        )
        {
            var matches = JsonbDocuments.Matches(
                value.Inner,
                DocumentsJsonContext.Default.Gallery,
                value.InnerSnapshot
            );

            var innerCapture = JsonbDocuments.Capture(
                value.Inner,
                DocumentsJsonContext.Default.Gallery
            );

            writer.WriteStartObject();
            writer.WriteString("tag", value.Tag);
            writer.WriteBoolean("innerMatches", matches);
            writer.WriteNumber("innerLength", innerCapture.Utf8!.Length);
            writer.WriteEndObject();
        }
    }

    private sealed record ThrowingPayload;

    private sealed class ThrowingPayloadConverter(bool oversized) : JsonConverter<ThrowingPayload>
    {
        public override ThrowingPayload Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => throw new NotSupportedException();

        public override void Write(
            Utf8JsonWriter writer,
            ThrowingPayload value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();

            if (oversized)
            {
                writer.WriteString("padding", new string('z', 80 * 1024));
            }

            writer.WritePropertyName("broken");

            throw new InvalidOperationException("boom");
        }
    }

    private sealed class EscapedTextConverter : JsonConverter<string>
    {
        public override string Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => throw new NotSupportedException();

        public override void Write(
            Utf8JsonWriter writer,
            string value,
            JsonSerializerOptions options
        ) => writer.WriteStringValue(value);
    }

    private sealed class CoordinatesJsonConverter : JsonConverter<Coordinates>
    {
        public override Coordinates Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => throw new NotSupportedException();

        public override void Write(
            Utf8JsonWriter writer,
            Coordinates value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            writer.WriteNumber("latitude", value.Latitude);
            writer.WriteNumber("longitude", value.Longitude);
            writer.WriteEndObject();
        }
    }

    private sealed class NestedObjectConverter : JsonConverter<string>
    {
        public override string Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => throw new NotSupportedException();

        public override void Write(
            Utf8JsonWriter writer,
            string value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            writer.WritePropertyName(value);
            writer.WriteStartObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
    }
}
