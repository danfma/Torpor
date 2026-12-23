namespace Torpor.Sql.Syntax;

/// <summary>
/// Writes the nodes of the neutral syntax tree as the text of one database: quoting, keywords,
/// operator precedence and statement layout. A dialect is pure text, stateless, and knows nothing
/// about drivers; Torpor caches what it renders.
/// </summary>
/// <remarks>
/// <para>
/// The writer is the single authority on the dialect: a node's <c>Accept(writer)</c> calls the
/// <c>Write</c> overload for its own type on <see cref="SqlTextWriter.Dialect"/>, and a dialect
/// writes a child node by calling the child's <c>Accept(writer)</c>, never its own <c>Write</c>.
/// So every node of a rendering that goes through <c>Accept</c> is written by the writer's dialect,
/// and a dialect that decorates another sees the children too. There is one overload per node and no
/// default implementation, so a node added to Torpor is a compile error in every dialect until it
/// handles it, never a failure at run time.
/// </para>
/// <para>
/// A decorator delegates the node it is writing with <c>inner.Write(node, writer)</c>, never
/// <c>node.Accept(writer)</c>: <c>Accept</c> dispatches back to the writer's dialect, the decorator
/// itself, and recurses until the stack overflows, which cannot be caught. <c>Accept</c> is only for
/// children.
/// </para>
/// <para>
/// A dialect writes identifiers with <see cref="SqlTextWriter.WriteIdentifier"/>, which calls
/// <see cref="QuoteIdentifier"/>, and parameters with <see cref="SqlTextWriter.WriteParameter"/>,
/// which uses the driver's placeholder style. The node factories guarantee the structure; the
/// dialect adds the parentheses its operator precedence needs.
/// </para>
/// </remarks>
public interface ISqlDialect
{
    /// <summary>Writes an inequality.</summary>
    void Write(Inequality expression, SqlTextWriter writer);

    /// <summary>Writes a lower-bound comparison.</summary>
    void Write(LessThan expression, SqlTextWriter writer);

    /// <summary>Writes an inclusive lower-bound comparison.</summary>
    void Write(LessThanOrEqual expression, SqlTextWriter writer);

    /// <summary>Writes an upper-bound comparison.</summary>
    void Write(GreaterThan expression, SqlTextWriter writer);

    /// <summary>Writes an inclusive upper-bound comparison.</summary>
    void Write(GreaterThanOrEqual expression, SqlTextWriter writer);

    /// <summary>Writes a LIKE predicate.</summary>
    void Write(Like expression, SqlTextWriter writer);

    /// <summary>Writes a null predicate.</summary>
    void Write(IsNull expression, SqlTextWriter writer);

    /// <summary>Writes a non-null predicate.</summary>
    void Write(IsNotNull expression, SqlTextWriter writer);

    /// <summary>Writes a negation.</summary>
    void Write(Negation expression, SqlTextWriter writer);

    /// <summary>Writes a false predicate.</summary>
    void Write(FalsePredicate expression, SqlTextWriter writer);

    /// <summary>Writes a disjunction.</summary>
    void Write(Disjunction expression, SqlTextWriter writer);

    /// <summary>Writes an IN predicate.</summary>
    void Write(InPredicate expression, SqlTextWriter writer);

    /// <summary>Writes a membership test against one array parameter.</summary>
    void Write(InArrayPredicate expression, SqlTextWriter writer);

    /// <summary>Writes a membership test of a composite key against one array parameter per column.</summary>
    void Write(InKeysPredicate expression, SqlTextWriter writer);

    /// <summary>Writes an ascending key.</summary>
    void Write(AscendingOrder order, SqlTextWriter writer);

    /// <summary>Writes a descending key.</summary>
    void Write(DescendingOrder order, SqlTextWriter writer);

    /// <summary>Writes a select of the distinct rows, with its order and paging (ADR-0041).</summary>
    /// <remarks>A dialect never drops the <c>DISTINCT</c>: the statement would return duplicates.</remarks>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the text.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(DistinctSelectStatement statement, SqlTextWriter writer);

    /// <summary>Writes the count of the rows of a distinct select, which it writes through its <c>Accept</c>.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the text; its dialect is this one or a decorator of it.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(DistinctCountStatement statement, SqlTextWriter writer);

    /// <summary>Writes a count statement.</summary>
    void Write(CountStatement statement, SqlTextWriter writer);

