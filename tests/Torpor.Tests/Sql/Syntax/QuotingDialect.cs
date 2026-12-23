using System;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>A dialect that only quotes, as told; it writes no node.</summary>
internal sealed class QuotingDialect(Func<string, string> quote) : ISqlDialect
{
    public void Write(CreateEnumTypeStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(AddEnumCheckConstraintStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(TextEnumCheck check, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(NumericEnumCheck check, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(FlagsEnumCheck check, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(Inequality expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(LessThan expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(LessThanOrEqual expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(GreaterThan expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(GreaterThanOrEqual expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(FunctionCall expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(Like expression, SqlTextWriter writer) => throw new NotSupportedException();

    public void Write(IsNull expression, SqlTextWriter writer) => throw new NotSupportedException();

    public void Write(IsNotNull expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(Negation expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(FalsePredicate expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(Disjunction expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(InPredicate expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(InArrayPredicate expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(InKeysPredicate expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(AscendingOrder expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(DescendingOrder expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(CountStatement expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(DistinctSelectStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(DistinctCountStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(LockingSelectStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(UpdateLock rowLock, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(UpdateLockNoWait rowLock, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(NoKeyUpdateLock rowLock, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public string QuoteIdentifier(string identifier) => quote(identifier);

    public void Write(SelectStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(InsertStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(UpdateStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(DeleteStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(JoinSelectStatement statement, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(TableAlias tableAlias, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(InnerJoinClause clause, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(AliasedColumn expression, SqlTextWriter writer) =>
        throw new NotSupportedException();

    public void Write(QualifiedColumnReference expression, SqlTextWriter writer) =>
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
