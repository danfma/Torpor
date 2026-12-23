using System;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the signatures of <c>EnsureTenant</c> and <c>FillTenant</c>, whose bodies
/// <see cref="TenantBodyWriter"/> writes. A hierarchy writes them once, for the root's members: its
/// tenant is one of them, so <c>FillTenant</c> stays on the root. <c>EnsureTenant</c> also reads the
/// references, and <paramref name="writeSubtypeChecks"/> ends it with those a subtype declares.
/// <paramref name="splitsCore"/> moves the check into a private method, which column-array binding
/// calls too.
/// </summary>
internal sealed class TenantWriter(
    CodeWriter code,
    EmittedEntity entity,
    string contract,
    bool splitsCore,
    Action? writeSubtypeChecks = null
)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private const string EnsureParameters =
        $"global::System.Guid tenant, {TorporRuntime.TenantAssignment} assignment, string operation";

    public void WriteEnsureTenant()
    {
        code.Line(InheritDoc);

        code.Open(
            $"static void {contract}.EnsureTenant({entity.EntityType} entity, {EnsureParameters})"
        );

        if (entity.Map.Tenant is not null && splitsCore)
        {
            code.Line("EnsureTenantCore(entity, tenant, assignment, operation);");
            code.Close();
            code.Line();

            code.Open(
                $"private static void EnsureTenantCore({entity.EntityType} entity, {EnsureParameters})"
            );
        }

        new TenantBodyWriter(code, entity).WriteCheck();
        writeSubtypeChecks?.Invoke();

        code.Close();
    }

    public void WriteFillTenant()
    {
        code.Line(InheritDoc);

        code.Open(
            $"static void {contract}.FillTenant({entity.EntityType} entity, global::System.Guid tenant)"
        );

        new TenantBodyWriter(code, entity).WriteFill();

        code.Close();
    }
}