    /// <summary>Writes a select that locks the rows it returns: the select, then the lock (ADR-0020).</summary>
    /// <remarks>
    /// The dialect writes both children through their <c>Accept</c>
    /// (<see cref="LockingSelectStatement.Select"/>, then <see cref="LockingSelectStatement.RowLock"/>),
    /// so a decorator of either overload sees its node, and it never drops the lock: an unlocked
    /// statement that should have locked is a defect no test of the dialect would see.
    /// </remarks>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the text; its dialect is this one or a decorator of it.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(LockingSelectStatement statement, SqlTextWriter writer);

    /// <summary>Writes the exclusive row lock that waits (PostgreSQL: <c>FOR UPDATE</c>).</summary>
    /// <remarks>
    /// A dialect never writes a weaker lock than the node asks, and never none: what a lock node
    /// guarantees is what it excludes, here every other writer and locker of the row.
    /// </remarks>
    /// <param name="rowLock">The lock.</param>
    /// <param name="writer">The writer that collects the text.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="rowLock"/> or <paramref name="writer"/> is null.</exception>
    void Write(UpdateLock rowLock, SqlTextWriter writer);

    /// <summary>
    /// Writes the exclusive row lock that fails at once instead of waiting (PostgreSQL:
    /// <c>FOR UPDATE NOWAIT</c>).
    /// </summary>
    /// <remarks>
    /// A dialect never writes a weaker lock than the node asks, and never none. It does not write
    /// the waiting lock either: the caller asked not to wait.
    /// </remarks>
    /// <param name="rowLock">The lock.</param>
    /// <param name="writer">The writer that collects the text.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="rowLock"/> or <paramref name="writer"/> is null.</exception>
    void Write(UpdateLockNoWait rowLock, SqlTextWriter writer);

    /// <summary>
    /// Writes the row lock of an update that changes no key column (PostgreSQL:
    /// <c>FOR NO KEY UPDATE</c>).
    /// </summary>
    /// <remarks>
    /// A dialect never writes a weaker lock than the node asks, and never none: the node excludes
    /// every other writer and locker of the row's columns. A dialect whose database lacks this
    /// strength writes the next stronger lock it has, its exclusive row lock. That other
    /// transactions' inserts of referencing rows do not wait is PostgreSQL's behaviour under this
    /// lock, not a guarantee of the node: under the stronger lock they wait.
    /// </remarks>
    /// <param name="rowLock">The lock.</param>
    /// <param name="writer">The writer that collects the text.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="rowLock"/> or <paramref name="writer"/> is null.</exception>
    void Write(NoKeyUpdateLock rowLock, SqlTextWriter writer);

    /// <summary>Writes <c>CREATE TYPE … AS ENUM</c> for a native enum type (ADR-0021).</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the text; see <see cref="Write(SelectStatement, SqlTextWriter)"/>.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(CreateEnumTypeStatement statement, SqlTextWriter writer);

    /// <summary>Writes the statement that adds a check constraint to a table.</summary>
    /// <param name="statement">The statement; its condition is written with <c>Accept</c>.</param>
    /// <param name="writer">The writer that collects the text.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(AddEnumCheckConstraintStatement statement, SqlTextWriter writer);

    /// <summary>Writes the condition that keeps a text column to a list of labels.</summary>
    /// <param name="check">The check.</param>
    /// <param name="writer">The writer that collects the text.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="check"/> or <paramref name="writer"/> is null.</exception>
    void Write(TextEnumCheck check, SqlTextWriter writer);

    /// <summary>Writes the condition that keeps an integer column to a list of values.</summary>
    /// <param name="check">The check.</param>
    /// <param name="writer">The writer that collects the text.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="check"/> or <paramref name="writer"/> is null.</exception>
    void Write(NumericEnumCheck check, SqlTextWriter writer);

    /// <summary>Writes the condition that keeps an integer column to the bits of a mask.</summary>
    /// <param name="check">The check.</param>
    /// <param name="writer">The writer that collects the text.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="check"/> or <paramref name="writer"/> is null.</exception>
    void Write(FlagsEnumCheck check, SqlTextWriter writer);

