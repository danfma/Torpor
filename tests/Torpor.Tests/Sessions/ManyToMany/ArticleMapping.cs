using Torpor.Mapping;

namespace Torpor.Tests.Sessions.ManyToMany;

internal sealed class ArticleMapping : ClassMapping<Article>
{
    public ArticleMapping()
    {
        Table("articles");
        Id<int>("<Id>k__BackingField").Column("id");

        ManyToMany<Label>("_labels")
            .Table("article_labels")
            .Key("article_id")
            .ManyToMany("label_id");
    }
}

internal sealed class LabelMapping : ClassMapping<Label>
{
    public LabelMapping()
    {
        Table("labels");
        Id<int>("<Id>k__BackingField").Column("id");
        ManyToMany<Article>("_articles").Inverse("_labels");
    }
}
