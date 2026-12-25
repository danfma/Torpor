namespace Torpor.Sessions.Joins;

/// <summary>One join write of a flush.</summary>
/// <param name="Owner">The owner it belongs to.</param>
/// <param name="Keys">The target keys of its bag; <see langword="null"/> for a delete by owner.</param>
/// <param name="Position">The position of the target in those keys.</param>
internal readonly record struct JoinWrite(JoinOwner Owner, IJoinKeys? Keys, int Position);
