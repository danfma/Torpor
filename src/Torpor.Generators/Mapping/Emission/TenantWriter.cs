using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes <c>EnsureTenant</c> and <c>FillTenant</c>. The tenant is one of the root's columns, so a
/// hierarchy writes them once. <paramref name="splitsCore"/> moves the check into a private method,
/// which column-array binding calls too.
/// </summary>
internal sealed class TenantWriter(
    CodeWriter code,
    EmittedEntity entity,
    string contract,
    bool splitsCore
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

        if (entity.Map.Tenant is { } member)
        {
            WriteOwnTenant(member);

            foreach (
                var reference in entity
                    .Members.Select(item => item.Writer)
                    .OfType<ReferenceMemberWriter>()
            )
            {
                reference.WriteTenantVerification(code);
            }
        }

        code.Close();
    }

    /// <summary>
    /// The one place that assigns the tenant: an unset member takes the session's, a set one is
    /// left alone. Empty for an entity that is not tenant-scoped.
    /// </summary>
    public void WriteFillTenant()
    {
        code.Line(InheritDoc);
        code.Open(
            $"static void {contract}.FillTenant({entity.EntityType} entity, global::System.Guid tenant)"
        );

        if (entity.Map.Tenant is { } member)
        {
            var access = TenantAccess(member);

            var filled = member.Columns[0].Conversion is { } conversion
                ? $"{TenantFromProvider(conversion)}(tenant)"
                : "tenant";

            code.Open($"if ({UnsetTenant(member, access)})");
            code.Line($"{access} = {filled};");
            code.Close();
        }

        code.Close();
    }

    /// <summary>
    /// The entity's own tenant: one that is set must be the session's; an unset one is accepted
    /// only where the assignment says so, and only if the value a fill would assign reads back as
    /// the session's tenant. Nothing is assigned here, and no converter receives an unset value.
    /// </summary>
    private void WriteOwnTenant(MemberMap member)
    {
        var access = TenantAccess(member);
        var conversion = member.Columns[0].Conversion;

        var mismatch =
            $"new {TorporRuntime.TenantMismatchException}(typeof({entity.EntityType}), {AccessorsClass}.{entity.Identity.Map.AccessorName}(entity), operation)";

        code.Open($"if ({UnsetTenant(member, access)})");
        code.Open($"if ((assignment & {TorporRuntime.AcceptUnsetTenant}) == 0)");
        code.Line($"throw {mismatch};");
        code.Close();

        if (conversion is not null)
        {
            code.Line($"var filled = {TenantFromProvider(conversion)}(tenant);");
            code.Open(
                $"if ({UnsetTenant(member, "filled")} || {TenantToProvider(conversion)}(filled) != tenant)"
            );
            code.Line($"throw {mismatch};");
            code.Close();
        }

        code.Close();

        var provided = conversion is null ? access : $"{TenantToProvider(conversion)}({access})";

        code.Open($"else if ({provided} != tenant)");
        code.Line($"throw {mismatch};");
        code.Close();
    }

    private static string TenantAccess(MemberMap member) =>
        $"{AccessorsClass}.{member.AccessorName}(entity)";

    private static string UnsetTenant(MemberMap member, string value) =>
        $"{GeneratedSyntax.EqualityComparer}<{member.FieldType}>.Default.Equals({value}, default!)";

    // Method groups of the converter helpers: a tenant's conversion is a named converter, never a
    // JSON document (AsJsonb on a tenant is TORP0120), so its raw type names are the helpers' own.
    private static string TenantFromProvider(ColumnConversion conversion) =>
        $"{FromProvider}<{conversion.Converter}, {conversion.Domain}, {conversion.Provider}>";

    private static string TenantToProvider(ColumnConversion conversion) =>
        $"{ToProvider}<{conversion.Converter}, {conversion.Domain}, {conversion.Provider}>";
}
