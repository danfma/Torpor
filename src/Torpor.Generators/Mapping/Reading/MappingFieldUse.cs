using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// A mapping read for field use (<see cref="ReadPurpose.FieldUse"/>): what the reader made of it, and
/// the domain fields its generated accessors would use if the mapping is accepted.
/// </summary>
/// <param name="Result">The read, as the generator's pipeline would resolve it.</param>
/// <param name="Fields">The fields, as definitions; they count only for an accepted mapping.</param>
internal sealed record MappingFieldUse(MappingResult Result, IReadOnlyList<IFieldSymbol> Fields);
