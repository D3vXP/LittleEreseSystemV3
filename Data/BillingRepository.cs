using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;

namespace LittleEreseSystemV3.Data
{
    /// <summary>
    /// Every database rule about the bill of one appointment and the payments made on it.
    /// An appointment has exactly ONE bill, so the billing row is created together with the
    /// appointment (the same transaction).
    ///
    /// The methods that take a SqlConnection + SqlTransaction are used from inside a booking /
    /// cancel transaction (see Db.InTransaction), so the appointment, its bill and its payment
    /// are saved as one unit of work.
    /// </summary>
    internal static class BillingRepository
    {
        /// <summary>Money in the project format: peso sign + #,##0.00.</summary>
        private const string MoneyFormat = "\u20B1#,##0.00";

        /// <summary>
        /// Creates the bill of an appointment and returns the new billing_id.
        /// Runs inside the caller's transaction, so the bill can never exist without its appointment.
        /// </summary>
        public static int CreateBilling(SqlConnection connection, SqlTransaction transaction, int appointmentId,
            decimal subtotal, int promoId, decimal discountAmount, decimal totalAmount,
            decimal downpayment, string downpaymentStatus, decimal balanceDue, string paymentStatus)
        {
            object id = Db.Scalar(connection, transaction,
                "INSERT INTO Billing (appointment_id, promo_id, subtotal, discount_amount, downpayment, " +
                "                     downpayment_status, total_amount, balance_due, payment_status) " +
                "VALUES (@appointment_id, @promo_id, @subtotal, @discount_amount, @downpayment, " +
                "        @downpayment_status, @total_amount, @balance_due, @payment_status); " +
                "SELECT CAST(SCOPE_IDENTITY() AS int);",
                Db.P("@appointment_id", appointmentId),
                Db.P("@promo_id", promoId > 0 ? (object)promoId : null),
                Db.P("@subtotal", subtotal),
                Db.P("@discount_amount", discountAmount),
                Db.P("@downpayment", downpayment),
                Db.P("@downpayment_status", downpaymentStatus),
                Db.P("@total_amount", totalAmount),
                Db.P("@balance_due", balanceDue),
                Db.P("@payment_status", paymentStatus));

            return Convert.ToInt32(id);
        }

        /// <summary>
        /// Records one payment of a bill and refreshes the balance / payment status of that bill,
        /// so those two columns always agree with the Payments table.
        /// paymentType is 'Downpayment' (first installment), 'Balance' (later installment) or 'Final' (settlement).
        /// </summary>
        public static int AddPayment(SqlConnection connection, SqlTransaction transaction, int billingId,
            int receivedBy, string paymentType, string paymentMethod, string referenceNumber,
            decimal amountPaid, string verificationStatus)
        {
            if (receivedBy <= 0 || (LittleEreseSystemV3.Helpers.Session.UserId > 0 && receivedBy != LittleEreseSystemV3.Helpers.Session.UserId))
                throw new InvalidOperationException("A payment must be attributed to the signed-in user's account.");
            if (NeedsReference(paymentMethod) && !LittleEreseSystemV3.Helpers.Validators.IsValidReference(referenceNumber))
                throw new InvalidOperationException("A valid E-Wallet/bank reference number is required.");
            object id = Db.Scalar(connection, transaction,
                "INSERT INTO Payments (billing_id, received_by, payment_type, payment_method, " +
                "                      reference_number, amount_paid, verification_status) " +
                "VALUES (@billing_id, @received_by, @payment_type, @payment_method, " +
                "        @reference_number, @amount_paid, @verification_status); " +
                "SELECT CAST(SCOPE_IDENTITY() AS int);",
                Db.P("@billing_id", billingId),
                Db.P("@received_by", receivedBy),
                Db.P("@payment_type", paymentType),
                Db.P("@payment_method", paymentMethod),
                Db.P("@reference_number", string.IsNullOrWhiteSpace(referenceNumber) ? null : referenceNumber.Trim()),
                Db.P("@amount_paid", amountPaid),
                Db.P("@verification_status", verificationStatus));

            RefreshBalance(connection, transaction, billingId);

            return Convert.ToInt32(id);
        }

        /// <summary>
        /// Bills belonging to the selected appointment and to every future appointment that uses
        /// the same client-selected package/plan. The selected bill is ordered first, then future
        /// weekly sessions in date/session order. Cancelled/closed no-show bills are excluded.
        /// </summary>
        private static DataTable GetPlanBills(SqlConnection connection, SqlTransaction transaction, int appointmentId)
        {
            return Db.Query(connection, transaction,
@"SELECT DISTINCT b.billing_id, b.appointment_id, b.total_amount, b.balance_due, b.payment_status,
         ISNULL(paid.paid_amount, 0) AS paid_so_far,
         a.appointment_date,
         CASE WHEN b.appointment_id = @appointment_id THEN 0 ELSE 1 END AS current_sort,
         ISNULL(session_info.session_number, 1) AS session_number
FROM Billing b
INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
LEFT JOIN (
    SELECT billing_id, SUM(amount_paid) AS paid_amount
    FROM Payments WHERE verification_status = 'Verified'
    GROUP BY billing_id
) paid ON paid.billing_id = b.billing_id
OUTER APPLY (
    SELECT MIN(ISNULL(asv.session_number, 1)) AS session_number
    FROM AppointmentServices asv WHERE asv.appointment_id = a.appointment_id
) session_info
WHERE b.payment_status <> 'Forfeited'
  AND a.status NOT IN ('Cancelled','No Show')
  AND (
        b.appointment_id = @appointment_id
        OR EXISTS (
            SELECT 1
            FROM AppointmentServices selected_line
            INNER JOIN AppointmentServices related_line
                ON related_line.package_id = selected_line.package_id
            WHERE selected_line.appointment_id = @appointment_id
              AND selected_line.package_id IS NOT NULL
              AND related_line.appointment_id = a.appointment_id
        )
      )
ORDER BY current_sort, a.appointment_date, session_number, b.appointment_id",
                Db.P("@appointment_id", appointmentId));
        }

        public static decimal GetPlanOutstanding(int appointmentId)
        {
            DataTable bills = GetPlanBills(null, null, appointmentId);
            decimal total = 0m;
            foreach (DataRow row in bills.Rows)
            {
                decimal balance = Db.Get<decimal>(row["balance_due"]);
                if (balance > 0m) total += balance;
            }
            return total;
        }

        public static decimal GetPlanPaid(int appointmentId)
        {
            DataTable bills = GetPlanBills(null, null, appointmentId);
            decimal total = 0m;
            foreach (DataRow row in bills.Rows)
                total += Db.Get<decimal>(row["paid_so_far"]);
            return total;
        }

        public static decimal GetPlanTotalDue(int appointmentId)
        {
            DataTable bills = GetPlanBills(null, null, appointmentId);
            decimal total = 0m;
            foreach (DataRow row in bills.Rows)
                total += Db.Get<decimal>(row["total_amount"]);
            return total;
        }

        /// <summary>
        /// Applies a promotion to the payment schedule, earliest installment first. The full
        /// plan total therefore equals the discounted amount even when several weekly bills were
        /// created before payment is recorded.
        /// </summary>
        public static void ApplyPlanDiscount(SqlConnection connection, SqlTransaction transaction,
            int appointmentId, int promoId, decimal discount)
        {
            decimal remaining = Math.Max(0m, discount);
            if (remaining <= 0m) return;

            DataTable bills = GetPlanBills(connection, transaction, appointmentId);
            foreach (DataRow row in bills.Rows)
            {
                if (remaining <= 0m) break;
                int billingId = Db.Get<int>(row["billing_id"]);
                decimal total = Db.Get<decimal>(row["total_amount"]);
                if (total <= 0m) continue;
                decimal reduction = Math.Min(total, remaining);
                Db.Execute(connection, transaction,
@"UPDATE Billing
SET promo_id = @promo_id,
    discount_amount = ISNULL(discount_amount,0) + @reduction,
    total_amount = CASE WHEN total_amount - @reduction < 0 THEN 0 ELSE total_amount - @reduction END,
    updated_at = GETDATE()
WHERE billing_id = @billing_id",
                    Db.P("@promo_id", promoId), Db.P("@reduction", reduction), Db.P("@billing_id", billingId));
                RefreshBalance(connection, transaction, billingId);
                remaining -= reduction;
            }
        }

        /// <summary>
        /// Allocates one payment across the selected bill first and then the next weekly plan
        /// bills. This is what makes early payments automatically reduce the amount required on
        /// later session dates.
        /// </summary>
        public static int AddPlanPayment(SqlConnection connection, SqlTransaction transaction,
            int appointmentId, int receivedBy, decimal amount, string paymentMethod,
            string referenceNumber, string verificationStatus)
        {
            if (amount <= 0m) throw new InvalidOperationException("Payment must be more than zero.");

            DataTable bills = GetPlanBills(connection, transaction, appointmentId);
            decimal available = 0m;
            foreach (DataRow row in bills.Rows)
                available += Math.Max(0m, Db.Get<decimal>(row["balance_due"]));
            if (amount > available + 0.005m)
                throw new InvalidOperationException("Payment cannot exceed the remaining plan balance of " + Money(available) + ".");

            decimal remaining = amount;
            int firstPaymentId = 0;
            foreach (DataRow row in bills.Rows)
            {
                if (remaining <= 0m) break;
                int billingId = Db.Get<int>(row["billing_id"]);
                decimal balance = Db.Get<decimal>(row["balance_due"]);
                decimal paidBefore = Db.Get<decimal>(row["paid_so_far"]);
                if (balance <= 0m) continue;

                decimal allocation = Math.Min(balance, remaining);
                string type = paidBefore <= 0m
                    ? "Downpayment"
                    : (allocation >= balance ? "Final" : "Balance");
                int paymentId = AddPayment(connection, transaction, billingId, receivedBy,
                    type, paymentMethod, referenceNumber, allocation, verificationStatus);
                if (firstPaymentId == 0) firstPaymentId = paymentId;

                if (paidBefore <= 0m)
                {
                    Db.Execute(connection, transaction,
@"UPDATE Billing
SET downpayment = @amount,
    downpayment_status = CASE WHEN balance_due <= 0 THEN 'Applied' ELSE 'Held' END
WHERE billing_id = @billing_id",
                        Db.P("@amount", allocation), Db.P("@billing_id", billingId));
                }

                remaining -= allocation;
            }
            return firstPaymentId;
        }

