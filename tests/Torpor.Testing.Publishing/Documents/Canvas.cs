using System.Collections.Generic;

namespace Torpor.Testing.Publishing.Documents;

/// <summary>
/// A mutable JSON document with nested arrays: stored in a <c>jsonb</c> column through System.Text.Json
/// metadata (ADR-0027), and edited in place by the application.
/// </summary>
public sealed class Canvas
{
    public string Theme { get; set; } = "light";

    public List<Section> Sections { get; set; } = [];
}
