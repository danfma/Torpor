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

    /// <summary>Writes an ascending key.</summary>
    void Write(AscendingOrder order, SqlTextWriter writer);

    /// <summary>Writes a descending key.</summary>
    void Write(DescendingOrder order, SqlTextWriter writer);

    /// <summary>Writes a count statement.</summary>
    void Write(CountStatement statement, SqlTextWriter writer);

    /// <summary>Writes a select that locks its rows: the select, then the lock.</summary>
    /// <remarks>
    /// The dialect writes both children through their <c>Accept</c>: <see cref="LockingSelectStatement.Select"/>
    /// and <see cref="LockingSelectStatement.RowLock"/>. It never drops the lock.
    /// </remarks>
    void Write(LockingSelectStatement statement, SqlTextWriter writer);

    /// <summary>Writes the exclusive row lock that waits.</summary>
    /// <remarks>A dialect never writes a weaker lock than the node asks, and never none.</remarks>
    void Write(UpdateLock rowLock, SqlTextWriter writer);

    /// <summary>Writes the exclusive row lock that fails at once instead of waiting.</summary>
    /// <remarks>A dialect never writes a weaker lock than the node asks, and never none.</remarks>
    void Write(UpdateLockNoWait rowLock, SqlTextWriter writer);

    /// <summary>Writes the row lock of an update that changes no key column.</summary>
    /// <remarks>
    /// A dialect never writes a weaker lock than the node asks, and never none: a database without
    /// this strength gets its exclusive row lock.
    /// </remarks>
    void Write(NoKeyUpdateLock rowLock, SqlTextWriter writer);

    /// <summary>Quotes an identifier, escaping any embedded quote character.</summary>
    /// <param name="identifier">The unquoted identifier; never null, empty or whitespace when called by <see cref="SqlTextWriter"/>.</param>
    /// <returns>The quoted identifier; never null or empty.</returns>
    /// <exception cref="System.ArgumentException">
    /// <paramref name="identifier"/> is null, empty, whitespace, or cannot be an identifier of this database.
    /// </exception>
    string QuoteIdentifier(string identifier);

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
}
