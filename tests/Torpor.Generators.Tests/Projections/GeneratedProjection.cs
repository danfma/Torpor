using System;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Generators.Tests.Projections;

/// <summary>
/// The projection behind the transformer a compiled <c>Transformers.AliasToBean&lt;T&gt;()</c> call
/// returned: getting one proves the call was intercepted, and it runs the generated
/// <c>Shape</c>, <c>Validate</c> and <c>Read</c> as a session would.
/// </summary>
internal sealed class GeneratedProjection
{
    private readonly Assembly _application;
    private readonly Type _projection;
    private readonly ValueConversions _conversions;

    private GeneratedProjection(Assembly application, Type projection, ValueConversions conversions)
    {
        _application = application;
        _projection = projection;
        _conversions = conversions;
    }

    /// <summary>Gets the generated projection type's name.</summary>
    public string TypeName => _projection.Name;

    public ProjectionShape Shape =>
        (ProjectionShape)_projection.GetProperty("Shape", StaticMembers)!.GetValue(null)!;

    private static BindingFlags StaticMembers => BindingFlags.Public | BindingFlags.Static;

    /// <summary>The members of the shape: <c>Id!, Notes?</c>, where <c>!</c> marks a needed one.</summary>
    public string Members =>
        string.Join(
            ", ",
            Enumerable
                .Range(0, Shape.MemberCount)
                .Select(Shape.MemberAt)
                .Select(member => member.Name + (member.IsNeeded ? "!" : "?"))
        );

    /// <summary>A value of an enum the application declares, as a driver would return it.</summary>
    public object EnumValue(string enumType, int value) =>
        Enum.ToObject(_application.GetType(enumType, throwOnError: true)!, value);

    public void Validate() => Invoke("Validate", _conversions, ProjectionColumnReaders.None);

    /// <summary>Reads one row of the named columns, matched as a session matches them.</summary>
    /// <returns>The projected instance.</returns>
    public object Read(params (string Name, object? Value)[] row)
    {
        var header = row.Select(column => column.Name).ToArray();
        var columns = ProjectionColumnResolver.Resolve(Shape, header);
        var reader = new TableReader(header, [.. row.Select(column => column.Value)]);

        return Invoke("Read", reader, columns, ProjectionColumnReaders.None, _conversions)!;
    }

    /// <summary>
    /// Runs the static method <c>Shop.Calls.{method}</c> of a loaded test assembly, which returns
    /// the transformer of an <c>AliasToBean</c> call, and finds its projection. The value
    /// conversions are those <c>Shop.Registrations.Register</c> registers, when the assembly has it.
    /// </summary>
    public static GeneratedProjection Behind(Assembly assembly, string method = "Transformer")
    {
        var transformer = Call(assembly.GetType("Shop.Calls", throwOnError: true)!, method)!;
        var catalog = new MappingCatalog();

        if (assembly.GetType("Shop.Registrations") is { } registrations)
        {
            Call(registrations, "Register", catalog);
        }

        return new GeneratedProjection(
            assembly,
            transformer.GetType().GetGenericArguments()[1],
            catalog.BuildConversions()
        );
    }

    private object? Invoke(string method, params object[] arguments) =>
        Call(_projection, method, arguments);

    private static object? Call(Type type, string method, params object[] arguments)
    {
        try
        {
            return type.GetMethod(method, StaticMembers)!.Invoke(null, arguments);
        }
        catch (TargetInvocationException failure) when (failure.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Throw(inner);

            throw;
        }
    }
}
