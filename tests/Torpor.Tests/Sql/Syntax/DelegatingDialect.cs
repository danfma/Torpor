using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>
/// PostgreSQL, written through another dialect: every overload delegates the node it is given to
/// <see cref="PostgreSqlDialect"/> with <c>Write</c>, as a decorator must, so a test dialect
/// overrides only what it changes.
/// </summary>
internal class DelegatingDialect : ISqlDialect, IJsonSqlDialect
{
    private static readonly PostgreSqlDialect Inner = PostgreSqlDialect.Instance;

    public virtual void Write(CreateEnumTypeStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(AddEnumCheckConstraintStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(TextEnumCheck check, SqlTextWriter writer) =>
        Inner.Write(check, writer);

    public virtual void Write(NumericEnumCheck check, SqlTextWriter writer) =>
        Inner.Write(check, writer);

    public virtual void Write(FlagsEnumCheck check, SqlTextWriter writer) =>
        Inner.Write(check, writer);

    public virtual void Write(FunctionCall expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual string QuoteIdentifier(string identifier) => Inner.QuoteIdentifier(identifier);

    public virtual void Write(SelectStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(InsertStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(UpdateStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(DeleteStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(DistinctSelectStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(DistinctCountStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(CountStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(LockingSelectStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(UpdateLock rowLock, SqlTextWriter writer) =>
        Inner.Write(rowLock, writer);

    public virtual void Write(UpdateLockNoWait rowLock, SqlTextWriter writer) =>
        Inner.Write(rowLock, writer);

    public virtual void Write(NoKeyUpdateLock rowLock, SqlTextWriter writer) =>
        Inner.Write(rowLock, writer);

    public virtual void Write(JoinSelectStatement statement, SqlTextWriter writer) =>
        Inner.Write(statement, writer);

    public virtual void Write(TableAlias tableAlias, SqlTextWriter writer) =>
        Inner.Write(tableAlias, writer);

    public virtual void Write(InnerJoinClause clause, SqlTextWriter writer) =>
        Inner.Write(clause, writer);

    public virtual void Write(AliasedColumn expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(QualifiedColumnReference expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(ColumnReference expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(ParameterReference expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(Equality expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(Conjunction expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(Inequality expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(LessThan expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(LessThanOrEqual expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(GreaterThan expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(GreaterThanOrEqual expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(Like expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(IsNull expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(IsNotNull expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(Negation expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(FalsePredicate expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(Disjunction expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(InPredicate expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(InArrayPredicate expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(InKeysPredicate expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(AscendingOrder order, SqlTextWriter writer) =>
        Inner.Write(order, writer);

    public virtual void Write(DescendingOrder order, SqlTextWriter writer) =>
        Inner.Write(order, writer);

    public virtual void Write(JsonPathExtract expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(JsonContains expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(JsonHasKey expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(JsonHasAnyKey expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(JsonHasAllKeys expression, SqlTextWriter writer) =>
        Inner.Write(expression, writer);

    public virtual void Write(AscendingJsonOrder order, SqlTextWriter writer) =>
        Inner.Write(order, writer);

    public virtual void Write(DescendingJsonOrder order, SqlTextWriter writer) =>
        Inner.Write(order, writer);
}
