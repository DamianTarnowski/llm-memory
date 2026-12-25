using System.Text;
using Memory.Domain;
using Npgsql;
using NpgsqlTypes;

namespace Memory.Pipeline.Search;

internal static class GraphNoteFilter
{
    private static bool HasMass(double value) => value > 0 && double.IsFinite(value);

    internal static async Task<IReadOnlyList<GraphRetrievalHit>> FindAsync(
        NpgsqlConnection connection, ProjectId project, SearchRequest request,
        IReadOnlyDictionary<EntityId, double> scores, int limit, CancellationToken ct)
    {
        if (limit < 1 || !scores.Values.Any(HasMass)) return [];

        await using var cmd = CreateCommand(project, request, scores, limit);
        cmd.Connection = connection;
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<GraphRetrievalHit> hits = [];
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var related = reader.GetFieldValue<Guid[]>(3).Select(id => new EntityId(id)).ToArray();
            hits.Add(new GraphRetrievalHit(new NoteId(reader.GetGuid(0)), reader.GetString(1),
                reader.GetDouble(2), related));
        }
        return hits;
    }

    internal static NpgsqlCommand CreateCommand(
        ProjectId project, SearchRequest request, IReadOnlyDictionary<EntityId, double> scores, int limit)
    {
        // Both arrays come from one snapshot. unnest pairs their entries by index.
        var active = scores.Where(kv => HasMass(kv.Value)).ToArray();
        var cmd = new NpgsqlCommand();
        cmd.Parameters.AddWithValue("entities", NpgsqlDbType.Array | NpgsqlDbType.Uuid,
            active.Select(kv => kv.Key.Value).ToArray());
        cmd.Parameters.AddWithValue("weights", NpgsqlDbType.Array | NpgsqlDbType.Double,
            active.Select(kv => kv.Value).ToArray());
        cmd.Parameters.AddWithValue("limit", limit);

        // A mention is unique per (note_id, entity_id). Sum in a stable order
        // and return only the winning notes, even in a large project.
        var sql = new StringBuilder("""
            SELECT n.id, n.content, sum(p.weight ORDER BY m.entity_id) AS score,
                   array_agg(m.entity_id ORDER BY m.entity_id)
            FROM unnest(@entities, @weights) AS p(entity_id, weight)
            JOIN memory.note_entity_mentions m ON m.entity_id = p.entity_id
            JOIN memory.notes n ON n.id = m.note_id AND n.project_id = m.project_id
            WHERE n.superseded_at IS NULL
            """);
        SearchFilters.AppendFilters(sql, cmd, project, request);
        sql.Append(" GROUP BY n.id ORDER BY score DESC, n.id LIMIT @limit");
        cmd.CommandText = sql.ToString();
        return cmd;
    }
}
