using Base.Accounts;
using Base.Data;
using Gehalt.Integrations.Paperless;
using Npgsql;

namespace Gehalt.Paperless;

/// <summary>
/// The statements of the connection of a person to their Paperless (DATA-03: each one names the person; there is one row per person). The token is sealed with the base's <see cref="SecretBox"/>, bound to this row, and only <see cref="TargetOf"/> opens it,
/// for a call to the Paperless: it never goes into an answer, a log or an audit row.
/// </summary>
public static class PaperlessConnections
{
    public const string Table = "paperless_connections", TokenColumn = "token_sealed";

    public sealed record Row(string BaseUrl, byte[] TokenSealed, string Query, DateTimeOffset? LastRunAt, string? LastError);

    public const string ReadSql = "select base_url, token_sealed, query::text, last_run_at, last_error from paperless_connections where user_id = $1";

    public static Row ReadRow(NpgsqlDataReader r) => new(r.GetString(0), r.GetFieldValue<byte[]>(1), r.GetString(2), r.IsDBNull(3) ? null : r.Time(3), r.TextOrNull(4));

    /// <summary>Saves the connection; a new address starts the search from the beginning (the ids of another Paperless mean nothing here), the same address keeps its place. The caller's transaction.</summary>
    public const string UpsertSql = """
        insert into paperless_connections (user_id, base_url, token_sealed, query, created_at) values ($1, $2, $3, $4::jsonb, $5)
        on conflict (user_id) do update set
          last_seen_id = case when paperless_connections.base_url = excluded.base_url then paperless_connections.last_seen_id else 0 end,
          last_run_at = case when paperless_connections.base_url = excluded.base_url then paperless_connections.last_run_at else null end,
          base_url = excluded.base_url, token_sealed = excluded.token_sealed, query = excluded.query, last_error = null
        """;

    public const string DeleteSql = "delete from paperless_connections where user_id = $1";

    public static byte[] Seal(SecretBox box, Guid userId, string token) => box.Seal(Table, TokenColumn, userId, token);

    /// <summary>The target of a call: the stored address and the opened token; null when the address is no longer one or the token does not open (the key changed, the value is damaged).</summary>
    public static PaperlessTarget? TargetOf(SecretBox box, Guid userId, Row row) =>
        PaperlessAddress.Normalize(row.BaseUrl) is { } address && box.Open(Table, TokenColumn, userId, row.TokenSealed) is { } token ? new PaperlessTarget(address, token) : null;
}
