namespace Torpor.Generators.Contexts;

/// <summary>
/// A function a refused <c>[SqlFunction]</c> meant to declare. Its refusal is reported on the
/// declaration, so a query that calls it says nothing more (TORP0095).
/// </summary>
internal sealed record RefusedFunction(string Name, int Arguments);
