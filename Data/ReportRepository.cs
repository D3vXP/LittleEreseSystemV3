using System;
using System.Data;

namespace LittleEreseSystemV3.Data
{
    /// <summary>
    /// The read-only queries behind the Reports page. Every method returns a DataTable whose
    /// column names match the DataPropertyName values of the Reports grids.
    ///
    /// Sales are counted only when a service is completed. Payment collections represent
    /// actual payments on the received date. These should never be mislabeled as equal totals.
    /// </summary>
    internal class ReportRepository
    {
        /// <summary>
        /// The money of one service line, already reduced by the line's proportional share of the
        /// bill discount. Shared by the sales, the top services and the totals, so a category, a
        /// service and the grand total always add up to the same number.
        /// WHY proportional: a discount belongs to the whole bill, so it is spread over the lines by
        /// their share of the subtotal.
        /// </summary>
        private const string LineCte =
@"WITH SalesLine AS (
    SELECT CAST(ISNULL(asv.actual_completed_at, CAST(ISNULL(asv.service_date,a.appointment_date) AS datetime)) AS date) AS appointment_date,
           s.service_id, s.service_name, sc.category_name,
           asv.quantity * asv.price AS gross_amount,
           CASE WHEN ISNULL(b.subtotal, 0) > 0
                THEN ISNULL(b.discount_amount, 0) * (asv.quantity * asv.price) / b.subtotal
                ELSE 0 END AS discount_share
    FROM AppointmentServices asv
    INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
    INNER JOIN Services s ON s.service_id = asv.service_id
    INNER JOIN ServiceCategories sc ON sc.category_id = s.category_id
    LEFT JOIN Billing b ON b.appointment_id = a.appointment_id
    WHERE a.status NOT IN ('Cancelled', 'No Show')
      AND asv.status = 'Completed'
      AND CAST(ISNULL(asv.actual_completed_at, CAST(ISNULL(asv.service_date,a.appointment_date) AS datetime)) AS date) >= @from_date
      AND CAST(ISNULL(asv.actual_completed_at, CAST(ISNULL(asv.service_date,a.appointment_date) AS datetime)) AS date) <= @to_date
    UNION ALL
    SELECT CAST(v.actual_completed_at AS date), s.service_id, s.service_name, sc.category_name,
           v.price AS gross_amount, CAST(0 AS decimal(10,2)) AS discount_share
    FROM InstantServiceVisits v
    INNER JOIN Services s ON s.service_id=v.service_id
    INNER JOIN ServiceCategories sc ON sc.category_id=s.category_id
    WHERE v.status='Completed' AND v.verification_status='Verified'
      AND CAST(v.actual_completed_at AS date)>=@from_date
      AND CAST(v.actual_completed_at AS date)<=@to_date
)";

        /// <summary>
        /// Sales per service category: category_name, services_count, gross_sales,
        /// discount_total and net_sales.
        /// </summary>
        public static DataTable GetSalesByCategory(DateTime from, DateTime to)
        {
            return Db.Query(
LineCte +
@"
SELECT category_name,
       COUNT(*) AS services_count,
       SUM(gross_amount) AS gross_sales,
       SUM(discount_share) AS discount_total,
       SUM(gross_amount - discount_share) AS net_sales
FROM SalesLine
GROUP BY category_name
ORDER BY SUM(gross_amount - discount_share) DESC, category_name",
                Db.P("@from_date", from.Date),
                Db.P("@to_date", to.Date));
        }

