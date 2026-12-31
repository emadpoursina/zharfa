namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

/// <summary>
/// Reads the synced sales copy state from PostgreSQL: the copy-format marker and the saved
/// per-table fully-read signatures in one query. Readers never query live Mabna and never expose
/// the stored signatures (source column names) through an API, log or error message.
/// </summary>
public static class SalesCopyStateReader
{
    internal const string CopyStateSql =
        "SELECT format, signatures::text FROM mabna.sales_copy_format WHERE id = 1";

    /// <summary>
    /// Reads the marker and saved signatures. A missing row reads not-current with no saved
    /// signatures (everything is treated as never read).
    /// </summary>
    public static async Task<SalesCopyState> ReadAsync(
        NpgsqlDataSource dataSource,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        await using var cmd = dataSource.CreateCommand(CopyStateSql);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new SalesCopyState(
                CopyCurrent: false,
                SavedSignatures: new SortedDictionary<string, string>(StringComparer.Ordinal));
        }

        int? format = reader.IsDBNull(0)
            ? null
            : Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
        var signatures = reader.IsDBNull(1)
            ? new SortedDictionary<string, string>(StringComparer.Ordinal)
            : SalesCopySignatures.ParseSaved(reader.GetString(1));

        return new SalesCopyState(
            CopyCurrent: !SyncRunner.RequiresFullSalesRead(format),
            SavedSignatures: signatures);
    }
}
