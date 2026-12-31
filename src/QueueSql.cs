namespace SmartQueue.Server.Modules.Queue;

// Tên bảng/cột là GIẢ ĐỊNH, đối chiếu với migration của trưởng nhóm.
public static class QueueSql
{
    public const string DeskVersion = """
        SELECT Version FROM Desk WHERE Id = @deskId
        """;
    public const string DayTickets = """
        SELECT t.Id, t.Number, t.State, t.Version, t.IssuedAt, u.FullName, s.Name AS ServiceName, a.StartAt
        FROM Ticket t
        JOIN "User" u ON u.Id = t.CustomerId
        JOIN Service s ON s.Id = t.ServiceId
        LEFT JOIN Appointment a ON a.Id = t.AppointmentId
        WHERE t.DeskId = @deskId AND t.ServiceDate = @date
          AND (@serviceId IS NULL OR t.ServiceId = @serviceId)
          AND (@status IS NULL OR t.State = @status)
          AND (@staffId IS NULL OR t.StaffId = @staffId)
        ORDER BY t.IssuedAt, t.Id
        """;
    public const string DayAppointments = """
        SELECT a.Id, a.State, a.Version, a.StartAt, u.FullName, s.Name AS ServiceName
        FROM Appointment a
        JOIN "User" u ON u.Id = a.CustomerId
        JOIN Service s ON s.Id = a.ServiceId
        WHERE a.DeskId = @deskId AND a.ServiceDate = @date
          AND (@serviceId IS NULL OR a.ServiceId = @serviceId)
          AND (@status IS NULL OR a.State = @status)
          AND (@staffId IS NULL OR a.StaffId = @staffId)
        ORDER BY a.StartAt, a.Id
        """;
    public const string FindTicket = """
        SELECT DeskId, State, Version, AppointmentId, CalledAt FROM Ticket WHERE Id = @id
        """;
    public const string OtherActive = """
        SELECT COUNT(*) FROM Ticket WHERE DeskId = @deskId AND Id <> @id AND State IN ('CALLED','SERVING')
        """;
    public const string Start = """
        UPDATE Ticket SET State = 'SERVING', StartedAt = @now, Version = Version + 1
        WHERE Id = @id AND State = 'CALLED' AND Version = @version
        """;
    public const string Complete = """
        UPDATE Ticket SET State = 'COMPLETED', FinishedAt = @now, Version = Version + 1
        WHERE Id = @id AND State = 'SERVING' AND Version = @version
        """;
    public const string NoShow = """
        UPDATE Ticket SET State = 'NO_SHOW', FinishedAt = @now, Version = Version + 1
        WHERE Id = @id AND State = 'CALLED' AND Version = @version AND CalledAt <= @calledBefore
        """;
    public const string MoveAppointment = """
        UPDATE Appointment SET State = @to, Version = Version + 1 WHERE Id = @id AND State = @from
        """;
    public const string OverdueAppointments = """
        SELECT Id, DeskId FROM Appointment WHERE State = 'CONFIRMED' AND StartAt <= @limit
        """;
    public const string EndedShifts = """
        SELECT StaffId, ShiftDate FROM Shift GROUP BY StaffId, ShiftDate HAVING MAX(EndAt) <= @now
        """;
    public const string UncheckedAtClose = """
        SELECT Id, DeskId FROM Appointment
        WHERE State = 'CONFIRMED' AND StaffId = @staffId AND ServiceDate = @date
        """;
    public const string WaitingAtClose = """
        SELECT Id, DeskId, AppointmentId FROM Ticket
        WHERE State = 'WAITING' AND StaffId = @staffId AND ServiceDate = @date
        """;
    public const string Expire = """
        UPDATE Ticket SET State = 'EXPIRED', FinishedAt = @now, Version = Version + 1
        WHERE Id = @id AND State = 'WAITING'
        """;
}
