using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Tests.Mapping;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// What the compiler refuses of <c>SqlFragment</c> (ADR-0042, Decisions 1 and 4): no SQL text from a
/// <see cref="string"/>, no format, and no hole without a type.
/// </summary>
public sealed class SqlFragmentCompilationTests
{
    [Test]
    [Arguments("_ = SqlFragment.Of($\"a = {x}\");", "")]
    [Arguments("_ = SqlFragment.Of(text);", "CS1620")]
    [Arguments("_ = SqlFragment.Of(\"a\" + text);", "CS1620")]
    [Arguments("_ = SqlFragment.Of(ref text);", "CS1503")]
    [Arguments("SqlFragment fragment = text;", "CS0029")]
    [Arguments("SqlFragment fragment = $\"a\";", "CS0029")]
    [Arguments("_ = SqlFragment.Of($\"a = {x:N2}\");", "CS1739")]
    [Arguments("_ = SqlFragment.Of($\"a = {x,5}\");", "CS1739")]
    [Arguments("_ = SqlFragment.Of($\"a = {default}\");", "CS0121")]
    [Arguments("_ = SqlFragment.Of($\"a = {null}\");", "CS1503")]
    public async Task OnlyAnInterpolatedStringMakesAFragment(string statement, string expected)
    {
        var compilation = GeneratorHarness.Compilation(
            $$"""
            using Torpor.Sessions.Queries;

            public static class Statements
            {
                public static void Run(int x, string text)
                {
                    {{statement}}
                }
            }
            """
        );

        var errors = compilation
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Id)
            .Distinct();

        await Assert.That(string.Join(",", errors)).IsEqualTo(expected);
    }
}
