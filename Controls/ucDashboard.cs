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

        // Runtime Admin management cards share the Designer calendar with Front Desk.
        private DataGridView _dgvAdminTopServices;
        private DataGridView _dgvAdminStatus;
        private DataGridView _dgvAdminWalkInStatus;
        private bool _showCompletedOnSelectedDay;
        private DataGridView _dgvAdminOutstanding;
        private Label _lblAdminPeriod;
        private Label _lblAdminDayTitle;
        private DataGridView _dgvAdminDay;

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
            // The same live calendar works for both staff and administrators.
            HookCalendar();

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
                picCardPackages.Image = IconHelper.Load("ServicesIcon", 30);
                return;
            }

            picCardToday.Image = IconHelper.Load("CalendarDarkIcon", 30);
            picCardRemaining.Image = IconHelper.Load("ClockIcon", 30);
            picCardCompleted.Image = IconHelper.Load("CheckIcon", 30);
            picCardSales.Image = IconHelper.Load("BillingIcon", 30);
            picCardPackages.Image = IconHelper.Load("BillingIcon", 30);
        }

        /// <summary>
        /// Admin and Front Desk share an interactive calendar. Admin adds compact management
        /// metrics alongside it rather than hiding scheduling behind a separate window.
        /// </summary>
        private void ApplyRoleLayout()
        {
            if (Session.IsAdmin)
            {
                BuildAdminDashboard();
                return;
            }

            lblCardTodayTitle.Text = "Today's Active Visits";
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
            lblCardTodayTitle.Text = "Collected Today";
            lblCardRemainingTitle.Text = "Collected This Month";
            lblCardCompletedTitle.Text = "To Be Collected";
            lblCardSalesTitle.Text = "Active Clients";
            lblCardPackagesTitle.Text = "Active Promos";

            // Small KPI strip gives the appointment calendar more vertical space.
            tlpKpi.Height = 82;
            foreach (Label number in new[] { lblCardTodayValue, lblCardRemainingValue, lblCardCompletedValue,
                lblCardSalesValue, lblCardPackagesValue })
                number.Font = new Font("Segoe UI Semibold", 17F);
            foreach (Control card in new Control[] { pnlCardToday, pnlCardRemaining, pnlCardCompleted,
                pnlCardSales, pnlCardPackages }) card.Margin = new Padding(0, 0, 8, 0);

            tlpBody.SuspendLayout();
            tlpBody.Controls.Clear();
            tlpBody.ColumnStyles.Clear();
            tlpBody.RowStyles.Clear();
            tlpBody.ColumnCount = 1;
            tlpBody.RowCount = 2;
            tlpBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tlpBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            tlpBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tlpBody.Padding = new Padding(0, 8, 0, 0);

            Panel heading = new Panel { Dock = DockStyle.Fill, BackColor = Theme.AppBack };
            Label title = new Label { Text = "Dashboard  /  Service Calendar", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 13F), ForeColor = Theme.TextDark,
                Location = new Point(2, 5) };
            heading.Controls.Add(title);
            _lblAdminPeriod = new Label { AutoSize = true, Font = new Font("Segoe UI", 9F),
                ForeColor = Theme.TextMuted, Location = new Point(318, 10) };
            heading.Controls.Add(_lblAdminPeriod);
            tlpBody.Controls.Add(heading, 0, 0);

            // Calendar and selected-day appointments are always on the left, with the management
            // tables compressed into three useful cards on the right.
            TableLayoutPanel content = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62F));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tlpBody.Controls.Add(content, 0, 1);

            TableLayoutPanel left = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 10, 0) };
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 67F));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 33F));
            content.Controls.Add(left, 0, 0);

            Panel month = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface,
                BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(8, 6, 8, 6),
                Margin = new Padding(0, 0, 0, 8) };
            // An explicit two-row layout prevents the section title from covering the
            // previous/next/today month buttons on the embedded calendar.
            TableLayoutPanel monthLayout = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            monthLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            monthLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            monthLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Label monthTitle = new Label { Text = "Appointments & Walk-in Services  •  select a day to view both",
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI Semibold", 10F), ForeColor = Theme.TextDark };
            monthLayout.Controls.Add(monthTitle, 0, 0);
            calMonth.Dock = DockStyle.Fill;
            calMonth.Margin = Padding.Empty;
            monthLayout.Controls.Add(calMonth, 0, 1);
            month.Controls.Add(monthLayout);
            left.Controls.Add(month, 0, 0);

            Panel day = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface,
                BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(8, 6, 8, 8), Margin = Padding.Empty };
            _lblAdminDayTitle = new Label { Text = "Selected Day", Dock = DockStyle.Top,
                Height = 30, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI Semibold", 10F), ForeColor = Theme.TextDark };
            Button openDay = new Button { Text = "Open in Scheduling", Dock = DockStyle.Right, Width = 174 };
            Theme.StyleSecondaryButton(openDay);
            openDay.Click += delegate { OpenAppointmentsPage(_selectedDay); };
            Panel dayTop = new Panel { Dock = DockStyle.Top, Height = 32, BackColor = Theme.Surface };
            dayTop.Controls.Add(openDay);
            _lblAdminDayTitle.Dock = DockStyle.Fill;
            dayTop.Controls.Add(_lblAdminDayTitle);
            _lblAdminDayTitle.SendToBack();
            _dgvAdminDay = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true,
                AutoGenerateColumns = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect };
            Theme.StyleGrid(_dgvAdminDay);
            _dgvAdminDay.ScrollBars = ScrollBars.None;
            _dgvAdminDay.RowHeadersVisible = false;
            _dgvAdminDay.RowTemplate.Height = 23;
            _dgvAdminDay.AllowUserToResizeRows = false;
            _dgvAdminDay.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs e)
            { if (e.RowIndex >= 0) OpenAppointmentsPage(_selectedDay); };
            day.Controls.Add(_dgvAdminDay);
            day.Controls.Add(dayTop);
            dayTop.BringToFront();
            left.Controls.Add(day, 0, 1);

            TableLayoutPanel right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1,
                RowCount = 4, Margin = Padding.Empty };
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 22F));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 34F));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 16F));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 28F));
            content.Controls.Add(right, 1, 0);

            Panel topServices = MakeAdminSection("Top Services — This Month", out _dgvAdminTopServices);
            topServices.Margin = new Padding(0, 0, 0, 8);
            right.Controls.Add(topServices, 0, 0);
            Panel status = MakeAdminSection("Appointment Status — This Month", out _dgvAdminStatus);
            status.Margin = new Padding(0, 0, 0, 8);
            right.Controls.Add(status, 0, 1);
            Panel walkInStatus = MakeAdminSection("Walk-in Services Completed — This Month", out _dgvAdminWalkInStatus);
            walkInStatus.Margin = new Padding(0, 0, 0, 8);
            right.Controls.Add(walkInStatus, 0, 2);
            Panel remaining = MakeAdminSection("Amount Due — Action Required", out _dgvAdminOutstanding);
            remaining.Margin = Padding.Empty;
            right.Controls.Add(remaining, 0, 3);
            _dgvAdminOutstanding.CellDoubleClick += dgvAdminOutstanding_CellDoubleClick;

            tlpBody.ResumeLayout(true);
        }

        private static Panel MakeAdminSection(string titleText, out DataGridView grid)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Surface;
            card.BorderStyle = BorderStyle.FixedSingle;
            card.Padding = new Padding(10, 7, 10, 8);

            Label title = new Label();
            title.Dock = DockStyle.Top;
            title.Height = 30;
            title.Text = titleText;
            title.Font = new Font("Segoe UI Semibold", 10F);
            title.ForeColor = Theme.TextDark;
            title.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(title);

            grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.AutoGenerateColumns = true;
            grid.Margin = Padding.Empty;
            Theme.StyleGrid(grid);
            // Dashboard is a compact preview, not a second full-page report.
            // Display the first few rows without internal scrollbars; full data
            // remains available in the corresponding module.
            grid.ScrollBars = ScrollBars.None;
            grid.RowHeadersVisible = false;
            grid.RowTemplate.Height = 22;
            grid.ColumnHeadersHeight = 25;
            grid.AllowUserToResizeRows = false;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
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
            // Display recorded completion events only. Viewing a dashboard must never
            // complete a treatment just because its scheduled end time passed.
            DateTime today = DateTime.Today;

            try
            {
                if (Session.IsAdmin)
                {
                    ShowAdminDashboard(today);
                    ShowMonth(calMonth.VisibleMonth);
                    ShowSelectedDay(calMonth.SelectedDate ?? today, _showCompletedOnSelectedDay);
                    return;
                }

                ShowStaffCards(today);
                ShowTodayGrid(today);
                ShowMonth(calMonth.VisibleMonth);

                if (calMonth.SelectedDate.HasValue)
                    ShowSelectedDay(calMonth.SelectedDate.Value, _showCompletedOnSelectedDay);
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
            lblCardTodayTitle.Text = "Collected Today";
            lblCardRemainingTitle.Text = "Collected This Month";
            lblCardCompletedTitle.Text = "To Be Collected";
            lblCardPackagesTitle.Text = "Active Promos";
            DataRow stats = ReportRepository.GetAdminDashboardStats(today);
            lblCardTodayValue.Text = Money(Db.Get<decimal>(stats["collected_today"]));
            lblCardRemainingValue.Text = Money(Db.Get<decimal>(stats["collected_month"]));
            lblCardCompletedValue.Text = Money(Db.Get<decimal>(stats["to_be_collected"]));
            lblCardSalesValue.Text = Db.Get<int>(stats["active_clients"]).ToString();
            lblCardPackagesValue.Text = Db.Get<int>(stats["active_promos"]).ToString();

            DateTime monthStart = new DateTime(today.Year, today.Month, 1);
            DateTime monthEnd = monthStart.AddMonths(1).AddDays(-1);
            if (_lblAdminPeriod != null)
                _lblAdminPeriod.Text = today.ToString("MMMM yyyy") + " • refreshed " + DateTime.Now.ToString("h:mm tt");

            if (_dgvAdminTopServices != null)
            {
                _dgvAdminTopServices.DataSource = ReportRepository.GetTopServices(monthStart, today, 4);
                FormatTopServicesGrid(_dgvAdminTopServices);
            }

            if (_dgvAdminStatus != null)
            {
                _dgvAdminStatus.DataSource = ReportRepository.GetAppointmentStatusCounts(monthStart, monthEnd);
                FormatStatusGrid(_dgvAdminStatus);
            }

            if (_dgvAdminWalkInStatus != null)
            {
                _dgvAdminWalkInStatus.DataSource = ReportRepository.GetCompletedWalkInServiceCounts(monthStart, today);
                FormatStatusGrid(_dgvAdminWalkInStatus);
            }
            if (_dgvAdminOutstanding != null)
            {
                _dgvAdminOutstanding.DataSource = ReportRepository.GetOutstandingBilling(4);
                FormatOutstandingGrid(_dgvAdminOutstanding);
            }
        }

        private static void FormatAdminDayGrid(DataGridView grid)
        {
            foreach (DataGridViewColumn column in grid.Columns)
            {
                string name = column.Name;
                column.Visible = name == "time_range" || name == "client_name" ||
                    name == "services" || name == "status";
            }
            SetHeader(grid, "time_range", "Time");
            SetHeader(grid, "client_name", "Client");
            SetHeader(grid, "services", "Services");
            SetHeader(grid, "status", "Status");
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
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
            SetHeader(grid, "balance_due", "Amount Due");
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
            DataTable active = ActiveVisitsOnly(schedule);
            dgvToday.DataSource = active;
            lblTodayHeading.Text = "Today - " + today.ToString("MMM dd, yyyy") +
                " (" + ScheduleSummary(active) + ")";
        }

        private void ShowMonth(DateTime month)
        {
            DataTable appointments = AppointmentRepository.GetMonthAppointments(month.Year, month.Month);
            calMonth.LoadMonth(month, appointments);
        }

        private void calMonth_DaySelected(DateTime date)
        {
            _showCompletedOnSelectedDay = true;
            ShowSelectedDay(date, true);
            tabSide.SelectedTab = tabDay;
        }

        private void calMonth_DayOpened(DateTime date)
        {
            OpenAppointmentsPage(date);
        }

        private void calMonth_AppointmentOpened(int appointmentId)
        {
            if (appointmentId < 0)
            {
                // Instant visits are shown in the calendar without masquerading as appointments.
                OpenAppointmentsPage(calMonth.SelectedDate ?? DateTime.Today);
                return;
            }
            DateTime date = DateOfAppointment(appointmentId);
            if (date == DateTime.MinValue) return;
            OpenAppointmentsPage(date);
        }

        private void calMonth_MonthChanged(DateTime month)
        {
            try { ShowMonth(month); }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void ShowSelectedDay(DateTime date, bool showCompleted = false)
        {
            DataTable schedule;
            try
            {
                schedule = AppointmentRepository.GetScheduleByDate(date);
                // Completed visits remain in the calendar as historical entries, but
                // disappear from the active-work list at the right of the calendar.
                DataTable active = ActiveVisitsOnly(schedule);
                // Daily activity stays active-only by default. Clicking a date in the
                // calendar deliberately opens its complete history, including completed walk-ins.
                DataTable visible = showCompleted ? schedule : active;
                dgvDay.DataSource = visible;
                if (_dgvAdminDay != null)
                {
                    DataTable preview = visible.Clone();
                    for (int i = 0; i < visible.Rows.Count && i < 5; i++)
                        preview.ImportRow(visible.Rows[i]);
                    _dgvAdminDay.DataSource = preview;
                    FormatAdminDayGrid(_dgvAdminDay);
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            _selectedDay = date.Date;
            DataTable current = ActiveVisitsOnly(schedule);
            int completed = schedule.Rows.Count - current.Rows.Count;
            string daySummary = ScheduleSummary(current) + " active • " + completed + " completed";
            if (showCompleted && completed > 0) daySummary += " (history visible)";
            lblDayHeading.Text = date.ToString("MMMM dd, yyyy") + " - " + daySummary;
            if (_lblAdminDayTitle != null)
                _lblAdminDayTitle.Text = date.ToString("MMM dd, yyyy") + "  •  " + daySummary +
                    ((showCompleted ? schedule.Rows.Count : current.Rows.Count) > 5 ? " (showing first 5)" : "");
        }

        /// <summary>
        /// The Dashboard shows one row per SERVICE, but a client may have several services under
        /// one appointment. Keep both numbers visible so the staff does not mistake two service
        /// rows for two separate bookings.
        /// </summary>
        private static DataTable ActiveVisitsOnly(DataTable all)
        {
            if (all == null) return null;
            DataTable current = all.Clone();
            foreach (DataRow row in all.Rows)
            {
                if (!string.Equals(Db.Get<string>(row["status"]), "Completed", StringComparison.OrdinalIgnoreCase))
                    current.ImportRow(row);
            }
            return current;
        }

        private static string ScheduleSummary(DataTable schedule)
        {
            if (schedule == null || schedule.Rows.Count == 0) return "0 appointments";

            int services = schedule.Rows.Count;
            System.Collections.Generic.HashSet<int> appointments = new System.Collections.Generic.HashSet<int>();
            int walkIns = 0;
            foreach (DataRow row in schedule.Rows)
            {
                int id = Db.Get<int>(row["appointment_id"]);
                if (id < 0) walkIns++;
                else appointments.Add(id);
            }
            return appointments.Count + " appointments / " + walkIns + " walk-in services (" +
                services + " services)";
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
                case "in progress":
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
