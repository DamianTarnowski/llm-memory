using System.Data;
using Memory.Storage;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Memory.Pipeline.Search;

internal static class SearchConnection
{
    extension(MemoryDbContext db)
    {
        internal async Task<T> WithSearchConnectionAsync<T>(
            Func<NpgsqlConnection, Task<T>> read, CancellationToken ct)
        {
            // Open through EF so that the tenant interceptor still runs. Leave
            // an existing connection (including its transaction) to its owner.
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            if (connection.State == ConnectionState.Open)
                return await read(connection).ConfigureAwait(false);

            await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
            try
            {
                return await read(connection).ConfigureAwait(false);
            }
            finally
            {
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }
}
