using System.Diagnostics.CodeAnalysis;

// The folder and namespace name the feature, as ISession.SetReadOnly does (ADR-0032); the scenarios
// are consumed by no other language.
[assembly: SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Scope = "namespace",
    Target = "~N:Torpor.Npgsql.Scenarios.ReadOnly",
    Justification = "ADR-0032's name for the feature; no other language consumes the scenarios."
)]