        /// <summary>
        /// The money really collected: payment_method, payments_count and amount, from the payments
        /// that were not rejected, dated by payment_date (when the money arrived).
        /// </summary>
        public static DataTable GetPaymentsByMethod(DateTime from, DateTime to)
        {
            // Every method gets a row (zeros included), so a quiet method is visibly zero
            // instead of missing from the report.
            return Db.Query(
@"SELECT m.payment_method, COUNT(collection.amount) AS payments_count,
       ISNULL(SUM(collection.amount), 0) AS amount
FROM (VALUES ('Cash'), ('E-Wallet'), ('Bank Transfer')) m(payment_method)
LEFT JOIN (
 SELECT p.payment_method,p.amount_paid AS amount,p.payment_date AS date_paid
 FROM Payments p WHERE p.verification_status='Verified'
 UNION ALL
 SELECT v.payment_method,v.price AS amount,ISNULL(v.verified_at,v.requested_at) AS date_paid
 FROM InstantServiceVisits v WHERE v.verification_status='Verified'
) collection ON collection.payment_method = m.payment_method
   AND collection.date_paid >= @from_date AND collection.date_paid < @to_date_exclusive
GROUP BY m.payment_method
ORDER BY ISNULL(SUM(collection.amount), 0) DESC, m.payment_method",
                Db.P("@from_date", from.Date),
                // The whole "to" day belongs to the range, so the next day is the boundary.
                Db.P("@to_date_exclusive", to.Date.AddDays(1)));
        }

        /// <summary>
        /// The other money lines of the Sales tab, as one row:
        ///   retained_cancellation - verified payments kept on appointments CANCELLED in the period
        ///                           (dated by cancellation, not by payment)
        ///   retained_no_show      - non-refundable no-show fees kept on services MISSED in the period
        ///                           (dated by the missed service date)
        ///   outstanding_balance   - what clients still owe on bookings dated in the period
        /// Retained money was already counted as collected cash on its payment date, so these are
        /// never added to collections again; they explain income that is not a completed service.
        /// </summary>
        public static DataRow GetSalesSummary(DateTime from, DateTime to)
        {
            DataTable table = Db.Query(
@"SELECT
    (SELECT ISNULL(SUM(p.amount_paid), 0)
       FROM Appointments a
       INNER JOIN Billing b ON b.appointment_id = a.appointment_id
       INNER JOIN Payments p ON p.billing_id = b.billing_id
      WHERE a.status = 'Cancelled'
        AND a.cancelled_at >= @from_date AND a.cancelled_at < @to_date_exclusive
        AND p.verification_status = 'Verified') AS retained_cancellation,
    (SELECT ISNULL(SUM(fee.amount), 0) FROM (
        SELECT asv.forfeited_amount AS amount,
               CAST(ISNULL(asv.service_date, a.appointment_date) AS date) AS missed_on
          FROM AppointmentServices asv
          INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
         WHERE asv.status = 'No Show' AND asv.forfeited_amount > 0
        UNION ALL
        -- Older whole-appointment no-shows kept the fee on the bill only.
        SELECT b.forfeited_amount, a.appointment_date
          FROM Billing b
          INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
         WHERE a.status = 'No Show' AND b.forfeited_amount > 0
           AND NOT EXISTS (SELECT 1 FROM AppointmentServices x
                            WHERE x.appointment_id = a.appointment_id AND x.forfeited_amount > 0)
     ) fee WHERE fee.missed_on >= @from_date AND fee.missed_on <= @to_date) AS retained_no_show,
    (SELECT ISNULL(SUM(b.balance_due), 0)
       FROM Billing b
       INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
      WHERE a.status NOT IN ('Cancelled', 'No Show')
        AND a.appointment_date >= @from_date AND a.appointment_date <= @to_date
        AND b.balance_due > 0) AS outstanding_balance",
                Db.P("@from_date", from.Date),
                Db.P("@to_date", to.Date),
                Db.P("@to_date_exclusive", to.Date.AddDays(1)));
            return table.Rows[0];
        }

        /// <summary>
        /// The best selling services: rank_no, service_name, category_name, times_availed and
        /// revenue (net of discounts). top = how many rows the owner wants to see.
        /// </summary>
        public static DataTable GetTopServices(DateTime from, DateTime to, int top)
        {
            int limit = top < 1 ? 10 : top;

            return Db.Query(
LineCte +
@",
Ranked AS (
    SELECT service_name, category_name,
           COUNT(*) AS times_availed,
           SUM(gross_amount - discount_share) AS revenue,
           ROW_NUMBER() OVER (ORDER BY COUNT(*) DESC, SUM(gross_amount - discount_share) DESC, service_name) AS rank_no
    FROM SalesLine
    GROUP BY service_name, category_name
)
SELECT TOP (@top) rank_no, service_name, category_name, times_availed, revenue
FROM Ranked
ORDER BY rank_no",
                Db.P("@from_date", from.Date),
                Db.P("@to_date", to.Date),
                Db.P("@top", limit));
        }

