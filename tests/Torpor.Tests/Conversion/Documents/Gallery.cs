using System.Collections.Generic;

namespace Torpor.Tests.Conversion.Documents;

/// <summary>A mutable class document with a nested array, the shape of an application's JSON column.</summary>
public sealed class Gallery
{
    public string Title { get; set; } = "";

    public List<Picture> Pictures { get; set; } = [];
}
