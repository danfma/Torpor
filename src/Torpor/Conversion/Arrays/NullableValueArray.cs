using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>The array of a value provider type, <c>TValue?[]</c>.</summary>
internal sealed class NullableValueArray<TValue>(int length) : NullableProviderArray<TValue>
    where TValue : struct
{
    private readonly TValue?[] _values = new TValue?[length];

    public override void Set(int index, TValue value) => _values[index] = value;

    public override void AddTo(ParameterSink sink) => sink.Add(_values);
}
