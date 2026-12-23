using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>The array of a reference provider type, whose NULL elements are null entries.</summary>
internal sealed class NullableReferenceArray<TProvider>(int length)
    : NullableProviderArray<TProvider>
    where TProvider : notnull
{
    private readonly TProvider[] _values = new TProvider[length];

    public override void Set(int index, TProvider value) => _values[index] = value;

    public override void AddTo(ParameterSink sink) => sink.Add(_values);
}
