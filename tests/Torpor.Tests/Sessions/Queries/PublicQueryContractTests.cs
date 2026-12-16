using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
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
                "IProjection`1.static ProjectionShape Shape { get; } | "
                    + "IProjection`1.static TResult Read(DbDataReader, ProjectionColumnMap, ValueConversions) | "
                    + "IProjection`1.static Void Validate(ValueConversions)"
            );
        await Assert
            .That(SurfaceOf(typeof(ProjectionShape)))
            .IsEqualTo(
                "ProjectionShape.Int32 MemberCount { get; } | "
                    + "ProjectionShape.InvalidOperationException NullInMember(Int32, String) | "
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
            .That(SurfaceOf(typeof(ResultTransformer<>)))
            .IsEqualTo("ResultTransformer`1.static ResultTransformer<TResult> Generated()");
        await Assert
            .That(SurfaceOf(typeof(Transformers)))
            .IsEqualTo("Transformers.static ResultTransformer<TResult> AliasToBean()");
    }

    private static string SurfaceOf(System.Type type) => string.Join(" | ", PublicSurface.Of(type));
}