        /// <summary>
        /// The commission summary of every staff member for the period: full_name, services_count,
        /// total_commission, unpaid_amount and paid_amount.
        /// The same numbers as CommissionRepository.GetSummary (all staff, all payouts), so the
        /// Commissions report and the Commissions page can never disagree.
        /// </summary>
        public static DataTable GetCommissionReport(DateTime from, DateTime to)
        {
            return CommissionRepository.GetSummary(from, to, 0, "All");
        }

        /// <summary>
        /// The five counting rows of the Appointments tab: Upcoming, Ongoing, Completed, Cancelled
        /// and Rescheduled. The first four come from the appointments of the period; the last one
        /// comes from the 'Rescheduled' history rows written in the period.
        /// The rows always come back (zeros included), so the grid never looks broken.
        /// </summary>
        public static DataTable GetAppointmentStatusCounts(DateTime from, DateTime to)
        {
            DataTable counts = Db.Query(
@"SELECT effective.status_label, COUNT(*) AS total
FROM Appointments a
CROSS APPLY (
    SELECT CASE
        WHEN a.status IN ('Completed','Cancelled','No Show') THEN a.status
        WHEN a.appointment_date < CAST(GETDATE() AS date) THEN 'Awaiting Outcome'
        WHEN a.appointment_date = CAST(GETDATE() AS date) AND a.end_time <= CAST(GETDATE() AS time) THEN 'Awaiting Outcome'
        WHEN a.appointment_date = CAST(GETDATE() AS date)
             AND a.start_time <= CAST(GETDATE() AS time)
             AND a.end_time > CAST(GETDATE() AS time) THEN 'Ongoing'
        ELSE 'Upcoming' END AS status_label
) effective
WHERE a.appointment_date >= @from_date AND a.appointment_date <= @to_date
GROUP BY effective.status_label",
                Db.P("@from_date", from.Date),
                Db.P("@to_date", to.Date));

            // POLISH: "Rescheduled" counts the moves MADE in the period (changed_at), not the
            // appointments that sit on a rescheduled date. Confirm which one the owner reads.
            object rescheduled = Db.Scalar(
@"SELECT COUNT(*) FROM AppointmentHistory
WHERE change_type = 'Rescheduled'
  AND changed_at >= @from_date AND changed_at < @to_date_exclusive",
                Db.P("@from_date", from.Date),
                Db.P("@to_date_exclusive", to.Date.AddDays(1)));

            DataTable table = new DataTable();
            table.Columns.Add("status_label", typeof(string));
            table.Columns.Add("total", typeof(int));

            string[] labels = { "Upcoming", "Ongoing", "Awaiting Outcome", "Completed", "No Show", "Cancelled" };
            for (int i = 0; i < labels.Length; i++)
            {
                table.Rows.Add(labels[i], CountFor(counts, labels[i]));
            }

            table.Rows.Add("Rescheduled", Db.Get<int>(rescheduled));
            return table;
        }

        /// <summary>
        /// Count completed Walk-in Service lines by their actual completion date.
        /// A multi-service visit contributes one count for each completed service.
        /// </summary>
        public static DataTable GetCompletedWalkInServiceCounts(DateTime from, DateTime to)
        {
            return Db.Query(@"SELECT CAST('Completed' AS varchar(30)) AS status_label,
                  COUNT(*) AS total
                FROM InstantServiceVisits v
                WHERE v.status = 'Completed'
                  AND ISNULL(v.actual_completed_at,v.planned_start) >= @from_date
                  AND ISNULL(v.actual_completed_at,v.planned_start) < @to_exclusive",
                Db.P("@from_date", from.Date),
                Db.P("@to_exclusive", to.Date.AddDays(1)));
        }

