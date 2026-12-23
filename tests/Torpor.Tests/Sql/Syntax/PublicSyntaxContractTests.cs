using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>
/// The syntax tree is public contract (ADR-0006, Decision 1): this list changes only with a break
/// marked <c>!</c>, and only Torpor creates node types.
/// </summary>
public sealed class PublicSyntaxContractTests
{
    private static readonly Type[] PublicTypes = typeof(ISqlDialect)
        .Assembly.GetExportedTypes()
        .Where(type => type.Namespace == "Torpor.Sql.Syntax")
        .OrderBy(type => type.Name, StringComparer.Ordinal)
        .ToArray();

    /// <summary>The five bases a node derives from: statements, expressions, sort keys, row locks, and clauses.</summary>
    private static readonly Type[] NodeBases =
    [
        typeof(SqlStatement),
        typeof(SqlExpression),
        typeof(SqlOrder),
        typeof(SqlRowLock),
        typeof(SqlClause),
    ];

    /// <summary>
    /// The public members of the syntax types and of <see cref="PostgreSqlDialect"/>, with their
    /// nullability and modifiers; a new or changed member is a break marked <c>!</c>.
    /// </summary>
    private static readonly string[] PublicMembers =
    [
        "AddEnumCheckConstraintStatement.EnumCheck Check { get; }",
        "AddEnumCheckConstraintStatement.String ConstraintName { get; }",
        "AddEnumCheckConstraintStatement.TableName Table { get; }",
        "AddEnumCheckConstraintStatement.override Void Accept(SqlTextWriter)",
        "AddEnumCheckConstraintStatement.static AddEnumCheckConstraintStatement Of(TableName, String, EnumCheck)",
        "CreateEnumTypeStatement.DatabaseTypeName Type { get; }",
        "CreateEnumTypeStatement.IReadOnlyList<String> Labels { get; }",
        "CreateEnumTypeStatement.override Void Accept(SqlTextWriter)",
        "CreateEnumTypeStatement.static CreateEnumTypeStatement Of(DatabaseTypeName, IEnumerable<String>)",
        "EnumCheck.String Column { get; }",
        "FlagsEnumCheck.Int64 Mask { get; }",
        "FlagsEnumCheck.override Void Accept(SqlTextWriter)",
        "FlagsEnumCheck.static FlagsEnumCheck Of(String, Int64)",
        "NumericEnumCheck.IReadOnlyList<Int64> Values { get; }",
        "NumericEnumCheck.override Void Accept(SqlTextWriter)",
        "NumericEnumCheck.static NumericEnumCheck Of(String, IEnumerable<Int64>)",
        "TextEnumCheck.IReadOnlyList<String> Labels { get; }",
        "TextEnumCheck.override Void Accept(SqlTextWriter)",
        "TextEnumCheck.static TextEnumCheck Of(String, IEnumerable<String>)",
        "ISqlDialect.abstract Void Write(AddEnumCheckConstraintStatement, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(CreateEnumTypeStatement, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(FlagsEnumCheck, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(NumericEnumCheck, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(TextEnumCheck, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(AddEnumCheckConstraintStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(CreateEnumTypeStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(FlagsEnumCheck, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(NumericEnumCheck, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(TextEnumCheck, SqlTextWriter)",
        "Assignment.ColumnReference Column { get; }",
        "Assignment.SqlExpression Value { get; }",
        "Assignment.static Assignment Of(ColumnReference, SqlExpression)",
        "ColumnReference.String Name { get; }",
        "ColumnReference.override Void Accept(SqlTextWriter)",
        "ColumnReference.static ColumnReference Named(String)",
        "Conjunction.ReadOnlySpan<SqlExpression> Terms { get; }",
        "Conjunction.override Void Accept(SqlTextWriter)",
        "Conjunction.static Conjunction Of(ReadOnlySpan<SqlExpression>)",
        "DeleteStatement.SqlExpression Where { get; }",
        "DeleteStatement.TableName Table { get; }",
        "DeleteStatement.override Void Accept(SqlTextWriter)",
        "DeleteStatement.static DeleteStatement From(TableName, SqlExpression)",
        "Equality.SqlExpression Left { get; }",
        "Equality.SqlExpression Right { get; }",
        "Equality.override Void Accept(SqlTextWriter)",
        "Equality.static Equality Of(SqlExpression, SqlExpression)",
        "ISqlDialect.abstract String QuoteIdentifier(String)",
        "ISqlDialect.abstract Void Write(ColumnReference, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(Conjunction, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(DeleteStatement, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(Equality, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(InsertStatement, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(ParameterReference, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(SelectStatement, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(UpdateStatement, SqlTextWriter)",
        "IColumnArrayUpdateDialect.abstract Void Write(ColumnArrayUpdateStatement, SqlTextWriter)",
        "InsertStatement.ReadOnlySpan<ColumnReference> Columns { get; }",
        "InsertStatement.ReadOnlySpan<SqlExpression> Values { get; }",
        "InsertStatement.TableName Table { get; }",
        "InsertStatement.override Void Accept(SqlTextWriter)",
        "InsertStatement.ReadOnlySpan<ColumnReference> Returning { get; }",
        "InsertStatement.static InsertStatement Into(TableName, ReadOnlySpan<ColumnReference>, ReadOnlySpan<SqlExpression>, ReadOnlySpan<ColumnReference>)",
        "ParameterReference.Int32 Index { get; }",
        "ParameterReference.override Void Accept(SqlTextWriter)",
        "ParameterReference.static ParameterReference At(Int32)",
        "PostgreSqlDialect.String QuoteIdentifier(String)",
        "PostgreSqlDialect.Void Write(ColumnReference, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(Conjunction, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(DeleteStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(Equality, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(InsertStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(ParameterReference, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(SelectStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(UpdateStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(ColumnArrayUpdateStatement, SqlTextWriter)",
        "PostgreSqlDialect.static PostgreSqlDialect Instance { get; }",
        "SelectStatement.ReadOnlySpan<ColumnReference> Columns { get; }",
        "SelectStatement.SqlExpression? Where { get; }",
        "SelectStatement.TableName Table { get; }",
        "SelectStatement.override Void Accept(SqlTextWriter)",
        "SelectStatement.static SelectStatement From(TableName, ReadOnlySpan<ColumnReference>, SqlExpression?)",
        "SqlExpression.abstract Void Accept(SqlTextWriter)",
        "SqlStatement.abstract Void Accept(SqlTextWriter)",
        "SqlTextWriter..ctor(ISqlDialect, PlaceholderStyle)",
        "SqlTextWriter.ISqlDialect Dialect { get; }",
        "SqlTextWriter.Void Write(Char)",
        "SqlTextWriter.Void Write(String)",
        "SqlTextWriter.Void WriteIdentifier(String)",
        "SqlTextWriter.Void WriteParameter(Int32)",
        "SqlTextWriter.override String ToString()",
        "UpdateStatement.ReadOnlySpan<Assignment> Assignments { get; }",
        "UpdateStatement.SqlExpression Where { get; }",
        "UpdateStatement.TableName Table { get; }",
        "UpdateStatement.override Void Accept(SqlTextWriter)",
        "UpdateStatement.ReadOnlySpan<ColumnReference> Returning { get; }",
        "UpdateStatement.static UpdateStatement Of(TableName, ReadOnlySpan<Assignment>, SqlExpression, ReadOnlySpan<ColumnReference>)",
        "ColumnArrayUpdateColumn.Boolean Equals(ColumnArrayUpdateColumn)",
        "ColumnArrayUpdateColumn.ColumnReference Column { get; }",
        "ColumnArrayUpdateColumn.Nullable<> DatabaseType { get; }",
        "ColumnArrayUpdateColumn.override Boolean Equals(Object)",
        "ColumnArrayUpdateColumn.override Int32 GetHashCode()",
        "ColumnArrayUpdateColumn.override String ToString()",
        "ColumnArrayUpdateColumn.static ColumnArrayUpdateColumn Of(ColumnReference, Nullable<>)",
        "ColumnArrayUpdateStatement.Boolean ReturnsVersion { get; }",
        "ColumnArrayUpdateStatement.ColumnReference? NextVersionColumn { get; }",
        "ColumnArrayUpdateStatement.ColumnReference? TenantColumn { get; }",
        "ColumnArrayUpdateStatement.ColumnReference? TouchedKeyColumn { get; }",
        "ColumnArrayUpdateStatement.ColumnReference? VersionColumn { get; }",
        "ColumnArrayUpdateStatement.ReadOnlySpan<ColumnArrayUpdateColumn> Assignments { get; }",
        "ColumnArrayUpdateStatement.ReadOnlySpan<ColumnArrayUpdateColumn> Keys { get; }",
        "ColumnArrayUpdateStatement.TableName Table { get; }",
        "ColumnArrayUpdateStatement.override Void Accept(SqlTextWriter)",
        "ColumnArrayUpdateStatement.static ColumnArrayUpdateStatement Of(TableName, ReadOnlySpan<ColumnArrayUpdateColumn>, ReadOnlySpan<ColumnArrayUpdateColumn>, ColumnReference?, ColumnReference?, ColumnReference?, ColumnReference?, Boolean)",
    ];

