using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;

namespace LittleEreseSystemV3.Data
{
    /// <summary>
    /// Every database rule about appointments lives here: the day list, the booking, the
    /// reschedule, the cancel and the "start service" step.
    ///
    /// The business rules of PROJECT_RULES.md (opening hours, daily capacity, rooms,
    /// technicians, downpayment and promos) are written down ONLY here, so a screen can never
    /// book something the shop does not allow.
    ///
    /// A booking, a reschedule and a cancel each write several tables, so each of them runs
    /// inside ONE transaction (Db.InTransaction) and can never be left half saved.
    /// </summary>
    internal static class AppointmentRepository
    {
        // ---- The booking rules, in one place ----
        public const int MaxAppointmentsPerDay = 30;         // non-cancelled appointments per day
        public const int MaxMassageAppointmentsPerDay = 10;  // of those, how many may contain a massage
        public const int NoticeDays = 3;                     // cancel / reschedule needs this much notice

        /// <summary>Massage categories are the ones whose name starts with this word.</summary>
        public const string MassageCategoryPrefix = "Massage";

        // Aesthetic services run from 10:00 AM to 8:00 PM, massage from 1:00 PM to 10:00 PM.
        public static readonly TimeSpan AestheticOpening = new TimeSpan(10, 0, 0);
        public static readonly TimeSpan AestheticClosing = new TimeSpan(20, 0, 0);
        public static readonly TimeSpan MassageOpening = new TimeSpan(13, 0, 0);
        public static readonly TimeSpan MassageClosing = new TimeSpan(22, 0, 0);

        // The columns a "lines" table must have (built by AppointmentForm or read back
        // with GetLinesForBooking). Keeping the names here stops a silent typo.
        public const string ColServiceId = "service_id";
        public const string ColServiceName = "service_name";
        public const string ColQuantity = "quantity";
        public const string ColPrice = "price";
        public const string ColDuration = "duration_minutes";
        public const string ColTechnicianId = "technician_id";
        public const string ColAssistantNurseId = "assistant_nurse_id";
        public const string ColPackageId = "package_id";
        public const string ColSessionNumber = "session_number";
        public const string ColTotalSessions = "total_sessions";
        public const string ColScheduledStart = "scheduled_start_time";
        public const string ColScheduledEnd = "scheduled_end_time";
        public const string ColRoomId = "room_id";
        public const string ColRoomName = "room_name";

        // ---------------------------------------------------------------------
        // READ
        // ---------------------------------------------------------------------

