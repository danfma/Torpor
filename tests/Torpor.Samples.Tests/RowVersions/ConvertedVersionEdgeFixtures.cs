using System;
using System.Threading;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.RowVersions;

public readonly record struct CappedRevision(int Value);

public sealed class CappedRevisionConverter : IValueConverter<CappedRevision, int>
{
    public static int ToProvider(CappedRevision value) => value.Value;

    public static CappedRevision FromProvider(int value)
    {
        if (value >= 3)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Revision cannot reach 3.");
        }

        return new(value);
    }
}

public sealed class CappedNote
{
    private CappedRevision _version;

    private CappedNote() { }

    public CappedNote(Guid id, string body, CappedRevision version)
    {
        Id = id;
        Body = body;
        _version = version;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public CappedRevision Version => _version;

    public void Edit(string body) => Body = body;
}

public sealed class CappedNoteMapping : ClassMapping<CappedNote>
{
    public CappedNoteMapping()
    {
        Table("capped_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<CappedRevision>("_version").ConvertedBy<CappedRevisionConverter, int>();
    }
}

public readonly record struct RejectSeedRevision(int Value);

public sealed class RejectSeedConverter : IValueConverter<RejectSeedRevision, int>
{
    public static int ToProvider(RejectSeedRevision value) => value.Value;

    public static RejectSeedRevision FromProvider(int value)
    {
        if (value == 1)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Seed 1 is rejected.");
        }

        return new(value);
    }
}

public sealed class RejectSeedNote
{
    private RejectSeedRevision? _version;

    private RejectSeedNote() { }

    public RejectSeedNote(Guid id, string body, RejectSeedRevision? version = null)
    {
        Id = id;
        Body = body;
        _version = version;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public RejectSeedRevision? Version => _version;
}

public sealed class RejectSeedNoteMapping : ClassMapping<RejectSeedNote>
{
    public RejectSeedNoteMapping()
    {
        Table("reject_seed_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<RejectSeedRevision?>("_version")
            .ConvertedBy<RejectSeedConverter, RejectSeedRevision, int>();
    }
}

public readonly record struct CappedXmin(uint Value);

public sealed class CappedXminConverter : IValueConverter<CappedXmin, uint>
{
    public static uint ToProvider(CappedXmin value) => value.Value;

    public static CappedXmin FromProvider(uint value)
    {
        if (value >= 4_000_000_000u)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Generated xmin out of accepted range."
            );
        }

        return new(value);
    }
}

public sealed class CappedXminNote
{
    private CappedXmin? _version;

    private CappedXminNote() { }

    public CappedXminNote(Guid id, string body)
    {
        Id = id;
        Body = body;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public CappedXmin? Version => _version;
}

public sealed class CappedXminNoteMapping : ClassMapping<CappedXminNote>
{
    public CappedXminNoteMapping()
    {
        Table("capped_xmin_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<CappedXmin?>("_version")
            .Column("xmin")
            .Generated(VersionGeneration.Always)
            .ConvertedBy<CappedXminConverter, CappedXmin, uint>();
    }
}

public readonly record struct FlakyRevision(int Value);

public sealed class FlakyRevisionConverter : IValueConverter<FlakyRevision, int>
{
    private sealed class ArmedFailure(int remaining, bool throwOutOfMemory)
    {
        public int Remaining = remaining;
        public bool ThrowOutOfMemory { get; } = throwOutOfMemory;
    }

    private static readonly AsyncLocal<ArmedFailure?> FailOnCall = new();

    public static void ArmFailureOnCall(int callNumber) =>
        FailOnCall.Value = new ArmedFailure(callNumber, throwOutOfMemory: false);

    public static void ArmOutOfMemoryOnCall(int callNumber) =>
        FailOnCall.Value = new ArmedFailure(callNumber, throwOutOfMemory: true);

    public static void Disarm() => FailOnCall.Value = null;

    public static int ToProvider(FlakyRevision value) => value.Value;