        /// <summary>One bill row with its paid total, or null when the appointment has no bill yet.</summary>
        public static DataRow GetByAppointment(int appointmentId)
        {
            DataTable table = Db.Query(
                "SELECT b.billing_id, b.appointment_id, b.promo_id, b.subtotal, b.discount_amount, " +
                "       b.downpayment, b.downpayment_status, b.total_amount, b.balance_due, " +
                "       b.payment_status, ISNULL(b.forfeited_amount, 0) AS forfeited_amount, p.promo_name, " +
                "       ISNULL(paid.paid_amount, 0) AS paid_amount " +
                "FROM Billing b " +
                "LEFT JOIN Promotions p ON p.promo_id = b.promo_id " +
                "LEFT JOIN (SELECT billing_id, SUM(amount_paid) AS paid_amount FROM Payments " +
                "            WHERE verification_status = 'Verified' GROUP BY billing_id) paid " +
                "       ON paid.billing_id = b.billing_id " +
                "WHERE b.appointment_id = @appointment_id",
                Db.P("@appointment_id", appointmentId));

            return table.Rows.Count == 0 ? null : table.Rows[0];
        }

        /// <summary>
        /// Re-computes balance_due and payment_status of one bill from its payments.
        /// WHY it lives here: the rule "balance = total minus every payment that was not rejected"
        /// must be written down exactly once.
        /// </summary>
        public static void RefreshBalance(SqlConnection connection, SqlTransaction transaction, int billingId)
        {
            Db.Execute(connection, transaction,
                "UPDATE Billing SET " +
                "       balance_due = CASE WHEN b.payment_status = 'Forfeited' THEN 0 " +
                "                           WHEN total_amount - ISNULL(paid.paid_amount, 0) < 0 THEN 0 " +
                "                           ELSE total_amount - ISNULL(paid.paid_amount, 0) END, " +
                "       payment_status = CASE WHEN b.payment_status = 'Forfeited' THEN 'Forfeited' " +
                "                             WHEN ISNULL(paid.paid_amount, 0) <= 0 THEN 'Unpaid' " +
                "                             WHEN total_amount - ISNULL(paid.paid_amount, 0) <= 0 THEN 'Paid' " +
                "                             ELSE 'Partial' END, " +
                "       updated_at = GETDATE() " +
                "FROM Billing b " +
                "LEFT JOIN (SELECT billing_id, SUM(amount_paid) AS paid_amount FROM Payments " +
                "            WHERE verification_status = 'Verified' GROUP BY billing_id) paid " +
                "       ON paid.billing_id = b.billing_id " +
                "WHERE b.billing_id = @billing_id",
                Db.P("@billing_id", billingId));
        }

        // ---------------------------------------------------------------------
        // READ: the checkout queue, one bill, the transactions list and the receipt
        // ---------------------------------------------------------------------

        /// <summary>
        /// The queue of one selected day. The nullable overload below also supports an All Dates
        /// view. Returns appointment_id, a date/time range, client, services, appointment status,
        /// payment status and the bill totals. Service names are assembled in C# so the project
        /// does not depend on STRING_AGG.
        /// </summary>
        public static DataTable GetQueue(DateTime date)
        {
            return GetQueue((DateTime?)date);
        }

        /// <summary>
        /// Billing queue for either one selected date or every date when date is null.
        /// All-dates mode keeps the same columns and service-name formatting as the per-day queue.
        /// </summary>
        public static DataTable GetQueue(DateTime? date)
        {
            // Reading Billing must not mark a service completed. Completion is performed
            // by the signed-in staff member through Complete Appointment.

            // Only today's appointments can transition into Ongoing automatically.
            AppointmentRepository.SyncOngoingStatus(date.HasValue ? date.Value.Date : DateTime.Today);

            string dateFilter = date.HasValue ? "  AND a.appointment_date = @appointment_date\r\n" : string.Empty;
            string orderBy = date.HasValue
                ? "ORDER BY a.start_time, a.appointment_id"
                : "ORDER BY a.appointment_date DESC, a.start_time DESC, a.appointment_id DESC";

            string sql =
@"SELECT a.appointment_id, a.appointment_date, a.start_time, a.end_time,
         c.last_name + ', ' + c.first_name AS client_name,
         a.status,
         ISNULL(b.payment_status, 'Unpaid') AS payment_status,
         ISNULL(b.total_amount, 0) AS total_amount,
         ISNULL(paid.paid_amount, 0) AS paid_so_far,
         ISNULL(b.balance_due, 0) AS balance_due
FROM Appointments a
INNER JOIN Clients c ON c.client_id = a.client_id
LEFT JOIN Billing b ON b.appointment_id = a.appointment_id
LEFT JOIN (SELECT billing_id, SUM(amount_paid) AS paid_amount FROM Payments
           WHERE verification_status = 'Verified' GROUP BY billing_id) paid
       ON paid.billing_id = b.billing_id
WHERE a.status <> 'Cancelled'
" + dateFilter + orderBy;

            DataTable table = date.HasValue
                ? Db.Query(sql, Db.P("@appointment_date", date.Value.Date))
                : Db.Query(sql);

            Dictionary<int, string> services = NamesForRows(table, "appointment_id", false);

            table.Columns.Add("time_range", typeof(string));
            table.Columns.Add("services", typeof(string));

            foreach (DataRow row in table.Rows)
            {
                int appointmentId = Db.Get<int>(row["appointment_id"]);

                TimeSpan startTime = ReadTime(row["start_time"]);
                TimeSpan endTime = ReadTime(row["end_time"]);
                DateTime appointmentDate = Db.Get<DateTime>(row["appointment_date"]).Date;
                row["time_range"] = appointmentDate.ToString("MMM dd, yyyy") + "  •  " + Clock(startTime) + " - " + Clock(endTime);
                row["status"] = AppointmentRepository.EffectiveStatus(appointmentDate, startTime, endTime, Db.Get<string>(row["status"]));

                string names;
                row["services"] = services.TryGetValue(appointmentId, out names) ? names : "-";
            }

            // The raw time columns are not shown anywhere, so they do not travel to the grid.
            table.Columns.Remove("appointment_date");
            table.Columns.Remove("start_time");
            table.Columns.Remove("end_time");

            return table;
        }

        /// <summary>
        /// The bill of one appointment for the bill card: billing_id, client_name,
        /// appointment_date, start_time, end_time, appointment_status, promo_id, promo_name,
        /// subtotal, discount_amount, total_amount, paid_so_far (every payment that was not
        /// rejected), balance_due and payment_status.
        /// Returns null when the appointment has no bill (or no longer exists).
        /// </summary>
        public static DataRow GetBillHeader(int appointmentId)
        {
            DataTable table = Db.Query(
@"SELECT b.billing_id, b.appointment_id, b.promo_id, b.subtotal, b.discount_amount,
         b.total_amount, b.balance_due, b.payment_status, ISNULL(b.forfeited_amount, 0) AS forfeited_amount,
         ISNULL(paid.paid_amount, 0) AS paid_so_far,
         a.appointment_date, a.start_time, a.end_time, a.booking_source,
         a.status AS appointment_status,
         c.last_name + ', ' + c.first_name AS client_name,
         ISNULL(p.promo_name, '') AS promo_name,
         ISNULL(creator.full_name, '-') AS appointment_created_by,
         ISNULL(last_receiver.full_name, 'No payment yet') AS last_payment_received_by,
         ISNULL(plan_info.plan_total_amount, b.total_amount) AS plan_total_amount
FROM Appointments a
INNER JOIN Clients c ON c.client_id = a.client_id
INNER JOIN Billing b ON b.appointment_id = a.appointment_id
LEFT JOIN Promotions p ON p.promo_id = b.promo_id
LEFT JOIN Users creator ON creator.user_id = a.user_id
LEFT JOIN (SELECT billing_id, SUM(amount_paid) AS paid_amount FROM Payments
           WHERE verification_status = 'Verified' GROUP BY billing_id) paid
       ON paid.billing_id = b.billing_id
OUTER APPLY (
    SELECT TOP 1 u.full_name
    FROM Payments px
    INNER JOIN Users u ON u.user_id = px.received_by
    WHERE px.billing_id = b.billing_id AND px.verification_status = 'Verified'
    ORDER BY px.payment_date DESC, px.payment_id DESC
) last_receiver
OUTER APPLY (
    SELECT SUM(CASE WHEN asv.package_id IS NULL
                    THEN asv.price * asv.quantity
                    ELSE ISNULL(cp.plan_total_amount, asv.price * ISNULL(asv.total_sessions,1) * asv.quantity)
               END) AS plan_total_amount
    FROM AppointmentServices asv
    LEFT JOIN ClientPackages cp ON cp.package_id = asv.package_id
    WHERE asv.appointment_id = a.appointment_id AND asv.status <> 'Cancelled'
) plan_info
WHERE a.appointment_id = @appointment_id",
                Db.P("@appointment_id", appointmentId));

            return table.Rows.Count == 0 ? null : table.Rows[0];
        }

