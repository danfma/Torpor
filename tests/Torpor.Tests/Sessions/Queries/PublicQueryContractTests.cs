using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The C# compiler lowers <c>session.CreateSQLQuery($"…")</c> into calls compiled into user
/// assemblies: the handler's constructor, <c>AppendLiteral</c>, both <c>AppendFormatted</c>
/// overloads and <c>CreateSQLQuery</c> itself, with <see cref="PreparedSqlQuery"/> passing between
/// the session and the handler. They are a binary contract (ADR-0006, Decision 7): these lists
/// change only with a break marked <c>!</c>.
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
    }
}
