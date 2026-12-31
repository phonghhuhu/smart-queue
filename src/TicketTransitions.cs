using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
namespace SmartQueue.Server.Modules.Queue;

public enum TicketAction { Start, Complete, NoShow }

public sealed class TicketTransitions(IQueuePlatform platform, TimeProvider clock)
{
    // Hai thao tác đồng thời: SQL Server hủy một transaction, trả 409 thay vì 500 (TC-18, TC-24).
    public async Task<IResult> RunAsync(HttpContext http, string id, TicketAction action,
        long expectedVersion, string? requestId)
    {
        try { return await ExecuteAsync(http, id, action, expectedVersion, requestId); }
        catch (DbException ex) when (IsConflict(ex)) { return Error(409, "STALE_VERSION"); }
    }

    // 1205: deadlock; 3960: xung đột snapshot; 2601/2627: trùng khóa (cùng X-Request-Id).
    // Đọc Number bằng reflection để module không phụ thuộc gói SqlClient.
    private static bool IsConflict(DbException ex) =>
        ex.GetType().GetProperty("Number")?.GetValue(ex) is 1205 or 3960 or 2601 or 2627;

    private async Task<IResult> ExecuteAsync(HttpContext http, string id, TicketAction action,
        long expectedVersion, string? requestId)
    {
        var user = platform.UserId(http);
        if (user is null) return Error(401, "SESSION_EXPIRED");
        if (string.IsNullOrWhiteSpace(requestId)) return Error(400, "BAD_REQUEST");

        await using var c = await platform.OpenAsync(http.RequestAborted);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable);

        var found = await Db.Rows(c, tx, QueueSql.FindTicket, ("id", id));
        if (found.Count == 0) return Error(404, "NOT_FOUND");
        var t = found[0];
        var deskId = (string)t["DeskId"]!;
        if (!await platform.CanManageDeskAsync(http, deskId)) return Error(403, "FORBIDDEN");

        var fingerprint = $"{action}|{id}|{expectedVersion}";
        var old = await platform.FindReceiptAsync(tx, user, requestId);
        if (old is not null)
            return old.Fingerprint == fingerprint
                ? Results.Content(old.Json, "application/json")
                : Error(409, "KEY_REUSED");

        if (Convert.ToInt64(t["Version"]) != expectedVersion) return Error(409, "STALE_VERSION");

        var (from, to, sql, apptFrom) = action switch
        {
            TicketAction.Start => ("CALLED", "SERVING", QueueSql.Start, "CHECKED_IN"),
            TicketAction.Complete => ("SERVING", "COMPLETED", QueueSql.Complete, "SERVING"),
            _ => ("CALLED", "NO_SHOW", QueueSql.NoShow, "CHECKED_IN")
        };
        if ((string)t["State"]! != from) return Error(409, "INVALID_STATE");

        if (action == TicketAction.Start)
        {
            var busy = await Db.Rows(c, tx, QueueSql.OtherActive, ("deskId", deskId), ("id", id));
            if (Convert.ToInt64(busy[0].Values.First()) > 0) return Error(409, "DESK_BUSY");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var args = new List<(string, object?)> { ("id", id), ("now", now), ("version", expectedVersion) };
        if (action == TicketAction.NoShow)
        {
            // Cột có thể là datetime2 hoặc datetimeoffset; thiếu CalledAt thì không cho báo vắng.
            if (t["CalledAt"] is not { } value) return Error(409, "INVALID_STATE");
            var calledAt = value is DateTimeOffset offset ? offset.UtcDateTime : Convert.ToDateTime(value);
            if (calledAt > now.AddMinutes(-2)) return Error(409, "INVALID_STATE");
            args.Add(("calledBefore", now.AddMinutes(-2)));
        }
        if (await Db.Execute(c, tx, sql, [.. args]) != 1) return Error(409, "STALE_VERSION");

        if (t["AppointmentId"] is string appointmentId &&
            await Db.Execute(c, tx, QueueSql.MoveAppointment,
                ("id", appointmentId), ("from", apptFrom), ("to", to)) != 1)
            return Error(409, "INVALID_STATE");   // không commit nên được rollback

        var json = JsonSerializer.Serialize(new { requestId,
            data = new { ticketId = id, deskId, state = to, at = now, version = expectedVersion + 1 } });
        await platform.RecordAsync(tx, user, action.ToString(), id, requestId);
        await platform.SaveReceiptAsync(tx, user, requestId, new Receipt(fingerprint, json));
        await tx.CommitAsync();
        await platform.PublishAsync(deskId);
        return Results.Content(json, "application/json");
    }

    internal static IResult Error(int status, string code) =>
        Results.Json(new { error = new { code } }, statusCode: status);
}
