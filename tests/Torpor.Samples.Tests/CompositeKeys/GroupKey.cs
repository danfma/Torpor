using System;

namespace Torpor.Samples.Tests.CompositeKeys;

internal readonly record struct GroupKey(Guid TenantId, string Code);
