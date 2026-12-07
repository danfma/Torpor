using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Owns statement construction, trailing bindings and one render-context cache entry.</summary>
internal abstract class CriteriaCommandShape
{
    // Not synchronized on purpose: the entry is an immutable record published by one reference write,
    // so a definition shared across threads at worst renders the same text twice.
    private RenderedCriteria? _cached;

    internal string Render<TEntity>(CriteriaRenderContext context, Criterion<TEntity>? predicate)
        where TEntity : class
    {
        if (_cached is { } cached && cached.Context.Equals(context))
        {
            return cached.Text;
        }

        var parameter = 0;
        var where = context.Filter(predicate?.Syntax(ref parameter), ref parameter);
        var statement = Statement(where, parameter);
        var text = new SqlRenderer(context.Dialect, context.Placeholders).Render(statement);
        _cached = new(context, text);

        return text;
    }

    internal abstract void Bind(ParameterSink sink);

    protected abstract SqlStatement Statement(SqlExpression? where, int parameter);

    private sealed record RenderedCriteria(CriteriaRenderContext Context, string Text);
}