        /// <summary>
        /// The service lines of one appointment for the bill card: appointment_service_id,
        /// service_name, quantity, price, session_label ("2 / 8" or empty),
        /// technician_id (0 when no technician is requested) and line_status.
        /// Cancelled lines are left out, because nobody pays for them.
        /// </summary>
        public static DataTable GetBillLines(int appointmentId)
        {
            return Db.Query(
@"SELECT asv.appointment_service_id,
         s.service_name + CASE WHEN asv.status = 'No Show' THEN ' (No-show fee)' ELSE '' END AS service_name,
         asv.quantity, CASE WHEN asv.status = 'No Show' THEN ISNULL(asv.forfeited_amount, 0) ELSE asv.price END AS price,
         CASE WHEN asv.session_number IS NOT NULL AND asv.total_sessions IS NOT NULL
              THEN CAST(asv.session_number AS varchar(10)) + ' / ' + CAST(asv.total_sessions AS varchar(10))
              ELSE '' END AS session_label,
         ISNULL(primary_staff.user_id, 0) AS technician_id,
         asv.status AS line_status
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
WHERE asv.appointment_id = @appointment_id AND asv.status <> 'Cancelled'
ORDER BY asv.appointment_service_id",
                Db.P("@appointment_id", appointmentId));
        }

        /// <summary>
        /// Payment History: ONE ROW PER ACTUAL PAYMENT, including the booking payment and every
        /// later balance payment. Nothing is grouped by bill, so the audit trail shows exactly
        /// when and how each installment was received. Rejected payments are excluded.
        /// </summary>
        public static DataTable GetTransactions(DateTime from, DateTime to, string search, string method)
        {
            string term = search == null ? string.Empty : search.Trim();
            string selectedMethod = string.IsNullOrEmpty(method) ? "All" : method;

            DataTable table = Db.Query(
@"SELECT p.payment_id, b.billing_id, b.total_amount,
         c.last_name + ', ' + c.first_name AS client_name,
         p.amount_paid, p.payment_date, p.payment_method, p.reference_number,
         p.payment_type AS payment_status,
         ISNULL(receiver.full_name, '-') AS payment_handler,
         a.appointment_id
FROM Payments p
INNER JOIN Billing b ON b.billing_id = p.billing_id
INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
INNER JOIN Clients c ON c.client_id = a.client_id
LEFT JOIN Users receiver ON receiver.user_id = p.received_by
WHERE p.verification_status = 'Verified'
  AND p.payment_date >= @from_date
  AND p.payment_date < @to_date
  AND (@search = ''
       OR (c.last_name + ', ' + c.first_name) LIKE @like
       OR c.first_name LIKE @like
       OR c.last_name LIKE @like)
  AND (@method = 'All' OR p.payment_method = @method)
ORDER BY p.payment_date DESC, p.payment_id DESC",
                Db.P("@from_date", from.Date), Db.P("@to_date", to.Date.AddDays(1)),
                Db.P("@search", term), Db.P("@like", "%" + term + "%"), Db.P("@method", selectedMethod));

            Dictionary<int, string> services = NamesForRows(table, "appointment_id", false);
            table.Columns.Add("services", typeof(string));
            foreach (DataRow row in table.Rows)
            {
                int id = Db.Get<int>(row["appointment_id"]);
                string names;
                row["services"] = services.TryGetValue(id, out names) ? names : "-";
            }
            table.Columns.Remove("appointment_id");
            return table;
        }

        /// <summary>Server-side pagination for large payment ledgers (never loads all 1,000 rows).</summary>
        public static DataTable GetTransactionsPage(DateTime from, DateTime to, string search, string method, int page, int pageSize)
        {
            if(page<1)page=1;
            if(pageSize<1 || pageSize>100)pageSize=25;
            string term=search==null?string.Empty:search.Trim();
            string selected=string.IsNullOrEmpty(method)?"All":method;
            DataTable rows=Db.Query(@"WITH Ledger AS (
 SELECT p.payment_id,b.billing_id,b.total_amount,c.last_name+', '+c.first_name AS client_name,
 p.amount_paid,p.payment_date,p.payment_method,p.reference_number,p.payment_type AS payment_status,
 ISNULL(receiver.full_name,'-') AS payment_handler,a.appointment_id,CAST(NULL AS varchar(100)) AS instant_service
 FROM Payments p INNER JOIN Billing b ON b.billing_id=p.billing_id
 INNER JOIN Appointments a ON a.appointment_id=b.appointment_id
 INNER JOIN Clients c ON c.client_id=a.client_id
 LEFT JOIN Users receiver ON receiver.user_id=p.received_by
 WHERE p.verification_status='Verified'
 UNION ALL
 SELECT -v.visit_id AS payment_id,0 AS billing_id,v.price AS total_amount,
 c.last_name+', '+c.first_name AS client_name,v.price AS amount_paid,
 ISNULL(v.verified_at,v.started_at) AS payment_date,v.payment_method,v.reference_number,
 'Instant Walk-in' AS payment_status,u.full_name AS payment_handler,-v.visit_id AS appointment_id,
 s.service_name AS instant_service
 FROM InstantServiceVisits v INNER JOIN Clients c ON c.client_id=v.client_id
 INNER JOIN Services s ON s.service_id=v.service_id
 INNER JOIN Users u ON u.user_id=v.recorded_by
 WHERE v.verification_status='Verified'
)
SELECT payment_id,billing_id,total_amount,client_name,amount_paid,payment_date,payment_method,
reference_number,payment_status,payment_handler,appointment_id,instant_service
FROM Ledger
WHERE payment_date >= @from_date AND payment_date < @to_date
 AND (@search='' OR client_name LIKE @like)
 AND (@method='All' OR payment_method=@method)
ORDER BY payment_date DESC,payment_id DESC
OFFSET @offset ROWS FETCH NEXT @page_size ROWS ONLY",
                Db.P("@from_date",from.Date),Db.P("@to_date",to.Date.AddDays(1)),
                Db.P("@search",term),Db.P("@like","%"+term+"%"),Db.P("@method",selected),
                Db.P("@offset",(page-1)*pageSize),Db.P("@page_size",pageSize));
            Dictionary<int,string> names=NamesForRows(rows,"appointment_id",false);
            rows.Columns.Add("services",typeof(string));
            foreach(DataRow row in rows.Rows)
            {
                int appointmentId=Db.Get<int>(row["appointment_id"]);
                string name;
                row["services"]=appointmentId<0?Db.Get<string>(row["instant_service"],"Walk-in"):
                    (names.TryGetValue(appointmentId,out name)?name:"-");
            }
            rows.Columns.Remove("appointment_id");rows.Columns.Remove("instant_service");
            return rows;
        }

