using System;
using System.Runtime.CompilerServices;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Turns TUnit's HTML reporter off for this project, before the engine starts: the reporter
/// registers an activity listener for every activity source, so with it the <c>Torpor</c> source
/// always has a listener and the zero-cost gate of statement observability (ADR-0028, Decision 7)
/// would measure the observed path instead.
/// </summary>
internal static class NoReporterListener
{
    [ModuleInitializer]
    internal static void DisableHtmlReporter() =>
        Environment.SetEnvironmentVariable("TUNIT_DISABLE_HTML_REPORTER", "true");
}