    /// <summary>Quotes an identifier, escaping any embedded quote character.</summary>
    /// <param name="identifier">The unquoted identifier; never null, empty or whitespace when called by <see cref="SqlTextWriter"/>.</param>
    /// <returns>The quoted identifier; never null or empty.</returns>
    /// <exception cref="System.ArgumentException">
    /// <paramref name="identifier"/> is null, empty, whitespace, or cannot be an identifier of this database.
    /// </exception>
    string QuoteIdentifier(string identifier);

    /// <summary>Writes a joined <c>SELECT</c> statement (ADR-0035, Decision 4).</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">The writer that collects the text; its dialect is this one or a decorator of it.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(JoinSelectStatement statement, SqlTextWriter writer);

    /// <summary>Writes a table and its query alias binding (ADR-0035, Decision 4).</summary>
    /// <param name="tableAlias">The table alias clause.</param>
    /// <param name="writer">The writer that collects the text; its dialect is this one or a decorator of it.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="tableAlias"/> or <paramref name="writer"/> is null.</exception>
    void Write(TableAlias tableAlias, SqlTextWriter writer);

    /// <summary>Writes an <c>INNER JOIN</c> clause (ADR-0035, Decision 4).</summary>
    /// <param name="clause">The join clause.</param>
    /// <param name="writer">The writer that collects the text; its dialect is this one or a decorator of it.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="clause"/> or <paramref name="writer"/> is null.</exception>
    void Write(InnerJoinClause clause, SqlTextWriter writer);

    /// <summary>Writes an aliased projection expression (ADR-0035, Decision 4).</summary>
    /// <param name="expression">The aliased expression.</param>
    /// <param name="writer">The writer that collects the text; its dialect is this one or a decorator of it.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="expression"/> or <paramref name="writer"/> is null.</exception>
    void Write(AliasedColumn expression, SqlTextWriter writer);

    /// <summary>Writes a column reference qualified by a table alias (ADR-0035, Decision 4).</summary>
    /// <param name="expression">The qualified column reference.</param>
    /// <param name="writer">The writer that collects the text; its dialect is this one or a decorator of it.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="expression"/> or <paramref name="writer"/> is null.</exception>
    void Write(QualifiedColumnReference expression, SqlTextWriter writer);

    /// <summary>Writes a <c>SELECT</c>.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(SelectStatement statement, SqlTextWriter writer);

    /// <summary>Writes an <c>INSERT</c>.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(InsertStatement statement, SqlTextWriter writer);

    /// <summary>Writes an <c>UPDATE</c>, including its assignments.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(UpdateStatement statement, SqlTextWriter writer);

    /// <summary>Writes a <c>DELETE</c>.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="statement"/> or <paramref name="writer"/> is null.</exception>
    void Write(DeleteStatement statement, SqlTextWriter writer);

    /// <summary>Writes a column reference.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="expression"/> or <paramref name="writer"/> is null.</exception>
    void Write(ColumnReference expression, SqlTextWriter writer);

    /// <summary>Writes a parameter placeholder.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="expression"/> or <paramref name="writer"/> is null.</exception>
    void Write(ParameterReference expression, SqlTextWriter writer);

    /// <summary>Writes an equality, parenthesizing operands its grammar requires.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="expression"/> or <paramref name="writer"/> is null.</exception>
    void Write(Equality expression, SqlTextWriter writer);

    /// <summary>Writes a conjunction.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="expression"/> or <paramref name="writer"/> is null.</exception>
    void Write(Conjunction expression, SqlTextWriter writer);

    /// <summary>Writes a call of a function (ADR-0023, Decision 9).</summary>
    /// <remarks>
    /// A built-in is rendered from the dialect's own table. One the dialect has no rendering for is
    /// refused with <see cref="System.NotSupportedException"/>, never written by its name. A
    /// declared function is written by its name, with its arguments in order.
    /// </remarks>
    /// <param name="expression">The call.</param>
    /// <param name="writer">
    /// The writer that collects the text. Its <see cref="SqlTextWriter.Dialect"/> must be this
    /// dialect or a decorator of it: children are dispatched to the writer's dialect, so a writer of
    /// another dialect would mix two dialects in one statement. To render a node with any writer,
    /// call the node's <c>Accept</c>.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="expression"/> or <paramref name="writer"/> is null.</exception>
    /// <exception cref="System.NotSupportedException">The dialect has no rendering for the built-in.</exception>
    void Write(FunctionCall expression, SqlTextWriter writer);
}
