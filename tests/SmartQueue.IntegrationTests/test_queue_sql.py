"""Chạy đúng các câu SQL trong QueueSql.cs trên SQLite (schema giả định).
KHÔNG chạy code C#: HTTP, phân quyền, biên nhận, worker chưa được kiểm thử."""
import pathlib, re, sqlite3, unittest
src = (pathlib.Path(__file__).parent.parent / "Modules/Queue/QueueSql.cs").read_text(encoding="utf-8")
Q = dict(re.findall(r'const string (\w+) = """\n(.*?)\n\s*""";', src, re.S))

def at(hm): return f"2027-01-04T{hm}"

class QueueSqlTest(unittest.TestCase):
    def setUp(s):
        s.db = sqlite3.connect(":memory:")
        s.db.executescript('''
        CREATE TABLE "User"(Id,FullName); CREATE TABLE Service(Id,Name);
        CREATE TABLE Desk(Id,Version); CREATE TABLE Shift(StaffId,ShiftDate,EndAt);
        CREATE TABLE Appointment(Id,CustomerId,ServiceId,StaffId,DeskId,ServiceDate,State,Version,StartAt);
        CREATE TABLE Ticket(Id,Number,CustomerId,ServiceId,StaffId,DeskId,ServiceDate,State,Version,
          AppointmentId,IssuedAt,CalledAt,StartedAt,FinishedAt);
        INSERT INTO "User" VALUES('u1','An'); INSERT INTO Service VALUES('DV01','S1'),('DV02','S2');''')

    def ticket(s, id, state, service="DV01", called=None):
        s.db.execute("INSERT INTO Ticket VALUES(?,?,'u1',?,'NV01','Q01','2027-01-04',?,1,NULL,?,?,NULL,NULL)",
                     (id, id, service, state, at("08:00:00"), called))

    def run_sql(s, name, **p): return s.db.execute(Q[name], p)
    def state(s, id): return s.db.execute("SELECT State FROM Ticket WHERE Id=?", (id,)).fetchone()[0]

    def test_fr13_filter(s):
        s.ticket("T1", "WAITING"); s.ticket("T2", "WAITING", "DV02"); s.ticket("T3", "CALLED")
        rows = s.run_sql("DayTickets", deskId="Q01", date="2027-01-04", serviceId="DV01",
                         status="WAITING", staffId=None).fetchall()
        s.assertEqual([r[0] for r in rows], ["T1"])

    def test_fr19_start(s):
        s.ticket("T1", "CALLED"); s.ticket("T2", "WAITING")
        s.assertEqual(s.run_sql("Start", id="T1", now=at("09:00:00"), version=1).rowcount, 1)
        s.assertEqual(s.run_sql("Start", id="T2", now=at("09:00:00"), version=1).rowcount, 0)
        s.assertEqual(s.run_sql("OtherActive", deskId="Q01", id="T2").fetchone()[0], 1)

    def test_fr20_complete(s):
        s.ticket("T1", "SERVING"); s.ticket("T2", "CALLED")
        s.assertEqual(s.run_sql("Complete", id="T1", now=at("09:15:00"), version=1).rowcount, 1)
        s.assertEqual(s.run_sql("Complete", id="T2", now=at("09:15:00"), version=1).rowcount, 0)

    def test_fr21_two_minutes(s):
        s.ticket("T1", "CALLED", called=at("09:10:00"))
        early = s.run_sql("NoShow", id="T1", now=at("09:11:59"), version=1, calledBefore=at("09:09:59"))
        s.assertEqual(early.rowcount, 0)
        ok = s.run_sql("NoShow", id="T1", now=at("09:12:00"), version=1, calledBefore=at("09:10:00"))
        s.assertEqual(ok.rowcount, 1)

    def test_fr21_checkin_deadline(s):
        s.db.execute("INSERT INTO Appointment VALUES('A1','u1','DV01','NV01','Q01','2027-01-04','CONFIRMED',1,?)",
                     (at("09:00:00"),))
        s.assertEqual(s.run_sql("OverdueAppointments", limit=at("08:59:59")).fetchall(), [])
        s.assertEqual(s.run_sql("OverdueAppointments", limit=at("09:00:00")).fetchall(), [("A1", "Q01")])

    def test_fr22_close(s):
        s.db.execute("INSERT INTO Shift VALUES('NV01','2027-01-04',?),('NV01','2027-01-04',?)",
                     (at("12:00:00"), at("17:00:00")))
        s.ticket("T1", "WAITING"); s.ticket("T2", "SERVING")
        s.assertEqual(s.run_sql("EndedShifts", now=at("12:30:00")).fetchall(), [])
        s.assertEqual(len(s.run_sql("EndedShifts", now=at("17:00:00")).fetchall()), 1)
        for row in s.run_sql("WaitingAtClose", staffId="NV01", date="2027-01-04").fetchall():
            s.run_sql("Expire", id=row[0], now=at("17:00:00"))
        s.assertEqual((s.state("T1"), s.state("T2")), ("EXPIRED", "SERVING"))

    def test_same_version_only_once(s):  # mô phỏng tuần tự, chưa phải đồng thời thật
        s.ticket("T1", "CALLED", called=at("09:00:00"))
        a = s.run_sql("Start", id="T1", now=at("09:03:00"), version=1).rowcount
        b = s.run_sql("NoShow", id="T1", now=at("09:03:00"), version=1, calledBefore=at("09:01:00")).rowcount
        s.assertEqual((a, b), (1, 0))

if __name__ == "__main__": unittest.main(verbosity=2)
