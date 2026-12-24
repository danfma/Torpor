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

    public JoinDatabase(params (int Article, int Label)[] links)
    {
        _links = links;
        _driver = new ScriptedDriver { ReaderFor = Read, AffectedFor = Write };

        Factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                _binder,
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

    public int Writes => _driver.NonQueryCalls;

    public ISession Open() => Factory.OpenSession();

    /// <summary>Gets each write that reached the driver: its statement, then its values.</summary>
    public List<string> Statements { get; } = [];

    /// <summary>Gets or sets the rows a statement reports; one for every statement by default.</summary>
    public Func<string, int> RowsOf { get; set; } = static _ => 1;

    private int Write(DbCommand command)
    {
        var values = _binder.Calls.Skip(_bound).Select(call => call.Split('(', ')')[1]);

        Statements.Add($"{command.CommandText} [{string.Join(',', values)}]");
        _bound = _binder.Calls.Count;

        return RowsOf(command.CommandText);
    }

    private DataTableReader Read(DbCommand command)
    {
        var sql = command.CommandText;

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
