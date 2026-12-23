using System;
using System.Collections;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sql.Binding;

public sealed class ParameterSinkTests
{
    [Test]
    public async Task RejectsNullParameters()
    {
        await Assert
            .That(() => new ParameterSink(null!, new NoopBinder()))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsANullBinder()
    {
        await Assert
            .That(() => new ParameterSink(new NoopParameters(), null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ForwardsValuesAndNullsToTheBinder()
    {
        var binder = new NoopBinder();
        var sink = new ParameterSink(new NoopParameters(), binder);

        sink.Add(5);
        sink.AddNull<string>();

        await Assert.That(binder.Calls).IsEqualTo("Add:Int32,AddNull:String");
    }

    [Test]
    public async Task ForwardsDatabaseTypedValuesAndNullsToTheBinder()
    {
        var binder = new NoopBinder();
        var sink = new ParameterSink(new NoopParameters(), binder);

        sink.AddWithDatabaseType("Draft", "order_status");
        sink.AddNullWithDatabaseType("order_status");

        await Assert
            .That(binder.Calls)
            .IsEqualTo(
                "AddWithDatabaseType:Draft:order_status,AddNullWithDatabaseType:order_status"
            );
    }

    private sealed class NoopBinder : IParameterBinder
    {
        private string _calls = "";

        public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

        public string Calls => _calls;

        public void Add<T>(DbParameterCollection parameters, T value)
            where T : notnull => Record("Add", typeof(T));

        public void AddNull<T>(DbParameterCollection parameters)
            where T : notnull => Record("AddNull", typeof(T));

        public void AddArray<T>(DbParameterCollection parameters, T[] values)
            where T : notnull => Record("AddArray", typeof(T));

        public void AddWithDatabaseType(
            DbParameterCollection parameters,
            string value,
            string databaseType
        ) => Record($"AddWithDatabaseType:{value}:{databaseType}");

        public void AddNullWithDatabaseType(
            DbParameterCollection parameters,
            string databaseType
        ) => Record($"AddNullWithDatabaseType:{databaseType}");

        public void AddArrayWithDatabaseType(
            DbParameterCollection parameters,
            string?[] values,
            string databaseType
        ) => Record($"AddArrayWithDatabaseType:{values.Length}:{databaseType}");

        private void Record(string call) => _calls += (_calls.Length == 0 ? "" : ",") + call;

        private void Record(string call, Type type) =>
            _calls += (_calls.Length == 0 ? "" : ",") + call + ":" + type.Name;
    }

    private sealed class NoopParameters : DbParameterCollection
    {
        public override int Count => throw new NotSupportedException();

        public override object SyncRoot => throw new NotSupportedException();

        public override int Add(object value) => throw new NotSupportedException();

        public override void AddRange(Array values) => throw new NotSupportedException();

        public override void Clear() => throw new NotSupportedException();

        public override bool Contains(object value) => throw new NotSupportedException();

        public override bool Contains(string value) => throw new NotSupportedException();

        public override void CopyTo(Array array, int index) => throw new NotSupportedException();

        public override IEnumerator GetEnumerator() => throw new NotSupportedException();

        public override int IndexOf(object value) => throw new NotSupportedException();

        public override int IndexOf(string parameterName) => throw new NotSupportedException();

        public override void Insert(int index, object value) => throw new NotSupportedException();

        public override void Remove(object value) => throw new NotSupportedException();

        public override void RemoveAt(int index) => throw new NotSupportedException();

        public override void RemoveAt(string parameterName) => throw new NotSupportedException();

        protected override DbParameter GetParameter(int index) => throw new NotSupportedException();

        protected override DbParameter GetParameter(string parameterName) =>
            throw new NotSupportedException();

        protected override void SetParameter(int index, DbParameter value) =>
            throw new NotSupportedException();

        protected override void SetParameter(string parameterName, DbParameter value) =>
            throw new NotSupportedException();
    }
}
