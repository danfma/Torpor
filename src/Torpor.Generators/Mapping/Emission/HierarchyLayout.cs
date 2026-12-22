using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// A hierarchy as its writers read it: the root's members, one class per concrete type, and the
/// names generated code adds. It lays nothing out; <see cref="HierarchyModel"/> already did.
/// </summary>
internal sealed class HierarchyLayout
{
    private readonly HierarchyModel _model;

    public HierarchyLayout(EntityMap map)
    {
        Map = map;
        _model = map.Hierarchy!;
        Root = EmittedEntity.Flat(map);

        Members = Root
            .Members.Concat(
                _model.Subtypes.SelectMany(subtype =>
                    DeclaredBy(subtype, EmittedOf(subtype.EntityType, subtype.Members))
                )
            )
            .ToList();

        Types = _model
            .ConcreteTypes.Select(type => new HierarchyType(
                type,
                EmittedOf(type.EntityType, type.Members),
                _model.ReservedPrefix
            ))
            .ToList();
    }

    public EntityMap Map { get; }

    /// <summary>The root with its own members alone, which hold the key, the version and the tenant.</summary>
    public EmittedEntity Root { get; }

    /// <summary>Every member of every type, in shape order, each once.</summary>
    public IReadOnlyList<MemberEmission> Members { get; }

    /// <summary>The types that have rows, in type tag order.</summary>
    public IReadOnlyList<HierarchyType> Types { get; }

    /// <summary>The ordinal of the discriminator, which is the number of root columns.</summary>
    public int DiscriminatorOrdinal => _model.DiscriminatorOrdinal;

    public MappedColumn Discriminator => Map.Discriminator!.Column;

    /// <summary>The snapshot property that says which type the snapshot is of.</summary>
    public string TypeTagProperty => _model.ReservedPrefix + "typeTag";

    /// <summary>Whether any concrete type can bind its full update as column arrays.</summary>
    public bool SupportsUpdateSlices => Types.Any(type => type.Entity.SupportsUpdateSlices);

    /// <summary>The expression a <c>switch</c> over type tags ends with for a tag that names no type.</summary>
    public string UnknownTag(string parameter) =>
        $"throw new {GeneratedSyntax.ArgumentOutOfRangeException}({GeneratedSyntax.Literal(parameter)}, {parameter}, {GeneratedSyntax.Literal($"Not a type tag of {Map.EntityDisplayName}.")})";

    /// <summary>
    /// Writes a member body that returns what <paramref name="call"/> gives for the concrete type
    /// that <paramref name="tag"/> names.
    /// </summary>
    public void WriteReturnByTag(
        CodeWriter code,
        string tag,
        string parameter,
        Func<HierarchyType, string> call
    )
    {
        code.Open($"return {tag} switch");

        foreach (var type in Types)
        {
            code.Line($"{type.Tag} => {call(type)},");
        }

        code.Line($"_ => {UnknownTag(parameter)},");
        code.Close(";");
    }

    /// <summary>Writes a <c>switch</c> statement that runs <paramref name="call"/> for the type of <paramref name="tag"/>.</summary>
    public void WriteSwitchByTag(
        CodeWriter code,
        string tag,
        string parameter,
        Func<HierarchyType, string> call
    )
    {
        code.Open($"switch ({tag})");

        foreach (var type in Types)
        {
            code.Open($"case {type.Tag}:");
            code.Line($"{call(type)};");
            code.Line("break;");
            code.Close();
        }

        code.Line("default:");
        code.Line($"    {UnknownTag(parameter)};");
        code.Close();
    }

    /// <summary>The members of a class of the hierarchy, each writer looking up only its class.</summary>
    private EmittedEntity EmittedOf(string entityType, IEnumerable<HierarchyMember> members) =>
        new(
            Map,
            new MemberScope(
                entityType,
                Map.Table.Display,
                members
                    .Select(member => new ScopedMember(member.Member, member.FirstOrdinal))
                    .ToList()
            )
        );

    private static IEnumerable<MemberEmission> DeclaredBy(
        HierarchySubtype subtype,
        EmittedEntity entity
    )
    {
        var declared = new HashSet<int>(
            subtype.DeclaredMembers.Select(member => member.FirstOrdinal)
        );

        return entity.Members.Where(member => declared.Contains(member.FirstOrdinal));
    }
}

/// <summary>One concrete type of a hierarchy and the names of what is generated for it.</summary>
internal sealed class HierarchyType(
    HierarchyConcreteType model,
    EmittedEntity entity,
    string reservedPrefix
)
{
    public byte Tag => model.Tag;

    public EmittedEntity Entity { get; } = entity;

    public string EntityType => model.EntityType;

    public string EntityName => model.EntityName;

    /// <summary>The discriminator value of the type, as C# writes it.</summary>
    public string DiscriminatorLiteral => model.DiscriminatorLiteral;

    /// <summary>The field that holds the discriminator value as the provider reads it.</summary>
    public string DiscriminatorField => "DiscriminatorValue" + Tag;

    /// <summary>The accessor of the type's constructor.</summary>
    public string Instantiate => $"{reservedPrefix}instantiate{Tag}";

    /// <summary>The private method that does <paramref name="operation"/> for this type.</summary>
    public string Method(string operation) => $"{operation}Type{Tag}";

    /// <summary><paramref name="expression"/> of the root type, as this type.</summary>
    public string Cast(string expression) => $"({EntityType}){expression}";
}