        /// <summary>
        /// The appointments of one day, ready for the grid.
        ///   status - "All" means every status
        ///   search - matches the client name (empty = everybody)
        /// Returns appointment_id, time_range ("10:00 AM - 11:30 AM"), client_name, services
        /// (comma separated, with " x2" for a doubled service), staff_names ("Unassigned" when
        /// nobody is assigned yet), room_names, booking_source, status and payment_status.
        /// WHY the comma lists are built in C#: the app must not depend on a SQL Server version
        /// with STRING_AGG (the same reason the promotions screen builds "Applies to" in C#).
        /// </summary>
        public static DataTable GetByDate(DateTime date, string status, string search)
        {
            string term = search == null ? string.Empty : search.Trim();

            DataTable table = Db.Query(
@"SELECT a.appointment_id,
         ISNULL(day_services.first_start,a.start_time) AS start_time,
         ISNULL(day_services.last_end,a.end_time) AS end_time,
         c.last_name + ', ' + c.first_name AS client_name,
         a.booking_source,
         a.status,
         ISNULL(b.payment_status, 'Unpaid') AS payment_status
FROM Appointments a
INNER JOIN Clients c ON c.client_id = a.client_id
LEFT JOIN Billing b ON b.appointment_id = a.appointment_id
OUTER APPLY (
 SELECT MIN(d.scheduled_start_time) AS first_start,
        MAX(d.scheduled_end_time) AS last_end
 FROM AppointmentServices d WHERE d.appointment_id=a.appointment_id
 AND ISNULL(d.service_date,a.appointment_date)=@appointment_date
 AND d.status<>'Cancelled'
) day_services
WHERE ((a.status IN ('Cancelled','No Show') AND a.appointment_date=@appointment_date) OR EXISTS(
  SELECT 1 FROM AppointmentServices moved WHERE moved.appointment_id=a.appointment_id
  AND ISNULL(moved.service_date,a.appointment_date)=@appointment_date AND moved.status<>'Cancelled'))
  AND (@search = ''
       OR (c.last_name + ', ' + c.first_name) LIKE @like
       OR c.first_name LIKE @like
       OR c.last_name LIKE @like)
ORDER BY a.start_time, a.appointment_id",
                Db.P("@appointment_date", date.Date),
                Db.P("@search", term),
                Db.P("@like", "%" + term + "%"));

            // The three text columns the grid shows but the database does not store.
            table.Columns.Add("date_display", typeof(string));
            table.Columns.Add("time_range", typeof(string));
            table.Columns.Add("services", typeof(string));
            table.Columns.Add("staff_names", typeof(string));
            table.Columns.Add("room_names", typeof(string));

            Dictionary<int, string> services = ChildNames(date,
@"SELECT asv.appointment_id,
         s.service_name + CASE WHEN asv.session_number IS NOT NULL AND asv.total_sessions IS NOT NULL THEN ' (' + CAST(asv.session_number AS varchar(10)) + ' of ' + CAST(asv.total_sessions AS varchar(10)) + ')' ELSE '' END + CASE WHEN asv.quantity > 1 THEN ' x' + CAST(asv.quantity AS varchar(10)) ELSE '' END AS name
FROM AppointmentServices asv
INNER JOIN Services s ON s.service_id = asv.service_id
INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
WHERE ISNULL(asv.service_date,a.appointment_date) = @appointment_date
ORDER BY asv.appointment_service_id");

            Dictionary<int, string> staff = ChildNames(date,
@"SELECT ast.appointment_id, u.full_name AS name
FROM AppointmentStaff ast
INNER JOIN Users u ON u.user_id = ast.user_id
INNER JOIN Appointments a ON a.appointment_id = ast.appointment_id
INNER JOIN AppointmentServices asv ON asv.appointment_service_id=ast.appointment_service_id
WHERE ISNULL(asv.service_date,a.appointment_date) = @appointment_date AND ast.status <> 'Reassigned'
ORDER BY ast.appointment_staff_id");

            Dictionary<int, string> rooms = ChildNames(date,
@"SELECT ar.appointment_id, r.room_name AS name
FROM AppointmentRooms ar
INNER JOIN Rooms r ON r.room_id = ar.room_id
INNER JOIN Appointments a ON a.appointment_id = ar.appointment_id
INNER JOIN AppointmentServices asv ON asv.appointment_service_id=ar.appointment_service_id
WHERE ISNULL(asv.service_date,a.appointment_date) = @appointment_date AND ar.status<>'Released'
ORDER BY ar.appointment_room_id");

            List<DataRow> filteredOut = new List<DataRow>();
            foreach (DataRow row in table.Rows)
            {
                int appointmentId = Db.Get<int>(row["appointment_id"]);

                TimeSpan start = ReadTime(row["start_time"]);
                TimeSpan end = ReadTime(row["end_time"]);
                row["date_display"] = date.Date.ToString("MMM dd, yyyy");
                row["time_range"] = Clock(start) + " - " + Clock(end);

                string effectiveStatus = EffectiveStatus(date.Date, start, end, Db.Get<string>(row["status"]));
                row["status"] = effectiveStatus;
                if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(status, effectiveStatus, StringComparison.OrdinalIgnoreCase))
                {
                    filteredOut.Add(row);
                    continue;
                }

                row["services"] = Lookup(services, appointmentId, "-");
                row["staff_names"] = Lookup(staff, appointmentId, "Unassigned");
                row["room_names"] = Lookup(rooms, appointmentId, "-");
            }

            foreach (DataRow row in filteredOut) table.Rows.Remove(row);

            // The raw time columns are not shown anywhere, so they are dropped instead of
            // travelling to the grid as two invisible columns.
            // GetByDate has no _chronological column: its SELECT is already ordered by time.
            // That temporary column belongs exclusively to GetScheduleEntries (calendar data).
            table.Columns.Remove("start_time");
            table.Columns.Remove("end_time");
            return table;
        }

        /// <summary>
        /// Complete appointment history across every date, newest first. Status is still the
        /// effective status staff see (Upcoming/Ongoing/Completed/Cancelled), not just the raw
        /// database value. This is the default Appointments-page data source.
        /// </summary>
        public static DataTable GetAll(string status)
        {
            DataTable dates = Db.Query(
                @"SELECT DISTINCT appointment_date FROM (
 SELECT appointment_date FROM Appointments
 UNION ALL SELECT service_date AS appointment_date FROM AppointmentServices WHERE service_date IS NOT NULL
) days ORDER BY appointment_date DESC");

            DataTable result = null;
            foreach (DataRow dateRow in dates.Rows)
            {
                DateTime day = Db.Get<DateTime>(dateRow["appointment_date"]);
                DataTable oneDay = GetByDate(day, status, string.Empty);
                if (result == null) result = oneDay.Clone();

                // GetByDate is chronological inside one day. The history is reverse
                // chronological, so later appointments of the same day appear first too.
                for (int i = oneDay.Rows.Count - 1; i >= 0; i--)
                    result.ImportRow(oneDay.Rows[i]);
            }

            if (result == null) result = GetByDate(DateTime.Today, status, string.Empty).Clone();
            return result;
        }

        /// <summary>
        /// Searches one client's appointments across all dates, newest first. The per-day loader
        /// is reused so effective status, service names, staff names and rooms remain consistent.
        /// </summary>
        public static DataTable GetByClientSearch(string status, string search)
        {
            string term = search == null ? string.Empty : search.Trim();
            if (term.Length == 0)
            {
                DataTable empty = GetByDate(DateTime.Today, status, string.Empty).Clone();
                return empty;
            }

            DataTable dates = Db.Query(
@"SELECT DISTINCT ISNULL(x.service_date,a.appointment_date) AS appointment_date
FROM Appointments a
LEFT JOIN AppointmentServices x ON x.appointment_id=a.appointment_id
INNER JOIN Clients c ON c.client_id = a.client_id
WHERE ((c.last_name + ', ' + c.first_name) LIKE @like
       OR c.first_name LIKE @like
       OR c.last_name LIKE @like)
ORDER BY appointment_date DESC",
                Db.P("@like", "%" + term + "%"));

            DataTable result = null;
            foreach (DataRow dateRow in dates.Rows)
            {
                DateTime day = Db.Get<DateTime>(dateRow["appointment_date"]);
                DataTable oneDay = GetByDate(day, status, term);
                if (result == null) result = oneDay.Clone();
                for (int i = oneDay.Rows.Count - 1; i >= 0; i--) result.ImportRow(oneDay.Rows[i]);
            }

            if (result == null) result = GetByDate(DateTime.Today, status, string.Empty).Clone();
            return result;
        }

        /// <summary>
        /// Returns the status staff should see based on the appointment's actual time window.
        /// IMPORTANT: unpaid/partial services are never completed merely because time passed.
        /// Fully paid services are synchronized separately by BillingRepository and become
        /// Completed after their own scheduled end time. Unsettled services remain Awaiting Outcome
        /// so staff can resolve payment or mark the specific service as No Show.
        /// </summary>
        public static string EffectiveStatus(DateTime appointmentDate, TimeSpan start, TimeSpan end, string storedStatus)
        {
            if (string.Equals(storedStatus, "Cancelled", StringComparison.OrdinalIgnoreCase)) return "Cancelled";
            if (string.Equals(storedStatus, "No Show", StringComparison.OrdinalIgnoreCase)) return "No Show";
            if (string.Equals(storedStatus, "Completed", StringComparison.OrdinalIgnoreCase)) return "Completed";

            DateTime day = appointmentDate.Date;
            DateTime today = DateTime.Today;
            if (day < today) return "Awaiting Outcome";
            if (day > today) return "Upcoming";

            TimeSpan now = DateTime.Now.TimeOfDay;
            // A recorded manual check-in overrides the clock's upcoming display.
            if (string.Equals(storedStatus, "Ongoing", StringComparison.OrdinalIgnoreCase)) return "In Progress";
            if (now < start) return "Upcoming";
            if (end > start && now < end) return "In Progress";
            return "Awaiting Outcome";
        }

        /// <summary>
        /// Moves today's Upcoming appointments to Ongoing once their scheduled start time arrives.
        /// Fully paid completion is handled separately by BillingRepository after the end time.
        /// </summary>
        public static int SyncOngoingStatus(DateTime date)
        {
            if (date.Date != DateTime.Today) return 0;

            return Db.Execute(
                "UPDATE Appointments SET status = 'Ongoing', updated_at = GETDATE() " +
                "WHERE appointment_date = @appointment_date AND status = 'Upcoming' " +
                "  AND start_time <= CAST(GETDATE() AS time) " +
                "  AND end_time > CAST(GETDATE() AS time)",
                Db.P("@appointment_date", date.Date));
        }

        /// <summary>The per-appointment values of one child query (services, technicians, rooms).</summary>
        private static Dictionary<int, string> ChildNames(DateTime date, string sql)
        {
            return CollectChildNames(Db.Query(sql, Db.P("@appointment_date", date.Date)));
        }

        /// <summary>The same child query but for a range of days (used by the month calendar).</summary>
        private static Dictionary<int, string> ChildNamesForRange(DateTime first, DateTime last, string sql)
        {
            return CollectChildNames(Db.Query(sql, Db.P("@from_date", first.Date), Db.P("@to_date", last.Date)));
        }

        /// <summary>Turns the (appointment_id, name) rows into one comma separated list per appointment.</summary>
        private static Dictionary<int, string> CollectChildNames(DataTable rows)
        {
            Dictionary<int, string> values = new Dictionary<int, string>();

            foreach (DataRow row in rows.Rows)
            {
                int appointmentId = Db.Get<int>(row["appointment_id"]);
                string name = Db.Get<string>(row["name"]);
                if (string.IsNullOrEmpty(name)) continue;

                string existing;
                // Two services of the same appointment end up as one comma separated list.
                if (values.TryGetValue(appointmentId, out existing))
                {
                    values[appointmentId] = existing + ", " + name;
                }
                else
                {
                    values[appointmentId] = name;
                }
            }

            return values;
        }

        /// <summary>
        /// Dashboard schedule rows for one day. Unlike GetByDate (which intentionally returns one
        /// row per booking for the Appointments module), this returns ONE ROW PER SERVICE so the
        /// operational calendar does not turn a multi-service booking into one misleading block.
        /// </summary>
        public static DataTable GetScheduleByDate(DateTime date)
        {
            return GetScheduleEntries(date.Date, date.Date);
        }

        /// <summary>
        /// Dashboard month schedule. One booking with two services therefore contributes two
        /// calendar entries, each using AppointmentServices.scheduled_start_time/end_time.
        /// </summary>
        public static DataTable GetMonthAppointments(int year, int month)
        {
            DateTime first = new DateTime(year, month, 1);
            DateTime last = first.AddMonths(1).AddDays(-1);
            return GetScheduleEntries(first, last);
        }

        /// <summary>
        /// Builds service-level schedule entries for the Dashboard calendar/day panel.
        /// Billing and rescheduling still remain appointment-level; this method only changes
        /// how the operational schedule is DISPLAYED.
        /// </summary>
        private static DataTable GetScheduleEntries(DateTime first, DateTime last)
        {
            DataTable table = Db.Query(
@"SELECT a.appointment_id,
         asv.appointment_service_id,
         ISNULL(asv.service_date,a.appointment_date) AS appointment_date,
         ISNULL(asv.scheduled_start_time, a.start_time) AS start_time,
         ISNULL(asv.scheduled_end_time, a.end_time) AS end_time,
         c.last_name + ', ' + c.first_name AS client_name,
         s.service_name
             + CASE WHEN asv.session_number IS NOT NULL AND asv.total_sessions IS NOT NULL
                    THEN ' (' + CAST(asv.session_number AS varchar(10)) + ' of '
                         + CAST(asv.total_sessions AS varchar(10)) + ')'
                    ELSE '' END
             + CASE WHEN asv.quantity > 1
                    THEN ' x' + CAST(asv.quantity AS varchar(10))
                    ELSE '' END AS services,
         ISNULL(NULLIF(STUFF((
             SELECT ', ' + u.full_name
             FROM AppointmentStaff ast
             INNER JOIN Users u ON u.user_id = ast.user_id
             WHERE ast.appointment_service_id = asv.appointment_service_id
               AND ast.status <> 'Reassigned'
             ORDER BY CASE WHEN u.specialty = 'Nurse' THEN 1 ELSE 0 END,
                      ast.appointment_staff_id
             FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, ''), ''), 'Unassigned') AS staff_names,
         CASE WHEN asv.status IN ('Cancelled','No Show','Completed') THEN asv.status ELSE a.status END AS status,
         ISNULL(b.payment_status, 'Unpaid') AS payment_status,
         CAST(asv.price AS decimal(18,2)) AS service_price,
         asv.quantity AS service_quantity,
         CAST(ISNULL(b.total_amount,0) AS decimal(18,2)) AS plan_total,
         CAST(ISNULL(b.balance_due,0) AS decimal(18,2)) AS amount_due
FROM AppointmentServices asv
INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
INNER JOIN Clients c ON c.client_id = a.client_id
INNER JOIN Services s ON s.service_id = asv.service_id
LEFT JOIN Billing b ON b.appointment_id = a.appointment_id
WHERE ISNULL(asv.service_date,a.appointment_date) >= @from_date
  AND ISNULL(asv.service_date,a.appointment_date) <= @to_date
ORDER BY ISNULL(asv.service_date,a.appointment_date),
         ISNULL(asv.scheduled_start_time, a.start_time),
         asv.appointment_service_id",
                Db.P("@from_date", first.Date),
                Db.P("@to_date", last.Date));

            table.Columns.Add("start_time_text", typeof(string));
            table.Columns.Add("time_range", typeof(string));
            table.Columns.Add("_chronological", typeof(DateTime));

            List<DataRow> hiddenDashboardRows = new List<DataRow>();
            foreach (DataRow row in table.Rows)
            {
                TimeSpan start = ReadTime(row["start_time"]);
                TimeSpan end = ReadTime(row["end_time"]);

                row["start_time_text"] = Clock(start);
                row["time_range"] = Clock(start) + " - " + Clock(end);
                row["_chronological"] = Db.Get<DateTime>(row["appointment_date"]).Date.Add(start);

                string storedStatus = Db.Get<string>(row["status"]);
                string effectiveStatus = EffectiveStatus(
                    Db.Get<DateTime>(row["appointment_date"]),
                    start,
                    end,
                    storedStatus);
                row["status"] = effectiveStatus;

                // The Dashboard is a live operational schedule, not an audit/history screen.
                // Only the four states represented by the Dashboard legend belong here.
                // No Show / Forfeited, Cancelled and Awaiting Outcome remain available in
                // Appointments, Billing and Reports, but are intentionally hidden here.
                if (!IsDashboardScheduleStatus(effectiveStatus))
                    hiddenDashboardRows.Add(row);
            }

            foreach (DataRow row in hiddenDashboardRows)
                table.Rows.Remove(row);

            // The operational calendar includes instant visits as well as appointments.
            // Negative identifiers distinguish walk-ins without changing existing schemas.
            // Completed visits remain on the calendar; cancelled visits stay in history only.
            DataTable instant = Db.Query(@"SELECT v.visit_id, v.planned_start, v.planned_end,
                    v.status, v.verification_status, v.price,
                    c.last_name+', '+c.first_name AS client_name,
                    s.service_name, u.full_name AS staff_names
                FROM InstantServiceVisits v
                INNER JOIN Clients c ON c.client_id=v.client_id
                INNER JOIN Services s ON s.service_id=v.service_id
                INNER JOIN Users u ON u.user_id=v.technician_id
                WHERE v.planned_start>=@from_date
                  AND v.planned_start<DATEADD(day,1,@to_date)
                  AND v.status <> 'Cancelled'
                ORDER BY v.planned_start, v.visit_id",
                Db.P("@from_date", first.Date), Db.P("@to_date", last.Date));
            foreach (DataRow visit in instant.Rows)
            {
                DateTime startDate = Db.Get<DateTime>(visit["planned_start"]);
                DateTime endDate = Db.Get<DateTime>(visit["planned_end"]);
                string state = Db.Get<string>(visit["status"]);
                if (string.Equals(state, "In Progress", StringComparison.OrdinalIgnoreCase)) state = "Ongoing";
                else if (string.Equals(state, "Pending Payment", StringComparison.OrdinalIgnoreCase)) state = "Upcoming";
                if (!IsDashboardScheduleStatus(state)) continue;
                DataRow line = table.NewRow();
                int visitId = Db.Get<int>(visit["visit_id"]);
                line["appointment_id"] = -visitId;
                line["appointment_service_id"] = -visitId;
                line["appointment_date"] = startDate.Date;
                line["start_time"] = startDate.TimeOfDay;
                line["end_time"] = endDate.TimeOfDay;
                line["client_name"] = visit["client_name"];
                line["services"] = visit["service_name"] + " (Walk-in Service)";
                line["service_price"] = Db.Get<decimal>(visit["price"]);
                line["service_quantity"] = 1;
                line["plan_total"] = Db.Get<decimal>(visit["price"]);
                line["amount_due"] = string.Equals(Db.Get<string>(visit["verification_status"]),
                    "Verified", StringComparison.OrdinalIgnoreCase) ? 0m : Db.Get<decimal>(visit["price"]);
                line["staff_names"] = visit["staff_names"];
                line["status"] = state;
                line["payment_status"] = string.Equals(Db.Get<string>(visit["verification_status"]),
                    "Verified", StringComparison.OrdinalIgnoreCase) ? "Paid" : "Pending";
                line["start_time_text"] = startDate.ToString("h:mm tt");
                line["time_range"] = startDate.ToString("h:mm tt") + " - " + endDate.ToString("h:mm tt");
                line["_chronological"] = startDate;
                table.Rows.Add(line);
            }

            table.Columns.Remove("start_time");
            table.Columns.Remove("end_time");

            return table;
        }

        private static bool IsDashboardScheduleStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return false;

            switch (status.Trim().ToLowerInvariant())
            {
                case "upcoming":
                case "ongoing":
                case "in progress":
                case "completed":
                case "rescheduled":
                    return true;
                default:
                    return false;
            }
        }

        private static string Lookup(Dictionary<int, string> values, int appointmentId, string fallback)
        {
            string found;
            if (values.TryGetValue(appointmentId, out found) && !string.IsNullOrWhiteSpace(found)) return found;
            return fallback;
        }

        /// <summary>
        /// The service lines of one appointment for the details card:
        /// service_name, quantity, price, staff_name ("Unassigned"), status and duration_minutes
        /// (the extra duration is used to show the end time when an appointment is rescheduled).
        /// </summary>
        public static DataTable GetServiceLines(int appointmentId)
        {
            DataTable table = Db.Query(
@"SELECT asv.appointment_service_id, ISNULL(asv.service_date,a.appointment_date) AS appointment_date,
         s.service_name + CASE WHEN asv.session_number IS NOT NULL AND asv.total_sessions IS NOT NULL THEN ' (' + CAST(asv.session_number AS varchar(10)) + ' of ' + CAST(asv.total_sessions AS varchar(10)) + ')' ELSE '' END AS service_name,
         asv.quantity, asv.price, ISNULL(asv.forfeited_amount, 0) AS forfeited_amount,
         ISNULL(NULLIF(STUFF((
             SELECT ', ' + u.full_name
             FROM AppointmentStaff ast
             INNER JOIN Users u ON u.user_id = ast.user_id
             WHERE ast.appointment_service_id = asv.appointment_service_id
               AND ast.status <> 'Reassigned'
             ORDER BY CASE WHEN u.specialty = 'Nurse' THEN 1 ELSE 0 END, ast.appointment_staff_id
             FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, ''), ''), 'Unassigned') AS staff_name,
         asv.status AS stored_status, s.duration_minutes, asv.scheduled_start_time, asv.scheduled_end_time
FROM AppointmentServices asv
INNER JOIN Services s ON s.service_id = asv.service_id
INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
WHERE asv.appointment_id = @appointment_id
ORDER BY asv.appointment_service_id",
                Db.P("@appointment_id", appointmentId));

            table.Columns.Add("time_range", typeof(string));
            table.Columns.Add("status", typeof(string));
            foreach (DataRow row in table.Rows)
            {
                TimeSpan start = ReadTime(row["scheduled_start_time"]);
                TimeSpan end = ReadTime(row["scheduled_end_time"]);
                row["time_range"] = Db.Get<DateTime>(row["appointment_date"]).ToString("MMM dd") + " | " +
                    (start > TimeSpan.Zero && end > start ? Clock(start) + " - " + Clock(end) : "-");

                string stored = Db.Get<string>(row["stored_status"]);
                if (string.Equals(stored, "Completed", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(stored, "Cancelled", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(stored, "No Show", StringComparison.OrdinalIgnoreCase))
                {
                    row["status"] = stored;
                }
                else
                {
                    DateTime day = Db.Get<DateTime>(row["appointment_date"]).Date;
                    DateTime now = DateTime.Now;
                    DateTime serviceStart = day.Add(start);
                    DateTime serviceEnd = day.Add(end);
                    row["status"] = now < serviceStart ? "Upcoming" : (now < serviceEnd ? "In Progress" : "Awaiting Outcome");
                }
            }
            return table;
        }

        /// <summary>One appointment row (date, times, source, status, notes), or null when it is gone.</summary>
        public static DataRow GetById(int appointmentId)
        {
            DataTable table = Db.Query(
@"SELECT a.appointment_id, a.client_id, a.user_id, a.appointment_date, a.start_time, a.end_time,
         a.booking_source, a.status, a.notes, a.cancelled_at, a.created_at, a.updated_at,
         c.last_name + ', ' + c.first_name AS client_name
FROM Appointments a
INNER JOIN Clients c ON c.client_id = a.client_id
WHERE a.appointment_id = @appointment_id",
                Db.P("@appointment_id", appointmentId));

            return table.Rows.Count == 0 ? null : table.Rows[0];
        }

        /// <summary>
        /// Available candidate starts at one-minute precision, without fixed booking intervals; service-specific durations,
        /// staffing, availability and department closing hours determine which ones can actually be booked.
        /// </summary>
        public static List<TimeSpan> GetTimeSlots()
        {
            List<TimeSpan> slots = new List<TimeSpan>();

            TimeSpan slot = AestheticOpening;
            TimeSpan lastStart = MassageClosing.Subtract(TimeSpan.FromMinutes(1));

            while (slot <= lastStart)
            {
                slots.Add(slot);
                slot = slot.Add(TimeSpan.FromMinutes(1));
            }

            return slots;
        }

        /// <summary>
        /// Start times that are actually usable for the selected services. Past times, opening-hour
        /// conflicts, full rooms/chairs and an assigned technician's overlaps are removed before the
        /// user sees the dropdown. An empty service list returns the normal future time grid.
        /// </summary>
        public static List<TimeSpan> GetSelectableTimeSlots(DateTime appointmentDate, DataTable lines, int excludeAppointmentId)
        {
            List<TimeSpan> result = new List<TimeSpan>();
            DateTime day = appointmentDate.Date;
            TimeSpan now = DateTime.Now.TimeOfDay;
            bool massageOnly = IsMassageOnly(lines);

            foreach (TimeSpan slot in GetTimeSlots())
            {
                // A massage-only appointment cannot start before the massage department opens.
                // A mixed appointment may start with aesthetics from 10 AM; BuildServiceSchedule
                // places the massage portion at 1 PM or later.
                if (massageOnly && slot < MassageOpening) continue;
                if (day < DateTime.Today) continue;
                if (day == DateTime.Today && slot <= now) continue;

                if (lines == null || lines.Rows.Count == 0)
                {
                    result.Add(slot);
                    continue;
                }

                DataTable scheduled = BuildServiceSchedule(lines, slot);
                bool fits = true;

                foreach (DataRow row in scheduled.Rows)
                {
                    DataRow service = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                    if (service == null) continue;

                    bool massage = IsMassageCategory(Db.Get<string>(service["category_name"]));
                    TimeSpan opens = massage ? MassageOpening : AestheticOpening;
                    TimeSpan closes = massage ? MassageClosing : AestheticClosing;
                    TimeSpan lineStart = Db.Get<TimeSpan>(row[ColScheduledStart]);
                    TimeSpan lineEnd = Db.Get<TimeSpan>(row[ColScheduledEnd]);
                    if (lineStart < opens || lineEnd > closes) { fits = false; break; }

                    int technicianId = Db.Get<int>(row[ColTechnicianId]);
                    if (technicianId > 0)
                    {
                        if (!TechnicianMatchesService(null, null, technicianId, Db.Get<string>(service["category_name"]), Db.Get<string>(service["service_name"])))
                        {
                            fits = false;
                            break;
                        }

                        TimeSpan staffEnd = StaffBusyEnd(Db.Get<string>(service["service_name"]), lineStart, lineEnd);
                        if (HasTechnicianOverlap(null, null, technicianId, day, lineStart, staffEnd, excludeAppointmentId))
                        {
                            fits = false;
                            break;
                        }
                    }
                }

                if (!fits) continue;

                List<string> roomProblems = new List<string>();
                TimeSpan scheduleEnd = ScheduleEnd(scheduled, slot);
                BuildRoomPlan(null, null, day, slot, scheduleEnd, scheduled, excludeAppointmentId, roomProblems);
                if (roomProblems.Count > 0) continue;

                result.Add(slot);
            }

            return result;
        }

        /// <summary>
        /// Start times that are genuinely free for ONE selected service. Unlike the old generic
        /// time list, this checks the currently assigned staff, required nurse companion, client
        /// overlap, room capacity and department closing time before a time is shown in the UI.
        /// </summary>
        // Database reservations are loaded once per selection, rather than executing multiple
        // SQL queries for every candidate minute. This keeps minute-level schedules responsive.
        private sealed class ReservationWindow
        {
            public int ResourceId;
            public int OwnerId;
            public TimeSpan Start;
            public TimeSpan End;
        }

        private static List<ReservationWindow> ReadReservationWindows(DataTable rows)
        {
            List<ReservationWindow> result = new List<ReservationWindow>();
            foreach (DataRow row in rows.Rows)
                result.Add(new ReservationWindow {
                    ResourceId = Db.Get<int>(row["resource_id"]),
                    OwnerId = Db.Get<int>(row["owner_id"]),
                    Start = ReadTime(row["start_time"]),
                    End = ReadTime(row["end_time"])
                });
            return result;
        }

        private static bool HasWindowOverlap(List<ReservationWindow> windows, int resourceId,
            TimeSpan start, TimeSpan end)
        {
            if (resourceId <= 0) return false;
            foreach (ReservationWindow window in windows)
                if (window.ResourceId == resourceId && window.Start < end && window.End > start)
                    return true;
            return false;
        }

        public static List<TimeSpan> GetSelectableTimeSlotsForService(DateTime appointmentDate,
            int clientId, int serviceId, int technicianId, int assistantNurseId, int durationMinutes,
            int excludeAppointmentId)
        {
            List<TimeSpan> result = new List<TimeSpan>();
            DateTime day = appointmentDate.Date;
            if (day < DateTime.Today || technicianId <= 0) return result;
            DataRow service = GetServiceInfo(null, null, serviceId);
            if (service == null) return result;

            string categoryName = Db.Get<string>(service["category_name"]);
            string serviceName = Db.Get<string>(service["service_name"]);
            bool massage = IsMassageCategory(categoryName);
            bool nurseRequired = RequiresNurseAssistant(categoryName, serviceName);
            TimeSpan opening = massage ? MassageOpening : AestheticOpening;
            TimeSpan closing = massage ? MassageClosing : AestheticClosing;
            int minutes = durationMinutes > 0 ? durationMinutes : Db.Get<int>(service["duration_minutes"]);
            if (minutes <= 0 || !TechnicianMatchesService(null, null, technicianId, categoryName, serviceName))
                return result;
            if (nurseRequired && (assistantNurseId <= 0 || assistantNurseId == technicianId ||
                !UserMatchesSpecialty(null, null, assistantNurseId, "Nurse"))) return result;

            DataTable rooms = GetRoomsForCategory(null, null, Db.Get<int>(service["category_id"]));
            if (rooms.Rows.Count == 0) return result;

            // Parent appointment timing is used for client exclusivity (matching the booking
            // validation); assigned service timing is used for staff and room reservations.
            List<ReservationWindow> clientBusy = clientId <= 0 ? new List<ReservationWindow>() :
                ReadReservationWindows(Db.Query(@"SELECT client_id AS resource_id, appointment_id AS owner_id,
    start_time, end_time FROM Appointments
WHERE client_id=@client AND appointment_date=@day AND appointment_id<>@exclude AND status<>'Cancelled'
UNION ALL
SELECT client_id AS resource_id, -visit_id AS owner_id,
    CAST(planned_start AS time) AS start_time, CAST(planned_end AS time) AS end_time
FROM InstantServiceVisits
WHERE client_id=@client AND planned_start>=@day AND planned_start<DATEADD(day,1,@day)
    AND status IN ('In Progress','Pending Payment')
    AND (status='In Progress' OR requested_at>DATEADD(minute,-15,GETDATE()))",
                Db.P("@client", clientId), Db.P("@day", day), Db.P("@exclude", excludeAppointmentId)));

            List<ReservationWindow> staffBusy = ReadReservationWindows(Db.Query(@"
SELECT ast.user_id AS resource_id, a.appointment_id AS owner_id,
  ISNULL(x.scheduled_start_time,a.start_time) AS start_time,
  CASE WHEN sx.service_name LIKE '%Drip%' AND ISNULL(ux.specialty,'')<>'Nurse'
    THEN CAST(DATEADD(minute,15,CAST(ISNULL(x.scheduled_start_time,a.start_time) AS datetime)) AS time)
    ELSE ISNULL(x.scheduled_end_time,a.end_time) END AS end_time
FROM AppointmentStaff ast
JOIN Appointments a ON a.appointment_id=ast.appointment_id
JOIN AppointmentServices x ON x.appointment_service_id=ast.appointment_service_id
JOIN Services sx ON sx.service_id=x.service_id
JOIN Users ux ON ux.user_id=ast.user_id
WHERE ast.user_id IN (@tech,@nurse) AND ast.status='Assigned'
  AND EXISTS(SELECT 1 FROM AppointmentRooms live
             WHERE live.appointment_service_id=x.appointment_service_id AND live.status<>'Released')
  AND a.status IN ('Upcoming','Ongoing','Rescheduled')
  AND ISNULL(x.service_date,a.appointment_date)=@day AND x.status='Pending'
  AND a.appointment_id<>@exclude
UNION ALL
SELECT technician_id AS resource_id, -visit_id AS owner_id,
  CAST(planned_start AS time) AS start_time, CAST(planned_end AS time) AS end_time
FROM InstantServiceVisits
WHERE technician_id IN (@tech,@nurse)
  AND planned_start>=@day AND planned_start<DATEADD(day,1,@day)
  AND status IN ('In Progress','Pending Payment')
  AND (status='In Progress' OR requested_at>DATEADD(minute,-15,GETDATE()))
UNION ALL
SELECT assistant_nurse_id AS resource_id, -visit_id AS owner_id,
  CAST(planned_start AS time) AS start_time, CAST(planned_end AS time) AS end_time
FROM InstantServiceVisits
WHERE assistant_nurse_id IN (@tech,@nurse)
  AND planned_start>=@day AND planned_start<DATEADD(day,1,@day)
  AND status IN ('In Progress','Pending Payment')
  AND (status='In Progress' OR requested_at>DATEADD(minute,-15,GETDATE()))",
                Db.P("@tech", technicianId), Db.P("@nurse", assistantNurseId),
                Db.P("@day", day), Db.P("@exclude", excludeAppointmentId)));

            List<ReservationWindow> roomBusy = ReadReservationWindows(Db.Query(@"
SELECT ar.room_id AS resource_id, a.appointment_id AS owner_id,
  ISNULL(x.scheduled_start_time,a.start_time) AS start_time,
  ISNULL(x.scheduled_end_time,a.end_time) AS end_time
FROM AppointmentRooms ar
JOIN Appointments a ON a.appointment_id=ar.appointment_id
JOIN AppointmentServices x ON x.appointment_service_id=ar.appointment_service_id
WHERE ar.status<>'Released' AND a.status IN ('Upcoming','Ongoing','Rescheduled')
  AND ISNULL(x.service_date,a.appointment_date)=@day AND x.status='Pending'
  AND a.appointment_id<>@exclude
UNION ALL
SELECT room_id AS resource_id, -visit_id AS owner_id,
  CAST(planned_start AS time) AS start_time, CAST(planned_end AS time) AS end_time
FROM InstantServiceVisits
WHERE planned_start>=@day AND planned_start<DATEADD(day,1,@day)
  AND status IN ('In Progress','Pending Payment')
  AND (status='In Progress' OR requested_at>DATEADD(minute,-15,GETDATE()))",
                Db.P("@day", day), Db.P("@exclude", excludeAppointmentId)));

            TimeSpan current = DateTime.Now.TimeOfDay;
            foreach (TimeSpan slot in GetTimeSlots())
            {
                TimeSpan end = slot.Add(TimeSpan.FromMinutes(minutes));
                if (slot < opening || end > closing) continue;
                if (day == DateTime.Today && slot <= current) continue;
                if (HasWindowOverlap(clientBusy, clientId, slot, end)) continue;
                TimeSpan staffEnd = StaffBusyEnd(serviceName, slot, end);
                if (HasWindowOverlap(staffBusy, technicianId, slot, staffEnd)) continue;
                if (nurseRequired && HasWindowOverlap(staffBusy, assistantNurseId, slot, end)) continue;

                bool capacityAvailable = false;
                foreach (DataRow room in rooms.Rows)
                {
                    int roomId = Db.Get<int>(room["room_id"]);
                    int capacity = Db.Get<int>(room["capacity"], 1);
                    HashSet<int> owners = new HashSet<int>();
                    foreach (ReservationWindow occupied in roomBusy)
                        if (occupied.ResourceId == roomId && occupied.Start < end && occupied.End > slot)
                            owners.Add(occupied.OwnerId);
                    if (owners.Count < capacity) { capacityAvailable = true; break; }
                }
                if (capacityAvailable) result.Add(slot);
            }
            return result;
        }

        /// <summary>The rooms of the shop (room_id, room_name, capacity, status).</summary>
        public static DataTable GetRooms()
        {
            return Db.Query("SELECT room_id, room_name, capacity, status FROM Rooms ORDER BY room_name");
        }

        /// <summary>
        /// How busy one day is: the appointments that are not cancelled, and of those how many
        /// contain a massage. Used by the toolbar strip of the Appointments page
        /// ("4 appointments - 1 massage").
        /// </summary>
        public static void GetDayCounts(DateTime date, out int appointmentCount, out int massageCount)
        {
            appointmentCount = CountAppointmentsThatDay(null, null, date, 0);
            massageCount = CountMassageThatDay(null, null, date, 0);
        }

        /// <summary>
        /// The rooms that may host a service of this category (linked in RoomServiceCategories),
        /// ordered the way the automatic assignment tries them.
        /// </summary>
        public static DataTable GetRoomsForCategory(int categoryId)
        {
            return GetRoomsForCategory(null, null, categoryId);
        }

        /// <summary>
        /// The lines of an appointment in the same shape Create expects, so a reschedule can
        /// rebuild the rooms and check the rules again without asking the user to re-enter anything.
        /// </summary>
        public static DataTable GetLinesForBooking(int appointmentId)
        {
            return Db.Query(
@"SELECT asv.service_id, s.service_name, asv.quantity, asv.price, s.duration_minutes,
         s.default_total_sessions,
         ISNULL(primary_staff.user_id, 0) AS technician_id,
         ISNULL(nurse_staff.user_id, 0) AS assistant_nurse_id,
         ISNULL(asv.package_id, 0) AS package_id,
         ISNULL(asv.session_number, 0) AS session_number,
         ISNULL(asv.total_sessions, 0) AS total_sessions,
         asv.scheduled_start_time, asv.scheduled_end_time
FROM AppointmentServices asv
INNER JOIN Services s ON s.service_id = asv.service_id
OUTER APPLY (
    SELECT TOP 1 ast.user_id
    FROM AppointmentStaff ast
    INNER JOIN Users u ON u.user_id = ast.user_id
    WHERE ast.appointment_service_id = asv.appointment_service_id
      AND ast.status <> 'Reassigned'
      AND ISNULL(u.specialty, '') <> 'Nurse'
    ORDER BY ast.appointment_staff_id
) primary_staff
OUTER APPLY (
    SELECT TOP 1 ast.user_id
    FROM AppointmentStaff ast
    INNER JOIN Users u ON u.user_id = ast.user_id
    WHERE ast.appointment_service_id = asv.appointment_service_id
      AND ast.status <> 'Reassigned'
      AND u.specialty = 'Nurse'
    ORDER BY ast.appointment_staff_id
) nurse_staff
WHERE asv.appointment_id = @appointment_id AND asv.status <> 'Cancelled'
ORDER BY asv.appointment_service_id",
                Db.P("@appointment_id", appointmentId));
        }

        // ---------------------------------------------------------------------
        // PACKAGE AND MONEY HELPERS (shared by the form and by the save methods)
        // ---------------------------------------------------------------------

        /// <summary>
        /// The package this booking will use, so the form and the save agree on the price and on
        /// the "Session 2 of 3" label.
        /// Returns false when the service is not a package (default_total_sessions is 1), which
        /// means "charge the normal price and set no session numbers".
        /// </summary>
        public static bool TryGetPackagePlan(int clientId, int serviceId,
            out int packageId, out int sessionNumber, out int totalSessions, out bool isNewPackage)
        {
            packageId = 0;
            sessionNumber = 0;
            totalSessions = 0;
            isNewPackage = false;

            DataRow service = GetServiceInfo(null, null, serviceId);
            if (service == null) return false;

            int defaultSessions = Db.Get<int>(service["default_total_sessions"], 1);
            if (defaultSessions <= 1) return false;

            DataRow existing = FindActivePackage(null, null, clientId, serviceId);

            if (existing == null)
            {
                // The first session of a brand-new package carries the whole package price.
                isNewPackage = true;
                sessionNumber = 1;
                totalSessions = defaultSessions;
                return true;
            }

            packageId = Db.Get<int>(existing["package_id"]);
            totalSessions = Db.Get<int>(existing["total_sessions"], defaultSessions);
            sessionNumber = Db.Get<int>(existing["sessions_completed"]) + 1;
            return true;
        }

        /// <summary>The total duration of a booking: every line's duration times its quantity.</summary>
        /// <summary>Returns the real end of the mixed-service schedule, including a wait until massage opens at 1 PM.</summary>
        public static TimeSpan GetScheduledEndTime(DataTable lines, TimeSpan requestedStart)
        {
            if (lines == null || lines.Rows.Count == 0) return requestedStart;
            return ScheduleEnd(BuildServiceSchedule(lines, requestedStart), requestedStart);
        }

        private static bool ContainsMassage(DataTable lines)
        {
            if (lines == null) return false;

            foreach (DataRow row in lines.Rows)
            {
                DataRow service = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                if (service == null) continue;
                if (IsMassageCategory(Db.Get<string>(service["category_name"]))) return true;
            }

            return false;
        }

        private static bool ContainsNonMassage(DataTable lines)
        {
            if (lines == null) return false;

            foreach (DataRow row in lines.Rows)
            {
                DataRow service = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                if (service == null) continue;
                if (!IsMassageCategory(Db.Get<string>(service["category_name"]))) return true;
            }

            return false;
        }

        private static bool IsMassageOnly(DataTable lines)
        {
            return ContainsMassage(lines) && !ContainsNonMassage(lines);
        }

        public static TimeSpan TotalDuration(DataTable lines)
        {
            int minutes = 0;

            if (lines != null)
            {
                foreach (DataRow row in lines.Rows)
                {
                    int duration = Db.Get<int>(row[ColDuration]);
                    int quantity = Db.Get<int>(row[ColQuantity], 1);
                    if (quantity < 1) quantity = 1;
                    minutes += duration * quantity;
                }
            }

            return new TimeSpan(0, minutes, 0);
        }

        /// <summary>The subtotal of a booking: every line's price times its quantity.</summary>
        public static decimal Subtotal(DataTable lines)
        {
            decimal subtotal = 0m;

            if (lines != null)
            {
                foreach (DataRow row in lines.Rows)
                {
                    int quantity = Db.Get<int>(row[ColQuantity], 1);
                    if (quantity < 1) quantity = 1;
                    int sessions = lines.Columns.Contains(ColTotalSessions)
                        ? Db.Get<int>(row[ColTotalSessions], 1) : 1;
                    if (sessions < 1) sessions = 1;
                    subtotal += Db.Get<decimal>(row[ColPrice]) * quantity * sessions;
                }
            }

            return subtotal;
        }

        /// <summary>
        /// True when the booking contains a treatment plan with more than one session. The row's
        /// chosen total_sessions is preferred; the service master is the fallback. This covers
        /// PRP/Vampire Facial and Tirzepatide without hard-coding only those two names.
        /// </summary>
        public static bool HasMultipleSessionTreatment(DataTable lines)
        {
            if (lines == null) return false;

            foreach (DataRow row in lines.Rows)
            {
                if (lines.Columns.Contains(ColTotalSessions))
                {
                    int selectedSessions = Db.Get<int>(row[ColTotalSessions], 0);
                    if (selectedSessions > 0)
                    {
                        if (selectedSessions > 1) return true;
                        continue;
                    }
                }

                int serviceId = lines.Columns.Contains(ColServiceId) ? Db.Get<int>(row[ColServiceId]) : 0;
                if (serviceId <= 0) continue;

                DataRow service = GetServiceInfo(null, null, serviceId);
                if (service != null && Db.Get<int>(service["default_total_sessions"], 1) > 1)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Payment policy for a new booking:
        /// - every booking source must pay at least 50% to confirm the reservation;
        /// - a same-day Walk-in with ordinary single-session services must pay in full;
        /// - a same-day Walk-in that includes a multi-session treatment may use the normal 50% downpayment.
        /// The same helper is used by the booking screen, Billing and the repository save guard.
        /// </summary>
        public static decimal MinimumInitialPayment(string bookingSource, DateTime appointmentDate, DataTable lines, decimal totalAmount)
        {
            if (totalAmount <= 0m) return 0m;
            if (RequiresFullPaymentAtBooking(bookingSource, appointmentDate, lines)) return totalAmount;

            return Math.Round(totalAmount * 0.50m, 2, MidpointRounding.AwayFromZero);
        }

        public static bool RequiresFullPaymentAtBooking(string bookingSource, DateTime appointmentDate, DataTable lines)
        {
            return string.Equals(bookingSource, "Walk-in", StringComparison.OrdinalIgnoreCase)
                && appointmentDate.Date == DateTime.Today
                && !HasMultipleSessionTreatment(lines);
        }

        // Compatibility overloads for any older caller. New booking code should always pass the
        // appointment date so a future Walk-in can correctly use a reservation downpayment.
        public static decimal MinimumInitialPayment(string bookingSource, DataTable lines, decimal totalAmount)
        {
            return MinimumInitialPayment(bookingSource, DateTime.Today, lines, totalAmount);
        }

        public static bool RequiresFullPaymentAtBooking(string bookingSource, DataTable lines)
        {
            return RequiresFullPaymentAtBooking(bookingSource, DateTime.Today, lines);
        }

        /// <summary>
        /// How much money the shop asks for right now:
        ///   - a promotion needs the FULL total, because promos are paid in full upfront
        ///   - otherwise a booking from Messenger / Text / Phone needs 50% of the subtotal
        ///   - a walk-in without a promotion pays at the counter, so nothing is required now
        /// The form and the validator both call this, so the amount can never differ between them.
        /// </summary>
        public static decimal RequiredNow(string bookingSource, decimal subtotal, decimal discount)
        {
            // Legacy helper kept for compatibility. New bookings use MinimumInitialPayment because
            // the walk-in rule also depends on whether the selected treatment is multi-session.
            decimal total = subtotal - discount;
            if (total < 0m) total = 0m;
            return Math.Round(total * 0.50m, 2, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// True when the appointment is less than 3 days away, so only an Admin may cancel or
        /// reschedule it and must type a reason. daysAway is the whole number of days left.
        /// </summary>
        public static bool IsInsideNoticeWindow(DateTime appointmentDate, out int daysAway)
        {
            TimeSpan left = appointmentDate.Date - DateTime.Today;
            daysAway = (int)left.TotalDays;
            return daysAway < NoticeDays;
        }

        // ---------------------------------------------------------------------
        // VALIDATION
        // ---------------------------------------------------------------------

        /// <summary>
        /// Checks a booking against the business rules and returns the problems it found
        /// (an empty list means the booking is fine).
        ///   appointmentId - 0 for a new booking, or the id being rescheduled, so the appointment
        ///                   does not count itself in the daily capacity or against the rooms
        ///   lines         - service_id, quantity, price, duration_minutes, technician_id per line
        ///   amountPaid    - the money handed over now (0 for a walk-in without promotion)
        /// Every message is a sentence a staff member can understand.
        /// </summary>
        public static List<string> ValidateBooking(int appointmentId, int clientId, DateTime appointmentDate,
            TimeSpan startTime, string bookingSource, DataTable lines, int promoId,
            decimal amountPaid, string paymentMethod, string paymentReference, bool paymentVerified)
        {
            List<string> problems = new List<string>();

            if (clientId <= 0)
            {
                problems.Add("Choose the client first.");
            }
            else
            {
                DataTable client = Db.Query(
                    "SELECT status, consent_status FROM Clients WHERE client_id = @client_id",
                    Db.P("@client_id", clientId));
                if (client.Rows.Count == 0)
                {
                    problems.Add("The selected client no longer exists.");
                }
                else
                {
                    if (!string.Equals(Db.Get<string>(client.Rows[0]["status"]), "Active", StringComparison.OrdinalIgnoreCase))
                        problems.Add("The selected client is archived and cannot be booked.");
                    if (!Db.Get<bool>(client.Rows[0]["consent_status"]))
                        problems.Add("A signed hard-copy intake/consent form is required before this client can be booked.");
                }
            }

            if (lines == null || lines.Rows.Count == 0)
            {
                problems.Add("Add at least one service to the appointment.");
                return problems;   // nothing else can be checked without services
            }

            if (lines.Rows.Count > 3)
            {
                problems.Add("A client appointment can contain a maximum of 3 services.");
                return problems;
            }

            // A service is one appointment line. Repeated services or quantity > 1 would charge
            // the same treatment twice; multi-session treatments are represented by session fields.
            HashSet<int> selectedServiceIds = new HashSet<int>();
            foreach (DataRow line in lines.Rows)
            {
                int serviceId = Db.Get<int>(line[ColServiceId]);
                if (serviceId > 0 && !selectedServiceIds.Add(serviceId))
                    problems.Add("The same service cannot be added more than once to one appointment.");
                if (Db.Get<int>(line[ColQuantity], 1) != 1)
                    problems.Add("Each selected service must have a quantity of 1.");
                if (Db.Get<int>(line[ColTechnicianId]) <= 0)
                    problems.Add("A qualified technician is required for every selected service.");

                DataRow selectedService = GetServiceInfo(null, null, serviceId);
                if (selectedService != null && RequiresNurseAssistant(
                    Db.Get<string>(selectedService["category_name"]), Db.Get<string>(selectedService["service_name"])))
                {
                    int nurseId = lines.Columns.Contains(ColAssistantNurseId)
                        ? Db.Get<int>(line[ColAssistantNurseId]) : 0;
                    if (nurseId <= 0)
                        problems.Add("'" + Db.Get<string>(selectedService["service_name"]) +
                            "' requires a Nurse to accompany the assigned aesthetician.");
                    else if (!UserMatchesSpecialty(null, null, nurseId, "Nurse"))
                        problems.Add("The nurse assigned to '" + Db.Get<string>(selectedService["service_name"]) +
                            "' is not an active Nurse.");
                }
            }
            if (problems.Count > 0) return problems;

            bool hasMassage = ContainsMassage(lines);
            bool massageOnly = hasMassage && !ContainsNonMassage(lines);
            if (massageOnly && startTime < MassageOpening)
            {
                problems.Add("Massage-only appointments can only be booked starting at " + Clock(MassageOpening) + ".");
            }

            DataTable scheduled = BuildServiceSchedule(lines, startTime);
            TimeSpan duration = TotalDuration(lines);
            TimeSpan endTime = ScheduleEnd(scheduled, startTime);

            if (duration <= TimeSpan.Zero)
            {
                problems.Add("The selected services have no duration, so the end time cannot be worked out.");
            }

            // The date may not be in the past. Today only works while the start time is ahead.
            if (appointmentDate.Date < DateTime.Today)
            {
                problems.Add("The appointment date is already in the past.");
            }
            else if (appointmentDate.Date == DateTime.Today && startTime <= DateTime.Now.TimeOfDay)
            {
                problems.Add("For today the start time must still be ahead (" +
                    DateTime.Today.Add(DateTime.Now.TimeOfDay).ToString("h:mm tt") + " now).");
            }

            // A client cannot have two non-cancelled appointments that overlap. This catches
            // accidental double-booking even when different rooms and technicians are available.
            if (clientId > 0 && endTime > startTime &&
                HasClientOverlap(null, null, clientId, appointmentDate, startTime, endTime, appointmentId))
            {
                problems.Add("This client already has another appointment that overlaps this time. Choose another slot.");
            }

            // Opening hours: every service must start after it opens and finish before it closes.
            foreach (DataRow row in scheduled.Rows)
            {
                DataRow service = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                if (service == null)
                {
                    problems.Add("One of the selected services no longer exists. Remove it and choose another service.");
                    continue;
                }
                if (!string.Equals(Db.Get<string>(service["status"]), "Active", StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add("'" + Db.Get<string>(service["service_name"]) + "' is archived and cannot be booked.");
                    continue;
                }

                string categoryName = Db.Get<string>(service["category_name"]);
                bool massage = IsMassageCategory(categoryName);
                if (massage) hasMassage = true;

                TimeSpan opens = massage ? MassageOpening : AestheticOpening;
                TimeSpan closes = massage ? MassageClosing : AestheticClosing;
                TimeSpan lineStart = Db.Get<TimeSpan>(row[ColScheduledStart]);
                TimeSpan lineEnd = Db.Get<TimeSpan>(row[ColScheduledEnd]);

                if (lineStart < opens || lineEnd > closes)
                {
                    problems.Add("'" + Db.Get<string>(service["service_name"]) + "' can only be done between " +
                        Clock(opens) + " and " + Clock(closes) + ", so this service does not fit.");
                }
            }

            // A client cannot receive two services at the same time, even when aesthetics and
            // massage use separate department start times.
            for (int firstIndex = 0; firstIndex < scheduled.Rows.Count; firstIndex++)
            {
                DataRow firstLine = scheduled.Rows[firstIndex];
                TimeSpan firstStart = Db.Get<TimeSpan>(firstLine[ColScheduledStart]);
                TimeSpan firstEnd = Db.Get<TimeSpan>(firstLine[ColScheduledEnd]);
                for (int secondIndex = firstIndex + 1; secondIndex < scheduled.Rows.Count; secondIndex++)
                {
                    DataRow secondLine = scheduled.Rows[secondIndex];
                    TimeSpan secondStart = Db.Get<TimeSpan>(secondLine[ColScheduledStart]);
                    TimeSpan secondEnd = Db.Get<TimeSpan>(secondLine[ColScheduledEnd]);
                    if (firstStart < secondEnd && firstEnd > secondStart)
                    {
                        problems.Add("The selected service times overlap. Choose a different time for one of the services.");
                        firstIndex = scheduled.Rows.Count;
                        break;
                    }
                }
            }

            // Daily capacity: at most 30 appointments a day, of which at most 10 contain a massage.
            int bookedThatDay = CountAppointmentsThatDay(null, null, appointmentDate, appointmentId);
            if (bookedThatDay >= MaxAppointmentsPerDay)
            {
                problems.Add("This day already has " + MaxAppointmentsPerDay +
                    " appointments (the daily limit). Choose another date.");
            }

            if (hasMassage && CountMassageThatDay(null, null, appointmentDate, appointmentId) >= MaxMassageAppointmentsPerDay)
            {
                problems.Add("This day already has " + MaxMassageAppointmentsPerDay +
                    " massage appointments (the daily limit). Choose another date.");
            }

            // Rooms: every line needs a room that is linked to its category and is still free.
            // BuildRoomPlan puts the chosen room in a copy of the lines table (see Create).
            BuildRoomPlan(null, null, appointmentDate, startTime, endTime, scheduled, appointmentId, problems);

            // A requested technician may not already have an overlapping service.
            foreach (DataRow row in scheduled.Rows)
            {
                int technicianId = Db.Get<int>(row[ColTechnicianId]);
                if (technicianId <= 0)
                {
                    problems.Add("A qualified technician is required for every selected service.");
                    continue;
                }
                DataRow service = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                if (service != null && !TechnicianMatchesService(null, null, technicianId,
                    Db.Get<string>(service["category_name"]), Db.Get<string>(service["service_name"])))
                {
                    problems.Add(UserName(null, null, technicianId) + " is not qualified for '" +
                        Db.Get<string>(service["service_name"]) + "'. Required staff: " +
                        RequiredTechnicianSpecialty(Db.Get<string>(service["category_name"]), Db.Get<string>(service["service_name"])) + ".");
                    continue;
                }

                TimeSpan lineStart = Db.Get<TimeSpan>(row[ColScheduledStart]);
                TimeSpan scheduledLineEnd = Db.Get<TimeSpan>(row[ColScheduledEnd]);
                TimeSpan primaryBusyEnd = service == null
                    ? scheduledLineEnd
                    : StaffBusyEnd(Db.Get<string>(service["service_name"]), lineStart, scheduledLineEnd);
                if (HasTechnicianOverlap(null, null, technicianId, appointmentDate, lineStart, primaryBusyEnd, appointmentId))
                {
                    string name = UserName(null, null, technicianId);
                    problems.Add(name + " is already booked for another service at this time. " +
                        "Choose another technician or another time.");
                }

                if (service != null && RequiresNurseAssistant(
                    Db.Get<string>(service["category_name"]), Db.Get<string>(service["service_name"])))
                {
                    int nurseId = scheduled.Columns.Contains(ColAssistantNurseId)
                        ? Db.Get<int>(row[ColAssistantNurseId]) : 0;
                    if (nurseId <= 0)
                    {
                        problems.Add("'" + Db.Get<string>(service["service_name"]) +
                            "' requires a Nurse companion.");
                    }
                    else if (!UserMatchesSpecialty(null, null, nurseId, "Nurse"))
                    {
                        problems.Add(UserName(null, null, nurseId) + " is not an active Nurse.");
                    }
                    else if (HasTechnicianOverlap(null, null, nurseId, appointmentDate,
                        lineStart, scheduledLineEnd, appointmentId))
                    {
                        problems.Add(UserName(null, null, nurseId) +
                            " is already assisting another service at this time. Choose another time.");
                    }
                }
            }

            // Promotion: it must be valid today AND apply to at least one service of this booking.
            decimal discount = 0m;
            if (promoId > 0)
            {
                string promoMessage;
                discount = PromotionRepository.CalculateDiscount(promoId, BuildPromoLines(lines), out promoMessage);

                if (!string.IsNullOrEmpty(promoMessage))
                {
                    problems.Add(promoMessage);
                }
            }

            // Payment is intentionally not validated here. Booking and payment are separate
            // steps: saving an appointment creates its bill, then the UI opens the Billing module.

            return problems;
        }

        // ---------------------------------------------------------------------
        // WRITE
        // ---------------------------------------------------------------------

        /// <summary>
        /// Books an appointment and everything that belongs to it in ONE transaction:
        /// the appointment, its service lines (with the package rules applied), the technicians,
        /// the rooms, the bill, the upfront payment, the history row and the activity log entry.
        /// Returns the new appointment_id.
        /// The rules are checked again here (through ValidateBooking by the caller) but the prices
        /// are always read from the database, so a changed service price can never be bypassed.
        /// </summary>
        public static int Create(int clientId, int userId, DateTime appointmentDate, TimeSpan startTime,
            string bookingSource, string notes, DataTable lines, int promoId,
            decimal amountPaid, string paymentMethod, string paymentReference, bool paymentVerified, int paymentReceivedBy)
        {
            if (lines == null || lines.Rows.Count == 0)
            {
                throw new InvalidOperationException("An appointment needs at least one service.");
            }
            if (lines.Rows.Count > 3)
            {
                throw new InvalidOperationException("A client appointment can contain a maximum of 3 services.");
            }

            HashSet<int> selectedServiceIds = new HashSet<int>();
            foreach (DataRow line in lines.Rows)
            {
                int serviceId = Db.Get<int>(line[ColServiceId]);
                if (serviceId > 0 && !selectedServiceIds.Add(serviceId))
                    throw new InvalidOperationException("The same service cannot be added more than once to one appointment.");
                if (Db.Get<int>(line[ColQuantity], 1) != 1)
                    throw new InvalidOperationException("Each selected service must have a quantity of 1.");
                if (Db.Get<int>(line[ColTechnicianId]) <= 0)
                    throw new InvalidOperationException("Every selected service must have an assigned technician before the appointment can be saved.");

                DataRow service = GetServiceInfo(null, null, serviceId);
                if (service != null && RequiresNurseAssistant(
                    Db.Get<string>(service["category_name"]), Db.Get<string>(service["service_name"])))
                {
                    int nurseId = lines.Columns.Contains(ColAssistantNurseId)
                        ? Db.Get<int>(line[ColAssistantNurseId]) : 0;
                    if (nurseId <= 0)
                        throw new InvalidOperationException("'" + Db.Get<string>(service["service_name"]) +
                            "' requires a Nurse companion before the appointment can be saved.");
                }
            }

            DataTable initialSchedule = BuildServiceSchedule(lines, startTime);
            TimeSpan endTime = ScheduleEnd(initialSchedule, startTime);
            int newAppointmentId = 0;

            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                // 1. The appointment itself.
                object id = Db.Scalar(connection, transaction,
@"INSERT INTO Appointments (client_id, user_id, appointment_date, start_time, end_time,
                           booking_source, status, notes)
VALUES (@client_id, @user_id, @appointment_date, CAST(@start_time AS time), CAST(@end_time AS time),
        @booking_source, 'Upcoming', @notes);
SELECT CAST(SCOPE_IDENTITY() AS int);",
                    Db.P("@client_id", clientId),
                    Db.P("@user_id", userId),
                    Db.P("@appointment_date", appointmentDate.Date),
                    Db.P("@start_time", SqlTime(startTime)),
                    Db.P("@end_time", SqlTime(endTime)),
                    Db.P("@booking_source", bookingSource),
                    Db.P("@notes", string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()));

                newAppointmentId = Convert.ToInt32(id);

                // 2. The prices, worked out from the database (package rule).
                DataTable resolved = ResolveLinePrices(connection, transaction, clientId, lines);
                resolved = BuildServiceSchedule(resolved, startTime);

                // 3. The rooms are chosen with the same helper the validator uses.
                List<string> roomProblems = new List<string>();
                DataTable plan = BuildRoomPlan(connection, transaction, appointmentDate, startTime, endTime,
                    resolved, 0, roomProblems);
                if (roomProblems.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, roomProblems.ToArray()));

                // 4. One row per service line, plus its technician and its room.
                // AppointmentServices.price remains the ONE-SESSION price even when the client
                // selected several weekly visits. Billing installments are stored separately.
                foreach (DataRow row in plan.Rows)
                {
                    int serviceId = Db.Get<int>(row[ColServiceId]);
                    int quantity = Db.Get<int>(row[ColQuantity], 1);
                    if (quantity < 1) quantity = 1;

                    decimal price = Db.Get<decimal>(row[ColPrice]);
                    int packageId = Db.Get<int>(row[ColPackageId]);
                    int sessionNumber = Db.Get<int>(row[ColSessionNumber], 1);
                    int totalSessions = Db.Get<int>(row[ColTotalSessions], 1);
                    int technicianId = Db.Get<int>(row[ColTechnicianId]);
                    int assistantNurseId = plan.Columns.Contains(ColAssistantNurseId)
                        ? Db.Get<int>(row[ColAssistantNurseId]) : 0;
                    int roomId = Db.Get<int>(row[ColRoomId]);

                    object lineId = Db.Scalar(connection, transaction,
@"INSERT INTO AppointmentServices (appointment_id, service_id, package_id, quantity, price,
                                  session_number, total_sessions, scheduled_start_time, scheduled_end_time, status)
VALUES (@appointment_id, @service_id, @package_id, @quantity, @price,
        @session_number, @total_sessions, CAST(@scheduled_start AS time), CAST(@scheduled_end AS time), 'Pending');
SELECT CAST(SCOPE_IDENTITY() AS int);",
                        Db.P("@appointment_id", newAppointmentId), Db.P("@service_id", serviceId),
                        Db.P("@package_id", packageId > 0 ? (object)packageId : null), Db.P("@quantity", quantity),
                        Db.P("@price", price), Db.P("@session_number", sessionNumber), Db.P("@total_sessions", totalSessions),
                        Db.P("@scheduled_start", SqlTime(Db.Get<TimeSpan>(row[ColScheduledStart]))),
                        Db.P("@scheduled_end", SqlTime(Db.Get<TimeSpan>(row[ColScheduledEnd]))));

                    int appointmentServiceId = Convert.ToInt32(lineId);
                    if (technicianId > 0)
                        Db.Execute(connection, transaction,
@"INSERT INTO AppointmentStaff (appointment_id, appointment_service_id, user_id, status)
VALUES (@appointment_id, @appointment_service_id, @user_id, 'Assigned')",
                            Db.P("@appointment_id", newAppointmentId), Db.P("@appointment_service_id", appointmentServiceId),
                            Db.P("@user_id", technicianId));
                    if (assistantNurseId > 0 && assistantNurseId != technicianId)
                        Db.Execute(connection, transaction,
@"INSERT INTO AppointmentStaff (appointment_id, appointment_service_id, user_id, status)
VALUES (@appointment_id, @appointment_service_id, @user_id, 'Assigned')",
                            Db.P("@appointment_id", newAppointmentId), Db.P("@appointment_service_id", appointmentServiceId),
                            Db.P("@user_id", assistantNurseId));
                    if (roomId > 0)
                        Db.Execute(connection, transaction,
@"INSERT INTO AppointmentRooms (appointment_id, appointment_service_id, room_id, status)
VALUES (@appointment_id, @appointment_service_id, @room_id, 'Reserved')",
                            Db.P("@appointment_id", newAppointmentId), Db.P("@appointment_service_id", appointmentServiceId),
                            Db.P("@room_id", roomId));
                }

                // 5. The client-selected remaining visits are created weekly at the same time.
                // Their bills contain only the installment due for that visit.
                CreateFuturePackageSessions(connection, transaction, clientId, userId, appointmentDate, bookingSource, plan);

                decimal fullPlanSubtotal = Subtotal(plan);
                decimal discount = 0m;
                if (promoId > 0)
                {
                    string promoMessage;
                    discount = PromotionRepository.CalculateDiscount(promoId, BuildPromoLines(plan), out promoMessage);
                    if (!string.IsNullOrEmpty(promoMessage))
                        throw new InvalidOperationException(promoMessage);
                }
                decimal fullPlanTotal = fullPlanSubtotal - discount;
                if (fullPlanTotal < 0m) fullPlanTotal = 0m;

                // 6. Booking payment rule: normally 50% of the complete selected plan. A promo
                // is paid in full according to the business policy. Single same-day walk-ins also
                // retain the existing full-payment requirement.
                decimal minimumInitialPayment = promoId > 0
                    ? fullPlanTotal
                    : MinimumInitialPayment(bookingSource, appointmentDate, plan, fullPlanTotal);
                if (amountPaid < minimumInitialPayment)
                {
                    bool fullOnly = promoId > 0 || RequiresFullPaymentAtBooking(bookingSource, appointmentDate, plan);
                    throw new InvalidOperationException(fullOnly
                        ? "This booking must be paid in full before it can be saved."
                        : "The booking requires at least a 50% downpayment of the full selected session plan.");
                }
                if (amountPaid > fullPlanTotal)
                    throw new InvalidOperationException("Payment cannot exceed the full selected session plan total.");

                // Session 1 carries 50% of a multi-session plan; the remaining 50% is divided
                // equally among Sessions 2..N. For a one-session service, this bill is the normal
                // full service price while only the required downpayment needs to be paid now.
                decimal currentInstallmentSubtotal = CurrentInstallmentSubtotal(plan);
                BillingRepository.CreateBilling(connection, transaction, newAppointmentId,
                    currentInstallmentSubtotal, 0, 0m, currentInstallmentSubtotal, 0m, "None",
                    currentInstallmentSubtotal, currentInstallmentSubtotal <= 0m ? "Paid" : "Unpaid");

                // Spread a promotion discount across this appointment and its generated weekly
                // installment bills, then apply the client's payment current-session first and
                // future sessions in date order. Paying early therefore reduces later dues.
                if (discount > 0m)
                    BillingRepository.ApplyPlanDiscount(connection, transaction, newAppointmentId, promoId, discount);

                if (amountPaid > 0m)
                {
                    // Business policy: entering a valid electronic reference records payment immediately.
                    // The signed-in cashier and reference remain in the payment audit trail.
                    if (NeedsReference(paymentMethod) && !LittleEreseSystemV3.Helpers.Validators.IsValidReference(paymentReference))
                        throw new InvalidOperationException("Enter a valid electronic payment reference.");
                    string verificationStatus = "Verified";
                    if (paymentReceivedBy != Helpers.Session.UserId || !UserRepository.IsActivePaymentHandler(paymentReceivedBy))
                        throw new InvalidOperationException("Choose the staff member who received/processed the initial payment.");
                    BillingRepository.AddPlanPayment(connection, transaction, newAppointmentId, paymentReceivedBy, amountPaid,
                        paymentMethod, paymentReference, verificationStatus);
                }

                // 8. History: the appointment was created.
                Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type, new_status, reason)
VALUES (@appointment_id, @changed_by, 'Created', 'Upcoming', @reason)",
                    Db.P("@appointment_id", newAppointmentId),
                    Db.P("@changed_by", userId),
                    Db.P("@reason", "Booked as a " + bookingSource + " appointment."));
            });

            ActivityRepository.Log(userId, "Book Appointment", "Appointments",
                "Appointment #" + newAppointmentId + " for client #" + clientId + " (" + bookingSource + ")");

            return newAppointmentId;
        }

        /// <summary>
        /// Moves an appointment to another date and time. The rules are checked again (the
        /// appointment does not count itself), rooms are re-assigned and a history row records the
        /// old date, the old time and the reason. The appointment stays 'Upcoming' and the
        /// downpayment stays 'Held'.
        /// Throws InvalidOperationException with a readable message when the move is not allowed.
        /// </summary>
        public static void Reschedule(int appointmentId, DateTime newDate, TimeSpan newStart, string reason, DataTable requestedLines = null)
        {
            if (!Helpers.Session.IsAdmin)
                throw new InvalidOperationException("Only the Administrator may reschedule appointments.");
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException("Enter the reason for rescheduling before saving.");
            DataRow appointment = GetById(appointmentId);
            if (appointment == null) throw new InvalidOperationException("This appointment no longer exists.");

            string currentStatus = Db.Get<string>(appointment["status"]);
            if (!string.Equals(currentStatus, "Upcoming", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Only an upcoming appointment can be rescheduled.");
            }

            DateTime oldDate = Db.Get<DateTime>(appointment["appointment_date"]);
            TimeSpan oldStart = ReadTime(appointment["start_time"]);
            string oldText = oldDate.ToString("MMM dd, yyyy") + " " + Clock(oldStart);

            // The 3-day rule: inside the notice window only an Admin may move it, with a reason.
            int daysAway;
            if (IsInsideNoticeWindow(oldDate, out daysAway))
            {
                if (!Helpers.Session.IsAdmin)
                {
                    throw new InvalidOperationException(
                        "An appointment can only be rescheduled at least " + NoticeDays +
                        " days before its date. This one is in " + Math.Max(daysAway, 0) +
                        " day(s). Ask an Admin.");
                }

                if (string.IsNullOrWhiteSpace(reason))
                {
                    throw new InvalidOperationException(
                        "This appointment is less than " + NoticeDays +
                        " days away, so an Admin must type a reason for the reschedule.");
                }
            }

            int movedCount=Convert.ToInt32(Db.Scalar("SELECT COUNT(*) FROM AppointmentServices WHERE appointment_id=@id AND service_date IS NOT NULL",Db.P("@id",appointmentId)));
            if(movedCount>0) throw new InvalidOperationException("This booking contains individually rescheduled services. Move each service separately to avoid overwriting its date and original payment.");
            DataTable lines = requestedLines == null ? GetLinesForBooking(appointmentId) : requestedLines.Copy();
            if (lines.Rows.Count == 0)
            {
                throw new InvalidOperationException("This appointment has no services, so it cannot be moved.");
            }

            DataTable reschedulePlan = BuildServiceSchedule(lines, newStart);
            TimeSpan endTime = ScheduleEnd(reschedulePlan, newStart);
            int clientId = Db.Get<int>(appointment["client_id"]);
            string bookingSource = Db.Get<string>(appointment["booking_source"]);

            // A reschedule keeps the money that is already held, so the payment rule is checked
            // against what was really received (and normally passes without a word).
            DataRow billing = BillingRepository.GetByAppointment(appointmentId);
            decimal paid = billing == null ? 0m : Db.Get<decimal>(billing["paid_amount"]);
            int promoId = billing == null ? 0 : Db.Get<int>(billing["promo_id"]);

            // A reschedule keeps the money that is already held, so the payment rule is checked
            // against what was really received (that is why it normally passes without a word).
            string method;
            string reference;
            bool verified;
            ReadPaymentInfo(appointmentId, out method, out reference, out verified);

            List<string> problems = ValidateBooking(appointmentId, clientId, newDate, newStart, bookingSource,
                lines, promoId, paid, method, reference, verified);

            if (problems.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, problems.ToArray()));
            }

            using (SqlConnection connection = Db.CreateConnection())
            {
                connection.Open();

                using (SqlTransaction transaction = connection.BeginTransaction())
                {
                    try
                    {
                        Db.Execute(connection, transaction,
@"UPDATE Appointments
SET appointment_date = @appointment_date, start_time = CAST(@start_time AS time),
    end_time = CAST(@end_time AS time), updated_at = GETDATE()
WHERE appointment_id = @appointment_id",
                            Db.P("@appointment_date", newDate.Date),
                            Db.P("@start_time", SqlTime(newStart)),
                            Db.P("@end_time", SqlTime(endTime)),
                            Db.P("@appointment_id", appointmentId));

                        // The old room reservations are not valid for the new time, so they are
                        // replaced by a fresh plan (the same helper the booking uses).
                        Db.Execute(connection, transaction,
                            "DELETE FROM AppointmentRooms WHERE appointment_id = @appointment_id",
                            Db.P("@appointment_id", appointmentId));

                        List<string> roomProblems = new List<string>();
                        DataTable plan = BuildRoomPlan(connection, transaction, newDate, newStart, endTime,
                            reschedulePlan, appointmentId, roomProblems);
                        if (roomProblems.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, roomProblems.ToArray()));

                        foreach (DataRow row in plan.Rows)
                        {
                            Db.Execute(connection, transaction,
@"UPDATE AppointmentServices SET scheduled_start_time = CAST(@start AS time), scheduled_end_time = CAST(@end AS time)
WHERE appointment_id = @appointment_id AND service_id = @service_id AND status <> 'Cancelled'",
                                Db.P("@start", SqlTime(Db.Get<TimeSpan>(row[ColScheduledStart]))),
                                Db.P("@end", SqlTime(Db.Get<TimeSpan>(row[ColScheduledEnd]))),
                                Db.P("@appointment_id", appointmentId),
                                Db.P("@service_id", Db.Get<int>(row[ColServiceId])));

                            int roomId = Db.Get<int>(row[ColRoomId]);
                            if (roomId <= 0) continue;

                            Db.Execute(connection, transaction,
@"INSERT INTO AppointmentRooms (appointment_id, appointment_service_id, room_id, status)
SELECT @appointment_id, asv.appointment_service_id, @room_id, 'Reserved'
FROM AppointmentServices asv
WHERE asv.appointment_id = @appointment_id AND asv.service_id = @service_id
  AND asv.status <> 'Cancelled'
  AND NOT EXISTS (SELECT 1 FROM AppointmentRooms ar
                  WHERE ar.appointment_service_id = asv.appointment_service_id)",
                                Db.P("@appointment_id", appointmentId),
                                Db.P("@service_id", Db.Get<int>(row[ColServiceId])),
                                Db.P("@room_id", roomId));
                        }

                        Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type,
                                 old_appointment_date, old_start_time, old_status, new_status, reason)
VALUES (@appointment_id, @changed_by, 'Rescheduled', @old_date, CAST(@old_time AS time),
        @old_status, @new_status, @reason)",
                            Db.P("@appointment_id", appointmentId),
                            Db.P("@changed_by", Helpers.Session.UserId),
                            Db.P("@old_date", oldDate.Date),
                            Db.P("@old_time", SqlTime(oldStart)),
                            Db.P("@old_status", currentStatus),
                            Db.P("@new_status", currentStatus),
                            Db.P("@reason", string.IsNullOrWhiteSpace(reason)
                                ? "Moved from " + oldText + " to " + newDate.ToString("MMM dd, yyyy") + " " + Clock(newStart) + "."
                                : reason.Trim()));

                        transaction.Commit();
                    }
                    catch
                    {
                        try { transaction.Rollback(); }
                        catch { /* the original error is the one to report */ }
                        throw;
                    }
                }
            }

