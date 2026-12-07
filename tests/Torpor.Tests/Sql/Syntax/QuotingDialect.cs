using System;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>A dialect that only quotes, as told; it writes no node.</summary>
internal sealed class QuotingDialect(Func<string, string> quote) : ISqlDialect
{
    public string QuoteIdentifier(string identifier) => quote(identifier);

    public void Write(SelectStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(InsertStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(UpdateStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(DeleteStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(ColumnReference expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(ParameterReference expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(Equality expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(Conjunction expression, SqlTextWriter writer) =>
        throw new NotSupportedException();
}
