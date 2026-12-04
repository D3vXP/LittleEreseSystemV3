using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using LittleEreseSystemV3.Controls;
using LittleEreseSystemV3.Data;

namespace LittleEreseSystemV3.Helpers
{
    /// <summary>
    /// A built-in health check, started with: LittleEreseSystemV3.exe --smoketest
    /// It builds every form and user control once and checks the database, so a broken
    /// designer file or a missing table is found before the owner clicks anything.
    /// It writes smoketest.log next to the exe and exits with code 0 (all good) or 1.
    /// It never shows a window on screen.
    /// </summary>
    internal static class SmokeTest
    {
        // The schema now has 18 tables (PromotionServices was added to link a promo to services).
        private const int ExpectedTables = 18;
        // The seed data has 77 services, but the owner adds more through the app, so only the
        // seeded minimum is checked (like the Users count below).
        private const int ExpectedMinServices = 77;
        private const int ExpectedMinUsers = 1;
        // The paper-aligned initial roster is seven individual staff plus the administrator.
        // Existing legitimate extra accounts may remain until the separate reset script runs.
        private const int ExpectedMinLoginAccounts = 8;
        private const int ExpectedMinActiveStaff = 7;

        private static readonly StringBuilder _log = new StringBuilder();
        private static int _passed;
        private static int _failed;
        private static int _skipped;

