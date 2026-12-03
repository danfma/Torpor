using System;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sql.Binding;

public sealed class ParameterSinkTests
{
    [Test]
    public async Task RejectsANullCommand()
    {
        await Assert
            .That(() => new ParameterSink(null!, new NoopBinder()))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsANullBinder()
    {
        await Assert
            .That(() => new ParameterSink(new NoopCommand(), null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ForwardsValuesAndNullsToTheBinder()
    {
        var binder = new NoopBinder();
        var sink = new ParameterSink(new NoopCommand(), binder);

        sink.Add(5);
        sink.AddNull<string>();

        await Assert.That(binder.Calls).IsEqualTo("Add:Int32,AddNull:String");
    }

    private sealed class NoopBinder : IParameterBinder
    {
        private string _calls = "";

        public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

        public string Calls => _calls;

        public void Add<T>(DbCommand command, T value)
            where T : notnull => Record("Add", typeof(T));

        public void AddNull<T>(DbCommand command)
            where T : notnull => Record("AddNull", typeof(T));

        private void Record(string call, Type type) =>
            _calls += (_calls.Length == 0 ? "" : ",") + call + ":" + type.Name;
    }

    private sealed class NoopCommand : DbCommand
    {
        [AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; }

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }

        protected override DbParameterCollection DbParameterCollection =>
            throw new NotSupportedException();

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel() => throw new NotSupportedException();

        public override int ExecuteNonQuery() => throw new NotSupportedException();

        public override object ExecuteScalar() => throw new NotSupportedException();

        public override void Prepare() => throw new NotSupportedException();

        protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
            throw new NotSupportedException();
    }
}
