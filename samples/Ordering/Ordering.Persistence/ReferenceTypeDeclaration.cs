using Ordering.Domain.Kernel;
using Torpor.Mapping;

// The domain's own reference type, found by its shape (ADR-0022): the domain references nothing of Torpor.
[assembly: ReferenceType(typeof(Reference<,>))]
