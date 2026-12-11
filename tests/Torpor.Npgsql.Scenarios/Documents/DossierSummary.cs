using System;
using Torpor.Testing.Publishing.Documents;

namespace Torpor.Npgsql.Scenarios.Documents;

/// <summary>A DTO that reads <c>jsonb</c> columns: the registered document types arrive through the registry.</summary>
public sealed record DossierSummary(Guid Id, string Title, Canvas Canvas, Geometry? Frame);