    /// <summary>The lock nodes (ADR-0020, Decision 6): one per clause a lock mode offers.</summary>
    private static readonly string[] LockNodes =
    [
        "NoKeyUpdateLock",
        "UpdateLock",
        "UpdateLockNoWait",
    ];

    [Test]
    public async Task ListsThePublicSyntaxTypes()
    {
        await Assert
            .That(string.Join(", ", PublicTypes.Select(type => type.Name)))
            .IsEqualTo(
                "AddEnumCheckConstraintStatement, AddForeignKeyStatement, AliasedColumn, AscendingJsonOrder, AscendingOrder, Assignment, ColumnArrayUpdateColumn, ColumnArrayUpdateStatement, ColumnDeclaration, ColumnReference, ColumnType, Conjunction, CountStatement, CreateEnumTypeStatement, CreateIndexStatement, CreateSchemaStatement, CreateTableStatement, "
                    + "DeleteStatement, DescendingJsonOrder, DescendingOrder, Disjunction, DistinctCountStatement, DistinctSelectStatement, EnumCheck, Equality, FalsePredicate, FlagsEnumCheck, FunctionCall, GreaterThan, GreaterThanOrEqual, "
                    + "IColumnArrayUpdateDialect, IJsonSqlDialect, ISchemaDdlDialect, ISqlDialect, InArrayPredicate, InKeysPredicate, InPredicate, Inequality, InnerJoinClause, InsertStatement, IsNotNull, IsNull, "
                    + "JoinSelectStatement, JsonContains, JsonHasAllKeys, JsonHasAnyKey, JsonHasKey, JsonPathExtract, JsonScalarType, LessThan, "
                    + "LessThanOrEqual, Like, LockingSelectStatement, NamedColumnType, Negation, NoKeyUpdateLock, NumericEnumCheck, ParameterReference, PrimaryKeyDeclaration, QualifiedColumnReference, "
                    + "SelectStatement, SqlClause, SqlExpression, SqlOrder, SqlRowLock, SqlStatement, SqlTextWriter, TableAlias, TextColumnType, TextEnumCheck, UpdateLock, "
                    + "UpdateLockNoWait, UpdateStatement"
            );
    }

