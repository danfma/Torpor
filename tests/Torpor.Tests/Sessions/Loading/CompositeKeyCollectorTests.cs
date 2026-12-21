using System;
using System.Data;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Tests.Conversion.Fakes;

namespace Torpor.Tests.Sessions.Loading;

/// <summary>Batches of composite keys (ADR-0026, Decision 5): one typed array per leaf, and slots found from every leaf.</summary>
public sealed class CompositeKeyCollectorTests
{
    private static readonly Guid Tenant = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid OtherTenant = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly KeyColumns Columns = KeyColumns.Of("tenant_id", "code");

    [Test]
    public async Task BindsOneArrayPerLeafInKeyOrder()
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder, width: 2);

        BindKey(collector, Tenant, "a");
        BindKey(collector, Tenant, "b");
        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(2);
        await Assert.That(binder.Calls).Count().IsEqualTo(2);
        await Assert.That(binder.Calls[0]).IsEqualTo($"AddArray<Guid>({Tenant},{Tenant})");
        await Assert.That(binder.Calls[1]).IsEqualTo("AddArray<String>(a,b)");
    }

    [Test]
    public async Task TheSameLocalIdInTwoTenantsAreTwoKeys()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, Tenant, "a");
        BindKey(collector, OtherTenant, "a");

        await Assert.That(collector.Count).IsEqualTo(2);
    }

    [Test]
    public async Task FindsTheSlotOfARowByEveryLeaf()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, Tenant, "a");
        BindKey(collector, OtherTenant, "a");
        BindKey(collector, Tenant, "b");

        using var reader = Rows((OtherTenant, "a"), (Tenant, "b"), (Tenant, "a"));

        collector.Keys.ReadKeysFrom(reader, Columns);

        await Assert.That(collector.Keys.SlotOf(reader)).IsEqualTo(1);
        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader)).IsEqualTo(2);
        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader)).IsEqualTo(0);
    }

    [Test]
    public async Task ARowOfAnotherKeyIsRefused()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, Tenant, "a");

        using var reader = Rows((OtherTenant, "a"));

        collector.Keys.ReadKeysFrom(reader, Columns);

        await Assert
            .That(() => collector.Keys.SlotOf(reader))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("not asked for");
    }

    [Test]
    public async Task RefusesAKeyThatBindsFewerValuesThanTheKeyColumns()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        collector.Sink().Add(Tenant);

        await Assert
            .That(() => collector.EndKey())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("binds 1 value");
    }

    [Test]
    public async Task RefusesAKeyThatBindsMoreValuesThanTheKeyColumns()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);
        var sink = collector.Sink();

        sink.Add(Tenant);
        sink.Add("a");

        await Assert.That(() => sink.Add("b")).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task RefusesANullLeafAndARepeatedKey()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        await Assert
            .That(() => collector.Sink().AddNull<Guid>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("every column");

        BindKey(collector, Tenant, "a");

        await Assert
            .That(() => BindKey(collector, Tenant, "a"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task RefusesALaterKeyOfOtherProviderTypes()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, Tenant, "a");

        await Assert.That(() => BindKey(collector, Tenant, 5)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task KeysWhoseHashesCollideKeepTheirOwnSlots()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, new Colliding(1), "a");
        BindKey(collector, new Colliding(2), "a");
        BindKey(collector, new Colliding(1), "b");

        var table = new DataTable();

        table.Columns.Add("tenant_id", typeof(Colliding));
        table.Columns.Add("code", typeof(string));
        table.Rows.Add(new Colliding(2), "a");
        table.Rows.Add(new Colliding(1), "b");
        table.Rows.Add(new Colliding(1), "a");

        using var reader = table.CreateDataReader();

        collector.Keys.ReadKeysFrom(reader, Columns);
        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader)).IsEqualTo(1);
        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader)).IsEqualTo(2);
        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader)).IsEqualTo(0);
        await Assert
            .That(() => BindKey(collector, new Colliding(2), "a"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("same provider values");
    }

    [Test]
    public async Task ARefusedKeyLeavesTheBatchAsItWas()
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder, width: 2);

        BindKey(collector, Tenant, "a");

        await Assert
            .That(() => BindKey(collector, Tenant, "a"))
            .Throws<InvalidOperationException>();

        collector.Sink().Add(OtherTenant);

        await Assert.That(() => collector.EndKey()).Throws<InvalidOperationException>();

        BindKey(collector, OtherTenant, "b");
        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(2);
        await Assert.That(binder.Calls[0]).IsEqualTo($"AddArray<Guid>({Tenant},{OtherTenant})");
        await Assert.That(binder.Calls[1]).IsEqualTo("AddArray<String>(a,b)");
    }

    [Test]
    public async Task ANullSecondLeafDropsTheWholeKey()
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder, width: 2);
        var sink = collector.Sink();

        sink.Add(Tenant);

        await Assert.That(() => sink.AddNull<string>()).Throws<InvalidOperationException>();

        BindKey(collector, OtherTenant, "b");
        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(1);
        await Assert.That(binder.Calls[0]).IsEqualTo($"AddArray<Guid>({OtherTenant})");
        await Assert.That(binder.Calls[1]).IsEqualTo("AddArray<String>(b)");
    }

    [Test]
    public async Task RefusesADatabaseTypedLeafUnlessExplicitlyEnabled()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);
        var sink = collector.Sink();

        await Assert
            .That(() => sink.AddWithDatabaseType("Calm", "mood"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("only accepted for composite-key leaves");
    }

    [Test]
    public async Task CollectsDatabaseTypedLeavesAsStringsWhenEnabled()
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder, width: 2, allowDatabaseTypes: true);
        var first = collector.Sink();

        first.AddWithDatabaseType("Calm", "mood");
        first.Add(1);
        collector.EndKey();

        var second = collector.Sink();

        second.AddWithDatabaseType("Focused", "mood");
        second.Add(2);
        collector.EndKey();

        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(2);
        await Assert.That(binder.Calls).Count().IsEqualTo(2);
        await Assert.That(binder.Calls[0]).IsEqualTo("AddArray<String>(Calm,Focused)");
        await Assert.That(binder.Calls[1]).IsEqualTo("AddArray<Int32>(1,2)");
    }

    [Test]
    public async Task DatabaseTypedLeavesReadViaGetStringAndRefuseMixingWithPlainStrings()
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder, width: 2, allowDatabaseTypes: true);
        var first = collector.Sink();

        first.AddWithDatabaseType("Calm", "mood");
        first.Add(1);
        collector.EndKey();

        var second = collector.Sink();

        second.AddWithDatabaseType("Focused", "mood");
        second.Add(2);
        collector.EndKey();

        var mixed = collector.Sink();

        await Assert
            .That(() => mixed.Add("Calm"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("more than one provider type");

        var plainFirst = new KeyCollector(
            new RecordingBinder(),
            width: 2,
            allowDatabaseTypes: true
        );

        var plainSink = plainFirst.Sink();

        plainSink.Add("Calm");
        plainSink.Add(1);
        plainFirst.EndKey();

        await Assert
            .That(() => plainFirst.Sink().AddWithDatabaseType("Focused", "mood"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("more than one provider type");

        using var reader = new GetStringOnlyReader(("Focused", 2), ("Calm", 1));

        collector.Keys.ReadKeysFrom(reader, KeyColumns.Of("mood", "seq"));

        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader)).IsEqualTo(1);
        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader)).IsEqualTo(0);
    }

    [Test]
    public async Task RejectsNullDatabaseTypedLeafEvenWhenEnabled()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2, allowDatabaseTypes: true);

        await Assert
            .That(() => collector.Sink().AddWithDatabaseType(null!, "mood"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("every column");

        await Assert
            .That(() => collector.Sink().AddNullWithDatabaseType("mood"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("every column");
    }

    [Test]
    public async Task RefusesDatabaseTypedFlagForSingleColumnKey()
    {
        await Assert
            .That(() => new KeyCollector(new RecordingBinder(), width: 1, allowDatabaseTypes: true))
            .Throws<ArgumentException>();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsEmptyDatabaseTypeName(string? databaseType)
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder, width: 2, allowDatabaseTypes: true);
        var sink = collector.Sink();

        sink.Add(Tenant);

        await Assert
            .That(() => sink.AddWithDatabaseType("Calm", databaseType!))
            .Throws<ArgumentException>();

        await Assert.That(collector.Count).IsEqualTo(0);

        BindKey(collector, OtherTenant, "b");
        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(1);
        await Assert.That(binder.Calls[0]).IsEqualTo($"AddArray<Guid>({OtherTenant})");
        await Assert.That(binder.Calls[1]).IsEqualTo("AddArray<String>(b)");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsEmptyDatabaseTypeNameForNullValue(string? databaseType)
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder, width: 2, allowDatabaseTypes: true);
        var sink = collector.Sink();

        sink.Add(Tenant);

        await Assert
            .That(() => sink.AddNullWithDatabaseType(databaseType!))
            .Throws<ArgumentException>();

        await Assert.That(collector.Count).IsEqualTo(0);

        BindKey(collector, OtherTenant, "b");
        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(1);
        await Assert.That(binder.Calls[0]).IsEqualTo($"AddArray<Guid>({OtherTenant})");
        await Assert.That(binder.Calls[1]).IsEqualTo("AddArray<String>(b)");
    }

    private static void BindKey<TFirst, TSecond>(
        KeyCollector collector,
        TFirst first,
        TSecond second
    )
        where TFirst : notnull
        where TSecond : notnull
    {
        var sink = collector.Sink();

        sink.Add(first);
        sink.Add(second);
        collector.EndKey();
    }

    private static DataTableReader Rows(params (Guid Tenant, string Code)[] rows)
    {
        var table = new DataTable();

        table.Columns.Add("tenant_id", typeof(Guid));
        table.Columns.Add("code", typeof(string));

        foreach (var (tenant, code) in rows)
        {
            table.Rows.Add(tenant, code);
        }

        var reader = table.CreateDataReader();

        reader.Read();

        return reader;
    }

    /// <summary>A provider value whose every instance has the same hash, so keys collide on purpose.</summary>
    private readonly record struct Colliding(int Value)
    {
        public override int GetHashCode() => 42;
    }

    /// <summary>
    /// Simulates an unmapped native-enum column: <see cref="GetFieldValue{T}(int)"/> throws
    /// <see cref="InvalidCastException"/> for <see cref="string"/> while <see cref="GetString(int)"/>
    /// returns the label (ADR-0021, Decision 2).
    /// </summary>
    private sealed class GetStringOnlyReader(params (string Mood, int Seq)[] rows)
        : System.Data.Common.DbDataReader
    {
        private int _index = -1;

        public override int FieldCount => 2;

        public override int Depth => 0;

        public override bool HasRows => rows.Length > 0;

        public override bool IsClosed => false;

        public override int RecordsAffected => -1;

        public override object this[int ordinal] => GetValue(ordinal);

        public override object this[string name] => throw new NotSupportedException();

        public override bool Read()
        {
            if (_index + 1 >= rows.Length)
            {
                return false;
            }

            _index++;

            return true;
        }

        public override bool NextResult() => false;

        public override int GetOrdinal(string name) => name == "mood" ? 0 : 1;

        public override string GetString(int ordinal) =>
            ordinal == 0 ? rows[_index].Mood : throw new NotSupportedException();

        public override int GetInt32(int ordinal) =>
            ordinal == 1 ? rows[_index].Seq : throw new NotSupportedException();

        public override T GetFieldValue<T>(int ordinal) =>
            typeof(T) == typeof(string)
                ? throw new InvalidCastException(
                    "Unmapped enum cannot be read via GetFieldValue<string>."
                )
            : ordinal == 1 && typeof(T) == typeof(int) ? (T)(object)rows[_index].Seq
            : throw new NotSupportedException();

        public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

        public override byte GetByte(int ordinal) => throw new NotSupportedException();

        public override long GetBytes(
            int ordinal,
            long dataOffset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => throw new NotSupportedException();

        public override long GetChars(
            int ordinal,
            long dataOffset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => throw new NotSupportedException();

        public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();

        public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

        public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

        public override double GetDouble(int ordinal) => throw new NotSupportedException();

        public override Type GetFieldType(int ordinal) =>
            ordinal == 0 ? typeof(string) : typeof(int);

        public override float GetFloat(int ordinal) => throw new NotSupportedException();

        public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

        public override short GetInt16(int ordinal) => throw new NotSupportedException();

        public override long GetInt64(int ordinal) => throw new NotSupportedException();

        public override string GetName(int ordinal) => ordinal == 0 ? "mood" : "seq";

        public override object GetValue(int ordinal) =>
            ordinal == 0 ? rows[_index].Mood : rows[_index].Seq;

        public override int GetValues(object[] values) => throw new NotSupportedException();

        public override bool IsDBNull(int ordinal) => false;

        public override System.Collections.IEnumerator GetEnumerator() =>
            throw new NotSupportedException();
    }
}
