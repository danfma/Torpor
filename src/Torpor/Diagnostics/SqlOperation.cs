using System;
using System.Data.Common;

namespace Torpor.Diagnostics;

/// <summary>
/// The <c>db.operation.name</c> of a statement (ADR-0028, Decision 5): its first keyword, when it
/// is one the conventions' examples name, as a constant string, so naming a span allocates
/// nothing.
/// </summary>
internal static class SqlOperation
{
    private static readonly string[] Keywords = ["SELECT", "INSERT", "UPDATE", "DELETE", "WITH"];

    private static readonly string[] Batches =
    [
        "BATCH SELECT",
        "BATCH INSERT",
        "BATCH UPDATE",
        "BATCH DELETE",
        "BATCH WITH",
    ];

    private const string Batch = "BATCH";

    /// <summary>Names the operation of one statement.</summary>
    /// <param name="statement">The statement's text.</param>
    /// <returns>The keyword, or <see langword="null"/> when it is not a known one.</returns>
    public static string? Of(string? statement) => KeywordAt(IndexOf(statement));

    /// <summary>
    /// Names the operation of a batch: <c>BATCH</c> and the common keyword when every statement
    /// shares one, otherwise <c>BATCH</c>.
    /// </summary>
    /// <param name="batch">The batch.</param>
    /// <returns>The operation name.</returns>
    public static string OfBatch(DbBatch batch)
    {
        var commands = batch.BatchCommands;
        var common = -1;

        for (var index = 0; index < commands.Count; index++)
        {
            var keyword = IndexOf(commands[index].CommandText);

            if (keyword < 0 || (common >= 0 && keyword != common))
            {
                return Batch;
            }

            common = keyword;
        }

        return common < 0 ? Batch : Batches[common];
    }

    private static string? KeywordAt(int index) => index < 0 ? null : Keywords[index];

    private static int IndexOf(string? statement)
    {
        if (statement is null)
        {
            return -1;
        }

        var text = statement.AsSpan().TrimStart();

        for (var index = 0; index < Keywords.Length; index++)
        {
            var keyword = Keywords[index];

            if (
                text.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)
                && (text.Length == keyword.Length || !char.IsLetterOrDigit(text[keyword.Length]))
            )
            {
                return index;
            }
        }

        return -1;
    }
}
