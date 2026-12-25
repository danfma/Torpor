using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Diagnostics;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>Answers an entity select with its row and a join select from the links given.</summary>
internal sealed class JoinDatabase
{
    private readonly (int Article, int Label)[] _links;
    private readonly ScriptedDriver _driver;
    private readonly RecordingBinder _binder = new();

    private int _bound;
    private int _probes;

    public JoinDatabase(params (int Article, int Label)[] links)
    {
        _links = links;

        _driver = new ScriptedDriver
        {
            ReaderFor = Read,
            AffectedFor = Write,
            CreateParameters = static () => new ListParameters(),
            CreateParameter = static () => new ValueParameter(null),
        };

        Factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new ArrayRecordingBinder(_binder),
                new ScriptedDataSource(_driver)
            ),
            static catalog =>
            {
                catalog.Add<ArticlePersistence, Article, int, ArticleSnapshot>();
                catalog.Add<LabelPersistence, Label, int, LabelSnapshot>();
                catalog.Add<DossierPersistence, Dossier, int, DossierSnapshot>();
                catalog.Add<LedgerPersistence, Ledger, int, LedgerSnapshot>();
            }
        );
    }

    public SessionFactory Factory { get; }

    public int[] Roots { get; init; } = [];

    public List<string> Selects { get; } = [];

    public int Writes => _driver.NonQueryCalls - _probes;

    /// <summary>Gets or sets whether the data source writes arrays.</summary>
    public bool WritesArrays { get; set; } = true;

    /// <summary>Gets or sets whether the driver runs the commands that ask about arrays.</summary>
    public bool AcceptsProbes { get; set; }

    /// <summary>Gets how many times the data source was asked whether it writes arrays.</summary>
    public int Probes => _probes;

    /// <summary>Gets the driver behind the factory.</summary>
    public ScriptedDriver Driver => _driver;

    /// <summary>
    /// Gets or sets the positions a delete of several links returns, of the links it was given; all
    /// of them, last first, by default.
    /// </summary>
    public Func<int, IEnumerable<long>> Removed { get; set; } =
        static links => Enumerable.Range(1, links).Reverse().Select(position => (long)position);

    public ISession Open() => Factory.OpenSession();

    /// <summary>Opens a session over a connection and a transaction of the application.</summary>
    public ISession OpenSupplied()
    {
        var connection = new ScriptedDataSource(_driver).OpenConnection();

        return Factory
            .WithOptions()
            .Connection(connection)
            .Transaction(connection.BeginTransaction())
            .OpenSession();
    }

    /// <summary>Gets each write that reached the driver: its statement, then its values.</summary>
    public List<string> Statements { get; } = [];

    /// <summary>Gets or sets the rows a statement reports; one for every statement by default.</summary>
    public Func<string, int> RowsOf { get; set; } = static _ => 1;

    private int Write(DbCommand command)
    {
        if (command.CommandText == "SELECT 1")
        {
            return Answer();
        }

        Record(command);

        return RowsOf(command.CommandText);
    }

    private void Record(DbCommand command)
    {
        var values = _binder.Calls.Skip(_bound).Select(call => call.Split('(', ')')[1]);

        Statements.Add($"{command.CommandText} [{string.Join(',', values)}]");
        _bound = _binder.Calls.Count;
    }

    // As Npgsql does: without arrays it refuses the array parameter, with them the output one. A
    // value of a type it cannot write it refuses either way. Nothing is sent in any of them. The
    // array is asked about first, then the value no driver writes.
    private int Answer()
    {
        var asksAboutArrays = _probes++ % 2 == 0;

        _bound = _binder.Calls.Count;

        if (AcceptsProbes)
        {
            return 0;
        }

        throw WritesArrays && asksAboutArrays
            ? new NotSupportedException("Output parameters are not supported.")
            : new InvalidCastException("Writing values of this type is not supported.");
    }

    private DataTableReader ReturnRemoved(DbCommand command)
    {
        var links = _binder.Calls[_bound].Split('(', ')')[1].Split(';').Length;
        var table = new DataTable();

        Record(command);
        table.Columns.Add("ord", typeof(long));

        foreach (var position in Removed(links))
        {
            table.Rows.Add(position);
        }

        return table.CreateDataReader();
    }

    private DataTableReader Read(DbCommand command)
    {
        var sql = command.CommandText;

        if (sql.StartsWith("DELETE", StringComparison.Ordinal))
        {
            return ReturnRemoved(command);
        }

        Selects.Add(sql);
        _bound = _binder.Calls.Count;

        var table = new DataTable();

        table.Columns.Add("id", typeof(int));

        if (!sql.Contains("INNER JOIN", StringComparison.Ordinal))
        {
            foreach (var id in sql.Contains(" WHERE ", StringComparison.Ordinal) ? [Key()] : Roots)
            {
                table.Rows.Add(id);
            }

            return table.CreateDataReader();
        }

        var byArticle = sql.Contains("""WHERE "j"."article_id" """, StringComparison.Ordinal);

        if (sql.Contains("__torpor_owner_0", StringComparison.Ordinal))
        {
            table.Columns.Add("__torpor_owner_0", typeof(int));

            foreach (var (article, label) in _links)
            {
                table.Rows.Add(label, article);
            }

            return table.CreateDataReader();
        }

        var key = Key();

        foreach (var (article, label) in _links)
        {
            if ((byArticle ? article : label) == key)
            {
                table.Rows.Add(byArticle ? label : article);
            }
        }

        return table.CreateDataReader();
    }

    // The key the last select bound, as the binder records it: "Add<Int32>(5)".
    private int Key() =>
        int.Parse(_binder.Calls[^1].Split('(', ')')[1], CultureInfo.InvariantCulture);
}
