using System;

namespace Ordering.App;

/// <summary>Thrown when the walkthrough observes something other than what it expects.</summary>
public sealed class ExpectationFailedException(string message) : Exception(message);
