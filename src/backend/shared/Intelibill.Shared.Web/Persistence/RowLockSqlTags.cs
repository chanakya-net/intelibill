namespace Intelibill.Shared.Web.Persistence;

internal static class RowLockSqlTags
{
    internal static string? Clause(ReadOnlySpan<char> comment) => comment switch
    {
        "-- " + RowLockQueryableExtensions.UpdateTag => "FOR UPDATE",
        "-- " + RowLockQueryableExtensions.NoKeyUpdateTag => "FOR NO KEY UPDATE",
        "-- " + RowLockQueryableExtensions.ShareTag => "FOR SHARE",
        "-- " + RowLockQueryableExtensions.SkipLockedTag => "FOR UPDATE SKIP LOCKED",
        _ => null,
    };

    // Inspect SQL comments, never quoted values: prepended SQL must not silently turn a tagged query into an unlocked query.
    internal static bool ContainsLockTag(ReadOnlySpan<char> sql)
    {
        if (!sql.Contains("intelibill:lock:", StringComparison.Ordinal))
        {
            return false;
        }

        var index = 0;
        while (index < sql.Length)
        {
            if (sql[index] is '\'' or '"')
            {
                index = SkipQuoted(sql, index);
            }
            else if (sql[index] == '$')
            {
                index = SkipDollarQuoted(sql, index);
            }
            else if (sql[index..].StartsWith("/*", StringComparison.Ordinal))
            {
                index = SkipBlockComment(sql, index);
            }
            else if (sql[index..].StartsWith("--", StringComparison.Ordinal))
            {
                var length = sql[index..].IndexOf('\n');
                var end = length < 0 ? sql.Length : index + length;
                if (Clause(sql[index..end].TrimEnd()) is not null)
                {
                    return true;
                }

                index = end;
            }
            else
            {
                index++;
            }
        }
        return false;
    }

    private static int SkipQuoted(ReadOnlySpan<char> sql, int start)
    {
        var quote = sql[start];
        var escaped = quote == '\'' && start > 0 && sql[start - 1] is 'E' or 'e';
        var index = start + 1;
        while (index < sql.Length)
        {
            if (escaped && sql[index] == '\\')
            {
                index += 2;
            }
            else if (sql[index++] == quote)
            {
                if (index == sql.Length || sql[index] != quote)
                {
                    return index;
                }

                index++;
            }
        }
        return sql.Length;
    }

    private static int SkipDollarQuoted(ReadOnlySpan<char> sql, int start)
    {
        var end = start + 1;
        while (end < sql.Length && (char.IsAsciiLetterOrDigit(sql[end]) || sql[end] == '_'))
        {
            end++;
        }

        if (end == sql.Length || sql[end] != '$')
        {
            return start + 1;
        }

        var delimiter = sql[start..(end + 1)];
        var length = sql[(end + 1)..].IndexOf(delimiter, StringComparison.Ordinal);
        return length < 0 ? sql.Length : end + 1 + length + delimiter.Length;
    }

    private static int SkipBlockComment(ReadOnlySpan<char> sql, int start)
    {
        var depth = 1;
        var index = start + 2;
        while (index < sql.Length && depth > 0)
        {
            if (sql[index..].StartsWith("/*", StringComparison.Ordinal))
            {
                depth++;
                index += 2;
            }
            else if (sql[index..].StartsWith("*/", StringComparison.Ordinal))
            {
                depth--;
                index += 2;
            }
            else
            {
                index++;
            }
        }
        return index;
    }
}