        /// <summary>
        /// How the bookings of the period came in: booking_source and total, cancelled bookings
        /// left out because they never happened.
        /// </summary>
        public static DataTable GetAppointmentSourceCounts(DateTime from, DateTime to)
        {
            return Db.Query(
@"SELECT a.booking_source, COUNT(*) AS total
FROM Appointments a
WHERE a.appointment_date >= @from_date
  AND a.appointment_date <= @to_date
  AND a.status NOT IN ('Cancelled', 'No Show')
GROUP BY a.booking_source
ORDER BY COUNT(*) DESC, a.booking_source",
                Db.P("@from_date", from.Date),
                Db.P("@to_date", to.Date));
        }

        /// <summary>
        /// Dashboard cash/transfer collections use the same confirmed-payment source and
        /// received dates as GetPaymentsByMethod. Service revenue is a separate metric:
        /// a downpayment is collected cash, not a completed-service sale.
        /// To Be Collected is the recorded amount due on non-cancelled appointments;
        /// it excludes completed/refunded obligations when their bill has no amount due.
        /// Active Promos counts only promotions valid on the selected day.
        /// </summary>
        public static DataRow GetAdminDashboardStats(DateTime date)
        {
            DateTime monthStart = new DateTime(date.Year, date.Month, 1);
            DateTime nextMonth = monthStart.AddMonths(1);

            DataTable stats = Db.Query(
@"WITH Collections AS (
    SELECT CAST(p.amount_paid AS decimal(18,2)) AS amount,
           p.payment_date AS received_at
    FROM Payments p
    WHERE p.verification_status = 'Verified'
    UNION ALL
    SELECT CAST(v.price AS decimal(18,2)) AS amount,
           ISNULL(v.verified_at, v.requested_at) AS received_at
    FROM InstantServiceVisits v
    WHERE v.verification_status = 'Verified'
)
SELECT
    (SELECT ISNULL(SUM(c.amount), 0) FROM Collections c
       WHERE c.received_at >= @day_start AND c.received_at < @day_end) AS collected_today,
    (SELECT ISNULL(SUM(c.amount), 0) FROM Collections c
       WHERE c.received_at >= @month_start AND c.received_at < @next_month) AS collected_month,
    (SELECT ISNULL(SUM(b.balance_due), 0) FROM Billing b
       INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
       WHERE a.status NOT IN ('Cancelled', 'No Show')
         AND b.balance_due > 0) AS to_be_collected,
    (SELECT COUNT(*) FROM Clients c WHERE c.status = 'Active') AS active_clients,
    (SELECT COUNT(*) FROM Promotions p
       WHERE p.status = 'Active'
         AND @day_start >= p.start_date
         AND @day_start <= p.end_date) AS active_promos",
                Db.P("@day_start", date.Date),
                Db.P("@day_end", date.Date.AddDays(1)),
                Db.P("@month_start", monthStart),
                Db.P("@next_month", nextMonth));

