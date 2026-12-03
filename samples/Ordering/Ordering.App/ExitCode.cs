namespace Ordering.App;

/// <summary>What the process reports to the shell.</summary>
public enum ExitCode
{
    Success = 0,
    ExpectationFailed = 1,
    MissingConnectionString = 2,
    Unexpected = 3,
}