    public static FlakyRevision FromProvider(int value)
    {
        if (FailOnCall.Value is { Remaining: > 0 } state)
        {
            state.Remaining--;

            if (state.Remaining == 0)
            {
                if (state.ThrowOutOfMemory)
                {
                    // Simulates an unwrappable runtime failure to verify the session's discard path.
#pragma warning disable CA2201
                    throw new OutOfMemoryException("simulated out-of-memory failure");
#pragma warning restore CA2201
                }

                throw new InvalidOperationException("non-deterministic failure");
            }
        }

        return new(value);
    }
}

public sealed class FlakyNote
{
    private FlakyRevision _version;

    private FlakyNote() { }

    public FlakyNote(Guid id, string body, FlakyRevision version)
    {
        Id = id;
        Body = body;
        _version = version;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public FlakyRevision Version => _version;

    public void Edit(string body) => Body = body;
}

public sealed class FlakyNoteMapping : ClassMapping<FlakyNote>
{
    public FlakyNoteMapping()
    {
        Table("flaky_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<FlakyRevision>("_version").ConvertedBy<FlakyRevisionConverter, int>();
    }
}

public struct ByteArrayVersion
{
    public byte[] Bytes { get; init; }
}

public sealed class ByteArrayVersionConverter : IValueConverter<ByteArrayVersion, int>
{
    public static int ToProvider(ByteArrayVersion value) => BitConverter.ToInt32(value.Bytes, 0);

    public static ByteArrayVersion FromProvider(int value) =>
        new() { Bytes = BitConverter.GetBytes(value) };
}

public sealed class ByteVersionNote
{
    private ByteArrayVersion _version;

    private ByteVersionNote() { }

    public ByteVersionNote(Guid id, string body, ByteArrayVersion version)
    {
        Id = id;
        Body = body;
        _version = version;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public ByteArrayVersion Version => _version;
}

public sealed class ByteVersionNoteMapping : ClassMapping<ByteVersionNote>
{
    public ByteVersionNoteMapping()
    {
        Table("byte_version_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<ByteArrayVersion>("_version").ConvertedBy<ByteArrayVersionConverter, int>();
    }
}

public readonly record struct StaleXmin(uint Value);

public sealed class StaleXminConverter : IValueConverter<StaleXmin, uint>
{
    public static uint ToProvider(StaleXmin value) => value.Value;

    public static StaleXmin FromProvider(uint value) =>
        throw new Torpor.Sessions.StaleObjectStateException(typeof(StaleXminNote), Guid.Empty);
}

public sealed class StaleXminNote
{
    private StaleXmin? _version;

    private StaleXminNote() { }

    public StaleXminNote(Guid id, string body)
    {
        Id = id;
        Body = body;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public StaleXmin? Version => _version;
}

public sealed class StaleXminNoteMapping : ClassMapping<StaleXminNote>
{
    public StaleXminNoteMapping()
    {
        Table("stale_xmin_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<StaleXmin?>("_version")
            .Column("xmin")
            .Generated(VersionGeneration.Always)
            .ConvertedBy<StaleXminConverter, StaleXmin, uint>();
    }
}

public readonly record struct OomXmin(uint Value);

public sealed class OomXminConverter : IValueConverter<OomXmin, uint>
{
    public static uint ToProvider(OomXmin value) => value.Value;

    // Simulates an unwrappable runtime failure to verify the session's discard path.
#pragma warning disable CA2201
    public static OomXmin FromProvider(uint value) =>
        throw new OutOfMemoryException("simulated out-of-memory xmin failure");
#pragma warning restore CA2201
}

public sealed class OomXminNote
{
    private OomXmin? _version;

    private OomXminNote() { }

    public OomXminNote(Guid id, string body)
    {
        Id = id;
        Body = body;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public OomXmin? Version => _version;
}

public sealed class OomXminNoteMapping : ClassMapping<OomXminNote>
{
    public OomXminNoteMapping()
    {
        Table("oom_xmin_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<OomXmin?>("_version")
            .Column("xmin")
            .Generated(VersionGeneration.Always)
            .ConvertedBy<OomXminConverter, OomXmin, uint>();
    }
}