            if (stats.Rows.Count == 0) stats.Rows.Add(stats.NewRow());
            return stats.Rows[0];
        }

        /// <summary>
        /// Actionable unpaid bills for the admin dashboard. Old balances remain visible until paid,
        /// regardless of which day the appointment happened.
        /// </summary>
        public static DataTable GetOutstandingBilling(int top)
        {
            int limit = top < 1 ? 12 : top;
            return Db.Query(
@"SELECT TOP (@top)
       a.appointment_id,
       c.last_name + ', ' + c.first_name AS client_name,
       a.appointment_date,
       b.total_amount,
       ISNULL(paid.paid_amount, 0) AS paid_amount,
       b.balance_due,
       b.payment_status
FROM Billing b
INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
INNER JOIN Clients c ON c.client_id = a.client_id
LEFT JOIN (
    SELECT billing_id, SUM(amount_paid) AS paid_amount
    FROM Payments
    WHERE verification_status = 'Verified'
    GROUP BY billing_id
) paid ON paid.billing_id = b.billing_id
WHERE a.status NOT IN ('Cancelled', 'No Show')
  AND b.balance_due > 0
ORDER BY a.appointment_date DESC, b.balance_due DESC, b.billing_id DESC",
                Db.P("@top", limit));
        }

        /// <summary>One of the counted statuses, or 0 when the period has none.</summary>
        private static int CountFor(DataTable counts, string status)
        {
            foreach (DataRow row in counts.Rows)
            {
                if (string.Equals(Db.Get<string>(row["status_label"]), status, StringComparison.OrdinalIgnoreCase))
                {
                    return Db.Get<int>(row["total"]);
                }
            }

            return 0;
        }

        /// <summary>
        /// Operational dashboard counts for Front Desk:
        /// today's remaining active appointments, all appointments still ahead, completed appointments today,
        /// and bills that still have a balance. A timed appointment moves out of Today's Appointments
        /// once its end time has passed, even if its stored status has not been refreshed yet.
        /// Staff sees counts only, never revenue amounts.
        /// </summary>
        public static DataRow GetDashboardStats(DateTime date, bool includeSales)
        {
            string salesExpression = includeSales
                ? @"((SELECT ISNULL(SUM(p.amount_paid), 0) FROM Payments p
       WHERE p.verification_status='Verified' AND p.payment_date>=@from_date AND p.payment_date<@to_date)
       +(SELECT ISNULL(SUM(v.price),0) FROM InstantServiceVisits v
       WHERE v.verification_status='Verified'
       AND ISNULL(v.verified_at,v.requested_at)>=@from_date AND ISNULL(v.verified_at,v.requested_at)<@to_date))"
                : "0";

            DataTable stats = Db.Query(
@"SELECT
    ((SELECT COUNT(*)
       FROM Appointments a
      WHERE a.appointment_date = @day_date
        AND a.status NOT IN ('Cancelled', 'Completed', 'No Show')
        AND (a.end_time IS NULL OR a.end_time > CAST(GETDATE() AS time)))
     +(SELECT COUNT(*) FROM InstantServiceVisits v
       WHERE v.planned_start>=@from_date AND v.planned_start<@to_date
         AND v.status IN ('In Progress','Pending Payment'))) AS today_total,
    (SELECT COUNT(*)
       FROM Appointments a
      WHERE a.status = 'Upcoming'
        AND (a.appointment_date > @day_date
             OR (a.appointment_date = @day_date
                 AND a.start_time > CAST(GETDATE() AS time)))) AS upcoming,
    ((SELECT COUNT(*)
        FROM AppointmentServices line
        INNER JOIN Appointments a ON a.appointment_id=line.appointment_id
        WHERE line.status='Completed'
          AND ISNULL(line.actual_completed_at,
              DATEADD(day,DATEDIFF(day,0,ISNULL(line.service_date,a.appointment_date)),0))>=@from_date
          AND ISNULL(line.actual_completed_at,
              DATEADD(day,DATEDIFF(day,0,ISNULL(line.service_date,a.appointment_date)),0))<@to_date)
      +(SELECT COUNT(*) FROM InstantServiceVisits v
        WHERE v.status='Completed'
          AND ISNULL(v.actual_completed_at,v.planned_start)>=@from_date
          AND ISNULL(v.actual_completed_at,v.planned_start)<@to_date)) AS completed,
    " + salesExpression + @" AS today_sales,
    (SELECT COUNT(*)
       FROM Billing b
       INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
      WHERE b.balance_due > 0
        AND a.status NOT IN ('Cancelled', 'No Show')) AS pending_payments",
                Db.P("@day_date", date.Date),
                Db.P("@from_date", date.Date),
                Db.P("@to_date", date.Date.AddDays(1)));

            if (stats.Rows.Count == 0) stats.Rows.Add(stats.NewRow());
            return stats.Rows[0];
        }
    }
}
