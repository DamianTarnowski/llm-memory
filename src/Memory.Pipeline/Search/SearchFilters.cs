using System.Text;
using Memory.Domain;
using Npgsql;
using NpgsqlTypes;

namespace Memory.Pipeline.Search;

internal static class SearchFilters
{
    // All four retrieval queries alias memory.notes as n. Keep the same
    // eligibility predicates in front of each source's ORDER BY and LIMIT.
    internal static void AppendFilters(StringBuilder sql, NpgsqlCommand cmd, ProjectId project, SearchRequest request)
    {
        sql.Append(" AND n.project_id = @project");
        cmd.Parameters.AddWithValue("project", project.Value);
        if (request.Tags is { Count: > 0 })
        {
            sql.Append(" AND n.tags && @tags");
            cmd.Parameters.Add(new NpgsqlParameter("tags", NpgsqlDbType.Array | NpgsqlDbType.Text)
            {
                Value = request.Tags.ToArray(),
            });
        }
        if (request.Since.HasValue)
        {
            sql.Append(" AND n.created_at >= @since");
            cmd.Parameters.AddWithValue("since", request.Since.Value.ToUniversalTime());
        }
        if (request.Until.HasValue)
        {
            sql.Append(" AND n.created_at <= @until");
            cmd.Parameters.AddWithValue("until", request.Until.Value.ToUniversalTime());
        }
        if (request.Kinds is { Count: > 0 })
        {
            sql.Append(" AND n.kind = ANY(@kinds)");
            cmd.Parameters.Add(new NpgsqlParameter("kinds", NpgsqlDbType.Array | NpgsqlDbType.Smallint)
            {
                Value = request.Kinds.Select(k => (short)k).ToArray(),
            });
        }
        if (request.MemoryTypes is { Count: > 0 })
        {
            sql.Append(" AND n.memory_type = ANY(@memory_types)");
            cmd.Parameters.Add(new NpgsqlParameter("memory_types", NpgsqlDbType.Array | NpgsqlDbType.Smallint)
            {
                Value = request.MemoryTypes.Select(t => (short)t).ToArray(),
            });
        }
    }
}
