using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The C# compiler lowers <c>session.CreateSQLQuery($"…")</c> into calls compiled into user
/// assemblies: the handler's constructors, <c>AppendLiteral</c>, both <c>AppendFormatted</c>
/// overloads and <c>CreateSQLQuery</c> itself, with <see cref="PreparedSqlQuery"/> passing between
/// the session and the handler. They are a binary contract (ADR-0006, Decision 7; ADR-0033,
/// Decisions 1 and 5): these lists change only with an explicit public surface decision.
/// </summary>
public sealed class PublicQueryContractTests
{
    [Test]
    public async Task TheHandlerExposesOnlyWhatTheCompilerCalls()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(SqlQueryHandler))))
            .IsEqualTo(
                "SqlQueryHandler..ctor(Int32, Int32, ISession) | "
                    + "SqlQueryHandler..ctor(Int32, Int32, IStatelessSession) | "
                    + "SqlQueryHandler.Void AppendFormatted(MappedName) | "
                    + "SqlQueryHandler.Void AppendFormatted(Nullable<>) | "
                    + "SqlQueryHandler.Void AppendFormatted(SqlFragment) | "
                    + "SqlQueryHandler.Void AppendFormatted(T?) | "
                    + "SqlQueryHandler.Void AppendLiteral(String)"
            );

        await Assert
            .That(string.Join(" | ", PublicSurface.GenericSignaturesOf(typeof(SqlQueryHandler))))
            .IsEqualTo(
                "SqlQueryHandler.AppendFormatted<T : struct>(Nullable<T>) | "
                    + "SqlQueryHandler.AppendFormatted<T>(T)"
            );
    }

    /// <summary>
    /// A fragment is public API of ADR-0042, Decision 1, and its handler is what the compiler calls
    /// for <c>SqlFragment.Of($"…")</c>, compiled into user assemblies.
    /// </summary>
    [Test]
    public async Task TheFragmentAndItsHandlerExposeOnlyWhatTheAdrDecided()
    {
        await Assert
            .That(SurfaceOf(typeof(SqlFragment)))
            .IsEqualTo(
                "SqlFragment.Boolean IsEmpty { get; } | "
                    + "SqlFragment.static SqlFragment And(ReadOnlySpan<SqlFragment>) | "
                    + "SqlFragment.static SqlFragment Empty { get; } | "
                    + "SqlFragment.static SqlFragment Of(SqlFragmentHandler&) | "
                    + "SqlFragment.static SqlFragment Or(ReadOnlySpan<SqlFragment>) | "
                    + "SqlFragment.static SqlFragment Where(ReadOnlySpan<SqlFragment>)"
            );

        await Assert
            .That(SurfaceOf(typeof(SqlFragmentHandler)))
            .IsEqualTo(
                "SqlFragmentHandler..ctor(Int32, Int32) | "
                    + "SqlFragmentHandler.Void AppendFormatted(MappedName) | "
                    + "SqlFragmentHandler.Void AppendFormatted(Nullable<>) | "
                    + "SqlFragmentHandler.Void AppendFormatted(SqlFragment) | "
                    + "SqlFragmentHandler.Void AppendFormatted(T?) | "
                    + "SqlFragmentHandler.Void AppendLiteral(String)"
            );

        await Assert
            .That(
                string.Join(" | ", PublicSurface.GenericSignaturesOf(typeof(SqlFragmentHandler)))
            )
            .IsEqualTo(
                "SqlFragmentHandler.AppendFormatted<T : struct>(Nullable<T>) | "
                    + "SqlFragmentHandler.AppendFormatted<T>(T)"
            );
    }

    /// <summary>Only Torpor builds one: no public constructor or member to depend on.</summary>
    [Test]
    public async Task ThePreparedQueryExposesNothing()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(PreparedSqlQuery))))
            .IsEqualTo("");
    }

    [Test]
    public async Task TheSessionKeepsTheNativeSqlEntryPoints()
    {
        await Assert
            .That(
                string.Join(
                    " | ",
                    PublicSurface
                        .Of(typeof(ISession))
                        .Where(member =>
                            member.Contains("SQLQuery", System.StringComparison.Ordinal)
                        )
                )
            )
            .IsEqualTo(
                "ISession.abstract ISQLQuery CreateSQLQuery(SqlQueryHandler&) | "
                    + "ISession.abstract PreparedSqlQuery PrepareSQLQuery()"
            );

        await Assert
            .That(
                string.Join(
                    " | ",
                    PublicSurface
                        .Of(typeof(IStatelessSession))
                        .Where(member =>
                            member.Contains("SQLQuery", System.StringComparison.Ordinal)
                        )
                )
            )
            .IsEqualTo(
                "IStatelessSession.abstract ISQLQuery CreateSQLQuery(SqlQueryHandler&) | "
                    + "IStatelessSession.abstract PreparedSqlQuery PrepareSQLQuery()"
            );
    }

    /// <summary>
    /// What generated projection code calls and implements (ADR-0006, Decision 7; ADR-0015): the
    /// port, the shape it declares, the column map it reads through, and the transformer its
    /// interceptor returns.
    /// </summary>
    [Test]
    public async Task TheProjectionPortKeepsWhatGeneratedCodeCalls()
    {
        await Assert
            .That(SurfaceOf(typeof(IProjection<>)))
            .IsEqualTo(
                "IProjection`1.static Boolean UsesColumnReaders { get; } | "
                    + "IProjection`1.static ProjectionShape Shape { get; } | "
                    + "IProjection`1.static TResult Read(DbDataReader, ProjectionColumnMap, ProjectionColumnReaders, ValueConversions) | "
                    + "IProjection`1.static Void Validate(ValueConversions, ProjectionColumnReaders)"
            );

        await Assert
            .That(SurfaceOf(typeof(ProjectionShape)))
            .IsEqualTo(
                "ProjectionShape.Int32 MemberCount { get; } | "
                    + "ProjectionShape.InvalidOperationException NullInMember(Int32, String) | "
                    + "ProjectionShape.InvalidOperationException NullInProjectedMember(Int32, String) | "
                    + "ProjectionShape.String ResultName { get; } | "
                    + "ProjectionShape.static ProjectionShape Create(String, ProjectionMember[])"
            );

        await Assert
            .That(SurfaceOf(typeof(ProjectionMember)))
            .IsEqualTo(
                "ProjectionMember.Boolean IsNeeded { get; } | "
                    + "ProjectionMember.String Name { get; } | "
                    + "ProjectionMember.static ProjectionMember Needed(String, String[]) | "
                    + "ProjectionMember.static ProjectionMember Optional(String, String[])"
            );

        await Assert
            .That(SurfaceOf(typeof(ProjectionColumnMap)))
            .IsEqualTo(
                "ProjectionColumnMap.Boolean Has(Int32) | "
                    + "ProjectionColumnMap.Int32 Item { get; }"
            );

        await Assert
            .That(SurfaceOf(typeof(ProjectionColumnReaders)))
            .IsEqualTo(
                "ProjectionColumnReaders.Boolean IsNone { get; } | "
                    + "ProjectionColumnReaders.Boolean TryGet(Int32, Func`3&?) | "
                    + "ProjectionColumnReaders.Void EnsureMember(Int32) | "
                    + "ProjectionColumnReaders.static ProjectionColumnReaders None { get; }"
            );

        await Assert
            .That(SurfaceOf(typeof(ResultTransformer<>)))
            .IsEqualTo("ResultTransformer`1.static ResultTransformer<TResult> Generated()");

        await Assert
            .That(SurfaceOf(typeof(Transformers)))
            .IsEqualTo("Transformers.static ResultTransformer<TResult> AliasToBean()");
    }

    /// <summary>
    /// User code compiles <c>&amp;&amp;</c>, <c>||</c> and <c>!</c> into calls to these operators
    /// (ADR-0038, Decision 2); the type has no other public member.
    /// </summary>
    [Test]
    public async Task TheCriterionExposesOnlyItsLogicalOperators()
    {
        await Assert.That(SurfaceOf(typeof(Criterion<>))).IsEqualTo("");

        await Assert
            .That(string.Join(" | ", PublicSurface.OperatorsOf(typeof(Criterion<>))))
            .IsEqualTo(
                "Criterion`1.static Boolean op_False(Criterion<TEntity>) | "
                    + "Criterion`1.static Boolean op_True(Criterion<TEntity>) | "
                    + "Criterion`1.static Criterion<TEntity> op_BitwiseAnd(Criterion<TEntity>, Criterion<TEntity>) | "
                    + "Criterion`1.static Criterion<TEntity> op_BitwiseOr(Criterion<TEntity>, Criterion<TEntity>) | "
                    + "Criterion`1.static Criterion<TEntity> op_LogicalNot(Criterion<TEntity>)"
            );
    }

    private static string SurfaceOf(System.Type type) => string.Join(" | ", PublicSurface.Of(type));
}
