using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    /// <summary>
    /// Role-aware dashboard.
    /// Front Desk receives the operational calendar and daily appointment view.
    /// Admin receives a management dashboard focused on cash collection, receivables,
    /// clients/packages and monthly service performance.
    /// </summary>
    public partial class ucDashboard : UserControl
    {
        private DateTime _selectedDay = DateTime.Today;
        private Timer _refreshTimer;

        // Runtime-only Admin dashboard controls. The Front Desk keeps the Designer calendar.
        private DataGridView _dgvAdminTopServices;
        private DataGridView _dgvAdminStatus;
        private DataGridView _dgvAdminOutstanding;
        private Label _lblAdminPeriod;

        public ucDashboard()
        {
            InitializeComponent();
        }

        private void ucDashboard_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            StyleControls();
            LoadIcons();
            ApplyRoleLayout();
            if (!Session.IsAdmin) HookCalendar();

            RefreshAll(true);
            StartRefreshTimer();
        }

        private void StyleControls()
        {
            Theme.StyleGrid(dgvToday);
            Theme.StyleGrid(dgvDay);

            picCardToday.SizeMode = PictureBoxSizeMode.CenterImage;
            picCardRemaining.SizeMode = PictureBoxSizeMode.CenterImage;
            picCardCompleted.SizeMode = PictureBoxSizeMode.CenterImage;
            picCardSales.SizeMode = PictureBoxSizeMode.CenterImage;
            picCardPackages.SizeMode = PictureBoxSizeMode.CenterImage;
        }

        private void LoadIcons()
        {
            if (Session.IsAdmin)
            {
                picCardToday.Image = IconHelper.Load("BillingIcon", 30);
                picCardRemaining.Image = IconHelper.Load("ReportIcon", 30);
                picCardCompleted.Image = IconHelper.Load("ClockIcon", 30);
                picCardSales.Image = IconHelper.Load("PeopleIcon", 30);
                picCardPackages.Image = IconHelper.Load("DiscountIcon", 30);
                return;
            }

            picCardToday.Image = IconHelper.Load("CalendarDarkIcon", 30);
            picCardRemaining.Image = IconHelper.Load("ClockIcon", 30);
            picCardCompleted.Image = IconHelper.Load("CheckIcon", 30);
            picCardSales.Image = IconHelper.Load("BillingIcon", 30);
            picCardPackages.Image = IconHelper.Load("BillingIcon", 30);
        }

        /// <summary>
        /// Admin and Front Desk intentionally get different dashboards. The calendar is an
        /// operational scheduling tool, so it stays with Front Desk. Admin sees management KPIs.
        /// </summary>
        private void ApplyRoleLayout()
        {
            if (Session.IsAdmin)
            {
                BuildAdminDashboard();
                return;
            }

            lblCardTodayTitle.Text = "Today's Appointments";
            lblCardRemainingTitle.Text = "Upcoming Appointments";
            lblCardCompletedTitle.Text = "Completed Today";
            lblCardPackagesTitle.Text = "Pending Payments";

            pnlCardSales.Visible = false;
            tlpKpi.ColumnStyles[3] = new ColumnStyle(SizeType.Absolute, 0F);
            tlpKpi.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 25F);
            tlpKpi.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 25F);
            tlpKpi.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 25F);
            tlpKpi.ColumnStyles[4] = new ColumnStyle(SizeType.Percent, 25F);
        }

        private void BuildAdminDashboard()
        {
            lblCardTodayTitle.Text = "Today Revenue";
            lblCardRemainingTitle.Text = "Month Revenue";
            lblCardCompletedTitle.Text = "Outstanding Balance";
            lblCardSalesTitle.Text = "Active Clients";
            lblCardPackagesTitle.Text = "Active Promotions";

            // Replace the calendar body only for Admin. The KPI strip above remains shared.
            tlpBody.SuspendLayout();
            tlpBody.Controls.Clear();
            tlpBody.ColumnStyles.Clear();
            tlpBody.RowStyles.Clear();
            tlpBody.ColumnCount = 1;
            tlpBody.RowCount = 2;
            tlpBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tlpBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            tlpBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tlpBody.Padding = new Padding(0, 12, 0, 0);

            Panel heading = new Panel();
            heading.Dock = DockStyle.Fill;
            heading.BackColor = Theme.AppBack;
            heading.Padding = new Padding(2, 2, 0, 4);

            Label title = new Label();
            title.AutoSize = true;
            title.Text = "Management Overview";
            title.Font = new Font("Segoe UI Semibold", 14F);
            title.ForeColor = Theme.TextDark;
            title.Location = new Point(0, 1);
            heading.Controls.Add(title);

            _lblAdminPeriod = new Label();
            _lblAdminPeriod.AutoSize = true;
            _lblAdminPeriod.Font = new Font("Segoe UI", 9F);
            _lblAdminPeriod.ForeColor = Theme.TextMuted;
            _lblAdminPeriod.Location = new Point(210, 5);
            heading.Controls.Add(_lblAdminPeriod);
            tlpBody.Controls.Add(heading, 0, 0);

            TableLayoutPanel content = new TableLayoutPanel();
            content.Dock = DockStyle.Fill;
            content.Margin = Padding.Empty;
            content.Padding = Padding.Empty;
            content.ColumnCount = 2;
            content.RowCount = 2;
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56F));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 42F));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 58F));

            Panel topServices = MakeAdminSection("Top Services — This Month", out _dgvAdminTopServices);
            topServices.Margin = new Padding(0, 0, 10, 0);
            content.Controls.Add(topServices, 0, 0);
            content.SetRowSpan(topServices, 2);

            Panel status = MakeAdminSection("Appointment Status — This Month", out _dgvAdminStatus);
            status.Margin = new Padding(0, 0, 0, 10);
            content.Controls.Add(status, 1, 0);

            Panel outstanding = MakeAdminSection("Outstanding Billing — Action Required", out _dgvAdminOutstanding);
            outstanding.Margin = Padding.Empty;
            content.Controls.Add(outstanding, 1, 1);
            _dgvAdminOutstanding.CellDoubleClick += dgvAdminOutstanding_CellDoubleClick;

            tlpBody.Controls.Add(content, 0, 1);
            tlpBody.ResumeLayout();
        }

        private static Panel MakeAdminSection(string titleText, out DataGridView grid)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Surface;
            card.BorderStyle = BorderStyle.FixedSingle;
            card.Padding = new Padding(12, 10, 12, 12);

            Label title = new Label();
            title.Dock = DockStyle.Top;
            title.Height = 32;
            title.Text = titleText;
            title.Font = new Font("Segoe UI Semibold", 11F);
            title.ForeColor = Theme.TextDark;
            title.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(title);

            grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.AutoGenerateColumns = true;
            grid.Margin = Padding.Empty;
            Theme.StyleGrid(grid);
            card.Controls.Add(grid);
            grid.BringToFront();
            return card;
        }

        private void HookCalendar()
        {
            calMonth.DaySelected += calMonth_DaySelected;
            calMonth.DayOpened += calMonth_DayOpened;
            calMonth.AppointmentOpened += calMonth_AppointmentOpened;
            calMonth.MonthChanged += calMonth_MonthChanged;
        }

        private void RefreshAll(bool showErrors)
        {
            // Dashboard is a live view. Settle fully paid services whose scheduled end time
            // has passed before calculating statuses and KPI counts.
            try { BillingRepository.SyncAutomaticPaidServiceCompletion(); }
            catch { if (showErrors) { } }
            DateTime today = DateTime.Today;

            try
            {
                if (Session.IsAdmin)
                {
                    ShowAdminDashboard(today);
                    return;
                }

                ShowStaffCards(today);
                ShowTodayGrid(today);
                ShowMonth(calMonth.VisibleMonth);

                if (calMonth.SelectedDate.HasValue)
                    ShowSelectedDay(calMonth.SelectedDate.Value);
            }
            catch (Exception ex)
            {
                if (showErrors) Messages.DbError(ex);
            }
        }

        private void ShowStaffCards(DateTime today)
        {
            DataRow stats = ReportRepository.GetDashboardStats(today, false);
            lblCardTodayValue.Text = Db.Get<int>(stats["today_total"]).ToString();
            lblCardRemainingValue.Text = Db.Get<int>(stats["upcoming"]).ToString();
            lblCardCompletedValue.Text = Db.Get<int>(stats["completed"]).ToString();
            lblCardPackagesValue.Text = Db.Get<int>(stats["pending_payments"]).ToString();
        }

        private void ShowAdminDashboard(DateTime today)
        {
            DataRow stats = ReportRepository.GetAdminDashboardStats(today);
            lblCardTodayValue.Text = Money(Db.Get<decimal>(stats["today_revenue"]));
            lblCardRemainingValue.Text = Money(Db.Get<decimal>(stats["month_revenue"]));
            lblCardCompletedValue.Text = Money(Db.Get<decimal>(stats["outstanding_balance"]));
            lblCardSalesValue.Text = Db.Get<int>(stats["active_clients"]).ToString();
            lblCardPackagesValue.Text = Db.Get<int>(stats["active_promotions"]).ToString();

            DateTime monthStart = new DateTime(today.Year, today.Month, 1);
            if (_lblAdminPeriod != null)
                _lblAdminPeriod.Text = today.ToString("MMMM yyyy") + " • refreshed " + DateTime.Now.ToString("h:mm tt");

            if (_dgvAdminTopServices != null)
            {
                _dgvAdminTopServices.DataSource = ReportRepository.GetTopServices(monthStart, today, 10);
                FormatTopServicesGrid(_dgvAdminTopServices);
            }

            if (_dgvAdminStatus != null)
            {
                _dgvAdminStatus.DataSource = ReportRepository.GetAppointmentStatusCounts(monthStart, today);
                FormatStatusGrid(_dgvAdminStatus);
            }

            if (_dgvAdminOutstanding != null)
            {
                _dgvAdminOutstanding.DataSource = ReportRepository.GetOutstandingBilling(12);
                FormatOutstandingGrid(_dgvAdminOutstanding);
            }
        }

        private static void FormatTopServicesGrid(DataGridView grid)
        {
            SetHeader(grid, "rank_no", "#");
            SetHeader(grid, "service_name", "Service");
            SetHeader(grid, "category_name", "Category");
            SetHeader(grid, "times_availed", "Availed");
            SetHeader(grid, "revenue", "Revenue");
            SetMoneyColumn(grid, "revenue");
            SetColumnWidth(grid, "rank_no", 42);
            SetColumnWidth(grid, "times_availed", 70);
        }

        private static void FormatStatusGrid(DataGridView grid)
        {
            SetHeader(grid, "status_label", "Status");
            SetHeader(grid, "total", "Count");
            SetColumnWidth(grid, "total", 78);
        }

        private static void FormatOutstandingGrid(DataGridView grid)
        {
            if (grid.Columns["appointment_id"] != null) grid.Columns["appointment_id"].Visible = false;
            SetHeader(grid, "client_name", "Client");
            SetHeader(grid, "appointment_date", "Date");
            SetHeader(grid, "total_amount", "Total");
            SetHeader(grid, "paid_amount", "Paid");
            SetHeader(grid, "balance_due", "Balance");
            SetHeader(grid, "payment_status", "Status");
            SetMoneyColumn(grid, "total_amount");
            SetMoneyColumn(grid, "paid_amount");
            SetMoneyColumn(grid, "balance_due");
            if (grid.Columns["appointment_date"] != null)
                grid.Columns["appointment_date"].DefaultCellStyle.Format = "MMM dd, yyyy";
        }

        private static void SetHeader(DataGridView grid, string columnName, string header)
        {
            if (grid.Columns[columnName] != null) grid.Columns[columnName].HeaderText = header;
        }

        private static void SetMoneyColumn(DataGridView grid, string columnName)
        {
            if (grid.Columns[columnName] == null) return;
            grid.Columns[columnName].DefaultCellStyle.Format = "₱#,##0.00";
            grid.Columns[columnName].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        }

        private static void SetColumnWidth(DataGridView grid, string columnName, int width)
        {
            if (grid.Columns[columnName] == null) return;
            grid.Columns[columnName].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            grid.Columns[columnName].Width = width;
        }

        private void dgvAdminOutstanding_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || _dgvAdminOutstanding == null) return;
            DataRowView view = _dgvAdminOutstanding.Rows[e.RowIndex].DataBoundItem as DataRowView;
            if (view == null) return;
            int appointmentId = Db.Get<int>(view["appointment_id"]);
            if (appointmentId <= 0) return;

            MainForm main = FindForm() as MainForm;
            if (main != null) main.OpenBilling(appointmentId);
        }

        private void ShowTodayGrid(DateTime today)
        {
            DataTable schedule = AppointmentRepository.GetScheduleByDate(today);
            dgvToday.DataSource = schedule;
            lblTodayHeading.Text = "Today - " + today.ToString("MMM dd, yyyy") +
                " (" + ScheduleSummary(schedule) + ")";
        }

        private void ShowMonth(DateTime month)
        {
            DataTable appointments = AppointmentRepository.GetMonthAppointments(month.Year, month.Month);
            calMonth.LoadMonth(month, appointments);
        }

        private void calMonth_DaySelected(DateTime date)
        {
            ShowSelectedDay(date);
            tabSide.SelectedTab = tabDay;
        }

        private void calMonth_DayOpened(DateTime date)
        {
            OpenAppointmentsPage(date);
        }

        private void calMonth_AppointmentOpened(int appointmentId)
        {
            DateTime date = DateOfAppointment(appointmentId);
            if (date == DateTime.MinValue) return;
            OpenAppointmentsPage(date);
        }

        private void calMonth_MonthChanged(DateTime month)
        {
            try { ShowMonth(month); }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void ShowSelectedDay(DateTime date)
        {
            DataTable schedule;
            try
            {
                schedule = AppointmentRepository.GetScheduleByDate(date);
                dgvDay.DataSource = schedule;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            _selectedDay = date.Date;
            lblDayHeading.Text = date.ToString("MMMM dd, yyyy") + " - " + ScheduleSummary(schedule);
        }

        /// <summary>
        /// The Dashboard shows one row per SERVICE, but a client may have several services under
        /// one appointment. Keep both numbers visible so the staff does not mistake two service
        /// rows for two separate bookings.
        /// </summary>
        private static string ScheduleSummary(DataTable schedule)
        {
            if (schedule == null || schedule.Rows.Count == 0) return "0 appointments";

            int services = schedule.Rows.Count;
            int appointments = schedule.DefaultView.ToTable(true, "appointment_id").Rows.Count;

            string serviceWord = services == 1 ? "service" : "services";
            string appointmentWord = appointments == 1 ? "appointment" : "appointments";

            return services + " " + serviceWord + " / " +
                   appointments + " " + appointmentWord;
        }

        private void dgvToday_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;
            if (dgvToday.Columns[e.ColumnIndex].Name != "colTodayStatus") return;
            e.CellStyle.ForeColor = DashboardScheduleColor(e.Value.ToString());
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }

        private void dgvDay_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;
            string column = dgvDay.Columns[e.ColumnIndex].Name;
            if (column != "colDayPayment") return;

            string paymentStatus = e.Value.ToString();
            // A forfeited no-show deposit is still shown for audit/history, but the Dashboard
            // should not turn the schedule red because of it. Billing keeps its normal styling.
            e.CellStyle.ForeColor = string.Equals(paymentStatus, "Forfeited", StringComparison.OrdinalIgnoreCase)
                ? Theme.TextMuted
                : Theme.StatusColor(paymentStatus);
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }

        private static Color DashboardScheduleColor(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return Theme.TextMuted;

            switch (status.Trim().ToLowerInvariant())
            {
                case "upcoming":
                    return Theme.StatusUpcoming;
                case "ongoing":
                    return Theme.StatusOngoing;
                case "completed":
                    return Theme.StatusCompleted;
                case "rescheduled":
                    return Theme.StatusRescheduled;
                default:
                    return Theme.TextMuted;
            }
        }

        private void dgvDay_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            int appointmentId = AppointmentIdOf(dgvDay, e.RowIndex);
            if (appointmentId <= 0) return;
            calMonth_AppointmentOpened(appointmentId);
        }

        private void btnOpenInAppointments_Click(object sender, EventArgs e)
        {
            OpenAppointmentsPage(_selectedDay);
        }

        private void OpenAppointmentsPage(DateTime date)
        {
            MainForm main = FindForm() as MainForm;
            if (main == null) return;
            main.OpenAppointments(date);
        }

        private static DateTime DateOfAppointment(int appointmentId)
        {
            if (appointmentId <= 0) return DateTime.MinValue;
            try
            {
                DataRow row = AppointmentRepository.GetById(appointmentId);
                if (row == null) return DateTime.MinValue;
                return Db.Get<DateTime>(row["appointment_date"]).Date;
            }
            catch (Exception) { return DateTime.MinValue; }
        }

        private static int AppointmentIdOf(DataGridView grid, int rowIndex)
        {
            if (grid == null || rowIndex < 0 || rowIndex >= grid.Rows.Count) return 0;
            DataRowView view = grid.Rows[rowIndex].DataBoundItem as DataRowView;
            if (view == null) return 0;
            return Db.Get<int>(view["appointment_id"]);
        }

        private void StartRefreshTimer()
        {
            if (_refreshTimer != null) return;
            _refreshTimer = new Timer();
            _refreshTimer.Interval = 60000;
            _refreshTimer.Tick += RefreshTimer_Tick;
            _refreshTimer.Start();
            Disposed += Dashboard_Disposed;
        }

        private void Dashboard_Disposed(object sender, EventArgs e)
        {
            DisposeRefreshTimer();
        }

        private void RefreshTimer_Tick(object sender, EventArgs e)
        {
            RefreshAll(false);
        }

        private void DisposeRefreshTimer()
        {
            if (_refreshTimer == null) return;
            _refreshTimer.Stop();
            _refreshTimer.Tick -= RefreshTimer_Tick;
            _refreshTimer.Dispose();
            _refreshTimer = null;
        }

        private static string Money(decimal amount)
        {
            return "\u20B1" + amount.ToString("N2");
        }
    }
}
