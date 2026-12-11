using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>PostgreSQL with square-bracket quoting, to see a node written by the writer's dialect.</summary>
internal sealed class QuotingBracketDialect : DelegatingDialect
{
    public override string QuoteIdentifier(string identifier) => $"[{identifier}]";
}
