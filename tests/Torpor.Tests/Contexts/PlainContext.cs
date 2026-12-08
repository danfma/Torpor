using Torpor.Contexts;
using Torpor.Sessions;

namespace Torpor.Tests.Contexts;

/// <summary>The smallest context: what the generator derives from, with no aggregate.</summary>
internal sealed class PlainContext(ISession session) : SessionContext(session);