            ActivityRepository.Log(Helpers.Session.UserId, "Reschedule Appointment", "Appointments",
                "Appointment #" + appointmentId + " moved from " + oldText + " to " +
                newDate.ToString("MMM dd, yyyy") + " " + Clock(newStart));
        }

        /// <summary>
        /// Number of still-scheduled appointments tied to the same multi-session package as this
        /// appointment. A value above one means cancelling this session will also cancel linked
        /// future sessions of the same package.
        /// </summary>
        public static int LinkedUpcomingPackageSessionCount(int appointmentId)
        {
            object value = Db.Scalar(
@"SELECT COUNT(DISTINCT a.appointment_id)
FROM Appointments a
INNER JOIN AppointmentServices linked ON linked.appointment_id = a.appointment_id
WHERE a.status = 'Upcoming'
  AND linked.package_id IS NOT NULL
  AND linked.package_id IN (
        SELECT seed.package_id
        FROM AppointmentServices seed
        WHERE seed.appointment_id = @appointment_id
          AND seed.package_id IS NOT NULL
          AND ISNULL(seed.total_sessions, 1) > 1
  )",
                Db.P("@appointment_id", appointmentId));
            return value == null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
        }

        /// <summary>
        /// Cancels an appointment: the statuses change, the rooms are released, the money paid
        /// upfront is forfeited, a package that was opened for this booking and never used
        /// expires, and the reason is written into the history.
        /// The 3-day rule is the same as for a reschedule (Admin override with a reason).
        /// </summary>
        public static void Cancel(int appointmentId, string reason)
        {
            if (!Helpers.Session.IsAdmin)
                throw new InvalidOperationException("Only the Administrator may cancel appointments.");
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException("A cancellation reason is required for the activity history.");
            DataRow appointment = GetById(appointmentId);
            if (appointment == null) throw new InvalidOperationException("This appointment no longer exists.");

            string currentStatus = Db.Get<string>(appointment["status"]);
            if (!string.Equals(currentStatus, "Upcoming", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Only an upcoming appointment can be cancelled.");
            }

            DateTime appointmentDate = Db.Get<DateTime>(appointment["appointment_date"]);

            int daysAway;
            if (IsInsideNoticeWindow(appointmentDate, out daysAway))
            {
                if (!Helpers.Session.IsAdmin)
                {
                    throw new InvalidOperationException(
                        "An appointment can only be cancelled at least " + NoticeDays +
                        " days before its date. This one is in " + Math.Max(daysAway, 0) +
                        " day(s). Ask an Admin.");
                }

                if (string.IsNullOrWhiteSpace(reason))
                {
                    throw new InvalidOperationException(
                        "This appointment is less than " + NoticeDays +
                        " days away, so an Admin must type a reason for the cancellation.");
                }
            }

            int userId = Helpers.Session.UserId;

            int cancelledCount = 1;
            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                // Build the cancellation set before any status is changed. The selected
                // appointment is always included. If it belongs to a multi-session package, every
                // still-Upcoming appointment carrying the same package_id is included too.
                DataTable targets = Db.Query(connection, transaction,
@"SELECT DISTINCT a.appointment_id, a.status
FROM Appointments a
WHERE a.appointment_id = @appointment_id
   OR (
        a.status = 'Upcoming'
        AND EXISTS (
            SELECT 1
            FROM AppointmentServices linked
            INNER JOIN AppointmentServices seed
                    ON seed.package_id = linked.package_id
            WHERE linked.appointment_id = a.appointment_id
              AND seed.appointment_id = @appointment_id
              AND seed.package_id IS NOT NULL
              AND ISNULL(seed.total_sessions, 1) > 1
        )
   )",
                    Db.P("@appointment_id", appointmentId));

                cancelledCount = targets.Rows.Count > 0 ? targets.Rows.Count : 1;

                foreach (DataRow target in targets.Rows)
                {
                    int targetAppointmentId = Db.Get<int>(target["appointment_id"]);
                    string targetOldStatus = Db.Get<string>(target["status"], "Upcoming");

                    Db.Execute(connection, transaction,
@"UPDATE Appointments
SET status = 'Cancelled', cancelled_at = GETDATE(), updated_at = GETDATE()
WHERE appointment_id = @target_appointment_id",
                        Db.P("@target_appointment_id", targetAppointmentId));

                    Db.Execute(connection, transaction,
                        "UPDATE AppointmentServices SET status = 'Cancelled' WHERE appointment_id = @target_appointment_id",
                        Db.P("@target_appointment_id", targetAppointmentId));

                    Db.Execute(connection, transaction,
                        "UPDATE AppointmentRooms SET status = 'Released' WHERE appointment_id = @target_appointment_id",
                        Db.P("@target_appointment_id", targetAppointmentId));

                    Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type, old_status, new_status, reason)
VALUES (@target_appointment_id, @changed_by, 'Cancelled', @old_status, 'Cancelled', @reason)",
                        Db.P("@target_appointment_id", targetAppointmentId),
                        Db.P("@changed_by", userId),
                        Db.P("@old_status", targetOldStatus),
                        Db.P("@reason", string.IsNullOrWhiteSpace(reason)
                            ? (targetAppointmentId == appointmentId
                                ? "Cancelled with more than " + NoticeDays + " days notice."
                                : "Cancelled automatically because another session in the same treatment plan was cancelled.")
                            : reason.Trim()));
                }

