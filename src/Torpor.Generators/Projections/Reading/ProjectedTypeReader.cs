using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Projections.Reading;

/// <summary>
/// Reads the type argument of one <c>AliasToBean&lt;T&gt;()</c> call into a
/// <see cref="ProjectedType"/> (ADR-0006, Decision 7, "Supported DTOs"): a non-abstract class the
/// generated code can name, its one public constructor, and its public settable properties. What
/// it cannot project is a diagnostic at the call; it reads public members only, because that is
/// what a reference assembly shows (ADR-0003, finding 2).
/// </summary>
internal sealed class ProjectedTypeReader
{
    private readonly Compilation _compilation;
    private readonly SourceSpan? _call;
    private readonly List<PipelineDiagnostic> _diagnostics = [];

    /// <summary>Creates the reader of one call.</summary>
    /// <param name="compilation">The compilation of the call, which the generated code joins.</param>
    /// <param name="call">Where the diagnostics are reported.</param>
    public ProjectedTypeReader(Compilation compilation, SourceSpan? call)
    {
        _compilation = compilation;
        _call = call;
    }

    /// <summary>Gets what the read reported; a blocking one means <see cref="Read"/> returned null.</summary>
    public IReadOnlyList<PipelineDiagnostic> Diagnostics => _diagnostics;

    /// <summary>Reads the projected type, or reports why it cannot be projected.</summary>
    /// <returns>The type; null after a blocking diagnostic, or for a type the compiler already rejects.</returns>
    public ProjectedType? Read(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Error)
        {
            return null;
        }

        var name = TypeDisplay.Readable(type);

        if (
            type
            is not INamedTypeSymbol
            {
                TypeKind: TypeKind.Class,
                SpecialType: not (SpecialType.System_Object or SpecialType.System_String)
            } candidate
        )
        {
            return Rejected(ProjectionDiagnostics.NotAClass, name);
        }

        if (!IsAccessible(candidate))
        {
            return Rejected(ProjectionDiagnostics.InaccessibleType, name);
        }

        if (candidate.IsAbstract)
        {
            return Rejected(ProjectionDiagnostics.AbstractType, name);
        }

        if (ConstructorOf(candidate, name) is not { } constructor)
        {
            return null;
        }

        var members = ProjectedMembers.Of(candidate, constructor);

        foreach (var hidden in ProjectedMembers.HiddenRequiredOf(candidate, constructor))
        {
            Report(ProjectionDiagnostics.HiddenRequiredMember, hidden, name);
        }

        ReportObliviousMembers(members, name);
        ReportSharedNames(members, name);

        return _diagnostics.Any(diagnostic => diagnostic.IsBlocking)
            ? null
            : new ProjectedType(
                // Without a top-level `?`: `AliasToBean<Tag?>()` already warns (CS8634), and the
                // name is used in `new`.
                TypeDisplay.Qualified(
                    candidate.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
                ),
                name,
                candidate.Name,
                EquatableArray.From(members.Select(member => member.Member))
            );
    }

    /// <summary>
    /// Whether the generated <c>file</c> type, in another file of this compilation, can name the
    /// type and its type arguments.
    /// </summary>
    private bool IsAccessible(INamedTypeSymbol type) =>
        TypeAccessibility.IsVisibleToGeneratedCode(type)
        && _compilation.IsSymbolAccessibleWithin(type, _compilation.Assembly);

    /// <summary>
    /// The constructor a row goes through: the only public one, or a record's primary constructor
    /// when it has others. A record's copy constructor is never a candidate.
    /// </summary>
    private IMethodSymbol? ConstructorOf(INamedTypeSymbol type, string name)
    {
        var candidates = type
            .InstanceConstructors.Where(constructor =>
                constructor.DeclaredAccessibility == Accessibility.Public
                && !IsCopyConstructor(constructor)
                && constructor.Parameters.All(parameter =>
                    parameter.RefKind is RefKind.None or RefKind.In
                )
            )
            .ToArray();

        if (candidates.Length == 1)
        {
            return candidates[0];
        }

        if (candidates.Length == 0)
        {
            Report(ProjectionDiagnostics.NoPublicConstructor, name);

            return null;
        }

        var primary = type.IsRecord ? candidates.Where(IsPrimary).ToArray() : [];

        if (primary.Length == 1)
        {
            return primary[0];
        }

        Report(
            ProjectionDiagnostics.AmbiguousConstructor,
            name,
            candidates.Length.ToString(CultureInfo.InvariantCulture)
        );

        return null;
    }

    private void ReportObliviousMembers(IReadOnlyList<ReadMember> members, string type)
    {
        foreach (var member in members.Where(member => member.IsOblivious))
        {
            Report(ProjectionDiagnostics.ObliviousMember, member.Member.Name, type);
        }
    }

    /// <summary>Two members that accept one column name, ignoring case: reported once per pair.</summary>
    private void ReportSharedNames(IReadOnlyList<ReadMember> members, string type)
    {
        for (var later = 1; later < members.Count; later++)
        {
            for (var earlier = 0; earlier < later; earlier++)
            {
                var shared = members[later]
                    .Member.AcceptedNames.FirstOrDefault(name =>
                        members[earlier]
                            .Member.AcceptedNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                    );

                if (shared is not null)
                {
                    Report(
                        ProjectionDiagnostics.SharedColumnName,
                        members[earlier].Member.Name,
                        members[later].Member.Name,
                        type,
                        shared
                    );
                }
            }
        }
    }

    private ProjectedType? Rejected(DiagnosticDescriptor descriptor, string type)
    {
        Report(descriptor, type);

        return null;
    }

    private void Report(DiagnosticDescriptor descriptor, params string[] arguments) =>
        _diagnostics.Add(
            PipelineDiagnostic.OfSpan(descriptor, _call, EquatableArray.From(arguments))
        );

    /// <summary>A record's <c>(Record original)</c> constructor, which <c>with</c> calls.</summary>
    private static bool IsCopyConstructor(IMethodSymbol constructor) =>
        constructor.ContainingType.IsRecord
        && constructor.Parameters.Length == 1
        && SymbolEqualityComparer.Default.Equals(
            constructor.Parameters[0].Type,
            constructor.ContainingType
        );

    /// <summary>
    /// Whether a constructor is declared by the type declaration itself
    /// (<c>record Label(string Text)</c>): visible for a type of this compilation only. A record
    /// from a reference with several public constructors is ambiguous.
    /// </summary>
    private static bool IsPrimary(IMethodSymbol constructor) =>
        constructor.DeclaringSyntaxReferences.Any(reference =>
            reference.GetSyntax() is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax
        );
}
