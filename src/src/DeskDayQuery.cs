using System.Data.Common;
namespace SmartQueue.Server.Modules.Queue;

internal static class Db
{
    public static DbCommand Command(DbConnection c, DbTransaction? tx, string sql, params (string, object?)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (name, value) in args)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = "@" + name;
            p.Value = value ?? DBNull.Value;
            if (value is null) p.DbType = System.Data.DbType.String;
            cmd.Parameters.Add(p);
        }
        return cmd;
    }

    public static async Task<List<Dictionary<string, object?>>> Rows(
        DbConnection c, DbTransaction? tx, string sql, params (string, object?)[] args)
    {
        await using var cmd = Command(c, tx, sql, args);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync())
            rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(
                reader.GetName, i => reader.IsDBNull(i) ? null : reader.GetValue(i)));
        return rows;
    }

    public static async Task<int> Execute(
        DbConnection c, DbTransaction tx, string sql, params (string, object?)[] args)
    {
        await using var cmd = Command(c, tx, sql, args);
        return await cmd.ExecuteNonQueryAsync();
    }
}

public static class DeskDayQuery
{
    public static async Task<object?> RunAsync(DbConnection c, string deskId, string date,
        string? serviceId, string? status, string? staffId)
    {
        // Đọc trong một transaction để version và danh sách khớp nhau.
        await using var tx = await c.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var desk = await Db.Rows(c, tx, QueueSql.DeskVersion, ("deskId", deskId));
        if (desk.Count == 0) return null;
        (string, object?)[] args = [("deskId", deskId), ("date", date),
            ("serviceId", serviceId), ("status", status), ("staffId", staffId)];
        return new
        {
            deskId, date, version = desk[0]["Version"],
            appointments = await Db.Rows(c, tx, QueueSql.DayAppointments, args),
            tickets = await Db.Rows(c, tx, QueueSql.DayTickets, args)
        };
    }
}
