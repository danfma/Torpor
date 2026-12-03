namespace Ordering.App;

/// <summary>Checks what the walkthrough observes; a failed check ends the run.</summary>
public static class Expect
{
    /// <summary>Fails with <paramref name="message"/> unless <paramref name="condition"/> holds.</summary>
    public static void That(bool condition, string message)
    {
        if (!condition)
        {
            throw new ExpectationFailedException(message);
        }
    }

    /// <summary>Returns <paramref name="value"/>, or fails with <paramref name="message"/> when it is null.</summary>
    public static T Found<T>(T? value, string message)
        where T : class => value ?? throw new ExpectationFailedException(message);
}