    [Test]
    public async Task KeepsTheNodeBaseConstructorsInternal()
    {
        foreach (var type in NodeBases)
        {
            var constructors = type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );

            await Assert.That(type.IsAbstract).IsTrue();
            await Assert.That(constructors).IsNotEmpty();
            await Assert.That(constructors.All(constructor => constructor.IsAssembly)).IsTrue();
        }
    }

    [Test]
    public async Task SealsEveryNodeAndCreatesItOnlyThroughItsFactory()
    {
        var nodes = PublicTypes.Where(type =>
            type == typeof(Assignment)
            || type == typeof(ColumnDeclaration)
            || type == typeof(PrimaryKeyDeclaration)
            || type == typeof(TextColumnType)
            || type == typeof(NamedColumnType)
            || IsConcreteNode(type)
        );

        foreach (var node in nodes)
        {
            var constructors = node.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );

            await Assert.That(node.IsSealed).IsTrue();
            await Assert.That(constructors.All(constructor => constructor.IsPrivate)).IsTrue();
        }
    }

    [Test]
    public async Task DeclaresOneAbstractWritePerConcreteNodeAndNoDefaultImplementation()
    {
        var nodes = PublicTypes
            .Where(IsConcreteNode)
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal);

        var dialectInterfaces = new[]
        {
            typeof(ISqlDialect),
            typeof(IColumnArrayUpdateDialect),
            typeof(IJsonSqlDialect),
            typeof(ISchemaDdlDialect),
        };

        var writes = dialectInterfaces
            .SelectMany(dialect => dialect.GetMethods())
            .Where(method => method.Name == nameof(ISqlDialect.Write))
            .ToArray();

        var written = writes
            .Where(method =>
                method.GetParameters() is [_, { ParameterType: var writer }]
                && writer == typeof(SqlTextWriter)
            )
            .Select(method => method.GetParameters()[0].ParameterType.Name)
            .Order(StringComparer.Ordinal);

        await Assert.That(string.Join(", ", written)).IsEqualTo(string.Join(", ", nodes));
        await Assert.That(written.Count()).IsEqualTo(writes.Length);

        await Assert
            .That(
                dialectInterfaces
                    .SelectMany(dialect => dialect.GetMethods())
                    .All(method => method.IsAbstract)
            )
            .IsTrue();
    }

    [Test]
    public async Task KeepsThePublicMembersOfTheSyntaxTypes()
    {
        var surface = PublicTypes
            .Append(typeof(PostgreSqlDialect))
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .SelectMany(PublicSurface.Of);

        var expected = PublicMembers
            .Concat(CriteriaMembers())
            .Concat(JsonMembers())
            .Concat(JoinMembers())
            .Concat(SchemaMembers())
            .Order(StringComparer.Ordinal);

        await Assert
            .That(string.Join("\n", surface.Order(StringComparer.Ordinal)))
            .IsEqualTo(string.Join("\n", expected));
    }

    /// <summary>
    /// The table of every statement node is a <see cref="TableName"/>, so its members are part of
    /// the same contract although it lives beside <see cref="EntityShape"/>, which holds one too.
    /// </summary>
    [Test]
    public async Task KeepsThePublicMembersOfTheTableName()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(TableName))))
            .IsEqualTo(
                "TableName.Boolean Equals(TableName) | "
                    + "TableName.String Name { get; } | "
                    + "TableName.String? Schema { get; } | "
                    + "TableName.override Boolean Equals(Object) | "
                    + "TableName.override Int32 GetHashCode() | "
                    + "TableName.override String ToString() | "
                    + "TableName.static TableName From(String) | "
                    + "TableName.static TableName From(String, String)"
            );
    }

    private static bool IsConcreteNode(Type type) =>
        !type.IsAbstract && NodeBases.Any(nodeBase => nodeBase.IsAssignableFrom(type));

    private static System.Collections.Generic.IEnumerable<string> CriteriaMembers()
    {
        var binary = (string[])
            [
                "GreaterThan",
                "GreaterThanOrEqual",
                "Inequality",
                "LessThan",
                "LessThanOrEqual",
                "Like",
            ];

        var unary = new[] { "IsNotNull", "IsNull", "Negation" };
        var orders = new[] { "AscendingOrder", "DescendingOrder" };

        var nodes = (string[])
            [
                .. binary,
                .. unary,
                .. orders,
                "CountStatement",
                "Disjunction",
                "FalsePredicate",
                "InPredicate",
                "InArrayPredicate",
                "InKeysPredicate",
            ];

        foreach (var node in nodes)
        {
            yield return $"{node}.override Void Accept(SqlTextWriter)";
            yield return $"ISqlDialect.abstract Void Write({node}, SqlTextWriter)";
            yield return $"PostgreSqlDialect.Void Write({node}, SqlTextWriter)";
        }

        foreach (var node in binary)
        {
            yield return $"{node}.SqlExpression Left {{ get; }}";
            yield return $"{node}.SqlExpression Right {{ get; }}";
            yield return $"{node}.static {node} Of(SqlExpression, SqlExpression)";
        }

        foreach (var node in unary)
        {
            yield return $"{node}.SqlExpression Operand {{ get; }}";
            yield return $"{node}.static {node} Of(SqlExpression)";
        }

        foreach (var node in orders)
        {
            yield return $"{node}.ColumnReference Column {{ get; }}";
            yield return $"{node}.static {node} Of(ColumnReference)";
        }

        yield return "CountStatement.SqlExpression? Where { get; }";
        yield return "CountStatement.TableName Table { get; }";
        yield return "CountStatement.static CountStatement From(TableName, SqlExpression?)";

        foreach (var node in new[] { "DistinctCountStatement", "DistinctSelectStatement" })
        {
            yield return $"{node}.override Void Accept(SqlTextWriter)";
            yield return $"ISqlDialect.abstract Void Write({node}, SqlTextWriter)";
            yield return $"PostgreSqlDialect.Void Write({node}, SqlTextWriter)";
        }

        yield return "DistinctCountStatement.DistinctSelectStatement Select { get; }";
        yield return "DistinctCountStatement.static DistinctCountStatement Of(DistinctSelectStatement)";
        yield return "DistinctSelectStatement.TableName Table { get; }";
        yield return "DistinctSelectStatement.ReadOnlySpan<ColumnReference> Columns { get; }";
        yield return "DistinctSelectStatement.SqlExpression? Where { get; }";
        yield return "DistinctSelectStatement.ReadOnlySpan<SqlOrder> OrderBy { get; }";
        yield return "DistinctSelectStatement.ParameterReference? Limit { get; }";
        yield return "DistinctSelectStatement.ParameterReference? Offset { get; }";
        yield return "DistinctSelectStatement.static DistinctSelectStatement From(TableName, ReadOnlySpan<ColumnReference>, SqlExpression?)";
        yield return "DistinctSelectStatement.static DistinctSelectStatement From(TableName, ReadOnlySpan<ColumnReference>, SqlExpression?, ReadOnlySpan<SqlOrder>, ParameterReference?, ParameterReference?)";
        yield return "Disjunction.ReadOnlySpan<SqlExpression> Terms { get; }";
        yield return "Disjunction.static Disjunction Of(ReadOnlySpan<SqlExpression>)";
        yield return "FalsePredicate.static FalsePredicate Create()";

        foreach (var member in FunctionMembers())
        {
            yield return member;
        }

        yield return "InArrayPredicate.SqlExpression Operand { get; }";
        yield return "InArrayPredicate.ParameterReference Values { get; }";
        yield return "InArrayPredicate.static InArrayPredicate Of(SqlExpression, ParameterReference)";
        yield return "InKeysPredicate.ReadOnlySpan<SqlExpression> Operands { get; }";
        yield return "InKeysPredicate.ReadOnlySpan<ParameterReference> Values { get; }";
        yield return "InKeysPredicate.static InKeysPredicate Of(ReadOnlySpan<SqlExpression>, ReadOnlySpan<ParameterReference>)";
        yield return "InPredicate.SqlExpression Operand { get; }";
        yield return "InPredicate.ReadOnlySpan<SqlExpression> Values { get; }";
        yield return "InPredicate.static InPredicate Of(SqlExpression, ReadOnlySpan<SqlExpression>)";
        yield return "SelectStatement.ReadOnlySpan<SqlOrder> OrderBy { get; }";
        yield return "SelectStatement.ParameterReference? Limit { get; }";
        yield return "SelectStatement.ParameterReference? Offset { get; }";
        yield return "SelectStatement.static SelectStatement From(TableName, ReadOnlySpan<ColumnReference>, SqlExpression?, ReadOnlySpan<SqlOrder>, ParameterReference?, ParameterReference?)";
        yield return "SqlOrder.abstract Void Accept(SqlTextWriter)";

        foreach (var node in LockNodes)
        {
            yield return $"{node}.override Void Accept(SqlTextWriter)";
            yield return $"{node}.static {node} Create()";
        }

        foreach (var node in LockNodes.Append("LockingSelectStatement"))
        {
            yield return $"ISqlDialect.abstract Void Write({node}, SqlTextWriter)";
            yield return $"PostgreSqlDialect.Void Write({node}, SqlTextWriter)";
        }

        yield return "LockingSelectStatement.SelectStatement Select { get; }";
        yield return "LockingSelectStatement.SqlRowLock RowLock { get; }";
        yield return "LockingSelectStatement.override Void Accept(SqlTextWriter)";
        yield return "LockingSelectStatement.static LockingSelectStatement Of(SelectStatement, SqlRowLock)";
        yield return "SqlRowLock.abstract Void Accept(SqlTextWriter)";
    }

    private static System.Collections.Generic.IEnumerable<string> FunctionMembers()
    {
        yield return "FunctionCall.Boolean IsBuiltIn { get; }";
        yield return "FunctionCall.field String Coalesce";
        yield return "FunctionCall.field String Contains";
        yield return "FunctionCall.field String EndsWith";
        yield return "FunctionCall.field String Length";
        yield return "FunctionCall.field String Lower";
        yield return "FunctionCall.field String StartsWith";
        yield return "FunctionCall.field String Trim";
        yield return "FunctionCall.field String Upper";
        yield return "FunctionCall.ReadOnlySpan<SqlExpression> Arguments { get; }";
        yield return "FunctionCall.String Name { get; }";
        yield return "FunctionCall.override Void Accept(SqlTextWriter)";
        yield return "FunctionCall.static FunctionCall BuiltIn(String, ReadOnlySpan<SqlExpression>)";
        yield return "FunctionCall.static FunctionCall Declared(String, ReadOnlySpan<SqlExpression>)";
        yield return "ISqlDialect.abstract Void Write(FunctionCall, SqlTextWriter)";
        yield return "PostgreSqlDialect.Void Write(FunctionCall, SqlTextWriter)";
    }

    private static System.Collections.Generic.IEnumerable<string> JsonMembers()
    {
        var nodes = (string[])
            [
                "AscendingJsonOrder",
                "DescendingJsonOrder",
                "JsonContains",
                "JsonHasAllKeys",
                "JsonHasAnyKey",
                "JsonHasKey",
                "JsonPathExtract",
            ];

        foreach (var node in nodes)
        {
            yield return $"{node}.override Void Accept(SqlTextWriter)";
            yield return $"IJsonSqlDialect.abstract Void Write({node}, SqlTextWriter)";
            yield return $"PostgreSqlDialect.Void Write({node}, SqlTextWriter)";
        }

        yield return "AscendingJsonOrder.JsonPathExtract Expression { get; }";
        yield return "AscendingJsonOrder.static AscendingJsonOrder Of(JsonPathExtract)";
        yield return "DescendingJsonOrder.JsonPathExtract Expression { get; }";
        yield return "DescendingJsonOrder.static DescendingJsonOrder Of(JsonPathExtract)";
        yield return "JsonContains.ParameterReference Probe { get; }";
        yield return "JsonContains.SqlExpression Target { get; }";
        yield return "JsonContains.static JsonContains Of(SqlExpression, ParameterReference)";
        yield return "JsonHasAllKeys.ReadOnlySpan<ParameterReference> Keys { get; }";
        yield return "JsonHasAllKeys.SqlExpression Target { get; }";
        yield return "JsonHasAllKeys.static JsonHasAllKeys Of(SqlExpression, ReadOnlySpan<ParameterReference>)";
        yield return "JsonHasAnyKey.ReadOnlySpan<ParameterReference> Keys { get; }";
        yield return "JsonHasAnyKey.SqlExpression Target { get; }";
        yield return "JsonHasAnyKey.static JsonHasAnyKey Of(SqlExpression, ReadOnlySpan<ParameterReference>)";
        yield return "JsonHasKey.ParameterReference Key { get; }";
        yield return "JsonHasKey.SqlExpression Target { get; }";
        yield return "JsonHasKey.static JsonHasKey Of(SqlExpression, ParameterReference)";
        yield return "JsonPathExtract.Boolean AsText { get; }";
        yield return "JsonPathExtract.ColumnReference Column { get; }";
        yield return "JsonPathExtract.Nullable<> ScalarType { get; }";
        yield return "JsonPathExtract.ReadOnlySpan<String> Path { get; }";
        yield return "JsonPathExtract.static JsonPathExtract Of(ColumnReference, ReadOnlySpan<String>, Boolean, Nullable<>)";
        yield return "JsonScalarType.field Int32 value__";

        foreach (var name in Enum.GetNames<JsonScalarType>())
        {
            yield return $"JsonScalarType.field JsonScalarType {name}";
        }
    }

    /// <summary>The nodes of the schema creation script (ADR-0040) and the capability that writes them.</summary>
    private static System.Collections.Generic.IEnumerable<string> SchemaMembers()
    {
        var nodes = (string[])
            [
                "AddForeignKeyStatement",
                "CreateIndexStatement",
                "CreateSchemaStatement",
                "CreateTableStatement",
            ];

        foreach (var node in nodes)
        {
            yield return $"{node}.override Void Accept(SqlTextWriter)";
            yield return $"ISchemaDdlDialect.abstract Void Write({node}, SqlTextWriter)";
            yield return $"PostgreSqlDialect.Void Write({node}, SqlTextWriter)";
        }

        yield return "AddForeignKeyStatement.KeyColumns Columns { get; }";
        yield return "AddForeignKeyStatement.KeyColumns TargetColumns { get; }";
        yield return "AddForeignKeyStatement.String ConstraintName { get; }";
        yield return "AddForeignKeyStatement.TableName Table { get; }";
        yield return "AddForeignKeyStatement.TableName Target { get; }";
        yield return "AddForeignKeyStatement.static AddForeignKeyStatement Of(TableName, String, KeyColumns, TableName, KeyColumns)";
        yield return "ColumnDeclaration.Boolean IsNullable { get; }";
        yield return "ColumnDeclaration.String Name { get; }";
        yield return "CreateIndexStatement.KeyColumns Columns { get; }";
        yield return "CreateIndexStatement.String IndexName { get; }";
        yield return "CreateIndexStatement.TableName Table { get; }";
        yield return "CreateIndexStatement.static CreateIndexStatement Of(TableName, String, KeyColumns)";
        yield return "CreateSchemaStatement.String Schema { get; }";
        yield return "CreateSchemaStatement.static CreateSchemaStatement Of(String)";
        yield return "CreateTableStatement.IReadOnlyList<ColumnDeclaration> Columns { get; }";
        yield return "CreateTableStatement.TableName Table { get; }";
        yield return "CreateTableStatement.static CreateTableStatement Of(TableName, IEnumerable<ColumnDeclaration>)";
        yield return "ColumnDeclaration.ColumnType Type { get; }";
        yield return "ColumnDeclaration.static ColumnDeclaration Of(String, ColumnType, Boolean)";
        yield return "CreateTableStatement.PrimaryKeyDeclaration? PrimaryKey { get; }";
        yield return "CreateTableStatement.static CreateTableStatement Of(TableName, IEnumerable<ColumnDeclaration>, PrimaryKeyDeclaration)";
        yield return "NamedColumnType.DatabaseTypeName Name { get; }";
        yield return "NamedColumnType.static NamedColumnType Of(DatabaseTypeName)";
        yield return "PrimaryKeyDeclaration.KeyColumns Columns { get; }";
        yield return "PrimaryKeyDeclaration.String Name { get; }";
        yield return "PrimaryKeyDeclaration.static PrimaryKeyDeclaration Of(String, KeyColumns)";
        yield return "TextColumnType.String Text { get; }";
        yield return "TextColumnType.static TextColumnType Of(String)";
        yield return "ISchemaDdlDialect.abstract String? DefaultTypeOf(Type)";
        yield return "ISchemaDdlDialect.abstract Boolean IsBuiltInSchema(String)";
        yield return "ISchemaDdlDialect.abstract Boolean IsBuiltInType(DatabaseTypeName)";
        yield return "ISchemaDdlDialect.abstract Boolean IsCatalogRelationName(String)";
        yield return "ISchemaDdlDialect.abstract Boolean IsCatalogTypeName(String)";
        yield return "ISchemaDdlDialect.abstract Boolean IsReservedSchemaName(String)";
        yield return "PostgreSqlDialect.String? DefaultTypeOf(Type)";
        yield return "PostgreSqlDialect.Boolean IsBuiltInSchema(String)";
        yield return "PostgreSqlDialect.Boolean IsBuiltInType(DatabaseTypeName)";
        yield return "PostgreSqlDialect.Boolean IsCatalogRelationName(String)";
        yield return "PostgreSqlDialect.Boolean IsCatalogTypeName(String)";
        yield return "PostgreSqlDialect.Boolean IsReservedSchemaName(String)";
    }

    private static System.Collections.Generic.IEnumerable<string> JoinMembers()
    {
        var nodes = (string[])
            [
                "AliasedColumn",
                "InnerJoinClause",
                "JoinSelectStatement",
                "QualifiedColumnReference",
                "TableAlias",
            ];

        foreach (var node in nodes)
        {
            yield return $"{node}.override Void Accept(SqlTextWriter)";
            yield return $"ISqlDialect.abstract Void Write({node}, SqlTextWriter)";
            yield return $"PostgreSqlDialect.Void Write({node}, SqlTextWriter)";
        }

        yield return "SqlClause.abstract Void Accept(SqlTextWriter)";
        yield return "AliasedColumn.SqlExpression Expression { get; }";
        yield return "AliasedColumn.String Alias { get; }";
        yield return "AliasedColumn.static AliasedColumn Of(SqlExpression, String)";
        yield return "InnerJoinClause.SqlExpression On { get; }";
        yield return "InnerJoinClause.TableAlias Table { get; }";
        yield return "InnerJoinClause.static InnerJoinClause Of(TableAlias, SqlExpression)";
        yield return "JoinSelectStatement.ReadOnlySpan<InnerJoinClause> Joins { get; }";
        yield return "JoinSelectStatement.ReadOnlySpan<SqlExpression> Columns { get; }";
        yield return "JoinSelectStatement.SqlExpression? Where { get; }";
        yield return "JoinSelectStatement.TableAlias Table { get; }";
        yield return "JoinSelectStatement.static JoinSelectStatement From(TableAlias, ReadOnlySpan<SqlExpression>, ReadOnlySpan<InnerJoinClause>, SqlExpression?)";
        yield return "QualifiedColumnReference.String Alias { get; }";
        yield return "QualifiedColumnReference.String Name { get; }";
        yield return "QualifiedColumnReference.static QualifiedColumnReference Of(String, String)";
        yield return "TableAlias.String Alias { get; }";
        yield return "TableAlias.TableName Table { get; }";
        yield return "TableAlias.static TableAlias Of(TableName, String)";
    }
}
