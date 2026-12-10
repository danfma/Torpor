using Torpor.Mapping;
using Torpor.Testing.Kernel;

// The fixtures' domains share one reference type (ADR-0022): one per infrastructure assembly.
[assembly: ReferenceType(typeof(Reference<,>))]
