using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Contexts;

namespace Torpor.Npgsql.Scenarios.QueryTexts;

/// <summary>Each function of <c>[Query]</c>, in both of its spellings where it has two (ADR-0023, slice 4).</summary>
[Aggregate(typeof(Caption))]
[SqlFunction("strpos", typeof(int), typeof(string), typeof(string))]
[SqlFunction("pg_catalog.textregexeq", typeof(bool), typeof(string), typeof(string))]
internal sealed partial class CaptionShelf
{
    internal sealed partial class CaptionRepository
    {
        [Query(
            "from c in Captions where ids.Contains(c.Id) && c.Title.ToLower() == text orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> Lowered(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && lower(c.Title) == text orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> LoweredInSql(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && c.Title.ToUpper() == text orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> Raised(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && upper(c.Title) == text orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> RaisedInSql(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && c.Title.StartsWith(text) orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> Starting(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && starts_with(c.Title, text) orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> StartingInSql(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && (c.Note ?? \"none\") == text orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> Noted(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && coalesce(c.Note, \"none\") == text orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> NotedInSql(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && c.Title.EndsWith(text) orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> Ending(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && c.Title.Contains(text) orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> Holding(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && like(c.Title, pattern) orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> Matching(Guid[] ids, string pattern);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && trim(c.Title) == text orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> Trimmed(Guid[] ids, string text);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && length(c.Title) > limit orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> LongerThan(Guid[] ids, int limit);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && strpos(c.Title, part) > 0 orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> HoldingByPosition(Guid[] ids, string part);

        [Query(
            "from c in Captions where ids.Contains(c.Id) && pg_catalog.textregexeq(c.Title, pattern) orderby c.Id select c"
        )]
        public partial ValueTask<IList<Caption>> MatchingExpression(Guid[] ids, string pattern);
    }
}