        /// <summary>
        /// Runs every check, prints the report and ends the process (0 = all passed, 1 = a failure).
        /// </summary>
        public static void Run()
        {
            Line("Little Erese's smoke test - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            // Bootstrap migrations (including the once-only seven-staff roster) before
            // repairing the default administrator login; no clients are seeded.
            try
            {
                DatabaseBootstrapper.EnsureDatabase();
                AccountProvisioner.EnsureAdminAccount();
                Line("Database/account setup: OK");
            }
            catch (Exception ex)
            {
                Line("Database/account setup: FAILED - " + ex.Message);
                Fail("Database/account setup", ex);
            }

            Line("");
            BuildEveryFormAndControl();

            Line("");
            CheckGridSelectionHelper();

            Line("");
            CheckDatabase();

            Line("");
            CheckAdminAndDemoCleanup();

            Line("");
            CheckSevenStaffRoster();

            Line("");
            CheckLogin();

            Line("");
            CheckRepositories();

            Line("");
            Line("SUMMARY: " + _passed + " passed, " + _failed + " failed, " + _skipped + " skipped");

            WriteLog();

            Environment.Exit(_failed == 0 ? 0 : 1);
        }

        /// <summary>
        /// Constructs every Form in LittleEreseSystemV3.Forms and every UserControl in
        /// LittleEreseSystemV3.Controls. Only constructing is tested (no Show), so nothing
        /// appears on screen. Controls without a public parameterless constructor are skipped.
        /// </summary>
        private static void BuildEveryFormAndControl()
        {
            List<Type> types = new List<Type>();

            foreach (Type type in typeof(SmokeTest).Assembly.GetTypes())
            {
                if (type.IsAbstract || type.IsInterface) continue;

                bool isForm = typeof(Form).IsAssignableFrom(type)
                    && type.Namespace == "LittleEreseSystemV3.Forms";
                bool isControl = typeof(UserControl).IsAssignableFrom(type)
                    && type.Namespace == "LittleEreseSystemV3.Controls";

                if (!isForm && !isControl) continue;

                if (type.GetConstructor(Type.EmptyTypes) == null)
                {
                    Skipped(type.Name);
                    continue;
                }

                types.Add(type);
            }

            // Alphabetical order keeps the log easy to compare between runs.
            types.Sort(delegate (Type a, Type b) { return string.CompareOrdinal(a.FullName, b.FullName); });

            foreach (Type type in types)
            {
                object instance = null;
                try
                {
                    instance = Activator.CreateInstance(type);
                    Pass(type.Name);
                }
                catch (Exception ex)
                {
                    Exception real = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    Fail(type.Name, real);
                }
                finally
                {
                    IDisposable disposable = instance as IDisposable;
                    if (disposable != null)
                    {
                        try { disposable.Dispose(); }
                        catch { /* a failed Dispose must not stop the smoke test */ }
                    }
                }
            }
        }


        /// <summary>Checks all seven paper-described employees were provisioned.</summary>
        private static void CheckSevenStaffRoster()
        {
            try
            {
                int matching = Convert.ToInt32(Db.Scalar(
                    "SELECT COUNT(*) FROM dbo.Users WHERE role='Staff' AND status='Active' " +
                    "AND can_login=1 AND is_technician=1 AND ((username IN " +
                    "('aesthetician1','aesthetician2','aesthetician3','aesthetician4') " +
                    "AND specialty='Aesthetician') OR (username IN ('massage1','massage2') " +
                    "AND specialty='Massage Therapist') OR (username='nurse' AND specialty='Nurse'))"));
                if (matching == 7) Pass("All 7 paper-aligned Staff logins are active");
                else Fail("Paper staff roster: expected 7 active profiles, found " + matching);
            }
            catch (Exception ex) { Fail("Paper staff roster", ex); }
        }

        /// <summary>
        /// Verifies the shared DataGridView selection helper does not confuse CurrentRow with a
        /// highlighted row after ClearSelection(). This protects Appointments, Billing, Clients,
        /// Services, Promotions and Staff screens from stale details/actions.
        /// </summary>

        /// <summary>Read-only verification of the admin lock and known demo cleanup.</summary>
        private static void CheckAdminAndDemoCleanup()
        {
            try
            {
                int enabled = Convert.ToInt32(Db.Scalar(
                    "SELECT COUNT(*) FROM sys.triggers WHERE name='TR_Users_ProtectAdministrators' " +
                    "AND parent_id=OBJECT_ID('dbo.Users') AND is_disabled=0"));
                if (enabled == 1) Pass("Administrator protection trigger is enabled");
                else Fail("Administrator protection trigger is missing or disabled");
            }
            catch (Exception ex) { Fail("Administrator protection trigger", ex); }

            try
            {
                int remaining = Convert.ToInt32(Db.Scalar(
                    "SELECT COUNT(*) FROM dbo.Clients WHERE " +
                    "(first_name LIKE 'Sample %' AND contact_number BETWEEN '09171234501' AND '09171234512') " +
                    "OR (first_name IN ('Sample Eliza','Sample Nico','Sample Mara') " +
                    "AND contact_number IN ('09179990001','09179990002','09179990003')) " +
                    "OR (contact_number IN ('09981110001','09981110002','09981110003') " +
                    "AND address LIKE 'Sample Process Address%')"));
                if (remaining == 0) Pass("Known fictional clients removed");
                else Fail("Known fictional clients remain: " + remaining);
            }
            catch (Exception ex) { Fail("Demo-client cleanup", ex); }
        }

        private static void CheckGridSelectionHelper()
        {
            try
            {
                using (DataGridView grid = new DataGridView())
                {
                    grid.AllowUserToAddRows = false;
                    grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
                    grid.MultiSelect = false;

                    DataGridViewTextBoxColumn id = new DataGridViewTextBoxColumn();
                    id.Name = "id";
                    id.Visible = false;
                    grid.Columns.Add(id);

                    DataGridViewTextBoxColumn name = new DataGridViewTextBoxColumn();
                    name.Name = "name";
                    name.Visible = true;
                    grid.Columns.Add(name);

                    grid.Rows.Add(101, "First");
                    grid.Rows.Add(202, "Second");
                    grid.CurrentCell = grid.Rows[0].Cells["name"];
                    grid.ClearSelection();

                    if (GridHelper.GetSelectedId(grid, "id") == 0)
                        Pass("GridHelper: ClearSelection means no selected id");
                    else
                        Fail("GridHelper: stale CurrentRow was treated as selected");

                    // Read-only detail panes intentionally follow CurrentRow even during the brief
                    // period where WinForms has not repopulated SelectedRows yet.
                    if (GridHelper.GetCurrentId(grid, "id") == 101)
                        Pass("GridHelper: CurrentRow id remains available for detail panes");
                    else
                        Fail("GridHelper: CurrentRow id was unavailable for detail panes");

                    if (GridHelper.SelectRowById(grid, "id", 202) &&
                        GridHelper.GetSelectedId(grid, "id") == 202)
                        Pass("GridHelper: selected row id follows highlighted row");
                    else
                        Fail("GridHelper: selected row id did not follow highlighted row");
                }
            }
            catch (Exception ex)
            {
                Fail("GridHelper selection checks", ex);
            }
        }

        /// <summary>Connection, expected table count and the seeded row counts.</summary>
        private static void CheckDatabase()
        {
            string error;
            if (Db.CanConnect(out error)) Pass("Db.CanConnect");
            else Fail("Db.CanConnect - " + error);

            CheckCount("Base tables", "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0", ExpectedTables);

            // Services grows while the owner uses the app, so only the minimum is checked.
            try
            {
                int services = Convert.ToInt32(Db.Scalar("SELECT COUNT(*) FROM Services"));
                if (services >= ExpectedMinServices) Pass("Services rows = " + services + " (expected at least " + ExpectedMinServices + ")");
                else Fail("Services rows = " + services + " (expected at least " + ExpectedMinServices + ")");
            }
            catch (Exception ex)
            {
                Fail("Services rows", ex);
            }

            // Users grows while the owner uses the app, so only the minimum is checked.
            try
            {
                int users = Convert.ToInt32(Db.Scalar("SELECT COUNT(*) FROM Users"));
                if (users >= ExpectedMinUsers) Pass("Users rows = " + users + " (expected at least " + ExpectedMinUsers + ")");
                else Fail("Users rows = " + users + " (expected at least " + ExpectedMinUsers + ")");
            }
            catch (Exception ex)
            {
                Fail("Users rows", ex);
            }
        }

        private static void CheckCount(string label, string sql, int expected)
        {
            try
            {
                int actual = Convert.ToInt32(Db.Scalar(sql));
                string message = label + " = " + actual + " (expected " + expected + ")";
                if (actual == expected) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The required administrator account is present and invalid identities are refused.</summary>
        private static void CheckLogin()
        {
            try
            {
                DataTable admin = Db.Query(
                    "SELECT user_id FROM Users WHERE LOWER(username) = 'admin' " +
                    "AND role = 'Admin' AND can_login = 1 AND status = 'Active'");
                if (admin.Rows.Count == 1) Pass("active System Administrator login exists");
                else Fail("active System Administrator login exists (got " + admin.Rows.Count + " rows)");
            }
            catch (Exception ex)
            {
                Fail("active System Administrator login exists", ex);
            }

            CheckAuthenticate("nonexistent login is refused", "__smoketest_missing_user__", "wrong-password", false);
        }

        private static void CheckAuthenticate(string label, string username, string password, bool expectRow)
        {
            try
            {
                DataRow row = UserRepository.Authenticate(username, password);
                bool gotRow = row != null;

                if (gotRow == expectRow) Pass(label);
                else Fail(label + " (got " + (gotRow ? "a row" : "null") + ")");
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>
        /// Read-only checks for the Service / Promotion repositories added with the Services and
        /// Promotions logic. Nothing is written or changed here.
        /// </summary>
        private static void CheckRepositories()
        {
            try
            {
                DataTable categories = ServiceRepository.GetCategories();
                string message = "ServiceRepository.GetCategories rows = " +
                    categories.Rows.Count + " (expected 10)";
                if (categories.Rows.Count == 10) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail("ServiceRepository.GetCategories", ex);
            }

            try
            {
                DataTable services = ServiceRepository.GetServices("", 0, "Active");
                string message = "ServiceRepository.GetServices(\"\", 0, \"Active\") rows = " +
                    services.Rows.Count + " (expected at least " + ExpectedMinServices + ")";
                if (services.Rows.Count >= ExpectedMinServices) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail("ServiceRepository.GetServices", ex);
            }

            try
            {
                DataTable promos = PromotionRepository.GetPromotions("", "All");
                Pass("PromotionRepository.GetPromotions(\"\", \"All\") rows = " + promos.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail("PromotionRepository.GetPromotions", ex);
            }

            // The three read-only Staff Accounts checks. Nothing is written or changed here.
            try
            {
                DataTable users = UserRepository.GetUsers("", "All");
                string message = "UserRepository.GetUsers(\"\", \"All\") rows = " +
                    users.Rows.Count + " (expected at least " + ExpectedMinLoginAccounts + ")";
                if (users.Rows.Count >= ExpectedMinLoginAccounts) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail("UserRepository.GetUsers", ex);
            }

            try
            {
                int admins = UserRepository.CountActiveAdmins();
                string message = "UserRepository.CountActiveAdmins() = " + admins + " (expected at least 1)";
                if (admins >= 1) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail("UserRepository.CountActiveAdmins", ex);
            }

            try
            {
                DataTable staff = UserRepository.GetActiveStaff();
                string message = "UserRepository.GetActiveStaff() rows = " +
                    staff.Rows.Count + " (expected at least " + ExpectedMinActiveStaff + ")";
                if (staff.Rows.Count >= ExpectedMinActiveStaff) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail("UserRepository.GetActiveStaff", ex);
            }

            // The three read-only promotion-to-services checks. Nothing is written or changed here.
            CheckComputeDiscount("Percentage", 15m, 1000m, 150.00m);
            CheckComputeDiscount("Fixed", 500m, 300m, 300.00m);
            CheckNoServiceLinks();

            // The three read-only Clients checks (Step 14). Nothing is written or changed here.
            CheckClientSearch();
            CheckClientCombo();
            CheckEmptyPackageList();

            // The three read-only Appointment checks (Step 16). Nothing is written or changed here.
            CheckAppointmentDayList();
            CheckAppointmentDetailRoundTrip();
            CheckTimeSlots();
            CheckBookingWithoutClient();

            // The three read-only Billing checks (Step 18). Nothing is written or changed here.
            CheckBillingQueue();
            CheckBillingDetailRoundTrip();
            CheckBillingTransactions();
            CheckBillingHeaderWithoutBill();

            // The three read-only Commission / Report checks (Step 20). Nothing is written here.
            CheckCommissionSummary();
            CheckReportSalesByCategory();
            CheckReportAppointmentStatusCounts();

            // The three read-only Dashboard checks (Step 22). Nothing is written here.
            CheckMonthAppointments();
            CheckDashboardStats();
            CheckCalendarCells();

            // The three read-only Activity Log / File Maintenance checks (Step 26).
            // Nothing is written, and a backup or a restore is NEVER run here.
            CheckActivityLog();
            CheckMaintenanceTableCounts();
            CheckMaintenanceDatabaseInfo();

            // Read-only consistency checks that are valid even when the owner starts with an empty database.
            CheckCleanDataConsistency();
        }

        /// <summary>
        /// Read-only consistency checks that remain valid on a clean database and after real records
        /// are added later. No minimum amount of sample/demo data is required.
        /// </summary>
        private static void CheckCleanDataConsistency()
        {
            CheckScalarZero("Data consistency: no Billing row has balance_due < 0",
                "SELECT COUNT(*) FROM Billing WHERE balance_due < 0");

            CheckScalarZero("Data consistency: every ClientPackages row has 0 <= sessions_completed <= total_sessions",
                "SELECT COUNT(*) FROM ClientPackages " +
                "WHERE sessions_completed < 0 OR sessions_completed > total_sessions");

            CheckScalarZero("Data consistency: no non-cancelled appointment ends after 10:00 PM",
                "SELECT COUNT(*) FROM Appointments " +
                "WHERE status <> 'Cancelled' AND end_time > CAST('22:00:00' AS time)");

            CheckScalarZero("Data consistency: every Billing.total_amount = subtotal - discount_amount",
                "SELECT COUNT(*) FROM Billing " +
                "WHERE total_amount <> subtotal - discount_amount");
        }

        /// <summary>PASS when the query returns exactly 0 (the rule holds everywhere).</summary>
        private static void CheckScalarZero(string label, string sql)
        {
            try
            {
                int count = Convert.ToInt32(Db.Scalar(sql));
                string message = label + " (got " + count + " bad rows)";

                if (count == 0) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>PASS when the query returns at least <paramref name="minimum"/>.</summary>
        private static void CheckScalarAtLeast(string label, int minimum, string sql)
        {
            try
            {
                int count = Convert.ToInt32(Db.Scalar(sql));
                string message = label + count + " (expected at least " + minimum + ")";

                if (count >= minimum) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>GetLog for the last 7 days must run and come back with the columns the grid needs.</summary>
        private static void CheckActivityLog()
        {
            const string label = "ActivityRepository.GetLog(last 7 days)";
            try
            {
                DataTable log = ActivityRepository.GetLog(DateTime.Today.AddDays(-7), DateTime.Today, 0, "All", "");

                // The grid binds by name, so a renamed alias would show empty cells instead of failing.
                bool hasColumns = log.Columns.Contains("log_id")
                    && log.Columns.Contains("logged_at")
                    && log.Columns.Contains("full_name")
                    && log.Columns.Contains("action")
                    && log.Columns.Contains("module")
                    && log.Columns.Contains("description");

                string message = label + " rows = " + log.Rows.Count + " (6 columns)";
                if (hasColumns) Pass(message);
                else Fail(message + " - a column is missing");
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The schema script says 18 tables, and sys.tables must agree.</summary>
        private static void CheckMaintenanceTableCounts()
        {
            string label = "MaintenanceRepository.GetTableCounts returns " + ExpectedTables + " tables";
            try
            {
                DataTable counts = MaintenanceRepository.GetTableCounts();
                string message = label + " (got " + counts.Rows.Count + ")";
                if (counts.Rows.Count == ExpectedTables) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The System information card needs one row with the three values.</summary>
        private static void CheckMaintenanceDatabaseInfo()
        {
            const string label = "MaintenanceRepository.GetDatabaseInfo returns a row";
            try
            {
                DataRow info = MaintenanceRepository.GetDatabaseInfo();
                if (info != null) Pass(label);
                else Fail(label + " (no row)");
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>When an appointment exists, its grid id must open the same detail record.</summary>
        private static void CheckAppointmentDetailRoundTrip()
        {
            const string label = "Appointment detail round-trip";
            try
            {
                object value = Db.Scalar("SELECT TOP 1 appointment_id FROM Appointments ORDER BY appointment_id DESC");
                if (value == null || value == DBNull.Value)
                {
                    Skipped(label + " (no appointments)");
                    return;
                }

                int appointmentId = Convert.ToInt32(value);
                DataRow row = AppointmentRepository.GetById(appointmentId);
                if (row != null && Db.Get<int>(row["appointment_id"]) == appointmentId)
                    Pass(label + " #" + appointmentId);
                else
                    Fail(label + " #" + appointmentId + " did not load");
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>When a bill exists, its appointment id must open the Billing detail header.</summary>
        private static void CheckBillingDetailRoundTrip()
        {
            const string label = "Billing detail round-trip";
            try
            {
                object value = Db.Scalar("SELECT TOP 1 appointment_id FROM Billing ORDER BY billing_id DESC");
                if (value == null || value == DBNull.Value)
                {
                    Skipped(label + " (no bills)");
                    return;
                }

                int appointmentId = Convert.ToInt32(value);
                DataRow row = BillingRepository.GetBillHeader(appointmentId);
                if (row != null && Db.Get<int>(row["appointment_id"]) == appointmentId)
                    Pass(label + " appointment #" + appointmentId);
                else
                    Fail(label + " appointment #" + appointmentId + " did not load");
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>GetQueue(today) must list a day (usually empty) without an error.</summary>
        private static void CheckBillingQueue()
        {
            const string label = "BillingRepository.GetQueue(today)";
            try
            {
                DataTable queue = BillingRepository.GetQueue(DateTime.Today);
                Pass(label + " rows = " + queue.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The Transactions tab starts on the current month.</summary>
        private static void CheckBillingTransactions()
        {
            const string label = "BillingRepository.GetTransactions(first day of month, today, \"\", \"All\")";
            try
            {
                DateTime from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                DataTable payments = BillingRepository.GetTransactions(from, DateTime.Today, "", "All");
                Pass(label + " rows = " + payments.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>An appointment id that does not exist has no bill, and that must not throw.</summary>
        private static void CheckBillingHeaderWithoutBill()
        {
            const string label = "BillingRepository.GetBillHeader(0) returns no row";
            try
            {
                DataRow header = BillingRepository.GetBillHeader(0);
                if (header == null) Pass(label);
                else Fail(label + " (got a row)");
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The Commissions page opens on this month; the query must run without an error.</summary>
        private static void CheckCommissionSummary()
        {
            const string label = "CommissionRepository.GetSummary(this month, all staff, all payouts)";
            try
            {
                DateTime from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                DataTable summary = CommissionRepository.GetSummary(from, DateTime.Today, 0, "All");
                Pass(label + " rows = " + summary.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The Sales tab of the Reports page.</summary>
        private static void CheckReportSalesByCategory()
        {
            const string label = "ReportRepository.GetSalesByCategory(this month)";
            try
            {
                DateTime from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                DataTable sales = ReportRepository.GetSalesByCategory(from, DateTime.Today);
                Pass(label + " rows = " + sales.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>
        /// The Appointments tab always shows the same seven rows (zeros included), so the grid never
        /// looks broken on a quiet month.
        /// </summary>
        private static void CheckReportAppointmentStatusCounts()
        {
            const string label = "ReportRepository.GetAppointmentStatusCounts(this month) returns 7 rows";
            try
            {
                DateTime from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                DataTable counts = ReportRepository.GetAppointmentStatusCounts(from, DateTime.Today);
                string message = label + " (got " + counts.Rows.Count + ")";

                if (counts.Rows.Count == 7) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The month query of the Dashboard calendar must run for the current month.</summary>
        private static void CheckMonthAppointments()
        {
            const string label = "AppointmentRepository.GetMonthAppointments(this month)";
            try
            {
                DataTable month = AppointmentRepository.GetMonthAppointments(DateTime.Today.Year, DateTime.Today.Month);
                Pass(label + " rows = " + month.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The five KPI numbers must come back as one row.</summary>
        private static void CheckDashboardStats()
        {
            const string label = "ReportRepository.GetDashboardStats(today, true) returns one row";
            try
            {
                DataRow stats = ReportRepository.GetDashboardStats(DateTime.Today, true);

                if (stats == null) Fail(label + " (no row)");
                else Pass(label);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>
        /// An empty month must still fill the calendar with its 42 day cells. The cells are built
        /// in code (the "items generated from data" exception), so this is the check that they
        /// really are created without a parent window.
        /// </summary>
        private static void CheckCalendarCells()
        {
            const string label = "ucCalendarMonth.LoadMonth(empty table) builds 42 cells";
            try
            {
                DataTable empty = AppointmentRepository.GetMonthAppointments(DateTime.Today.Year, DateTime.Today.Month).Clone();

                using (ucCalendarMonth calendar = new ucCalendarMonth())
                {
                    calendar.LoadMonth(DateTime.Today, empty);

                    int cells = CountCells(calendar);

                    if (cells == 42) Pass(label);
                    else Fail(label + " (got " + cells + ")");
                }
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>Counts the direct children of the day grid (the day cells themselves).</summary>
        private static int CountCells(ucCalendarMonth calendar)
        {
            TableLayoutPanel grid = FindGrid(calendar);
            return grid == null ? 0 : grid.Controls.Count;
        }

        /// <summary>The day grid is the table named tlpDays (the weekday strip is a table too).</summary>
        private static TableLayoutPanel FindGrid(ucCalendarMonth calendar)
        {
            foreach (Control child in calendar.Controls)
            {
                if (child is TableLayoutPanel && child.Name == "tlpDays") return child as TableLayoutPanel;
            }

            return null;
        }

        /// <summary>GetByDate must list a day (usually empty) without an error.</summary>
        private static void CheckAppointmentDayList()
        {
            const string label = "AppointmentRepository.GetByDate(today, \"All\", \"\")";
            try
            {
                DataTable day = AppointmentRepository.GetByDate(DateTime.Today, "All", "");
                Pass(label + " rows = " + day.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>Starts may be offered at one-minute intervals; closing time still limits a service's END.</summary>
        private static void CheckTimeSlots()
        {
            const string label = "AppointmentRepository.GetTimeSlots() supports 1-minute starts";
            try
            {
                List<TimeSpan> slots = AppointmentRepository.GetTimeSlots();
                string message = label + " (got " + slots.Count + ")";

                if (slots.Count == 720 && slots[0] == new TimeSpan(10, 0, 0) &&
                    slots[slots.Count - 1] == new TimeSpan(21, 59, 0) &&
                    slots[1] - slots[0] == TimeSpan.FromMinutes(1)) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>A booking without a client must be refused with a readable problem.</summary>
        private static void CheckBookingWithoutClient()
        {
            const string label = "AppointmentRepository.ValidateBooking without a client reports a problem";
            try
            {
                // An empty service list: the missing client and the missing services are both
                // reported, which is exactly what the desk sees on a fresh dialog.
                DataTable lines = new DataTable();
                lines.Columns.Add("service_id", typeof(int));
                lines.Columns.Add("quantity", typeof(int));
                lines.Columns.Add("price", typeof(decimal));
                lines.Columns.Add("duration_minutes", typeof(int));
                lines.Columns.Add("technician_id", typeof(int));

                List<string> problems = AppointmentRepository.ValidateBooking(0, 0,
                    DateTime.Today.AddDays(1), new TimeSpan(14, 0, 0), "Walk-in", lines, 0,
                    0m, "Cash", string.Empty, false);

                string message = label + " (got " + problems.Count + " problem(s))";

                if (problems.Count > 0) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>Search("", "All") must list the clients without an error.</summary>
        private static void CheckClientSearch()
        {
            const string label = "ClientRepository.Search(\"\", \"All\", \"All Active\")";
            try
            {
                DataTable clients = ClientRepository.Search("", "All", "All Active");
                Pass(label + " rows = " + clients.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The booking screen needs the client drop-down list.</summary>
        private static void CheckClientCombo()
        {
            const string label = "ClientRepository.GetForCombo()";
            try
            {
                DataTable clients = ClientRepository.GetForCombo();
                Pass(label + " rows = " + clients.Rows.Count);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>Client id 0 means "nothing selected", so the package list must be empty (not null).</summary>
        private static void CheckEmptyPackageList()
        {
            const string label = "ClientRepository.GetPackages(0) returns an empty table";
            try
            {
                DataTable packages = ClientRepository.GetPackages(0);
                if (packages != null && packages.Rows.Count == 0) Pass(label);
                else Fail(label + " (got " + (packages == null ? "null" : packages.Rows.Count + " rows") + ")");
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>The ONE discount formula lives in PromotionRepository.ComputeDiscount.</summary>
        private static void CheckComputeDiscount(string type, decimal value, decimal subtotal, decimal expected)
        {
            string label = "PromotionRepository.ComputeDiscount(\"" + type + "\", " +
                value.ToString("0.00") + ", " + subtotal.ToString("0.00") + ")";
            try
            {
                decimal actual = PromotionRepository.ComputeDiscount(type, value, subtotal);
                string message = label + " = " + actual.ToString("0.00") +
                    " (expected " + expected.ToString("0.00") + ")";
                if (actual == expected) Pass(message);
                else Fail(message);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        /// <summary>A new promotion (id 0) has no linked services, so the list must be empty.</summary>
        private static void CheckNoServiceLinks()
        {
            const string label = "PromotionRepository.GetServiceIds(0) returns an empty list";
            try
            {
                List<int> ids = PromotionRepository.GetServiceIds(0);
                if (ids != null && ids.Count == 0) Pass(label);
                else Fail(label + " (got " + (ids == null ? "null" : ids.Count + " ids") + ")");
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        private static void Pass(string name)
        {
            _passed++;
            Line("PASS " + name);
        }

        private static void Fail(string name)
        {
            _failed++;
            Line("FAIL " + name);
        }

        private static void Fail(string name, Exception ex)
        {
            _failed++;
            Line("FAIL " + name + " - " + ex.Message);

            string stack = ex.StackTrace ?? "";
            Line("     " + ex.GetType().Name + " at " + stack.Split('\n')[0].Trim());
        }

        private static void Skipped(string name)
        {
            _skipped++;
            Line("SKIPPED " + name + " (no public parameterless constructor)");
        }

        private static void Line(string text)
        {
            _log.AppendLine(text);
        }

        /// <summary>Overwrites smoketest.log on every run. Never throws (a missing log must not hide the result).</summary>
        private static void WriteLog()
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "smoketest.log");
                File.WriteAllText(path, _log.ToString());
            }
            catch
            {
                // The exit code still tells the caller whether the checks passed.
            }
        }
    }
}
