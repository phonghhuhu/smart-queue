using System.Data;
namespace SmartQueue.Server.Modules.Queue;

public sealed class QueueDeadlines(IQueuePlatform platform, TimeProvider clock)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var desks = new HashSet<string>();
        await using var c = await platform.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        async Task Note(Dictionary<string, object?> row, string action)
        {
            await platform.RecordAsync(tx, "SYSTEM", action, (string)row["Id"]!, null);
            desks.Add((string)row["DeskId"]!);
        }
        async Task<bool> Move(object id, string from, string to) =>
            await Db.Execute(c, tx, QueueSql.MoveAppointment, ("id", id), ("from", from), ("to", to)) == 1;

        // FR-21: đúng startAt + 5 phút chưa check-in thì vắng.
        foreach (var a in await Db.Rows(c, tx, QueueSql.OverdueAppointments, ("limit", now.AddMinutes(-5))))
        {
            if (await Move(a["Id"]!, "CONFIRMED", "NO_SHOW")) await Note(a, "AppointmentNoShow");
        }

        // FR-22: hết ca cuối. CALLED và SERVING giữ nguyên.
        foreach (var s in await Db.Rows(c, tx, QueueSql.EndedShifts, ("now", now)))
        {
            (string, object?)[] key = [("staffId", s["StaffId"]), ("date", s["ShiftDate"])];
            foreach (var a in await Db.Rows(c, tx, QueueSql.UncheckedAtClose, key))
            {
                if (await Move(a["Id"]!, "CONFIRMED", "NO_SHOW")) await Note(a, "AppointmentNoShow");
            }
            foreach (var t in await Db.Rows(c, tx, QueueSql.WaitingAtClose, key))
            {
                // Lịch liên kết sai trạng thái: ghi log, không chặn các phiếu còn lại.
                if (t["AppointmentId"] is { } appointmentId && !await Move(appointmentId, "CHECKED_IN", "EXPIRED"))
                    await platform.RecordAsync(tx, "SYSTEM", "AppointmentStateMismatch", (string)appointmentId, null);
                await Db.Execute(c, tx, QueueSql.Expire, ("id", t["Id"]), ("now", now));
                await Note(t, "TicketExpired");
            }
        }

        await tx.CommitAsync(ct);
        foreach (var desk in desks) await platform.PublishAsync(desk);
    }
}
