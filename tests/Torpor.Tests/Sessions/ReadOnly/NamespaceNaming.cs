using System.Diagnostics.CodeAnalysis;

// The folder and namespace name the feature, as ISession.SetReadOnly does (ADR-0032); the test
// assembly is consumed by no other language.
[assembly: SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Scope = "namespace",
    Target = "~N:Torpor.Tests.Sessions.ReadOnly",
    Justification = "ADR-0032's name for the feature; no other language consumes the tests."
)]