        /// <summary>Count and money total for the currently filtered audit ledger.</summary>
        public static DataRow GetTransactionsTotals(DateTime from, DateTime to, string search, string method)
        {
            string term=search==null?string.Empty:search.Trim();
            DataTable totals=Db.Query(@"WITH Ledger AS (
 SELECT p.amount_paid,p.payment_date,p.payment_method,c.last_name+', '+c.first_name AS client_name
 FROM Payments p INNER JOIN Billing b ON b.billing_id=p.billing_id
 INNER JOIN Appointments a ON a.appointment_id=b.appointment_id
 INNER JOIN Clients c ON c.client_id=a.client_id WHERE p.verification_status='Verified'
 UNION ALL
 SELECT v.price,ISNULL(v.verified_at,v.started_at),v.payment_method,
 c.last_name+', '+c.first_name
 FROM InstantServiceVisits v INNER JOIN Clients c ON c.client_id=v.client_id
 WHERE v.verification_status='Verified'
)
SELECT COUNT(*) AS transaction_count,ISNULL(SUM(amount_paid),0) AS payment_total FROM Ledger
WHERE payment_date>=@from_date AND payment_date<@to_date
AND (@search='' OR client_name LIKE @like)
AND (@method='All' OR payment_method=@method)",Db.P("@from_date",from.Date),
 Db.P("@to_date",to.Date.AddDays(1)),Db.P("@search",term),Db.P("@like","%"+term+"%"),
 Db.P("@method",string.IsNullOrEmpty(method)?"All":method));
            return totals.Rows[0];
        }

        /// <summary>
        /// Everything the printed receipt needs, one row per service line (so the header fields
        /// repeat on every row): billing_id, client_name, appointment_date, payment_date,
        /// payment_method, reference_number, staff_names, subtotal, discount_amount,
        /// total_amount, amount_paid, balance_due, service_name, quantity and price.
        /// A bill without lines returns an empty table.
        /// </summary>
        public static DataTable GetReceiptData(int billingId)
        {
            DataTable table = Db.Query(
@"SELECT b.billing_id, b.subtotal, b.discount_amount, b.total_amount, b.balance_due,
         ISNULL(paid.paid_amount, 0) AS amount_paid,
         c.last_name + ', ' + c.first_name AS client_name,
         a.appointment_id, a.appointment_date,
         last_pay.payment_date, last_pay.payment_method, last_pay.reference_number,
         ISNULL(last_pay.payment_handler, '') AS payment_handler,
         asv.quantity,
         CASE WHEN asv.status = 'No Show' THEN ISNULL(asv.forfeited_amount, 0) ELSE asv.price END AS price,
         s.service_name + CASE WHEN asv.status = 'No Show' THEN ' (No-show fee)' ELSE '' END AS service_name
FROM Billing b
INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
INNER JOIN Clients c ON c.client_id = a.client_id
INNER JOIN AppointmentServices asv ON asv.appointment_id = a.appointment_id
                                  AND asv.status <> 'Cancelled'
INNER JOIN Services s ON s.service_id = asv.service_id
LEFT JOIN (SELECT billing_id, SUM(amount_paid) AS paid_amount FROM Payments
           WHERE verification_status = 'Verified' GROUP BY billing_id) paid
       ON paid.billing_id = b.billing_id
OUTER APPLY (SELECT TOP 1 p.payment_date, p.payment_method, p.reference_number,
                    u.full_name AS payment_handler
             FROM Payments p
             LEFT JOIN Users u ON u.user_id = p.received_by
             WHERE p.billing_id = b.billing_id AND p.verification_status = 'Verified'
             ORDER BY p.payment_date DESC, p.payment_id DESC) last_pay
WHERE b.billing_id = @billing_id
ORDER BY asv.appointment_service_id",
                Db.P("@billing_id", billingId));

            Dictionary<int, string> staff = NamesForRows(table, "appointment_id", true);

            table.Columns.Add("staff_names", typeof(string));

            foreach (DataRow row in table.Rows)
            {
                int appointmentId = Db.Get<int>(row["appointment_id"]);

                string people;
                row["staff_names"] = staff.TryGetValue(appointmentId, out people) ? people : "-";
            }

            table.Columns.Remove("appointment_id");
            return table;
        }

        /// <summary>
        /// Receipt data for one specific payment transaction. Used by Payment History so a later
        /// balance installment reprints its own receipt instead of the bill's latest payment.
        /// </summary>
        public static DataTable GetReceiptDataForPayment(int paymentId)
        {
            DataTable table = Db.Query(
@"SELECT p.payment_id, b.billing_id, b.subtotal, b.discount_amount, b.total_amount, b.balance_due,
         p.amount_paid,
         c.last_name + ', ' + c.first_name AS client_name,
         a.appointment_id, a.appointment_date,
         p.payment_date, p.payment_method, p.reference_number,
         ISNULL(receiver.full_name, '') AS payment_handler,
         asv.quantity,
         CASE WHEN asv.status = 'No Show' THEN ISNULL(asv.forfeited_amount, 0) ELSE asv.price END AS price,
         s.service_name + CASE WHEN asv.status = 'No Show' THEN ' (No-show fee)' ELSE '' END AS service_name
FROM Payments p
INNER JOIN Billing b ON b.billing_id = p.billing_id
INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
INNER JOIN Clients c ON c.client_id = a.client_id
LEFT JOIN Users receiver ON receiver.user_id = p.received_by
INNER JOIN AppointmentServices asv ON asv.appointment_id = a.appointment_id
                                  AND asv.status <> 'Cancelled'
INNER JOIN Services s ON s.service_id = asv.service_id
WHERE p.payment_id = @payment_id AND p.verification_status = 'Verified'
ORDER BY asv.appointment_service_id",
                Db.P("@payment_id", paymentId));

            Dictionary<int, string> staff = NamesForRows(table, "appointment_id", true);
            table.Columns.Add("staff_names", typeof(string));

            foreach (DataRow row in table.Rows)
            {
                int appointmentId = Db.Get<int>(row["appointment_id"]);
                string people;
                row["staff_names"] = staff.TryGetValue(appointmentId, out people) ? people : "-";
            }

            if (table.Columns.Contains("appointment_id")) table.Columns.Remove("appointment_id");
            return table;
        }

        // ---------------------------------------------------------------------
        // WRITE: the promotion, then the checkout
        // ---------------------------------------------------------------------

        /// <summary>
        /// Applies a promotion to the bill of an appointment and returns an empty text on success,
        /// otherwise a sentence a staff member can understand.
        /// Allowed only when the promotion is valid today, the bill has no promotion yet and
        /// nothing has been paid (a promotion is never an installment). The discount, the total
        /// and the balance are recalculated here.
        /// The discount ALWAYS comes from PromotionRepository.CalculateDiscount.
        /// </summary>
        public static string ApplyPromo(int appointmentId, int promoId)
        {
            if (promoId <= 0) return "Choose a promotion first.";

            DataRow bill = GetBillHeader(appointmentId);
            if (bill == null) return "This appointment has no bill yet.";

            if (Db.Get<int>(bill["promo_id"]) > 0) return "This bill already has a promotion.";

            if (Db.Get<decimal>(bill["paid_so_far"]) > 0m)
            {
                return "A promotion can only be applied before any payment is made.";
            }

            string status = Db.Get<string>(bill["appointment_status"]);
            if (string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                return "This appointment is already completed.";
            }

            string message;
            decimal discount = PromotionRepository.CalculateDiscount(promoId, PromoLines(appointmentId), out message);
            if (!string.IsNullOrEmpty(message)) return message;
            if (discount <= 0m) return "This promotion gives no discount on this bill.";

            decimal subtotal = Db.Get<decimal>(bill["subtotal"]);
            decimal total = subtotal - discount;
            if (total < 0m) total = 0m;

            int billingId = Db.Get<int>(bill["billing_id"]);

            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                Db.Execute(connection, transaction,
@"UPDATE Billing
SET promo_id = @promo_id, discount_amount = @discount_amount, total_amount = @total_amount,
    balance_due = @total_amount, updated_at = GETDATE()
WHERE billing_id = @billing_id",
                    Db.P("@promo_id", promoId),
                    Db.P("@discount_amount", discount),
                    Db.P("@total_amount", total),
                    Db.P("@billing_id", billingId));
            });

            ActivityRepository.Log(Helpers.Session.UserId, "Apply Promo", "Billing",
                "Promotion #" + promoId + " applied to bill #" + billingId + " (-" + Money(discount) + ")");

            return string.Empty;
        }

        /// <summary>True when at least one active service line belongs to a multi-session plan.</summary>
        public static bool HasMultipleSessionTreatment(int appointmentId)
        {
            object value = Db.Scalar(
@"SELECT COUNT(*)
FROM AppointmentServices
WHERE appointment_id = @appointment_id
  AND status <> 'Cancelled'
  AND ISNULL(total_sessions, 1) > 1",
                Db.P("@appointment_id", appointmentId));
            return value != null && value != DBNull.Value && Convert.ToInt32(value) > 0;
        }

        /// <summary>
        /// Required first payment for Billing. Every booking begins with at least 50%.
        /// The only full-payment case is an ordinary same-day Walk-in. A multi-session treatment
        /// keeps the 50% rule even when it is a same-day Walk-in.
        /// </summary>
        public static decimal RequiredFirstPayment(int appointmentId)
        {
            DataRow bill = GetBillHeader(appointmentId);
            if (bill == null) return 0m;

            decimal total = Db.Get<decimal>(bill["total_amount"]);
            if (total <= 0m) return 0m;

            string source = Db.Get<string>(bill["booking_source"]);
            DateTime appointmentDate = Db.Get<DateTime>(bill["appointment_date"]);
            bool multiSession = HasMultipleSessionTreatment(appointmentId);
            bool sameDayWalkInSingleSession = string.Equals(source, "Walk-in", StringComparison.OrdinalIgnoreCase)
                && appointmentDate.Date == DateTime.Today
                && !multiSession;
            if (sameDayWalkInSingleSession) return total;

            // For a client-selected multi-session plan, this appointment bill already IS the
            // installment due for the session (50% on Session 1, equal shares afterward).
            if (multiSession) return total;

            return Math.Round(total * 0.50m, 2, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Records any positive payment up to the current balance without completing the appointment.
        /// Clients can therefore pay a remaining balance on a different day from the treatment.
        /// </summary>
        public static int AddBalancePayment(int appointmentId, decimal amount, string method,
            string reference, bool verified, decimal tendered, int receivedBy)
        {
            DataRow bill = GetBillHeader(appointmentId);
            if (bill == null) throw new InvalidOperationException("This appointment has no bill yet.");

            string appointmentStatus = Db.Get<string>(bill["appointment_status"]);
            if (string.Equals(appointmentStatus, "No Show", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Db.Get<string>(bill["payment_status"]), "Forfeited", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This appointment was marked No Show. Its retained payment is closed as a no-show fee.");

            if (receivedBy != Helpers.Session.UserId || !UserRepository.IsActivePaymentHandler(receivedBy))
                throw new InvalidOperationException("Choose the staff member who received/processed this payment.");

            decimal planOutstanding = GetPlanOutstanding(appointmentId);
            if (planOutstanding <= 0m) throw new InvalidOperationException("This session plan is already fully paid.");
            if (amount <= 0m || amount > planOutstanding)
                throw new InvalidOperationException("Payment must be more than zero and cannot exceed the remaining plan balance of " + Money(planOutstanding) + ".");

            // Before a future session date the client may make any positive advance payment.
            // Once the session date arrives, the unpaid installment assigned to THIS visit must
            // be settled before recording only a smaller partial amount. Any excess is still
            // carried forward to the next weekly session(s).
            DateTime sessionDate = Db.Get<DateTime>(bill["appointment_date"]).Date;
            decimal currentSessionBalance = Db.Get<decimal>(bill["balance_due"]);
            if (sessionDate <= DateTime.Today && currentSessionBalance > 0m && amount + 0.005m < currentSessionBalance)
            {
                throw new InvalidOperationException("At least " + Money(currentSessionBalance) +
                    " is required for this session today. Advance payments already recorded have been deducted from this amount.");
            }

            string paymentMethod = method == null ? string.Empty : method.Trim();
            string paymentReference = reference == null ? string.Empty : reference.Trim();
            if (string.IsNullOrEmpty(paymentMethod)) throw new InvalidOperationException("Choose a payment method.");
            if (NeedsReference(paymentMethod))
            {
                if (string.IsNullOrWhiteSpace(paymentReference))
                    throw new InvalidOperationException("Type the " + paymentMethod + " reference number.");
                // The establishment treats a correctly entered reference as cashier confirmation.
                // It is not bank-side proof; the audit records who entered the reference.
            }
            else if (tendered < amount)
            {
                throw new InvalidOperationException("The cash tendered does not cover this payment.");
            }

            int paymentId = 0;
            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                paymentId = AddPlanPayment(connection, transaction, appointmentId, receivedBy, amount,
                    paymentMethod, paymentReference, "Verified");
            });

            ActivityRepository.Log(Helpers.Session.UserId, "Payment", "Billing",
                "Recorded " + Money(amount) + " for appointment #" + appointmentId +
                "; received by user #" + receivedBy + ".");
            return paymentId;
        }

        /// <summary>
        /// Real-time completion for fully paid services. A service is completed only after its own
        /// scheduled end time has passed, its bill is fully Paid, and it is still Pending. No Show
        /// and Cancelled lines are never touched. This method is intentionally idempotent: once a
        /// line is completed it is no longer selected, so timers/screens may call it repeatedly.
        /// Returns the number of service lines completed during this call.
        /// </summary>
        /// <summary>
        /// Manually close just one paid service after its actual start. The remaining appointment
        /// services retain their original times and payment allocation. Completion is audited.
        /// </summary>
        public static void CompleteServiceEarly(int appointmentServiceId)
        {
            if (!Helpers.Session.IsLoggedIn || appointmentServiceId <= 0)
                throw new InvalidOperationException("Sign in and select a service to complete.");
            DataTable dates = Db.Query(@"SELECT ISNULL(asv.service_date,a.appointment_date) AS appointment_date,
                    ISNULL(asv.scheduled_start_time, a.start_time) AS service_start,
                    s.service_name, asv.status
FROM AppointmentServices asv
INNER JOIN Appointments a ON a.appointment_id=asv.appointment_id
INNER JOIN Services s ON s.service_id=asv.service_id
WHERE asv.appointment_service_id=@id", Db.P("@id", appointmentServiceId));
            if (dates.Rows.Count == 0) throw new InvalidOperationException("Service not found.");
            DataRow row = dates.Rows[0];
            if (!string.Equals(Db.Get<string>(row["status"]), "Pending", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Only a pending service can be completed.");
            DateTime start = Db.Get<DateTime>(row["appointment_date"]).Date.Add(ReadTime(row["service_start"]));
            if (DateTime.Now < start)
                throw new InvalidOperationException("The service cannot be completed before its scheduled start.");
            if (!CompletePaidServiceLineAutomatically(appointmentServiceId, true))
                throw new InvalidOperationException("Complete the client's verified payment and assign a qualified staff member before ending this service.");
            ActivityRepository.Log(Helpers.Session.UserId, "Manual Completion", "Appointments",
                "Service #" + appointmentServiceId + " (" + Db.Get<string>(row["service_name"]) + ") finished early by signed-in employee.");
        }

        public static int SyncAutomaticPaidServiceCompletion()
        {
            DataTable eligible = Db.Query(
@"SELECT asv.appointment_service_id
FROM AppointmentServices asv
INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
INNER JOIN Billing b ON b.appointment_id = a.appointment_id
WHERE asv.status = 'Pending'
  AND a.status NOT IN ('Cancelled','No Show')
  AND b.payment_status = 'Paid'
  AND ISNULL(b.balance_due, 0) <= 0
  AND ISNULL(asv.service_date,a.appointment_date) <= CAST(GETDATE() AS date)
  AND EXISTS(SELECT 1 FROM AppointmentRooms live
             WHERE live.appointment_service_id=asv.appointment_service_id AND live.status<>'Released')
  AND (
        ISNULL(asv.service_date,a.appointment_date) < CAST(GETDATE() AS date)
        OR ISNULL(asv.scheduled_end_time, a.end_time) <= CAST(GETDATE() AS time)
      )
ORDER BY ISNULL(asv.service_date,a.appointment_date), ISNULL(asv.scheduled_end_time, a.end_time), asv.appointment_service_id");

            int completed = 0;
            foreach (DataRow candidate in eligible.Rows)
            {
                int lineId = Db.Get<int>(candidate["appointment_service_id"]);
                if (lineId > 0 && CompletePaidServiceLineAutomatically(lineId)) completed++;
            }
            return completed;
        }

        /// <summary>
        /// Completes one already-paid service line and creates exactly the same operational side
        /// effects as manual checkout used to create: staff completion, package progress,
        /// commission, treatment history and appointment completion when every line is resolved.
        /// </summary>
        private static bool CompletePaidServiceLineAutomatically(int appointmentServiceId, bool allowEarly = false)
        {
            bool didComplete = false;
            int activityAppointmentId = 0;
            string activityServiceName = string.Empty;

            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                DataTable infoTable = Db.Query(connection, transaction,
@"SELECT TOP 1
         asv.appointment_service_id, asv.appointment_id, asv.quantity, asv.price,
         ISNULL(asv.package_id, 0) AS package_id,
         ISNULL(asv.total_sessions, 0) AS total_sessions,
         ISNULL(asv.scheduled_end_time, a.end_time) AS scheduled_end_time,
         a.client_id, ISNULL(asv.service_date,a.appointment_date) AS appointment_date, a.status AS appointment_status,
         b.billing_id, b.subtotal, b.discount_amount, b.total_amount, b.balance_due, b.payment_status,
         s.service_name, s.pricing_mode,
         ISNULL(primary_staff.user_id, 0) AS technician_id
FROM AppointmentServices asv
INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
INNER JOIN Billing b ON b.appointment_id = a.appointment_id
INNER JOIN Services s ON s.service_id = asv.service_id
OUTER APPLY
(
    SELECT TOP 1 ast.user_id
    FROM AppointmentStaff ast
    INNER JOIN Users u ON u.user_id = ast.user_id
    WHERE ast.appointment_service_id = asv.appointment_service_id
      AND ast.status <> 'Reassigned'
      AND ISNULL(u.specialty, '') <> 'Nurse'
    ORDER BY ast.appointment_staff_id
) primary_staff
WHERE asv.appointment_service_id = @appointment_service_id
  AND asv.status = 'Pending'
  AND a.status NOT IN ('Cancelled','No Show')
  AND EXISTS(SELECT 1 FROM AppointmentRooms live
     WHERE live.appointment_service_id=asv.appointment_service_id AND live.status<>'Released')
  AND b.payment_status = 'Paid'
  AND ISNULL(b.balance_due, 0) <= 0",
                    Db.P("@appointment_service_id", appointmentServiceId));

                if (infoTable.Rows.Count == 0) return;
                DataRow info = infoTable.Rows[0];

                DateTime appointmentDate = Db.Get<DateTime>(info["appointment_date"]).Date;
                TimeSpan serviceEnd = ReadTime(info["scheduled_end_time"]);
                DateTime scheduledEnd = appointmentDate.Add(serviceEnd);
                if (DateTime.Now < scheduledEnd && !allowEarly) return;
                DateTime scheduledStart=appointmentDate.Add(ReadTime(Db.Scalar(connection,transaction,
                    "SELECT ISNULL(scheduled_start_time,(SELECT start_time FROM Appointments WHERE appointment_id=AppointmentServices.appointment_id)) FROM AppointmentServices WHERE appointment_service_id=@id",
                    Db.P("@id",appointmentServiceId))));
                if (allowEarly && DateTime.Now<scheduledStart) throw new InvalidOperationException("Service has not started yet. It cannot be completed early.");

                int appointmentId = Db.Get<int>(info["appointment_id"]);
                int clientId = Db.Get<int>(info["client_id"]);
                int billingId = Db.Get<int>(info["billing_id"]);
                int technicianId = Db.Get<int>(info["technician_id"]);
                string serviceName = Db.Get<string>(info["service_name"], "Service");

                // A booking should already have a qualified primary technician. If an old/sample
                // row somehow does not, leave it unresolved instead of fabricating a completion.
                if (technicianId <= 0) return;

                int affected = Db.Execute(connection, transaction,
@"UPDATE AppointmentServices
SET status = 'Completed', actual_completed_at=GETDATE()
WHERE appointment_service_id = @appointment_service_id AND status = 'Pending'",
                    Db.P("@appointment_service_id", appointmentServiceId));
                if (affected == 0) return;

                didComplete = true;
                activityAppointmentId = appointmentId;
                activityServiceName = serviceName;

                Db.Execute(connection, transaction,
@"UPDATE AppointmentStaff
SET status = 'Completed'
WHERE appointment_service_id = @appointment_service_id AND status <> 'Reassigned'",
                    Db.P("@appointment_service_id", appointmentServiceId));

                // A completed service must free its own room without affecting the other
                // services of the same appointment or changing their reserved times.
                Db.Execute(connection, transaction,
                    "UPDATE AppointmentRooms SET status = 'Released' " +
                    "WHERE appointment_service_id = @line_id AND status <> 'Released'",
                    Db.P("@line_id", appointmentServiceId));

                // Commission. This mirrors the existing pricing rules: per-session services earn
                // 10% for this visit; a whole package earns one commission for the full paid
                // package and later sessions never create a duplicate package commission.
                int existingLineCommission = Convert.ToInt32(Db.Scalar(connection, transaction,
                    "SELECT COUNT(*) FROM Commissions WHERE appointment_service_id = @appointment_service_id",
                    Db.P("@appointment_service_id", appointmentServiceId)));

                if (existingLineCommission == 0)
                {
                    decimal lineAmount = Db.Get<decimal>(info["price"]) * Db.Get<int>(info["quantity"], 1);
                    decimal subtotal = Db.Get<decimal>(info["subtotal"]);
                    decimal discount = Db.Get<decimal>(info["discount_amount"]);
                    decimal baseAmount = 0m;
                    int commissionPaymentId = 0;
                    bool createCommission = true;

                    int packageId = Db.Get<int>(info["package_id"]);
                    int totalSessions = Db.Get<int>(info["total_sessions"]);
                    string pricingMode = Db.Get<string>(info["pricing_mode"], ServiceRepository.PricingWholePackage);
                    bool wholePackage = packageId > 0 && totalSessions > 0 &&
                        pricingMode == ServiceRepository.PricingWholePackage;

                    if (wholePackage)
                    {
                        int existingPackageCommission = Convert.ToInt32(Db.Scalar(connection, transaction,
@"SELECT COUNT(*)
FROM Commissions c
INNER JOIN AppointmentServices package_line
        ON package_line.appointment_service_id = c.appointment_service_id
WHERE package_line.package_id = @package_id",
                            Db.P("@package_id", packageId)));

                        if (existingPackageCommission > 0)
                        {
                            createCommission = false;
                        }
                        else
                        {
                            DataTable packageCharge = Db.Query(connection, transaction,
@"SELECT TOP 1
         charged.price * ISNULL(NULLIF(charged.quantity, 0), 1) AS line_amount,
         b.subtotal, b.discount_amount, b.balance_due, b.payment_status,
         ISNULL(last_payment.payment_id, 0) AS payment_id
FROM AppointmentServices charged
INNER JOIN Appointments charged_appointment
        ON charged_appointment.appointment_id = charged.appointment_id
INNER JOIN Billing b ON b.appointment_id = charged_appointment.appointment_id
OUTER APPLY
(
    SELECT TOP 1 p.payment_id
    FROM Payments p
    WHERE p.billing_id = b.billing_id
      AND p.verification_status = 'Verified'
    ORDER BY p.payment_date DESC, p.payment_id DESC
) last_payment
WHERE charged.package_id = @package_id
  AND charged.status NOT IN ('Cancelled','No Show')
  AND charged.price > 0
ORDER BY charged.appointment_service_id",
                                Db.P("@package_id", packageId));

                            if (packageCharge.Rows.Count == 0)
                            {
                                createCommission = false;
                            }
                            else
                            {
                                DataRow charge = packageCharge.Rows[0];
                                if (Db.Get<decimal>(charge["balance_due"]) > 0m ||
                                    !string.Equals(Db.Get<string>(charge["payment_status"]), "Paid", StringComparison.OrdinalIgnoreCase))
                                {
                                    createCommission = false;
                                }
                                else
                                {
                                    decimal packageLineAmount = Db.Get<decimal>(charge["line_amount"]);
                                    decimal packageSubtotal = Db.Get<decimal>(charge["subtotal"]);
                                    decimal packageDiscount = Db.Get<decimal>(charge["discount_amount"]);
                                    baseAmount = packageLineAmount;
                                    if (packageSubtotal > 0m && packageDiscount > 0m)
                                        baseAmount -= packageDiscount * (packageLineAmount / packageSubtotal);
                                    commissionPaymentId = Db.Get<int>(charge["payment_id"]);
                                }
                            }
                        }
                    }
                    else
                    {
                        baseAmount = lineAmount;
                        if (subtotal > 0m && discount > 0m)
                            baseAmount -= discount * (lineAmount / subtotal);

                        commissionPaymentId = Db.Get<int>(Db.Scalar(connection, transaction,
@"SELECT TOP 1 payment_id FROM Payments
WHERE billing_id = @billing_id AND verification_status = 'Verified'
ORDER BY payment_date DESC, payment_id DESC",
                            Db.P("@billing_id", billingId)));
                    }

                    if (baseAmount < 0m) baseAmount = 0m;
                    if (createCommission)
                    {
                        decimal commission = Math.Round(baseAmount * 0.10m, 2, MidpointRounding.AwayFromZero);
                        Db.Execute(connection, transaction,
@"INSERT INTO Commissions (user_id, appointment_service_id, payment_id, commission_rate,
                          commission_amount, payout_status)
VALUES (@user_id, @appointment_service_id, @payment_id, 10.00, @commission_amount, 'Unpaid')",
                            Db.P("@user_id", technicianId),
                            Db.P("@appointment_service_id", appointmentServiceId),
                            Db.P("@payment_id", commissionPaymentId > 0 ? (object)commissionPaymentId : null),
                            Db.P("@commission_amount", commission));
                    }
                }

                int completedPackageId = Db.Get<int>(info["package_id"]);
                if (completedPackageId > 0)
                {
                    Db.Execute(connection, transaction,
@"UPDATE ClientPackages
SET sessions_completed = sessions_completed + 1
WHERE package_id = @package_id AND sessions_completed < total_sessions",
                        Db.P("@package_id", completedPackageId));
                    Db.Execute(connection, transaction,
@"UPDATE ClientPackages SET status = 'Completed'
WHERE package_id = @package_id AND sessions_completed >= total_sessions",
                        Db.P("@package_id", completedPackageId));
                }

                string staffName = Db.Get<string>(Db.Scalar(connection, transaction,
                    "SELECT full_name FROM Users WHERE user_id = @user_id",
                    Db.P("@user_id", technicianId)), "-");
                string historyLine = appointmentDate.ToString("MMM dd, yyyy") + " - " + serviceName + " (" + staffName + ")";
                string existingHistory = Db.Get<string>(Db.Scalar(connection, transaction,
                    "SELECT treatment_history FROM Clients WHERE client_id = @client_id",
                    Db.P("@client_id", clientId)));
                string combinedHistory = string.IsNullOrWhiteSpace(existingHistory)
                    ? historyLine
                    : existingHistory.TrimEnd() + Environment.NewLine + historyLine;
                Db.Execute(connection, transaction,
@"UPDATE Clients SET treatment_history = @treatment_history, updated_at = GETDATE()
WHERE client_id = @client_id",
                    Db.P("@treatment_history", combinedHistory), Db.P("@client_id", clientId));

                int pendingLines = Convert.ToInt32(Db.Scalar(connection, transaction,
@"SELECT COUNT(*) FROM AppointmentServices
WHERE appointment_id = @appointment_id AND status = 'Pending'",
                    Db.P("@appointment_id", appointmentId)));

                if (pendingLines == 0)
                {
                    int completedLines = Convert.ToInt32(Db.Scalar(connection, transaction,
@"SELECT COUNT(*) FROM AppointmentServices
WHERE appointment_id = @appointment_id AND status = 'Completed'",
                        Db.P("@appointment_id", appointmentId)));
                    string oldStatus = Db.Get<string>(info["appointment_status"]);
                    string newStatus = completedLines > 0 ? "Completed" : oldStatus;
                    if (!string.Equals(oldStatus, newStatus, StringComparison.OrdinalIgnoreCase))
                    {
                        Db.Execute(connection, transaction,
@"UPDATE Appointments SET status = @status, updated_at = GETDATE()
WHERE appointment_id = @appointment_id",
                            Db.P("@status", newStatus), Db.P("@appointment_id", appointmentId));
                        Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type, old_status, new_status, reason)
VALUES (@appointment_id, @changed_by, 'Status Change', @old_status, @new_status, @reason)",
                            Db.P("@appointment_id", appointmentId),
                            Db.P("@changed_by", Helpers.Session.UserId),
                            Db.P("@old_status", oldStatus),
                            Db.P("@new_status", newStatus),
                            Db.P("@reason", "Automatically completed after the fully paid service reached its scheduled end time."));
                    }
                }
            });

            if (didComplete)
            {
                ActivityRepository.Log(Helpers.Session.UserId, "Automatic Completion", "Appointments",
                    activityServiceName + " in appointment #" + activityAppointmentId +
                    " completed automatically after its paid scheduled time ended.");
            }
            return didComplete;
        }

        /// <summary>
        /// Pays out and closes one appointment, all in ONE transaction, and returns the billing_id.
        ///   technicianByLine - appointment_service_id -> user_id of the attending staff
        ///   method           - Cash / E-Wallet / Bank Transfer (only needed while money is due)
        ///   reference        - the E-Wallet / bank reference (needed for those two methods)
        ///   verified         - the "I checked it in the app" tick (same two methods)
        ///   tendered         - the cash handed over (must reach the balance for Cash)
        /// Besides the payment it completes the staff rows, the service lines, the appointment,
        /// the package sessions, the commissions and the client's treatment history.
        /// Throws InvalidOperationException with a readable message when the checkout is not allowed.
        /// </summary>
        public static int Checkout(int appointmentId, Dictionary<int, int> technicianByLine,
            string method, string reference, bool verified, decimal tendered)
        {
            DataRow appointment = AppointmentRepository.GetById(appointmentId);
            if (appointment == null) throw new InvalidOperationException("This appointment no longer exists.");

            string oldStatus = Db.Get<string>(appointment["status"]);
            if (string.Equals(oldStatus, "Cancelled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(oldStatus, "Completed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(oldStatus, "No Show", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("This appointment is already " + oldStatus.ToLowerInvariant() +
                    ", so it cannot be checked out.");
            }

            DateTime appointmentDate = Db.Get<DateTime>(appointment["appointment_date"]);
            if (appointmentDate.Date > DateTime.Today)
            {
                throw new InvalidOperationException(
                    "This appointment is on a future date, so it cannot be checked out yet.");
            }

            DataRow bill = GetBillHeader(appointmentId);
            if (bill == null) throw new InvalidOperationException("This appointment has no bill yet.");

            int billingId = Db.Get<int>(bill["billing_id"]);
            int clientId = Db.Get<int>(appointment["client_id"]);
            decimal subtotal = Db.Get<decimal>(bill["subtotal"]);
            decimal discount = Db.Get<decimal>(bill["discount_amount"]);
            decimal balance = Db.Get<decimal>(bill["balance_due"]);

            DataTable lines = GetBillLines(appointmentId);
            DataRow[] activeLines = lines.Select("line_status <> 'No Show' AND line_status <> 'Completed'");
            if (activeLines.Length == 0)
            {
                throw new InvalidOperationException("This appointment has no remaining service to complete.");
            }

            if (technicianByLine == null) technicianByLine = new Dictionary<int, int>();

            // Only services that were actually rendered need an attending staff member. A No Show
            // line stays visible for audit purposes but never earns commission or treatment history.
            foreach (DataRow row in activeLines)
            {
                int lineId = Db.Get<int>(row["appointment_service_id"]);

                int technicianId;
                if (!technicianByLine.TryGetValue(lineId, out technicianId) || technicianId <= 0)
                {
                    throw new InvalidOperationException(
                        "Give every completed service line an attending staff member first.");
                }
            }

            string paymentMethod = method == null ? string.Empty : method.Trim();
            string paymentReference = reference == null ? string.Empty : reference.Trim();

            if (balance > 0m)
            {
                if (string.IsNullOrEmpty(paymentMethod))
                {
                    throw new InvalidOperationException("Choose a payment method for the balance of " +
                        Money(balance) + ".");
                }

                if (NeedsReference(paymentMethod))
                {
                    if (string.IsNullOrWhiteSpace(paymentReference))
                    {
                        throw new InvalidOperationException("Type the " + paymentMethod + " reference number.");
                    }

                    if (!verified)
                    {
                        throw new InvalidOperationException(
                            "Tick 'I verified this payment in the E-Wallet / bank app' before saving a " +
                            paymentMethod + " payment.");
                    }
                }
                else if (tendered < balance)
                {
                    throw new InvalidOperationException("The amount tendered does not cover the balance of " +
                        Money(balance) + ".");
                }
            }

            int userId = Helpers.Session.UserId;
            int paymentId = 0;

            Db.InTransaction(delegate (SqlConnection connection, SqlTransaction transaction)
            {
                // (a) The money that is still due. A 'Final' payment closes the bill.
                if (balance > 0m)
                {
                    object id = Db.Scalar(connection, transaction,
@"INSERT INTO Payments (billing_id, received_by, payment_type, payment_method, reference_number,
                       amount_paid, verification_status)
VALUES (@billing_id, @received_by, 'Final', @payment_method, @reference_number,
        @amount_paid, 'Verified');
SELECT CAST(SCOPE_IDENTITY() AS int);",
                        Db.P("@billing_id", billingId),
                        Db.P("@received_by", userId),
                        Db.P("@payment_method", paymentMethod),
                        Db.P("@reference_number", string.IsNullOrWhiteSpace(paymentReference)
                            ? null
                            : paymentReference),
                        Db.P("@amount_paid", balance));

                    paymentId = Convert.ToInt32(id);
                }

                // (b) The bill is settled: nothing is due and the deposit (if any) was used.
                Db.Execute(connection, transaction,
@"UPDATE Billing
SET balance_due = 0, payment_status = 'Paid',
    downpayment_status = CASE WHEN downpayment_status = 'Held' THEN 'Applied' ELSE downpayment_status END,
    updated_at = GETDATE()
WHERE billing_id = @billing_id",
                    Db.P("@billing_id", billingId));

                // (c) The attending staff of every line. The requested technician is replaced by
                // the person who really did the service, and the row is marked 'Completed'.
                foreach (DataRow row in activeLines)
                {
                    int lineId = Db.Get<int>(row["appointment_service_id"]);
                    int technicianId = technicianByLine[lineId];

                    int affected = Db.Execute(connection, transaction,
@"UPDATE AppointmentStaff SET status = 'Completed'
WHERE appointment_service_id = @appointment_service_id AND status <> 'Reassigned'",
                        Db.P("@appointment_service_id", lineId));

                    if (affected == 0)
                    {
                        Db.Execute(connection, transaction,
@"INSERT INTO AppointmentStaff (appointment_id, appointment_service_id, user_id, status)
VALUES (@appointment_id, @appointment_service_id, @user_id, 'Completed')",
                            Db.P("@appointment_id", appointmentId),
                            Db.P("@appointment_service_id", lineId),
                            Db.P("@user_id", technicianId));
                    }
                }

                // (d) Every service of the appointment is done.
                Db.Execute(connection, transaction,
                    "UPDATE AppointmentServices SET status = 'Completed' " +
                    "WHERE appointment_id = @appointment_id AND status = 'Pending'",
                    Db.P("@appointment_id", appointmentId));

                // (e) The appointment itself.
                Db.Execute(connection, transaction,
@"UPDATE Appointments SET status = 'Completed', updated_at = GETDATE()
WHERE appointment_id = @appointment_id",
                    Db.P("@appointment_id", appointmentId));

                // The line details the commissions and the treatment history need. Services also
                // tells us whether a multi-session treatment is priced per visit or as one package.
                DataTable lineInfo = Db.Query(connection, transaction,
@"SELECT asv.appointment_service_id, asv.quantity, asv.price,
         ISNULL(asv.package_id, 0) AS package_id,
         ISNULL(asv.total_sessions, 0) AS total_sessions,
         s.price AS service_price, s.pricing_mode, s.service_name
FROM AppointmentServices asv
INNER JOIN Services s ON s.service_id = asv.service_id
WHERE asv.appointment_id = @appointment_id AND asv.status = 'Completed'
ORDER BY asv.appointment_service_id",
                    Db.P("@appointment_id", appointmentId));

                List<string> treatmentLines = new List<string>();

                foreach (DataRow info in lineInfo.Rows)
                {
                    int lineId = Db.Get<int>(info["appointment_service_id"]);
                    int technicianId = technicianByLine.ContainsKey(lineId) ? technicianByLine[lineId] : 0;

                    // (g) Commission:
                    //     Per Session  - keep the existing rule: 10% of this visit's net line amount.
                    //     Whole Package - once the ORIGINAL package bill is fully paid, award ONE
                    //                     commission for the whole paid package amount. Later package
                    //                     sessions must not create another commission for the same package.
                    decimal lineAmount = Db.Get<decimal>(info["price"]) * Db.Get<int>(info["quantity"], 1);
                    decimal baseAmount = 0m;
                    int commissionPaymentId = paymentId;
                    bool createCommission = true;

                    int packageId = Db.Get<int>(info["package_id"]);
                    int totalSessions = Db.Get<int>(info["total_sessions"]);

                    string pricingMode = Db.Get<string>(info["pricing_mode"], ServiceRepository.PricingWholePackage);
                    bool wholePackage = packageId > 0 && totalSessions > 0 &&
                        pricingMode == ServiceRepository.PricingWholePackage;

                    if (wholePackage)
                    {
                        // A whole package earns only one commission. If an earlier package session
                        // already created it, this and all later sessions do not add another one.
                        int existingPackageCommission = Convert.ToInt32(Db.Scalar(connection, transaction,
@"SELECT COUNT(*)
FROM Commissions c
INNER JOIN AppointmentServices package_line
        ON package_line.appointment_service_id = c.appointment_service_id
WHERE package_line.package_id = @package_id",
                            Db.P("@package_id", packageId)));

                        if (existingPackageCommission > 0)
                        {
                            createCommission = false;
                        }
                        else
                        {
                            // Read the appointment where the package price was actually charged.
                            // This also handles a package that was bought together with other services:
                            // its share of any promotion discount is removed proportionally.
                            DataTable packageCharge = Db.Query(connection, transaction,
@"SELECT TOP 1
         charged.price * ISNULL(NULLIF(charged.quantity, 0), 1) AS line_amount,
         b.subtotal, b.discount_amount, b.total_amount, b.balance_due, b.payment_status,
         ISNULL(last_payment.payment_id, 0) AS payment_id
FROM AppointmentServices charged
INNER JOIN Appointments charged_appointment
        ON charged_appointment.appointment_id = charged.appointment_id
INNER JOIN Billing b ON b.appointment_id = charged_appointment.appointment_id
OUTER APPLY
(
    SELECT TOP 1 p.payment_id
    FROM Payments p
    WHERE p.billing_id = b.billing_id
      AND p.verification_status = 'Verified'
    ORDER BY p.payment_date DESC, p.payment_id DESC
) last_payment
WHERE charged.package_id = @package_id
  AND charged.status NOT IN ('Cancelled','No Show')
  AND charged.price > 0
ORDER BY charged.appointment_service_id",
                                Db.P("@package_id", packageId));

                            if (packageCharge.Rows.Count == 0)
                            {
                                createCommission = false;
                            }
                            else
                            {
                                DataRow charge = packageCharge.Rows[0];
                                decimal packageBalance = Db.Get<decimal>(charge["balance_due"]);
                                string packagePaymentStatus = Db.Get<string>(charge["payment_status"]);

                                // Do not release a whole-package commission until the customer has
                                // completely paid the package bill.
                                if (packageBalance > 0m ||
                                    !string.Equals(packagePaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase))
                                {
                                    createCommission = false;
                                }
                                else
                                {
                                    decimal packageLineAmount = Db.Get<decimal>(charge["line_amount"]);
                                    decimal packageSubtotal = Db.Get<decimal>(charge["subtotal"]);
                                    decimal packageDiscount = Db.Get<decimal>(charge["discount_amount"]);

                                    baseAmount = packageLineAmount;
                                    if (packageSubtotal > 0m && packageDiscount > 0m)
                                    {
                                        baseAmount -= packageDiscount * (packageLineAmount / packageSubtotal);
                                    }

                                    commissionPaymentId = Db.Get<int>(charge["payment_id"]);
                                }
                            }
                        }
                    }
                    else
                    {
                        // Per-session services keep the original behavior.
                        baseAmount = lineAmount;
                        if (subtotal > 0m && discount > 0m)
                        {
                            baseAmount -= discount * (lineAmount / subtotal);
                        }
                    }

                    if (baseAmount < 0m) baseAmount = 0m;

                    if (createCommission)
                    {
                        decimal commission = Math.Round(baseAmount * 0.10m, 2, MidpointRounding.AwayFromZero);

                        Db.Execute(connection, transaction,
@"INSERT INTO Commissions (user_id, appointment_service_id, payment_id, commission_rate,
                          commission_amount, payout_status)
VALUES (@user_id, @appointment_service_id, @payment_id, 10.00, @commission_amount, 'Unpaid')",
                            Db.P("@user_id", technicianId),
                            Db.P("@appointment_service_id", lineId),
                            Db.P("@payment_id", commissionPaymentId > 0 ? (object)commissionPaymentId : null),
                            Db.P("@commission_amount", commission));
                    }

                    // (f) A package session was used, so one more session is done.
                    if (packageId > 0)
                    {
                        Db.Execute(connection, transaction,
@"UPDATE ClientPackages
SET sessions_completed = sessions_completed + 1
WHERE package_id = @package_id AND sessions_completed < total_sessions",
                            Db.P("@package_id", packageId));

                        Db.Execute(connection, transaction,
@"UPDATE ClientPackages SET status = 'Completed'
WHERE package_id = @package_id AND sessions_completed >= total_sessions",
                            Db.P("@package_id", packageId));
                    }

                    // (h) The treatment history entry:
                    // "MMM dd, yyyy - Service name (Staff full name)".
                    string staffName = Db.Get<string>(Db.Scalar(connection, transaction,
                        "SELECT full_name FROM Users WHERE user_id = @user_id",
                        Db.P("@user_id", technicianId)), "-");

                    treatmentLines.Add(appointmentDate.ToString("MMM dd, yyyy") + " - " +
                        Db.Get<string>(info["service_name"]) + " (" + staffName + ")");
                }

                if (treatmentLines.Count > 0)
                {
                    string existing = Db.Get<string>(Db.Scalar(connection, transaction,
                        "SELECT treatment_history FROM Clients WHERE client_id = @client_id",
                        Db.P("@client_id", clientId)));

                    string addition = string.Join(Environment.NewLine, treatmentLines.ToArray());
                    string combined = string.IsNullOrWhiteSpace(existing)
                        ? addition
                        : existing.TrimEnd() + Environment.NewLine + addition;

                    Db.Execute(connection, transaction,
                        "UPDATE Clients SET treatment_history = @treatment_history, updated_at = GETDATE() " +
                        "WHERE client_id = @client_id",
                        Db.P("@treatment_history", combined),
                        Db.P("@client_id", clientId));
                }

                // (i) The audit row of the status change.
                Db.Execute(connection, transaction,
@"INSERT INTO AppointmentHistory (appointment_id, changed_by, change_type, old_status, new_status, reason)
VALUES (@appointment_id, @changed_by, 'Status Change', @old_status, 'Completed', @reason)",
                    Db.P("@appointment_id", appointmentId),
                    Db.P("@changed_by", userId),
                    Db.P("@old_status", oldStatus),
                    Db.P("@reason", "Paid out at the counter (" +
                        (balance > 0m ? paymentMethod + ", " + Money(balance) : "nothing left to pay") + ")."));
            });

            // (j) The activity log. It never throws, so a failure here cannot undo the checkout.
            ActivityRepository.Log(userId, "Checkout", "Billing",
                "Appointment #" + appointmentId + " completed, bill #" + billingId +
                (balance > 0m ? ", " + paymentMethod + " " + Money(balance) : ", nothing left to pay"));

            return billingId;
        }

        // ---------------------------------------------------------------------
        // PRIVATE HELPERS
        // ---------------------------------------------------------------------

        /// <summary>The service names of every appointment of one day (for the queue grid).</summary>
        private static Dictionary<int, string> NamesForDate(DateTime date)
        {
            Dictionary<int, string> values = new Dictionary<int, string>();

            DataTable table = Db.Query(
@"SELECT asv.appointment_id,
         s.service_name + CASE WHEN asv.quantity > 1
                               THEN ' x' + CAST(asv.quantity AS varchar(10)) ELSE '' END AS name
FROM AppointmentServices asv
INNER JOIN Services s ON s.service_id = asv.service_id
INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
WHERE a.appointment_date = @appointment_date AND asv.status <> 'Cancelled'
ORDER BY asv.appointment_service_id",
                Db.P("@appointment_date", date.Date));

            Merge(values, table);
            return values;
        }

        /// <summary>
        /// The service names (staff = false) or technician names (staff = true) of the appointments
        /// listed in <paramref name="rows"/>. One query for the whole list instead of one per row.
        /// </summary>
        private static Dictionary<int, string> NamesForRows(DataTable rows, string idColumn, bool staff)
        {
            Dictionary<int, string> values = new Dictionary<int, string>();
            if (rows == null || rows.Rows.Count == 0) return values;

            List<int> ids = new List<int>();
            foreach (DataRow row in rows.Rows)
            {
                int id = Db.Get<int>(row[idColumn]);
                if (id > 0 && !ids.Contains(id)) ids.Add(id);
            }

            if (ids.Count == 0) return values;

            List<SqlParameter> parameters = new List<SqlParameter>();
            string[] placeholders = new string[ids.Count];

            for (int i = 0; i < ids.Count; i++)
            {
                placeholders[i] = "@id" + i;
                parameters.Add(Db.P(placeholders[i], ids[i]));
            }

            string inList = string.Join(", ", placeholders);

            string sql = staff
                ? "SELECT ast.appointment_id, u.full_name AS name " +
                  "FROM AppointmentStaff ast " +
                  "INNER JOIN Users u ON u.user_id = ast.user_id " +
                  "WHERE ast.status <> 'Reassigned' AND ast.appointment_id IN (" + inList + ") " +
                  "ORDER BY ast.appointment_staff_id"
                : "SELECT asv.appointment_id, " +
                  "       s.service_name + CASE WHEN asv.quantity > 1 " +
                  "                             THEN ' x' + CAST(asv.quantity AS varchar(10)) ELSE '' END AS name " +
                  "FROM AppointmentServices asv " +
                  "INNER JOIN Services s ON s.service_id = asv.service_id " +
                  "WHERE asv.status <> 'Cancelled' AND asv.appointment_id IN (" + inList + ") " +
                  "ORDER BY asv.appointment_service_id";

            Merge(values, Db.Query(sql, parameters.ToArray()));
            return values;
        }

        /// <summary>Turns "appointment_id + name" rows into one comma separated text per appointment.</summary>
        private static void Merge(Dictionary<int, string> values, DataTable table)
        {
            if (table == null) return;

            foreach (DataRow row in table.Rows)
            {
                int appointmentId = Db.Get<int>(row["appointment_id"]);
                string name = Db.Get<string>(row["name"]);
                if (string.IsNullOrEmpty(name)) continue;

                string existing;
                if (values.TryGetValue(appointmentId, out existing))
                {
                    values[appointmentId] = existing + ", " + name;
                }
                else
                {
                    values[appointmentId] = name;
                }
            }
        }

        /// <summary>
        /// The lines of an appointment in the shape the discount formula wants
        /// (service_id + amount = price x quantity). Cancelled lines are not paid for.
        /// </summary>
        private static DataTable PromoLines(int appointmentId)
        {
            DataTable table = new DataTable();
            table.Columns.Add("service_id", typeof(int));
            table.Columns.Add("amount", typeof(decimal));

            DataTable lines = Db.Query(
                "SELECT service_id, price, quantity FROM AppointmentServices " +
                "WHERE appointment_id = @appointment_id AND status <> 'Cancelled' " +
                "ORDER BY appointment_service_id",
                Db.P("@appointment_id", appointmentId));

            foreach (DataRow row in lines.Rows)
            {
                int quantity = Db.Get<int>(row["quantity"], 1);
                if (quantity < 1) quantity = 1;

                table.Rows.Add(Db.Get<int>(row["service_id"]), Db.Get<decimal>(row["price"]) * quantity);
            }

            return table;
        }

        /// <summary>True when the payment method needs a reference number and a verified tick.</summary>
        private static bool NeedsReference(string paymentMethod)
        {
            return string.Equals(paymentMethod, "E-Wallet", StringComparison.OrdinalIgnoreCase)
                || string.Equals(paymentMethod, "Bank Transfer", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A time column read back safely (the provider may hand over a TimeSpan).</summary>
        private static TimeSpan ReadTime(object value)
        {
            if (value == null || value == DBNull.Value) return TimeSpan.Zero;
            if (value is TimeSpan) return (TimeSpan)value;
            if (value is DateTime) return ((DateTime)value).TimeOfDay;

            TimeSpan parsed;
            if (TimeSpan.TryParse(value.ToString(), out parsed)) return parsed;
            return TimeSpan.Zero;
        }

        /// <summary>"10:00 AM" for a time value, so every line reads the same way.</summary>
        private static string Clock(TimeSpan value)
        {
            return DateTime.Today.Add(value).ToString("h:mm tt");
        }

        /// <summary>Money in the project format: peso sign + #,##0.00.</summary>
        private static string Money(decimal amount)
        {
            return amount.ToString(MoneyFormat);
        }
    }
}