                // Money belongs to the booking where it was collected. Keep the existing
                // forfeiture behavior on the appointment the user explicitly cancelled; linked
                // zero-cost future package sessions are simply closed/released.
                Db.Execute(connection, transaction,
@"UPDATE b SET
        downpayment_status = CASE WHEN b.downpayment_status IN ('Held', 'Applied') THEN 'Forfeited'
                                  ELSE b.downpayment_status END,
        payment_status = 'Forfeited',
        balance_due = 0,
        forfeited_amount = ISNULL((
            SELECT SUM(p.amount_paid) FROM Payments p
            WHERE p.billing_id = b.billing_id AND p.verification_status = 'Verified'
        ), 0),
        updated_at = GETDATE()
FROM Billing b
WHERE b.appointment_id = @appointment_id",
                    Db.P("@appointment_id", appointmentId));

                // Cancelling any scheduled session of a package ends the remaining plan. Completed
                // treatment history stays intact, but no later auto-scheduled session remains active.
                Db.Execute(connection, transaction,
@"UPDATE cp SET status = 'Expired'
FROM ClientPackages cp
WHERE cp.status = 'Active'
  AND cp.package_id IN (
      SELECT DISTINCT package_id
      FROM AppointmentServices
      WHERE appointment_id = @appointment_id
        AND package_id IS NOT NULL
        AND ISNULL(total_sessions, 1) > 1
  )",
                    Db.P("@appointment_id", appointmentId));
            });

            ActivityRepository.Log(userId, "Cancel Appointment", "Appointments",
                "Appointment #" + appointmentId + " cancelled" +
                (cancelledCount > 1 ? " together with " + (cancelledCount - 1) + " linked package session(s)" : string.Empty) +
                (string.IsNullOrWhiteSpace(reason) ? "." : ": " + reason.Trim()));
        }

        /// <summary>
        /// Marks one scheduled service line as No Show without closing the client's other services.
        /// Only that service's proportional share of the verified reservation payment is forfeited.
        /// The remaining services stay usable and their remaining balance stays collectible.
        /// </summary>
        public static decimal MarkServiceNoShow(int appointmentServiceId, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException("An audited no-show reason is required.");
            if (!Helpers.Session.IsAdmin &&
                !string.Equals(Helpers.Session.Role, "Staff", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Only signed-in staff or administrators may mark a service No Show.");
            DataTable infoTable = Db.Query(
@"SELECT TOP 1 asv.appointment_service_id, asv.appointment_id, asv.service_id,
         asv.quantity, asv.price, asv.status, asv.scheduled_start_time, asv.scheduled_end_time,
         ISNULL(asv.service_date,a.appointment_date) AS service_date,
         a.appointment_date, a.status AS appointment_status,
         s.service_name,
         b.billing_id, b.subtotal, b.discount_amount, b.downpayment
FROM AppointmentServices asv
INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
INNER JOIN Services s ON s.service_id = asv.service_id
INNER JOIN Billing b ON b.appointment_id = a.appointment_id
WHERE asv.appointment_service_id = @appointment_service_id",
                Db.P("@appointment_service_id", appointmentServiceId));

            if (infoTable.Rows.Count == 0)
                throw new InvalidOperationException("This service appointment no longer exists.");

            DataRow info = infoTable.Rows[0];
            string lineStatus = Db.Get<string>(info["status"]);
            if (string.Equals(lineStatus, "Completed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lineStatus, "Cancelled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lineStatus, "No Show", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("This service is already " + lineStatus.ToLowerInvariant() + ".");
            }

            if (string.Equals(Db.Get<string>(info["appointment_status"]), "Cancelled", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Cancelled appointments cannot be marked No Show.");
            DateTime serviceDate = Db.Get<DateTime>(info["service_date"]).Date;
            TimeSpan serviceStart = ReadTime(info["scheduled_start_time"]);
            if (serviceStart <= TimeSpan.Zero)
                throw new InvalidOperationException("This service has no scheduled starting time.");
            // The selected service, including a partially rescheduled one, has its own
            // grace period. The no-show action is not available before that threshold.
            DateTime eligibleAt = serviceDate.Add(serviceStart).AddMinutes(
                ServiceOperationsRepository.GraceMinutes());
            if (DateTime.Now < eligibleAt)
                throw new InvalidOperationException("No Show is available only after this service's scheduled start and the late-arrival grace period (" + eligibleAt.ToString("MMM dd, yyyy h:mm tt") + ").");

            int appointmentId = Db.Get<int>(info["appointment_id"]);
            int billingId = Db.Get<int>(info["billing_id"]);
            int userId = Helpers.Session.UserId;
            string serviceName = Db.Get<string>(info["service_name"], "Service");
            decimal lineForfeited = 0m;

            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                decimal subtotal = Db.Get<decimal>(info["subtotal"]);
                decimal discount = Db.Get<decimal>(info["discount_amount"]);
                decimal originalNet = subtotal - discount;
                if (originalNet < 0m) originalNet = 0m;

                decimal lineGross = Db.Get<decimal>(info["price"]) * Db.Get<int>(info["quantity"], 1);
                decimal lineDiscount = subtotal > 0m && discount > 0m
                    ? discount * (lineGross / subtotal)
                    : 0m;
                decimal lineNet = lineGross - lineDiscount;
                if (lineNet < 0m) lineNet = 0m;

                object paidValue = Db.Scalar(connection, transaction,
@"SELECT ISNULL(SUM(amount_paid), 0)
FROM Payments
WHERE billing_id = @billing_id AND verification_status <> 'Rejected'",
                    Db.P("@billing_id", billingId));
                decimal verifiedPaid = paidValue == null || paidValue == DBNull.Value ? 0m : Convert.ToDecimal(paidValue);

                decimal reservationPool = Db.Get<decimal>(info["downpayment"]);
                if (reservationPool > verifiedPaid) reservationPool = verifiedPaid;
                if (reservationPool < 0m) reservationPool = 0m;

                lineForfeited = originalNet > 0m
                    ? Math.Round(reservationPool * (lineNet / originalNet), 2, MidpointRounding.AwayFromZero)
                    : 0m;
                if (lineForfeited > lineNet) lineForfeited = lineNet;
                // Installment bills may be lower than the one-session catalog price. Never
                // forfeit more than verified money actually allocated to this missed visit.
                if (lineForfeited > reservationPool) lineForfeited = reservationPool;
                if (lineForfeited < 0m) lineForfeited = 0m;

                int updatedLine = Db.Execute(connection, transaction,
@"UPDATE AppointmentServices
SET status = 'No Show', forfeited_amount = @forfeited_amount
WHERE appointment_service_id = @appointment_service_id AND status = 'Pending'",
                    Db.P("@forfeited_amount", lineForfeited),
                    Db.P("@appointment_service_id", appointmentServiceId));
                if (updatedLine != 1)
                    throw new InvalidOperationException("This service was already handled by another user. Refresh and select again.");

                Db.Execute(connection, transaction,
@"UPDATE AppointmentRooms
SET status = 'Released'
WHERE appointment_service_id = @appointment_service_id AND status <> 'Released'",
                    Db.P("@appointment_service_id", appointmentServiceId));

                Db.Execute(connection, transaction,
@"DELETE FROM Commissions
WHERE appointment_service_id = @appointment_service_id AND payout_status = 'Unpaid'",
                    Db.P("@appointment_service_id", appointmentServiceId));

                DataTable noShowLines = Db.Query(connection, transaction,
@"SELECT asv.quantity * asv.price AS gross_amount,
         ISNULL(asv.forfeited_amount, 0) AS forfeited_amount
FROM AppointmentServices asv
WHERE asv.appointment_id = @appointment_id AND asv.status = 'No Show'",
                    Db.P("@appointment_id", appointmentId));

                decimal noShowNet = 0m;
                decimal forfeitedTotal = 0m;
                foreach (DataRow row in noShowLines.Rows)
                {
                    decimal gross = Db.Get<decimal>(row["gross_amount"]);
                    decimal share = subtotal > 0m && discount > 0m ? discount * (gross / subtotal) : 0m;
                    decimal net = gross - share;
                    if (net > 0m) noShowNet += net;
                    forfeitedTotal += Db.Get<decimal>(row["forfeited_amount"]);
                }

                decimal adjustedTotal = originalNet - noShowNet + forfeitedTotal;
                if (adjustedTotal < 0m) adjustedTotal = 0m;
                decimal adjustedBalance = adjustedTotal - verifiedPaid;
                if (adjustedBalance < 0m) adjustedBalance = 0m;

                int activeCount = Convert.ToInt32(Db.Scalar(connection, transaction,
@"SELECT COUNT(*) FROM AppointmentServices
WHERE appointment_id = @appointment_id AND status NOT IN ('Cancelled','No Show')",
                    Db.P("@appointment_id", appointmentId)));
                int noShowCount = Convert.ToInt32(Db.Scalar(connection, transaction,
@"SELECT COUNT(*) FROM AppointmentServices
WHERE appointment_id = @appointment_id AND status = 'No Show'",
                    Db.P("@appointment_id", appointmentId)));
                bool allNoShow = activeCount == 0 && noShowCount > 0;

                string paymentStatus = allNoShow ? "Forfeited"
                    : (verifiedPaid <= 0m ? "Unpaid" : (adjustedBalance <= 0m ? "Paid" : "Partial"));

                Db.Execute(connection, transaction,
@"UPDATE Billing
SET total_amount = @total_amount,
    balance_due = @balance_due,
    forfeited_amount = @forfeited_amount,
    payment_status = @payment_status,
    downpayment_status = CASE WHEN @all_no_show = 1 THEN 'Forfeited' ELSE downpayment_status END,
    updated_at = GETDATE()
WHERE billing_id = @billing_id",
                    Db.P("@total_amount", adjustedTotal),
                    Db.P("@balance_due", adjustedBalance),
                    Db.P("@forfeited_amount", forfeitedTotal),
                    Db.P("@payment_status", paymentStatus),
                    Db.P("@all_no_show", allNoShow ? 1 : 0),
                    Db.P("@billing_id", billingId));

                if (allNoShow)
                {
                    Db.Execute(connection, transaction,
@"UPDATE Appointments SET status = 'No Show', updated_at = GETDATE()
WHERE appointment_id = @appointment_id",
                        Db.P("@appointment_id", appointmentId));
                }

                string appointmentStatus = Db.Get<string>(info["appointment_status"]);
                Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type, old_status, new_status, reason)
VALUES (@appointment_id, @changed_by, 'Status Change', @old_status, @new_status, @reason)",
                    Db.P("@appointment_id", appointmentId),
                    Db.P("@changed_by", userId),
                    Db.P("@old_status", appointmentStatus),
                    Db.P("@new_status", allNoShow ? "No Show" : appointmentStatus),
                    Db.P("@reason", serviceName + " marked No Show; retained service reservation fee " +
                        lineForfeited.ToString("\u20B1#,##0.00") + ". Reason: " + reason.Trim()));
            });

            ActivityRepository.Log(userId, "Service No Show", "Appointments",
                serviceName + " in appointment #" + appointmentId + " marked No Show; retained fee " +
                lineForfeited.ToString("\u20B1#,##0.00") + ". Reason: " + reason.Trim());

            return lineForfeited;
        }

        /// <summary>
        /// Closes a past appointment as No Show. The verified money already received is retained
        /// as a non-refundable no-show fee, the collectible balance becomes zero, no service is
        /// completed, no package session is consumed and no commission is generated.
        /// </summary>
        public static decimal MarkNoShow(int appointmentId)
        {
            DataRow appointment = GetById(appointmentId);
            if (appointment == null) throw new InvalidOperationException("This appointment no longer exists.");

            string currentStatus = Db.Get<string>(appointment["status"]);
            if (string.Equals(currentStatus, "Completed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentStatus, "Cancelled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentStatus, "No Show", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("This appointment is already " + currentStatus.ToLowerInvariant() + ".");
            }

            DateTime date = Db.Get<DateTime>(appointment["appointment_date"]).Date;
            TimeSpan end = ReadTime(appointment["end_time"]);
            DateTime scheduledEnd = date.Add(end);
            if (DateTime.Now < scheduledEnd)
            {
                throw new InvalidOperationException("An appointment can only be marked as No Show after its scheduled end time has passed.");
            }

            int userId = Helpers.Session.UserId;
            decimal forfeited = 0m;

            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                object paidValue = Db.Scalar(connection, transaction,
@"SELECT ISNULL(SUM(p.amount_paid), 0)
FROM Billing b
LEFT JOIN Payments p ON p.billing_id = b.billing_id
                       AND p.verification_status <> 'Rejected'
WHERE b.appointment_id = @appointment_id",
                    Db.P("@appointment_id", appointmentId));
                forfeited = paidValue == null || paidValue == DBNull.Value ? 0m : Convert.ToDecimal(paidValue);

                Db.Execute(connection, transaction,
@"UPDATE Appointments
SET status = 'No Show', updated_at = GETDATE()
WHERE appointment_id = @appointment_id",
                    Db.P("@appointment_id", appointmentId));

                Db.Execute(connection, transaction,
@"UPDATE AppointmentServices
SET status = 'No Show'
WHERE appointment_id = @appointment_id AND status <> 'Completed'",
                    Db.P("@appointment_id", appointmentId));

                Db.Execute(connection, transaction,
@"UPDATE AppointmentRooms
SET status = 'Released'
WHERE appointment_id = @appointment_id AND status <> 'Released'",
                    Db.P("@appointment_id", appointmentId));

                Db.Execute(connection, transaction,
@"UPDATE Billing
SET balance_due = 0,
    payment_status = 'Forfeited',
    downpayment_status = CASE WHEN @forfeited_amount > 0 THEN 'Forfeited' ELSE downpayment_status END,
    forfeited_amount = @forfeited_amount,
    updated_at = GETDATE()
WHERE appointment_id = @appointment_id",
                    Db.P("@forfeited_amount", forfeited),
                    Db.P("@appointment_id", appointmentId));

                // Safety: a no-show must never have an unpaid service commission attached to it.
                Db.Execute(connection, transaction,
@"DELETE c
FROM Commissions c
INNER JOIN AppointmentServices aps ON aps.appointment_service_id = c.appointment_service_id
WHERE aps.appointment_id = @appointment_id AND c.payout_status = 'Unpaid'",
                    Db.P("@appointment_id", appointmentId));

                Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type, old_status, new_status, reason)
VALUES (@appointment_id, @changed_by, 'Status Change', @old_status, 'No Show', @reason)",
                    Db.P("@appointment_id", appointmentId),
                    Db.P("@changed_by", userId),
                    Db.P("@old_status", currentStatus),
                    Db.P("@reason", forfeited > 0m
                        ? "Client did not attend. Verified payment retained as non-refundable no-show fee."
                        : "Client did not attend. No payment had been collected."));
            });

            ActivityRepository.Log(userId, "No Show", "Appointments",
                "Appointment #" + appointmentId + " marked No Show" +
                (forfeited > 0m ? "; forfeited fee " + forfeited.ToString("\u20B1#,##0.00") : "; no payment collected") + ".");

            return forfeited;
        }

        /// <summary>
        /// Moves an appointment from 'Upcoming' to 'Ongoing' ("Start Service").
        /// WHY the date check: a service can only start on the day of the appointment itself.
        /// </summary>
        public static void SetStatus(int appointmentId, string newStatus)
        {
            DataRow appointment = GetById(appointmentId);
            if (appointment == null) throw new InvalidOperationException("This appointment no longer exists.");

            string currentStatus = Db.Get<string>(appointment["status"]);
            if (!string.Equals(currentStatus, "Upcoming", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Only an upcoming appointment can be started.");
            }

            if (Db.Get<DateTime>(appointment["appointment_date"]).Date != DateTime.Today)
            {
                throw new InvalidOperationException("An appointment can only be started on its own day.");
            }

            int userId = Helpers.Session.UserId;

            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                Db.Execute(connection, transaction,
@"UPDATE Appointments SET status = @status, updated_at = GETDATE()
WHERE appointment_id = @appointment_id",
                    Db.P("@status", newStatus),
                    Db.P("@appointment_id", appointmentId));

                Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type, old_status, new_status, reason)
VALUES (@appointment_id, @changed_by, 'Status Change', @old_status, @new_status, @reason)",
                    Db.P("@appointment_id", appointmentId),
                    Db.P("@changed_by", userId),
                    Db.P("@old_status", currentStatus),
                    Db.P("@new_status", newStatus),
                    Db.P("@reason", "Service started."));
            });

            ActivityRepository.Log(userId, "Start Service", "Appointments",
                "Appointment #" + appointmentId + " started (" + currentStatus + " -> " + newStatus + ")");
        }

        // ---------------------------------------------------------------------
        // PRIVATE HELPERS
        // ---------------------------------------------------------------------

        /// <summary>
        /// Works out the real price of every line and which treatment-plan/package row it uses.
        /// Per-session services charge the configured service price on every visit; whole-package
        /// services keep the legacy behavior where only Session 1 carries the package price.
        /// A package that does not exist yet is created here, inside the booking transaction.
        /// </summary>
        private static DataTable ResolveLinePrices(SqlConnection connection, SqlTransaction transaction,
            int clientId, DataTable lines)
        {
            DataTable resolved = BuildLinesTable();

            foreach (DataRow row in lines.Rows)
            {
                int serviceId = Db.Get<int>(row[ColServiceId]);
                int quantity = Db.Get<int>(row[ColQuantity], 1);
                if (quantity < 1) quantity = 1;

                DataRow service = GetServiceInfo(connection, transaction, serviceId);
                if (service == null)
                    throw new InvalidOperationException("One of the selected services no longer exists. Add it again.");

                decimal servicePrice = Db.Get<decimal>(service["price"]);
                int requestedSessions = lines.Columns.Contains(ColTotalSessions)
                    ? Db.Get<int>(row[ColTotalSessions], 1) : 1;
                if (requestedSessions < 1) requestedSessions = 1;

                int packageId = 0;
                if (requestedSessions > 1)
                {
                    // Every new booking creates its own treatment plan. The service master is only
                    // a one-session catalog item; the client-selected count belongs to this plan.
                    decimal planTotal = servicePrice * requestedSessions * quantity;
                    object id = Db.Scalar(connection, transaction,
@"INSERT INTO ClientPackages (client_id, service_id, total_sessions, sessions_completed, purchase_date, status, unit_price, plan_total_amount)
VALUES (@client_id, @service_id, @total_sessions, 0, CAST(GETDATE() AS date), 'Active', @unit_price, @plan_total);
SELECT CAST(SCOPE_IDENTITY() AS int);",
                        Db.P("@client_id", clientId), Db.P("@service_id", serviceId),
                        Db.P("@total_sessions", requestedSessions), Db.P("@unit_price", servicePrice),
                        Db.P("@plan_total", planTotal));
                    packageId = Convert.ToInt32(id);
                }

                TimeSpan explicitStart = lines.Columns.Contains(ColScheduledStart)
                    ? Db.Get<TimeSpan>(row[ColScheduledStart]) : TimeSpan.Zero;
                TimeSpan explicitEnd = lines.Columns.Contains(ColScheduledEnd)
                    ? Db.Get<TimeSpan>(row[ColScheduledEnd]) : TimeSpan.Zero;

                resolved.Rows.Add(
                    serviceId, Db.Get<string>(service["service_name"]), quantity, servicePrice,
                    Db.Get<int>(service[ColDuration]), Db.Get<int>(row[ColTechnicianId]),
                    lines.Columns.Contains(ColAssistantNurseId) ? Db.Get<int>(row[ColAssistantNurseId]) : 0,
                    packageId, 1, requestedSessions, explicitStart, explicitEnd);
            }

            return resolved;
        }

        /// <summary>An empty lines table, so the resolved prices can be walked through safely.</summary>
        private static DataTable BuildLinesTable()
        {
            DataTable table = new DataTable();
            table.Columns.Add(ColServiceId, typeof(int));
            table.Columns.Add(ColServiceName, typeof(string));
            table.Columns.Add(ColQuantity, typeof(int));
            table.Columns.Add(ColPrice, typeof(decimal));
            table.Columns.Add(ColDuration, typeof(int));
            table.Columns.Add(ColTechnicianId, typeof(int));
            table.Columns.Add(ColAssistantNurseId, typeof(int));
            table.Columns.Add(ColPackageId, typeof(int));
            table.Columns.Add(ColSessionNumber, typeof(int));
            table.Columns.Add(ColTotalSessions, typeof(int));
            table.Columns.Add(ColScheduledStart, typeof(TimeSpan));
            table.Columns.Add(ColScheduledEnd, typeof(TimeSpan));
            return table;
        }

        private static void CreateFuturePackageSessions(SqlConnection connection, SqlTransaction transaction,
            int clientId, int encodedBy, DateTime firstDate, string bookingSource, DataTable plan)
        {
            foreach (DataRow row in plan.Rows)
            {
                int packageId = Db.Get<int>(row[ColPackageId]);
                int totalSessions = Db.Get<int>(row[ColTotalSessions], 1);
                if (packageId <= 0 || totalSessions <= 1) continue;

                int serviceId = Db.Get<int>(row[ColServiceId]);
                int technicianId = Db.Get<int>(row[ColTechnicianId]);
                int assistantNurseId = plan.Columns.Contains(ColAssistantNurseId)
                    ? Db.Get<int>(row[ColAssistantNurseId]) : 0;
                int roomId = Db.Get<int>(row[ColRoomId]);
                TimeSpan lineStart = Db.Get<TimeSpan>(row[ColScheduledStart]);
                TimeSpan lineEnd = Db.Get<TimeSpan>(row[ColScheduledEnd]);
                DataRow service = GetServiceInfo(connection, transaction, serviceId);
                bool massage = service != null && IsMassageCategory(Db.Get<string>(service["category_name"]));
                decimal servicePrice = service == null ? Db.Get<decimal>(row[ColPrice]) : Db.Get<decimal>(service["price"]);

                for (int session = 2; session <= totalSessions; session++)
                {
                    // Client-selected repeat sessions are weekly, on the same weekday/time.
                    DateTime futureDate = firstDate.Date.AddDays(7 * (session - 1));
                    if (CountAppointmentsThatDay(connection, transaction, futureDate, 0) >= MaxAppointmentsPerDay)
                        throw new InvalidOperationException("Session " + session + " of " + totalSessions +
                            " cannot be scheduled on " + futureDate.ToString("MMM dd, yyyy") + " because the day is already full.");
                    if (massage && CountMassageThatDay(connection, transaction, futureDate, 0) >= MaxMassageAppointmentsPerDay)
                        throw new InvalidOperationException("The automatic massage session on " + futureDate.ToString("MMM dd, yyyy") +
                            " cannot be scheduled because the massage limit is already full.");
                    if (HasClientOverlap(connection, transaction, clientId, futureDate, lineStart, lineEnd, 0))
                        throw new InvalidOperationException("The client already has another appointment that overlaps Session " +
                            session + " of " + totalSessions + " on " + futureDate.ToString("MMM dd, yyyy") +
                            " at " + Clock(lineStart) + ". Choose a different starting date/time or session count.");

                    TimeSpan staffEnd = service == null ? lineEnd : StaffBusyEnd(Db.Get<string>(service["service_name"]), lineStart, lineEnd);
                    if (technicianId > 0 && HasTechnicianOverlap(connection, transaction, technicianId, futureDate, lineStart, staffEnd, 0))
                        throw new InvalidOperationException(UserName(connection, transaction, technicianId) +
                            " is not free for Session " + session + " of " + totalSessions + " on " +
                            futureDate.ToString("MMM dd, yyyy") + " at " + Clock(lineStart) + ".");
                    if (assistantNurseId > 0 && HasTechnicianOverlap(connection, transaction, assistantNurseId, futureDate, lineStart, lineEnd, 0))
                        throw new InvalidOperationException(UserName(connection, transaction, assistantNurseId) +
                            " is not free to assist Session " + session + " of " + totalSessions + " on " +
                            futureDate.ToString("MMM dd, yyyy") + " at " + Clock(lineStart) + ".");

                    if (roomId > 0)
                    {
                        object capacityValue = Db.Scalar(connection, transaction,
                            "SELECT capacity FROM Rooms WHERE room_id = @room_id", Db.P("@room_id", roomId));
                        int capacity = capacityValue == null || capacityValue == DBNull.Value ? 1 : Convert.ToInt32(capacityValue);
                        if (CountRoomUsage(connection, transaction, roomId, futureDate, lineStart, lineEnd, 0) >= capacity)
                            throw new InvalidOperationException("The required treatment area is full for Session " + session +
                                " of " + totalSessions + " on " + futureDate.ToString("MMM dd, yyyy") + " at " + Clock(lineStart) + ".");
                    }

                    object appointmentIdValue = Db.Scalar(connection, transaction,
@"INSERT INTO Appointments (client_id, user_id, appointment_date, start_time, end_time, booking_source, status, notes)
VALUES (@client_id, @user_id, @date, CAST(@start AS time), CAST(@end AS time), @source, 'Upcoming', @notes);
SELECT CAST(SCOPE_IDENTITY() AS int);",
                        Db.P("@client_id", clientId), Db.P("@user_id", encodedBy), Db.P("@date", futureDate),
                        Db.P("@start", SqlTime(lineStart)), Db.P("@end", SqlTime(lineEnd)), Db.P("@source", bookingSource),
                        Db.P("@notes", "Auto-scheduled weekly Session " + session + " of " + totalSessions + " at the same time."));
                    int futureAppointmentId = Convert.ToInt32(appointmentIdValue);

                    object lineIdValue = Db.Scalar(connection, transaction,
@"INSERT INTO AppointmentServices (appointment_id, service_id, package_id, quantity, price, session_number, total_sessions,
                                  scheduled_start_time, scheduled_end_time, status)
VALUES (@appointment_id, @service_id, @package_id, 1, @price, @session_number, @total_sessions,
        CAST(@start AS time), CAST(@end AS time), 'Pending');
SELECT CAST(SCOPE_IDENTITY() AS int);",
                        Db.P("@appointment_id", futureAppointmentId), Db.P("@service_id", serviceId), Db.P("@package_id", packageId),
                        Db.P("@price", servicePrice), Db.P("@session_number", session), Db.P("@total_sessions", totalSessions),
                        Db.P("@start", SqlTime(lineStart)), Db.P("@end", SqlTime(lineEnd)));
                    int futureLineId = Convert.ToInt32(lineIdValue);

                    if (technicianId > 0)
                        Db.Execute(connection, transaction,
                            "INSERT INTO AppointmentStaff (appointment_id, appointment_service_id, user_id, status) VALUES (@a,@s,@u,'Assigned')",
                            Db.P("@a", futureAppointmentId), Db.P("@s", futureLineId), Db.P("@u", technicianId));
                    if (assistantNurseId > 0 && assistantNurseId != technicianId)
                        Db.Execute(connection, transaction,
                            "INSERT INTO AppointmentStaff (appointment_id, appointment_service_id, user_id, status) VALUES (@a,@s,@u,'Assigned')",
                            Db.P("@a", futureAppointmentId), Db.P("@s", futureLineId), Db.P("@u", assistantNurseId));
                    if (roomId > 0)
                        Db.Execute(connection, transaction,
                            "INSERT INTO AppointmentRooms (appointment_id, appointment_service_id, room_id, status) VALUES (@a,@s,@r,'Reserved')",
                            Db.P("@a", futureAppointmentId), Db.P("@s", futureLineId), Db.P("@r", roomId));

                    decimal installment = FollowUpInstallment(servicePrice, totalSessions, session);
                    string futurePaymentStatus = installment <= 0m ? "Paid" : "Unpaid";
                    BillingRepository.CreateBilling(connection, transaction, futureAppointmentId,
                        installment, 0, 0m, installment, 0m, "None", installment, futurePaymentStatus);

                    Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type, new_status, reason)
VALUES (@appointment_id, @changed_by, 'Created', 'Upcoming', @reason)",
                        Db.P("@appointment_id", futureAppointmentId), Db.P("@changed_by", encodedBy),
                        Db.P("@reason", "Automatically created weekly Session " + session + " of " + totalSessions + "."));
                }
            }
        }

        private static decimal FirstInstallment(decimal unitPrice, int sessions)
        {
            if (sessions <= 1) return unitPrice;
            return Math.Round(unitPrice * sessions * 0.50m, 2, MidpointRounding.AwayFromZero);
        }

        private static decimal FollowUpInstallment(decimal unitPrice, int sessions, int sessionNumber)
        {
            if (sessions <= 1 || sessionNumber <= 1) return 0m;
            decimal planTotal = unitPrice * sessions;
            decimal remaining = planTotal - FirstInstallment(unitPrice, sessions);
            int remainingSessions = sessions - 1;
            decimal ordinary = Math.Round(remaining / remainingSessions, 2, MidpointRounding.AwayFromZero);
            if (sessionNumber < sessions) return ordinary;
            return remaining - ordinary * (remainingSessions - 1);
        }

        private static decimal CurrentInstallmentSubtotal(DataTable plan)
        {
            decimal total = 0m;
            foreach (DataRow row in plan.Rows)
            {
                int qty = Db.Get<int>(row[ColQuantity], 1);
                if (qty < 1) qty = 1;
                int sessions = Db.Get<int>(row[ColTotalSessions], 1);
                if (sessions < 1) sessions = 1;
                total += FirstInstallment(Db.Get<decimal>(row[ColPrice]) * qty, sessions);
            }
            return total;
        }

        /// <summary>Adds a configured treatment interval without hard-coding any service name.</summary>
        private static DateTime AddTreatmentInterval(DateTime startDate, int intervalValue, string intervalUnit, int multiplier)
        {
            int amount = Math.Max(1, intervalValue) * Math.Max(1, multiplier);
            if (string.Equals(intervalUnit, ServiceRepository.UnitDay, StringComparison.OrdinalIgnoreCase))
                return startDate.AddDays(amount);
            if (string.Equals(intervalUnit, ServiceRepository.UnitMonth, StringComparison.OrdinalIgnoreCase))
                return startDate.AddMonths(amount);

            // Week is also the backwards-compatible fallback for older service records.
            return startDate.AddDays(amount * 7);
        }

        private static DataTable BuildServiceSchedule(DataTable lines, TimeSpan requestedStart)
        {
            DataTable schedule = lines.Copy();
            if (!schedule.Columns.Contains(ColScheduledStart)) schedule.Columns.Add(ColScheduledStart, typeof(TimeSpan));
            if (!schedule.Columns.Contains(ColScheduledEnd)) schedule.Columns.Add(ColScheduledEnd, typeof(TimeSpan));

            bool hasCompleteExplicitSchedule = schedule.Rows.Count > 0;
            foreach (DataRow explicitRow in schedule.Rows)
            {
                TimeSpan explicitStart = Db.Get<TimeSpan>(explicitRow[ColScheduledStart]);
                TimeSpan explicitEnd = Db.Get<TimeSpan>(explicitRow[ColScheduledEnd]);
                if (explicitStart <= TimeSpan.Zero || explicitEnd <= explicitStart)
                {
                    hasCompleteExplicitSchedule = false;
                    break;
                }
            }
            if (hasCompleteExplicitSchedule) return schedule;

            TimeSpan cursor = requestedStart;
            List<DataRow> ordered = new List<DataRow>();
            if (requestedStart < MassageOpening)
            {
                foreach (DataRow row in schedule.Rows)
                {
                    DataRow svc = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                    if (svc != null && !IsMassageCategory(Db.Get<string>(svc["category_name"]))) ordered.Add(row);
                }
                foreach (DataRow row in schedule.Rows)
                {
                    DataRow svc = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                    if (svc != null && IsMassageCategory(Db.Get<string>(svc["category_name"]))) ordered.Add(row);
                }
            }
            else
            {
                // From 1 PM onward, put massage first. That makes a 1 PM mixed booking reserve
                // the client for massage at 1 PM, then place aesthetics after it instead of trying
                // to run both services at the same time.
                foreach (DataRow row in schedule.Rows)
                {
                    DataRow svc = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                    if (svc != null && IsMassageCategory(Db.Get<string>(svc["category_name"]))) ordered.Add(row);
                }
                foreach (DataRow row in schedule.Rows)
                {
                    DataRow svc = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                    if (svc != null && !IsMassageCategory(Db.Get<string>(svc["category_name"]))) ordered.Add(row);
                }
            }

            foreach (DataRow row in ordered)
            {
                DataRow svc = GetServiceInfo(null, null, Db.Get<int>(row[ColServiceId]));
                bool massage = svc != null && IsMassageCategory(Db.Get<string>(svc["category_name"]));
                if (massage && cursor < MassageOpening) cursor = MassageOpening;
                int qty = Db.Get<int>(row[ColQuantity], 1); if (qty < 1) qty = 1;
                int minutes = Db.Get<int>(row[ColDuration]) * qty;
                row[ColScheduledStart] = cursor;
                row[ColScheduledEnd] = cursor.Add(new TimeSpan(0, minutes, 0));
                cursor = Db.Get<TimeSpan>(row[ColScheduledEnd]);
            }
            return schedule;
        }

        private static TimeSpan ScheduleEnd(DataTable schedule, TimeSpan fallback)
        {
            TimeSpan end = fallback;
            if (schedule != null && schedule.Columns.Contains(ColScheduledEnd))
                foreach (DataRow row in schedule.Rows)
                    if (Db.Get<TimeSpan>(row[ColScheduledEnd]) > end) end = Db.Get<TimeSpan>(row[ColScheduledEnd]);
            return end;
        }

        private static TimeSpan StaffBusyEnd(string serviceName, TimeSpan start, TimeSpan scheduledEnd)
        {
            // A drip occupies a chair for its full duration, but the aesthetician only needs to
            // set it up and check the client; after 15 minutes the staff member may take another service.
            if (!string.IsNullOrEmpty(serviceName) && serviceName.IndexOf("Drip", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                TimeSpan setupEnd = start.Add(new TimeSpan(0, 15, 0));
                return setupEnd < scheduledEnd ? setupEnd : scheduledEnd;
            }
            return scheduledEnd;
        }

        private static bool RequiresNurseAssistant(string categoryName, string serviceName)
        {
            if (string.Equals(categoryName, "Glutathione", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(serviceName, "Tirzepatide", StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(serviceName) &&
                (serviceName.IndexOf("PRP", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 serviceName.IndexOf("Vampire", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            return false;
        }

        public static bool ServiceRequiresNurseAssistant(int serviceId)
        {
            DataRow service = GetServiceInfo(null, null, serviceId);
            return service != null && RequiresNurseAssistant(
                Db.Get<string>(service["category_name"]), Db.Get<string>(service["service_name"]));
        }

        private static string RequiredTechnicianSpecialty(string categoryName, string serviceName)
        {
            // Category specialization is administrator-managed in File Maintenance.
            // Nurse support requirements are checked independently of the primary worker.
            return UserRepository.RequiredSpecialtyForCategory(categoryName);
        }

        private static bool UserMatchesSpecialty(SqlConnection connection, SqlTransaction transaction,
            int userId, string required)
        {
            DataTable table = Db.Query(connection, transaction,
                "SELECT full_name, specialty FROM Users WHERE user_id = @user_id AND is_technician = 1 AND status = 'Active'",
                Db.P("@user_id", userId));
            if (table.Rows.Count == 0) return false;

            int added=Convert.ToInt32(Db.Scalar(connection,transaction,
                "SELECT COUNT(*) FROM StaffSpecialties WHERE user_id=@user_id AND specialty=@specialty",
                Db.P("@user_id",userId),Db.P("@specialty",required)));
            if(added>0)return true;
            string specialty = Db.Get<string>(table.Rows[0]["specialty"]);
            string name = Db.Get<string>(table.Rows[0]["full_name"]);
            if (!string.IsNullOrWhiteSpace(specialty))
            {
                foreach (string part in specialty.Split(','))
                    if (string.Equals(part.Trim(), required, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            return name.IndexOf(required, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool TechnicianMatchesService(SqlConnection connection, SqlTransaction transaction,
            int userId, string categoryName, string serviceName)
        {
            return UserMatchesSpecialty(connection, transaction, userId,
                RequiredTechnicianSpecialty(categoryName, serviceName));
        }

        /// <summary>True when the same client already has a non-cancelled overlapping appointment.</summary>
        private static bool HasClientOverlap(SqlConnection connection, SqlTransaction transaction, int clientId,
            DateTime appointmentDate, TimeSpan startTime, TimeSpan endTime, int excludeAppointmentId)
        {
            object count = Db.Scalar(connection, transaction,
@"SELECT COUNT(*)
FROM Appointments
WHERE client_id = @client_id
  AND appointment_date = @appointment_date
  AND appointment_id <> @exclude_appointment_id
  AND status <> 'Cancelled'
  AND start_time < CAST(@end_time AS time)
  AND end_time > CAST(@start_time AS time)",
                Db.P("@client_id", clientId),
                Db.P("@appointment_date", appointmentDate.Date),
                Db.P("@exclude_appointment_id", excludeAppointmentId),
                Db.P("@start_time", SqlTime(startTime)),
                Db.P("@end_time", SqlTime(endTime)));
            return Convert.ToInt32(count) > 0;
        }

        /// <summary>
        /// Chooses a room for every line: the first room linked to the service category whose
        /// overlapping reservations are still below its capacity. The result is a COPY of the
        /// lines table with room_id / room_name filled in, so the caller can insert them.
        /// Every problem found is added to <paramref name="problems"/>.
        /// POLISH: when a category has no room linked in RoomServiceCategories, nothing is
        /// assigned and no problem is raised - otherwise no booking would be possible until the
        /// owner links the rooms of the shop.
        /// </summary>
        private static DataTable BuildRoomPlan(SqlConnection connection, SqlTransaction transaction,
            DateTime appointmentDate, TimeSpan startTime, TimeSpan endTime, DataTable lines,
            int excludeAppointmentId, List<string> problems)
        {
            DataTable plan = lines.Copy();

            if (!plan.Columns.Contains(ColRoomId)) plan.Columns.Add(ColRoomId, typeof(int));
            if (!plan.Columns.Contains(ColRoomName)) plan.Columns.Add(ColRoomName, typeof(string));

            foreach (DataRow row in plan.Rows)
            {
                row[ColRoomId] = 0;
                row[ColRoomName] = string.Empty;

                DataRow service = GetServiceInfo(connection, transaction, Db.Get<int>(row[ColServiceId]));
                if (service == null) continue;

                int categoryId = Db.Get<int>(service["category_id"]);
                DataTable rooms = GetRoomsForService(connection, transaction,
                    Db.Get<int>(service["service_id"]), categoryId);

                // A bookable service must have at least one available room linked to its
                // category. Silently saving a service without a room makes the schedule look
                // available even though the business has nowhere to perform it.
                if (rooms.Rows.Count == 0)
                {
                    problems.Add("No available room is configured for '" +
                        Db.Get<string>(service["category_name"]) + "'. Update File Maintenance before booking this service.");
                    continue;
                }

                bool placed = false;

                foreach (DataRow room in rooms.Rows)
                {
                    int roomId = Db.Get<int>(room["room_id"]);
                    int capacity = Db.Get<int>(room["capacity"], 1);

                    TimeSpan lineStart = plan.Columns.Contains(ColScheduledStart) && Db.Get<TimeSpan>(row[ColScheduledStart]) > TimeSpan.Zero
                        ? Db.Get<TimeSpan>(row[ColScheduledStart]) : startTime;
                    TimeSpan lineEnd = plan.Columns.Contains(ColScheduledEnd) && Db.Get<TimeSpan>(row[ColScheduledEnd]) > lineStart
                        ? Db.Get<TimeSpan>(row[ColScheduledEnd]) : endTime;
                    int used = CountRoomUsage(connection, transaction, roomId, appointmentDate,
                        lineStart, lineEnd, excludeAppointmentId);

                    if (used < capacity)
                    {
                        row[ColRoomId] = roomId;
                        row[ColRoomName] = Db.Get<string>(room["room_name"]);
                        placed = true;
                        break;
                    }
                }

                if (!placed)
                {
                    TimeSpan failedStart = plan.Columns.Contains(ColScheduledStart)
                        ? Db.Get<TimeSpan>(row[ColScheduledStart]) : startTime;
                    TimeSpan failedEnd = plan.Columns.Contains(ColScheduledEnd)
                        ? Db.Get<TimeSpan>(row[ColScheduledEnd]) : endTime;
                    problems.Add("No '" + Db.Get<string>(service["category_name"]) + "' room is free from " +
                        Clock(failedStart) + " to " + Clock(failedEnd) + ". Choose another time or another date.");
                }
            }

            return plan;
        }

        /// <summary>The lines of a booking as the discount formula wants them (service_id + amount).</summary>
        private static DataTable BuildPromoLines(DataTable lines)
        {
            DataTable table = new DataTable();
            table.Columns.Add("service_id", typeof(int));
            table.Columns.Add("amount", typeof(decimal));

            if (lines != null)
            {
                foreach (DataRow row in lines.Rows)
                {
                    int quantity = Db.Get<int>(row[ColQuantity], 1);
                    if (quantity < 1) quantity = 1;

                    int sessions = lines.Columns.Contains(ColTotalSessions) ? Db.Get<int>(row[ColTotalSessions], 1) : 1;
                    if (sessions < 1) sessions = 1;
                    table.Rows.Add(Db.Get<int>(row[ColServiceId]), Db.Get<decimal>(row[ColPrice]) * quantity * sessions);
                }
            }

            return table;
        }

        /// <summary>The service with its category (price, duration, package size, category name).</summary>
        private static DataRow GetServiceInfo(SqlConnection connection, SqlTransaction transaction, int serviceId)
        {
            DataTable table = Db.Query(connection, transaction,
@"SELECT s.service_id, s.service_name, s.category_id, c.category_name, s.price,
         s.duration_minutes, s.default_total_sessions, s.pricing_mode, s.schedule_type, s.interval_value,
         s.interval_unit, s.min_interval_value, s.max_interval_value, s.status
FROM Services s
INNER JOIN ServiceCategories c ON c.category_id = s.category_id
WHERE s.service_id = @service_id",
                Db.P("@service_id", serviceId));

            return table.Rows.Count == 0 ? null : table.Rows[0];
        }

        private static DataTable GetRoomsForService(SqlConnection connection, SqlTransaction transaction,
            int serviceId, int categoryId)
        {
            // Explicit service assignments narrow the category default; existing services
            // without any assignments remain bookable in the category's configured rooms.
            return Db.Query(connection, transaction,
@"SELECT r.room_id, r.room_name, r.capacity
FROM RoomServiceCategories rsc
INNER JOIN Rooms r ON r.room_id=rsc.room_id
WHERE rsc.category_id=@category_id AND r.status='Available'
  AND (NOT EXISTS(SELECT 1 FROM ServiceRoomAssignments WHERE service_id=@service_id)
       OR EXISTS(SELECT 1 FROM ServiceRoomAssignments sra
                 WHERE sra.service_id=@service_id AND sra.room_id=r.room_id))
ORDER BY r.capacity DESC, r.room_name",
                Db.P("@category_id", categoryId), Db.P("@service_id", serviceId));
        }

        private static DataTable GetRoomsForCategory(SqlConnection connection, SqlTransaction transaction, int categoryId)
        {
            return Db.Query(connection, transaction,
@"SELECT r.room_id, r.room_name, r.capacity
FROM RoomServiceCategories rsc
INNER JOIN Rooms r ON r.room_id = rsc.room_id
WHERE rsc.category_id = @category_id AND r.status = 'Available'
ORDER BY r.capacity DESC, r.room_name",
                Db.P("@category_id", categoryId));
        }

        /// <summary>The Active package of a client for one service, or null when there is none.</summary>
        private static DataRow FindActivePackage(SqlConnection connection, SqlTransaction transaction,
            int clientId, int serviceId)
        {
            DataTable table = Db.Query(connection, transaction,
@"SELECT TOP 1 package_id, total_sessions, sessions_completed
FROM ClientPackages
WHERE client_id = @client_id AND service_id = @service_id AND status = 'Active'
ORDER BY purchase_date, package_id",
                Db.P("@client_id", clientId),
                Db.P("@service_id", serviceId));

            return table.Rows.Count == 0 ? null : table.Rows[0];
        }

        /// <summary>
        /// How many OTHER appointments already hold this room during the time slot.
        /// Two services of the SAME appointment share the room, so they count once.
        /// </summary>
        private static int CountRoomUsage(SqlConnection connection, SqlTransaction transaction, int roomId,
            DateTime appointmentDate, TimeSpan startTime, TimeSpan endTime, int excludeAppointmentId)
        {
            object count = Db.Scalar(connection, transaction,
@"SELECT COUNT(DISTINCT ar.appointment_id)
FROM AppointmentRooms ar
INNER JOIN Appointments a ON a.appointment_id = ar.appointment_id
INNER JOIN AppointmentServices x ON x.appointment_service_id = ar.appointment_service_id
WHERE ar.room_id = @room_id
  AND ar.status <> 'Released'
  AND a.status IN ('Upcoming','Ongoing','Rescheduled')
  AND ISNULL(x.service_date,a.appointment_date) = @appointment_date
  AND x.status='Pending'
  AND ISNULL(x.scheduled_start_time, a.start_time) < CAST(@end_time AS time)
  AND ISNULL(x.scheduled_end_time, a.end_time) > CAST(@start_time AS time)
  AND a.appointment_id <> @exclude_id",
                Db.P("@room_id", roomId),
                Db.P("@appointment_date", appointmentDate.Date),
                Db.P("@start_time", SqlTime(startTime)),
                Db.P("@end_time", SqlTime(endTime)),
                Db.P("@exclude_id", excludeAppointmentId));

            int booked = Convert.ToInt32(count);
            object walkIns = Db.Scalar(connection, transaction,
@"SELECT COUNT(*) FROM InstantServiceVisits WHERE room_id=@room AND status IN ('In Progress','Pending Payment')
  AND (status='In Progress' OR requested_at > DATEADD(MINUTE,-15,GETDATE()))
  AND planned_start<@end AND planned_end>@start",
                Db.P("@room",roomId),Db.P("@start",appointmentDate.Date.Add(startTime)),
                Db.P("@end",appointmentDate.Date.Add(endTime)));
            return booked + Convert.ToInt32(walkIns);
        }

        /// <summary>True when this technician is already assigned to an overlapping service.</summary>
        private static bool HasTechnicianOverlap(SqlConnection connection, SqlTransaction transaction,
            int technicianId, DateTime appointmentDate, TimeSpan startTime, TimeSpan endTime, int excludeAppointmentId)
        {
            object count = Db.Scalar(connection, transaction,
@"SELECT COUNT(*)
FROM AppointmentStaff ast
INNER JOIN Appointments a ON a.appointment_id = ast.appointment_id
INNER JOIN AppointmentServices x ON x.appointment_service_id = ast.appointment_service_id
INNER JOIN Services sx ON sx.service_id = x.service_id
INNER JOIN Users ux ON ux.user_id = ast.user_id
WHERE ast.user_id = @user_id
  AND ast.status = 'Assigned'
  AND EXISTS (SELECT 1 FROM AppointmentRooms live WHERE live.appointment_service_id=x.appointment_service_id AND live.status<>'Released')
  AND a.status IN ('Upcoming','Ongoing','Rescheduled')
  AND ISNULL(x.service_date,a.appointment_date) = @appointment_date
  AND x.status='Pending'
  AND ISNULL(x.scheduled_start_time, a.start_time) < CAST(@end_time AS time)
  AND (CASE WHEN sx.service_name LIKE '%Drip%' AND ISNULL(ux.specialty, '') <> 'Nurse'
            THEN CAST(DATEADD(MINUTE, 15, CAST(ISNULL(x.scheduled_start_time, a.start_time) AS datetime)) AS time)
            ELSE ISNULL(x.scheduled_end_time, a.end_time) END) > CAST(@start_time AS time)
  AND a.appointment_id <> @exclude_id",
                Db.P("@user_id", technicianId),
                Db.P("@appointment_date", appointmentDate.Date),
                Db.P("@start_time", SqlTime(startTime)),
                Db.P("@end_time", SqlTime(endTime)),
                Db.P("@exclude_id", excludeAppointmentId));

            if (Convert.ToInt32(count)>0) return true;
            object walkIns=Db.Scalar(connection,transaction,
@"SELECT COUNT(*) FROM InstantServiceVisits WHERE (technician_id=@tech OR assistant_nurse_id=@tech)
  AND status IN ('In Progress','Pending Payment') AND (status='In Progress' OR requested_at>DATEADD(MINUTE,-15,GETDATE()))
  AND planned_start<@end AND planned_end>@start",
                Db.P("@tech",technicianId),Db.P("@start",appointmentDate.Date.Add(startTime)),Db.P("@end",appointmentDate.Date.Add(endTime)));
            return Convert.ToInt32(walkIns)>0;
        }

        /// <summary>How many appointments (not cancelled) a day already has.</summary>
        private static int CountAppointmentsThatDay(SqlConnection connection, SqlTransaction transaction,
            DateTime appointmentDate, int excludeAppointmentId)
        {
            object count = Db.Scalar(connection, transaction,
@"SELECT COUNT(*) FROM Appointments
WHERE appointment_date = @appointment_date AND status <> 'Cancelled'
  AND appointment_id <> @exclude_id",
                Db.P("@appointment_date", appointmentDate.Date),
                Db.P("@exclude_id", excludeAppointmentId));

            return Convert.ToInt32(count);
        }

        /// <summary>How many appointments of that day already contain a massage service.</summary>
        private static int CountMassageThatDay(SqlConnection connection, SqlTransaction transaction,
            DateTime appointmentDate, int excludeAppointmentId)
        {
            object count = Db.Scalar(connection, transaction,
@"SELECT COUNT(DISTINCT a.appointment_id)
FROM Appointments a
INNER JOIN AppointmentServices asv ON asv.appointment_id = a.appointment_id
INNER JOIN Services s ON s.service_id = asv.service_id
INNER JOIN ServiceCategories c ON c.category_id = s.category_id
WHERE a.appointment_date = @appointment_date
  AND a.status <> 'Cancelled'
  AND a.appointment_id <> @exclude_id
  AND c.category_name LIKE @massage_like",
                Db.P("@appointment_date", appointmentDate.Date),
                Db.P("@exclude_id", excludeAppointmentId),
                Db.P("@massage_like", MassageCategoryPrefix + "%"));

            return Convert.ToInt32(count);
        }

        /// <summary>The full name of a user, for a readable message.</summary>
        private static string UserName(SqlConnection connection, SqlTransaction transaction, int userId)
        {
            DataTable table = Db.Query(connection, transaction,
                "SELECT full_name FROM Users WHERE user_id = @user_id",
                Db.P("@user_id", userId));

            return table.Rows.Count == 0 ? "The selected technician" : Db.Get<string>(table.Rows[0]["full_name"]);
        }

        /// <summary>
        /// The method and the reference of the last payment of an appointment.
        /// WHY verified is always true here: the money is already recorded on this booking, so a
        /// reschedule only re-checks the amount and the reference and must not ask for the
        /// "verified" tick all over again.
        /// </summary>
        private static void ReadPaymentInfo(int appointmentId, out string method, out string reference, out bool verified)
        {
            method = "Cash";
            reference = string.Empty;
            verified = true;

            DataTable table = Db.Query(
@"SELECT TOP 1 p.payment_method, p.reference_number
FROM Payments p
INNER JOIN Billing b ON b.billing_id = p.billing_id
WHERE b.appointment_id = @appointment_id AND p.verification_status <> 'Rejected'
ORDER BY p.payment_id DESC",
                Db.P("@appointment_id", appointmentId));

            if (table.Rows.Count == 0) return;

            DataRow row = table.Rows[0];
            method = Db.Get<string>(row["payment_method"], "Cash");
            reference = Db.Get<string>(row["reference_number"]);
        }

        /// <summary>True when the payment method needs a reference number and a verified tick.</summary>
        private static bool NeedsReference(string paymentMethod)
        {
            return string.Equals(paymentMethod, "E-Wallet", StringComparison.OrdinalIgnoreCase)
                || string.Equals(paymentMethod, "Bank Transfer", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when the category name means "massage" (they open later and close later).</summary>
        private static bool IsMassageCategory(string categoryName)
        {
            if (string.IsNullOrEmpty(categoryName)) return false;
            return categoryName.Trim().StartsWith(MassageCategoryPrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A time value written the way SQL Server reads it as a time, which keeps the parameters
        /// independent of the database provider's type mapping.
        /// </summary>
        private static string SqlTime(TimeSpan value)
        {
            return value.ToString(@"hh\:mm\:ss");
        }

        /// <summary>A time column read back safely (SqlDataReader and DataAdapter differ here).</summary>
        private static TimeSpan ReadTime(object value)
        {
            if (value == null || value == DBNull.Value) return TimeSpan.Zero;
            if (value is TimeSpan) return (TimeSpan)value;
            if (value is DateTime) return ((DateTime)value).TimeOfDay;

            TimeSpan parsed;
            if (TimeSpan.TryParse(value.ToString(), out parsed)) return parsed;
            return TimeSpan.Zero;
        }

        /// <summary>"10:00 AM" for a time value, so every message reads the same way.</summary>
        private static string Clock(TimeSpan value)
        {
            return DateTime.Today.Add(value).ToString("h:mm tt");
        }

        /// <summary>Money in the project format: peso sign + #,##0.00.</summary>
        private static string Money(decimal amount)
        {
            return "\u20B1" + amount.ToString("N2");
        }
    }
}
