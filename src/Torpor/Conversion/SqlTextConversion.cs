namespace Torpor.Conversion;

/// <summary>
/// The entry of a type that holds SQL text: a fragment, or a collection of fragments, which no hole
/// may bind as a value (ADR-0042, Decision 4).
/// </summary>
/// <param name="typeName">How the message names <typeparamref name="T"/>.</param>
/// <param name="remedy">What to write instead.</param>
internal sealed class SqlTextConversion<T>(string typeName, string remedy) : RejectedConversion<T>
{
    public override string Registration => $"SQL text {typeName}";

    protected override string Reason => $"'{typeName}' is SQL text, not a value: {remedy}.";
}
