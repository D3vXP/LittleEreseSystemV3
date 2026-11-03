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
    /// Appointments page: the appointments of one day on top and the details of the selected
    /// one below. Every database rule lives in AppointmentRepository; this screen only decides
    /// what the user sees and which buttons are allowed for the selected row.
    /// </summary>
    public partial class ucAppointments : UserControl
    {
        // Money in the project format: peso sign + #,##0.00.
        private const string MoneyFormat = "\u20B1#,##0.00";

        private const string StatusUpcoming = "Upcoming";
        private const string StatusAwaitingOutcome = "Awaiting Outcome";

        // True while the screen fills its own controls, so the filter and selection events do
        // not reload the grid or the details card twice.
        private bool _loading;
        private Label _lblDetailStatus;
        private Label _lblDetailTechnician;
        private TableLayoutPanel _detailsRoot;
        private Timer _statusTimer;
        private Panel _bookingHost;
        private AppointmentForm _embeddedBooking;
        private Button _btnNoShow;
        // The normal Appointments page opens as a complete history. A date becomes an active
        // filter only after the user chooses one (or when Dashboard opens a specific day).
        private bool _dateFilterActive;

        /// <summary>
        /// The day the page opens on. The caller (the Dashboard later) may set this before the
        /// control is shown; when it is not set the page opens on today.
        /// </summary>
        public DateTime StartDate { get; set; }

        public ucAppointments()
        {
            InitializeComponent();
            // Use the exact clicked/entered row for details. SelectionChanged is still wired by
            // the Designer, but transient empty selections are ignored instead of clearing the card.
            dgvAppointments.CellClick += dgvAppointments_CellClick;
            dgvAppointments.CellEnter += dgvAppointments_CellEnter;
            dgvDetailServices.SelectionChanged += dgvDetailServices_SelectionChanged;
            dgvDetailServices.CellClick += dgvDetailServices_CellClick;

            // When the screen is in "All Dates" mode the DateTimePicker still has an
            // underlying value (today). Selecting that same day from the drop-down does not
            // raise ValueChanged, so CloseUp explicitly turns the date filter on.
            dtpDate.CloseUp += dtpDate_CloseUp;
        }

        private void ucAppointments_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.StyleGrid(dgvAppointments);
            Theme.StyleGrid(dgvDetailServices);

            Theme.StylePrimaryButton(btnNew);
            btnStart.Visible = false; // status switches to Ongoing automatically at the scheduled time
            Theme.StyleSecondaryButton(btnStart);
            Theme.StyleSecondaryButton(btnReschedule);
            Theme.StyleDangerButton(btnCancelAppointment);

            _btnNoShow = new Button();
            _btnNoShow.Text = "Mark Service as No Show";
            _btnNoShow.AutoSize = false;
            _btnNoShow.Size = new Size(170, 30);
            _btnNoShow.Margin = new Padding(0, 0, 4, 0);
            _btnNoShow.Enabled = false;
            _btnNoShow.Visible = false;
            _btnNoShow.Click += btnNoShow_Click;
            Theme.StyleDangerButton(_btnNoShow);
            flpButtons.Controls.Add(_btnNoShow);

            btnRefresh.Visible = false;
            ApplyAppointmentsToolbarLayout();
            UpdateDateFilterAvailability();
            AutoScaleMode = AutoScaleMode.Font;
            ApplyDetailsCardPolish();
            Resize -= ucAppointments_ResponsiveResize;
            Resize += ucAppointments_ResponsiveResize;

            // The two glyph buttons keep the icon font the Designer gave them, which is why the
            // secondary style (it sets the body font) is NOT applied to them.

            // Keep Date and Time compact and visually grouped. The remaining columns share the rest.
            colDate.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            colDate.Width = 108;
            colDate.MinimumWidth = 100;
            colTime.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            colTime.Width = 145;
            colTime.MinimumWidth = 135;
            colClient.FillWeight = 15F;
            colServices.FillWeight = 24F;
            colTech.FillWeight = 14F;
            colRoom.FillWeight = 11F;
            colSource.FillWeight = 9F;
            colStatus.FillWeight = 9F;
            colPayment.FillWeight = 9F;

            // The grid columns only say "N2" in the Designer; at runtime money shows the peso sign.
            colDetailPrice.DefaultCellStyle.Format = MoneyFormat;

            _loading = true;
            try
            {
                cboStatus.SelectedIndex = 0;   // "All"

                // Opening Appointments from the sidebar shows the complete history. When the
                // Dashboard explicitly opens a day, StartDate activates the date filter instead.
                _dateFilterActive = StartDate.Date > DateTime.MinValue.Date;
                dtpDate.Value = _dateFilterActive ? StartDate.Date : DateTime.Today;
                SetDateFilterDisplay();
            }
            finally
            {
                _loading = false;
            }

            LoadAppointments(0);

            _statusTimer = new Timer();
            _statusTimer.Interval = 30000;
            _statusTimer.Tick += delegate
            {
                if (!Visible || _loading) return;
                LoadAppointments(CurrentAppointmentId());
            };
            _statusTimer.Start();
        }

        private void ApplyAppointmentsToolbarLayout()
        {
            flpNav.SuspendLayout();
            flpNav.Controls.Clear();
            flpNav.AutoSize = true;
            flpNav.WrapContents = false;

            lblSearch.Text = "Client";
            lblSearch.Margin = new Padding(0, 6, 6, 0);
            txtSearch.AutoSize = false;
            txtSearch.Height = 28;
            txtSearch.Margin = new Padding(0, 1, 16, 0);
            txtSearch.Width = 170;
            txtSearch.Font = new Font("Segoe UI", 9.5F);
            flpNav.Controls.Add(lblSearch);
            flpNav.Controls.Add(txtSearch);

            Label dateLabel = new Label();
            dateLabel.AutoSize = true;
            dateLabel.Text = "Date";
            dateLabel.Font = new Font("Segoe UI", 10F);
            dateLabel.ForeColor = Theme.TextDark;
            dateLabel.Margin = new Padding(0, 6, 6, 0);
            flpNav.Controls.Add(dateLabel);
            btnPrevDay.Margin = new Padding(0, 0, 4, 0);
            flpNav.Controls.Add(btnPrevDay);
            dtpDate.Font = new Font("Segoe UI", 9.5F);
            dtpDate.Margin = new Padding(0, 1, 4, 0);
            flpNav.Controls.Add(dtpDate);
            btnNextDay.Margin = new Padding(0, 0, 16, 0);
            flpNav.Controls.Add(btnNextDay);
            btnToday.Visible = false;

            lblStatus.Margin = new Padding(0, 6, 6, 0);
            cboStatus.Font = new Font("Segoe UI", 9.5F);
            cboStatus.Margin = new Padding(0, 1, 0, 0);
            flpNav.Controls.Add(lblStatus);
            flpNav.Controls.Add(cboStatus);
            Theme.StyleInputs(flpNav);
            flpNav.ResumeLayout(true);

            if (flpButtons.Controls.Contains(btnRefresh)) flpButtons.Controls.Remove(btnRefresh);
        }

        private void ucAppointments_ResponsiveResize(object sender, EventArgs e)
        {
            if (splitMain.Height <= 0) return;
            int desired = (int)(splitMain.Height * 0.43);
            int maximum = splitMain.Height - splitMain.Panel2MinSize - splitMain.SplitterWidth;
            if (desired < splitMain.Panel1MinSize) desired = splitMain.Panel1MinSize;
            if (desired > maximum) desired = maximum;
            if (desired > 0) splitMain.SplitterDistance = desired;
        }

        private void ApplyDetailsCardPolish()
        {
            BackColor = Theme.AppBack;
            pnlToolbar.BackColor = Theme.Surface;
            pnlDetails.BackColor = Theme.AppBack;
            pnlDetails.Padding = new Padding(12);
            splitMain.SplitterDistance = 250;
            splitMain.SplitterWidth = 8;
            splitMain.BackColor = Theme.AppBack;

            lblSummary.ForeColor = Theme.TextMuted;
            dgvAppointments.RowTemplate.Height = 34;
            dgvAppointments.ColumnHeadersHeight = 36;

            pnlDetails.Controls.Clear();

            TableLayoutPanel root = new TableLayoutPanel();
            _detailsRoot = root;
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 3;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 110F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));
            pnlDetails.Controls.Add(root);

            TableLayoutPanel cards = new TableLayoutPanel();
            cards.Dock = DockStyle.Fill;
            cards.ColumnCount = 5;
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23F));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19F));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14F));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16F));
            cards.Margin = new Padding(0, 0, 0, 8);
            root.Controls.Add(cards, 0, 0);

            Panel clientCard = DetailCard(Color.FromArgb(250, 248, 244));
            TableLayoutPanel clientLayout = new TableLayoutPanel();
            clientLayout.Dock = DockStyle.Fill;
            clientLayout.ColumnCount = 2;
            clientLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66F));
            clientLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            clientCard.Controls.Add(clientLayout);
            PictureBox clientAvatar = new PictureBox();
            clientAvatar.Dock = DockStyle.Fill;
            clientAvatar.Margin = new Padding(12, 14, 6, 14);
            clientAvatar.SizeMode = PictureBoxSizeMode.Zoom;
            clientAvatar.Image = IconHelper.Load("UserIconYellowishColorTransparent", 46);
            clientLayout.Controls.Add(clientAvatar, 0, 0);
            lblDetailClient.Parent = clientLayout;
            lblDetailClient.Dock = DockStyle.Fill;
            lblDetailClient.Font = new Font("Segoe UI Semibold", 12F, FontStyle.Regular);
            lblDetailClient.ForeColor = Theme.TextDark;
            lblDetailClient.Padding = new Padding(0, 3, 8, 3);
            lblDetailClient.TextAlign = ContentAlignment.MiddleLeft;
            clientLayout.Controls.Add(lblDetailClient, 1, 0);
            cards.Controls.Add(clientCard, 0, 0);

            Panel scheduleCard = DetailCard(Theme.Surface);
            Label scheduleTitle = DetailSmallTitle("Schedule");
            scheduleCard.Controls.Add(scheduleTitle);
            lblDetailSchedule.Parent = scheduleCard;
            lblDetailSchedule.Dock = DockStyle.Fill;
            lblDetailSchedule.Font = new Font("Segoe UI Semibold", 9F);
            lblDetailSchedule.ForeColor = Theme.TextDark;
            lblDetailSchedule.Padding = new Padding(12, 0, 10, 0);
            scheduleCard.Controls.Add(lblDetailSchedule);
            cards.Controls.Add(scheduleCard, 1, 0);

            Panel statusCard = DetailCard(Color.FromArgb(242, 246, 243));
            statusCard.Controls.Add(DetailSmallTitle("Status"));
            _lblDetailStatus = new Label();
            _lblDetailStatus.Dock = DockStyle.Fill;
            _lblDetailStatus.Padding = new Padding(12, 0, 10, 0);
            _lblDetailStatus.Font = new Font("Segoe UI Semibold", 14F);
            _lblDetailStatus.ForeColor = Theme.Success;
            _lblDetailStatus.TextAlign = ContentAlignment.MiddleLeft;
            statusCard.Controls.Add(_lblDetailStatus);
            cards.Controls.Add(statusCard, 2, 0);

            Panel paymentCard = DetailCard(Theme.Surface);
            paymentCard.Controls.Add(DetailSmallTitle("Payment"));
            lblDetailPayment.Parent = paymentCard;
            lblDetailPayment.Dock = DockStyle.Fill;
            lblDetailPayment.Padding = new Padding(12, 0, 10, 0);
            lblDetailPayment.Font = new Font("Segoe UI Semibold", 8.9F);
            lblDetailPayment.ForeColor = Theme.PrimaryDark;
            lblDetailPayment.TextAlign = ContentAlignment.MiddleLeft;
            lblDetailPayment.AutoEllipsis = true;
            paymentCard.Controls.Add(lblDetailPayment);
            cards.Controls.Add(paymentCard, 3, 0);

            Panel technicianCard = DetailCard(Theme.Surface);
            technicianCard.Controls.Add(DetailSmallTitle("Assigned Staff"));
            _lblDetailTechnician = new Label();
            _lblDetailTechnician.Dock = DockStyle.Fill;
            _lblDetailTechnician.Padding = new Padding(12, 0, 10, 0);
            _lblDetailTechnician.Font = new Font("Segoe UI Semibold", 10F);
            _lblDetailTechnician.ForeColor = Theme.TextDark;
            _lblDetailTechnician.TextAlign = ContentAlignment.MiddleLeft;
            technicianCard.Controls.Add(_lblDetailTechnician);
            cards.Controls.Add(technicianCard, 4, 0);

            Panel servicesCard = DetailCard(Theme.Surface);
            servicesCard.Margin = new Padding(0);
            servicesCard.Padding = new Padding(8, 6, 8, 8);
            root.Controls.Add(servicesCard, 0, 1);
            TableLayoutPanel servicesLayout = new TableLayoutPanel();
            servicesLayout.Dock = DockStyle.Fill;
            servicesLayout.ColumnCount = 1;
            servicesLayout.RowCount = 2;
            servicesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            servicesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            servicesCard.Controls.Add(servicesLayout);
            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Text = "Services Availed";
            title.Font = new Font("Segoe UI Semibold", 12F, FontStyle.Regular);
            title.ForeColor = Theme.TextDark;
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Padding = new Padding(4, 0, 0, 0);
            servicesLayout.Controls.Add(title, 0, 0);

            if (dgvDetailServices.Columns["colDetailTime"] == null)
            {
                DataGridViewTextBoxColumn timeColumn = new DataGridViewTextBoxColumn();
                timeColumn.Name = "colDetailTime";
                timeColumn.DataPropertyName = "time_range";
                timeColumn.HeaderText = "Time";
                timeColumn.ReadOnly = true;
                timeColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                timeColumn.MinimumWidth = 130;
                timeColumn.FillWeight = 18F;
                dgvDetailServices.Columns.Add(timeColumn);
                timeColumn.DisplayIndex = 1;
                colDetailService.DisplayIndex = 0;
                colDetailQty.DisplayIndex = 2;
                colDetailPrice.DisplayIndex = 3;
                colDetailStaff.DisplayIndex = 4;
                colDetailStatus.DisplayIndex = 5;
            }
            dgvDetailServices.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            colDetailService.MinimumWidth = 150;
            colDetailService.FillWeight = 25F;
            if (dgvDetailServices.Columns["colDetailTime"] != null)
            {
                dgvDetailServices.Columns["colDetailTime"].MinimumWidth = 130;
                dgvDetailServices.Columns["colDetailTime"].FillWeight = 18F;
            }
            // Keep the identifying service name anchored to the left, while operational values
            // are centered so Qty / Price / Time / Staff / Status line up cleanly across rows.
            colDetailService.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            colDetailService.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;

            if (dgvDetailServices.Columns["colDetailTime"] != null)
            {
                dgvDetailServices.Columns["colDetailTime"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvDetailServices.Columns["colDetailTime"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }

            colDetailQty.MinimumWidth = 60;
            colDetailQty.FillWeight = 8F;
            colDetailQty.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colDetailQty.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

            colDetailPrice.MinimumWidth = 90;
            colDetailPrice.FillWeight = 14F;
            colDetailPrice.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colDetailPrice.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

            colDetailStaff.MinimumWidth = 130;
            colDetailStaff.FillWeight = 21F;
            colDetailStaff.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colDetailStaff.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colDetailStaff.HeaderText = "Assigned Staff";

            colDetailStatus.MinimumWidth = 90;
            colDetailStatus.FillWeight = 14F;
            colDetailStatus.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colDetailStatus.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

            dgvDetailServices.Parent = servicesLayout;
            dgvDetailServices.Dock = DockStyle.Fill;
            dgvDetailServices.RowTemplate.Height = 36;
            dgvDetailServices.ColumnHeadersHeight = 34;
            dgvDetailServices.Margin = new Padding(0, 4, 0, 0);
            servicesLayout.Controls.Add(dgvDetailServices, 0, 1);

            tlpNotes.Parent = root;
            tlpNotes.Dock = DockStyle.Fill;
            tlpNotes.Margin = new Padding(0, 8, 0, 0);
            tlpNotes.BackColor = Theme.Surface;
            lblNotesTitle.Font = new Font("Segoe UI Semibold", 9F);
            txtDetailNotes.BackColor = Color.FromArgb(250, 247, 242);
            txtDetailNotes.BorderStyle = BorderStyle.None;
            root.Controls.Add(tlpNotes, 0, 2);
            tlpNotes.Visible = false;
            if (_detailsRoot != null && _detailsRoot.RowStyles.Count > 2) _detailsRoot.RowStyles[2].Height = 0F;
        }

        private static Panel DetailCard(Color backColor)
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.Margin = new Padding(0, 0, 10, 0);
            panel.BackColor = backColor;
            panel.BorderStyle = BorderStyle.FixedSingle;
            return panel;
        }

        private static Label DetailSmallTitle(string text)
        {
            Label label = new Label();
            label.Dock = DockStyle.Top;
            label.Height = 24;
            label.Padding = new Padding(10, 6, 0, 0);
            label.Text = text;
            label.Font = new Font("Segoe UI", 8.5F);
            label.ForeColor = Theme.TextMuted;
            return label;
        }

        // ---------------------------------------------------------------- loading

        /// <summary>
        /// Reloads the day list. keepAppointmentId is selected again afterwards (0 = nothing),
        /// so the row the user just booked, moved or cancelled stays highlighted.
        /// </summary>
        private void LoadAppointments(int keepAppointmentId)
        {
            // Keep service outcomes synchronized with the real clock before the list is shown.
            // Fully paid services complete after their own scheduled end time.
            BillingRepository.SyncAutomaticPaidServiceCompletion();

            string status = cboStatus.SelectedItem == null ? "All" : cboStatus.SelectedItem.ToString();

            // _loading stops SelectionChanged from filling the card while the grid rebinds.
            _loading = true;
            try
            {
                try
                {
                    string clientSearch = (txtSearch.Text ?? string.Empty).Trim();
                    if (clientSearch.Length > 0)
                    {
                        dgvAppointments.DataSource = AppointmentRepository.GetByClientSearch(status, clientSearch);
                    }
                    else if (_dateFilterActive)
                    {
                        dgvAppointments.DataSource = AppointmentRepository.GetByDate(dtpDate.Value.Date, status, string.Empty);
                    }
                    else
                    {
                        dgvAppointments.DataSource = AppointmentRepository.GetAll(status);
                    }
                    GridHelper.StampRowIds(dgvAppointments, "colAppointmentId");
                }
                catch (Exception ex)
                {
                    Messages.DbError(ex);
                    return;
                }

                dgvAppointments.ClearSelection();
                bool restored = GridHelper.SelectRowById(dgvAppointments, "colAppointmentId", keepAppointmentId);
                if (!restored && keepAppointmentId <= 0 && dgvAppointments.Rows.Count > 0)
                    GridHelper.SelectFirstRow(dgvAppointments, "colAppointmentId");
            }
            finally
            {
                _loading = false;
            }

            UpdateSummary();

            int appointmentId = CurrentAppointmentId();
            if (appointmentId > 0) ShowDetails(appointmentId);
            else ClearDetails();
        }

        /// <summary>The strip on the toolbar: how busy the day is (the example "3 appointments - 1 massage").</summary>
        private void UpdateSummary()
        {
            string clientSearch = (txtSearch.Text ?? string.Empty).Trim();
            if (clientSearch.Length > 0)
            {
                int shown = dgvAppointments.Rows.Count;
                lblSummary.Text = shown + (shown == 1 ? " appointment" : " appointments") + " found for this client";
                return;
            }

            int total = dgvAppointments.Rows.Count;
            if (!_dateFilterActive)
            {
                lblSummary.Text = total + (total == 1 ? " appointment" : " appointments") + " • All dates";
                return;
            }

            int massage = 0;
            try
            {
                int databaseTotal;
                AppointmentRepository.GetDayCounts(dtpDate.Value.Date, out databaseTotal, out massage);
                // The grid is the exact filtered set the user can see, so its count is the correct
                // number for this toolbar even if an older/reset database has stale summary data.
                total = dgvAppointments.Rows.Count;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            lblSummary.Text = total + (total == 1 ? " appointment" : " appointments") +
                " - " + massage + " massage";
        }

        private int CurrentAppointmentId()
        {
            return GridHelper.GetCurrentId(dgvAppointments, "colAppointmentId");
        }

        // ---------------------------------------------------------------- details card

        /// <summary>Fills the card below the grid with the selected appointment. Id 0 clears it.</summary>
        private void ShowDetails(int appointmentId)
        {
            if (appointmentId <= 0)
            {
                ClearDetails();
                return;
            }

            DataRow row;
            try
            {
                row = AppointmentRepository.GetById(appointmentId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (row == null)
            {
                // The row disappeared (the day changed under us), so nothing is shown for it.
                ClearDetails();
                return;
            }

            TimeSpan start = ReadTime(row["start_time"]);
            TimeSpan end = ReadTime(row["end_time"]);
            string status = AppointmentRepository.EffectiveStatus(
                Db.Get<DateTime>(row["appointment_date"]), start, end, Db.Get<string>(row["status"]));

            lblDetailClient.Text = Db.Get<string>(row["client_name"]);
            if (_lblDetailStatus != null)
            {
                _lblDetailStatus.Text = status;
                _lblDetailStatus.ForeColor = Theme.StatusColor(status);
            }

            lblDetailSchedule.Text = Db.Get<DateTime>(row["appointment_date"]).ToString("MMM dd, yyyy") +
                "  •  " + Clock(start) + " - " + Clock(end) + Environment.NewLine +
                Db.Get<string>(row["booking_source"]);

            lblDetailPayment.Text = PaymentSummary(appointmentId);

            string notes = Db.Get<string>(row["notes"]);
            txtDetailNotes.Text = notes;
            bool hasNotes = !string.IsNullOrWhiteSpace(notes);
            tlpNotes.Visible = hasNotes;
            if (_detailsRoot != null && _detailsRoot.RowStyles.Count > 2)
                _detailsRoot.RowStyles[2].Height = hasNotes ? 64F : 0F;

            try
            {
                DataTable serviceLines = AppointmentRepository.GetServiceLines(appointmentId);
                dgvDetailServices.DataSource = serviceLines;
                if (dgvDetailServices.Rows.Count > 0)
                {
                    dgvDetailServices.ClearSelection();
                    dgvDetailServices.Rows[0].Selected = true;
                    dgvDetailServices.CurrentCell = dgvDetailServices.Rows[0].Cells["colDetailService"];
                }
                UpdateServiceNoShowButton();

                string technician = "Unassigned";
                foreach (DataRow serviceLine in serviceLines.Rows)
                {
                    string staff = Db.Get<string>(serviceLine["staff_name"]);
                    if (!string.IsNullOrWhiteSpace(staff) && staff != "-")
                    {
                        technician = staff;
                        break;
                    }
                }
                if (_lblDetailTechnician != null) _lblDetailTechnician.Text = technician;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            // Start Service only makes sense while the appointment is upcoming AND today.
            bool isToday = Db.Get<DateTime>(row["appointment_date"]).Date == DateTime.Today;
            bool upcoming = string.Equals(status, StatusUpcoming, StringComparison.OrdinalIgnoreCase);

            btnStart.Enabled = upcoming && isToday;
            btnReschedule.Enabled = upcoming;
            btnCancelAppointment.Enabled = upcoming;
            UpdateServiceNoShowButton();
        }

        /// <summary>Empties the card and switches off every action that needs an appointment.</summary>
        private void ClearDetails()
        {
            lblDetailClient.Text = "Select an appointment";
            lblDetailSchedule.Text = "-";
            lblDetailPayment.Text = "Payment: -";
            if (_lblDetailStatus != null) _lblDetailStatus.Text = "-";
            if (_lblDetailTechnician != null) _lblDetailTechnician.Text = "-";
            txtDetailNotes.Text = string.Empty;
            tlpNotes.Visible = false;
            if (_detailsRoot != null && _detailsRoot.RowStyles.Count > 2) _detailsRoot.RowStyles[2].Height = 0F;
            dgvDetailServices.DataSource = null;

            btnStart.Enabled = false;
            btnReschedule.Enabled = false;
            btnCancelAppointment.Enabled = false;
            if (_btnNoShow != null)
            {
                _btnNoShow.Enabled = false;
                _btnNoShow.Visible = false;
            }
        }

        /// <summary>
        /// "Paid PHP 500.00 of PHP 1,000.00 - Balance PHP 500.00" for the selected appointment.
        /// This is information only, so a missing bill simply says so.
        /// </summary>
        private static string PaymentSummary(int appointmentId)
        {
            DataRow billing;
            try
            {
                billing = BillingRepository.GetByAppointment(appointmentId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return "Payment: -";
            }

            if (billing == null) return "Payment: no bill yet";

            decimal paid = Db.Get<decimal>(billing["paid_amount"]);
            decimal total = Db.Get<decimal>(billing["total_amount"]);
            decimal balance = Db.Get<decimal>(billing["balance_due"]);
            string paymentStatus = Db.Get<string>(billing["payment_status"], "Unpaid");
            decimal forfeited = billing.Table.Columns.Contains("forfeited_amount")
                ? Db.Get<decimal>(billing["forfeited_amount"])
                : 0m;

            string summary = "Payment status: " + paymentStatus + Environment.NewLine +
                "Paid " + Money(paid) + " of " + Money(total) +
                "  •  Remaining balance " + Money(balance);
            if (forfeited > 0m)
            {
                summary += Environment.NewLine + "No-show fee retained: " + Money(forfeited);
            }

            decimal savings = Db.Get<decimal>(billing["discount_amount"]);
            if (savings > 0m)
            {
                summary += Environment.NewLine + "Promo applied: " + Db.Get<string>(billing["promo_name"], "-") +
                    "  •  Savings " + Money(savings);
            }

            return summary;
        }

        private void UpdateDateFilterAvailability()
        {
            bool globalClientSearch = !string.IsNullOrWhiteSpace(txtSearch.Text);
            btnPrevDay.Enabled = !globalClientSearch;
            dtpDate.Enabled = !globalClientSearch;
            btnNextDay.Enabled = !globalClientSearch;
        }

        private void SetDateFilterDisplay()
        {
            if (_dateFilterActive)
            {
                dtpDate.Format = DateTimePickerFormat.Short;
                dtpDate.CustomFormat = string.Empty;
            }
            else
            {
                dtpDate.Format = DateTimePickerFormat.Custom;
                dtpDate.CustomFormat = "'All Dates'";
            }
        }

        // ---------------------------------------------------------------- toolbar actions

        private void btnPrevDay_Click(object sender, EventArgs e)
        {
            MoveDay(-1);
        }

        private void btnNextDay_Click(object sender, EventArgs e)
        {
            MoveDay(1);
        }

        private void btnToday_Click(object sender, EventArgs e)
        {
            _dateFilterActive = true;
            SetDateFilterDisplay();
            if (dtpDate.Value.Date == DateTime.Today) LoadAppointments(0);
            else dtpDate.Value = DateTime.Today;
        }

        private void MoveDay(int days)
        {
            DateTime baseDate = _dateFilterActive ? dtpDate.Value.Date : DateTime.Today;
            DateTime target = baseDate.AddDays(days);

            // The picker refuses dates before its minimum, so going back too far is simply ignored.
            if (target < dtpDate.MinDate) return;

            _dateFilterActive = true;
            SetDateFilterDisplay();
            if (dtpDate.Value.Date == target) LoadAppointments(0);
            else dtpDate.Value = target;
        }

        private void dtpDate_ValueChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            _dateFilterActive = true;
            SetDateFilterDisplay();
            LoadAppointments(0);
        }

        private void dtpDate_CloseUp(object sender, EventArgs e)
        {
            if (_loading || _dateFilterActive) return;

            // In All Dates mode the picker can already contain today's value. Choosing today
            // therefore produces no ValueChanged event; closing the calendar is the user's
            // explicit request to use the displayed day as a filter.
            _dateFilterActive = true;
            SetDateFilterDisplay();
            LoadAppointments(0);
        }

        private void cboStatus_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            LoadAppointments(0);
        }

        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            UpdateDateFilterAvailability();
            LoadAppointments(0);
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            LoadAppointments(CurrentAppointmentId());
        }

        private void btnNew_Click(object sender, EventArgs e)
        {
            ShowEmbeddedBooking();
        }

        private void ShowEmbeddedBooking()
        {
            MainForm shell = FindForm() as MainForm;
            if (shell != null) shell.SetAppointmentsHeader("New Appointment");

            // Booking is a dedicated workspace inside this module. Hide the list-only controls
            // instead of leaving a second toolbar above the booking form. This also lets the
            // client/date/source fields move to the very top of the available content area.
            pnlToolbar.Visible = false;
            splitMain.Visible = false;

            if (_embeddedBooking != null && !_embeddedBooking.IsDisposed)
            {
                _embeddedBooking.BringToFront();
                return;
            }

            if (_bookingHost == null)
            {
                _bookingHost = new Panel();
                _bookingHost.Dock = DockStyle.Fill;
                _bookingHost.BackColor = Theme.AppBack;
                Controls.Add(_bookingHost);
            }

            _bookingHost.Controls.Clear();
            _bookingHost.Visible = true;
            _bookingHost.BringToFront();

            _embeddedBooking = new AppointmentForm();
            _embeddedBooking.EmbeddedMode = true;
            _embeddedBooking.RescheduleId = 0;
            _embeddedBooking.StartDate = _dateFilterActive ? dtpDate.Value.Date : DateTime.Today;
            _embeddedBooking.TopLevel = false;
            _embeddedBooking.FormBorderStyle = FormBorderStyle.None;
            _embeddedBooking.Dock = DockStyle.Fill;
            _embeddedBooking.FormClosed += EmbeddedBooking_FormClosed;
            _bookingHost.Controls.Add(_embeddedBooking);
            _embeddedBooking.Show();
        }

        private void EmbeddedBooking_FormClosed(object sender, FormClosedEventArgs e)
        {
            AppointmentForm form = sender as AppointmentForm;
            int savedId = form == null ? 0 : form.SavedAppointmentId;
            DateTime savedDate = form == null ? DateTime.MinValue : form.SavedAppointmentDate;

            if (_bookingHost != null)
            {
                _bookingHost.Controls.Clear();
                _bookingHost.Visible = false;
                _bookingHost.SendToBack();
            }
            _embeddedBooking = null;

            pnlToolbar.Visible = true;
            splitMain.Visible = true;
            MainForm shell = FindForm() as MainForm;
            if (shell != null) shell.SetAppointmentsHeader(null);

            if (savedDate > DateTime.MinValue.Date)
            {
                _loading = true;
                try { dtpDate.Value = savedDate.Date; }
                finally { _loading = false; }
            }

            LoadAppointments(savedId);
        }

        private void btnReschedule_Click(object sender, EventArgs e)
        {
            int appointmentId = CurrentAppointmentId();
            if (appointmentId <= 0) return;

            using (AppointmentForm form = new AppointmentForm())
            {
                form.RescheduleId = appointmentId;

                IWin32Window dialogOwner = FindForm() ?? (IWin32Window)this;
                if (form.ShowDialog(dialogOwner) != DialogResult.OK) return;

                // The appointment moved to another day, so the page follows it.
                if (form.SavedAppointmentDate > DateTime.MinValue.Date)
                {
                    _loading = true;
                    try { dtpDate.Value = form.SavedAppointmentDate.Date; }
                    finally { _loading = false; }
                }

                LoadAppointments(appointmentId);
            }
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            int appointmentId = CurrentAppointmentId();
            if (appointmentId <= 0) return;

            if (!Messages.Confirm("Start the service for this appointment now?")) return;

            try
            {
                AppointmentRepository.SetStatus(appointmentId, "Ongoing");
            }
            catch (Exception ex)
            {
                // SetStatus spells out the rule it could not apply ("only on its own day", ...),
                // so that message is shown as a warning instead of a database error.
                Messages.Warn(ex.Message);
                LoadAppointments(appointmentId);
                return;
            }

            Messages.Info("The appointment is now ongoing.");
            LoadAppointments(appointmentId);
        }

        private int CurrentAppointmentServiceId()
        {
            if (dgvDetailServices.CurrentRow == null) return 0;
            DataRowView view = dgvDetailServices.CurrentRow.DataBoundItem as DataRowView;
            return view == null ? 0 : Db.Get<int>(view.Row["appointment_service_id"]);
        }

        private void UpdateServiceNoShowButton()
        {
            if (_btnNoShow == null) return;

            _btnNoShow.Text = "Mark Service as No Show";
            _btnNoShow.Enabled = false;
            _btnNoShow.Visible = false;

            // Keep the toolbar clean while every service in the selected appointment is still
            // Upcoming/Ongoing (or already resolved). The action only becomes relevant once at
            // least one pending service has passed its own scheduled end time.
            bool hasAwaitingOutcomeService = false;
            foreach (DataGridViewRow gridRow in dgvDetailServices.Rows)
            {
                DataRowView rowView = gridRow.DataBoundItem as DataRowView;
                if (rowView == null) continue;

                string rowDisplayStatus = Db.Get<string>(rowView.Row["status"]);
                string rowStoredStatus = rowView.Row.Table.Columns.Contains("stored_status")
                    ? Db.Get<string>(rowView.Row["stored_status"])
                    : rowDisplayStatus;

                if (string.Equals(rowStoredStatus, "Pending", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(rowDisplayStatus, StatusAwaitingOutcome, StringComparison.OrdinalIgnoreCase))
                {
                    hasAwaitingOutcomeService = true;
                    break;
                }
            }

            _btnNoShow.Visible = hasAwaitingOutcomeService;
            if (!hasAwaitingOutcomeService || dgvDetailServices.CurrentRow == null) return;

            DataRowView view = dgvDetailServices.CurrentRow.DataBoundItem as DataRowView;
            if (view == null) return;

            string displayStatus = Db.Get<string>(view.Row["status"]);
            string storedStatus = view.Row.Table.Columns.Contains("stored_status")
                ? Db.Get<string>(view.Row["stored_status"])
                : displayStatus;

            // The button may be visible because another service in this same appointment is
            // overdue, but it is clickable only when the currently selected service itself is
            // awaiting an outcome. This prevents an upcoming service from being marked No Show.
            _btnNoShow.Enabled = string.Equals(storedStatus, "Pending", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(displayStatus, StatusAwaitingOutcome, StringComparison.OrdinalIgnoreCase);
        }

        private void dgvDetailServices_SelectionChanged(object sender, EventArgs e)
        {
            UpdateServiceNoShowButton();
        }

        private void dgvDetailServices_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0) UpdateServiceNoShowButton();
        }

        private void btnNoShow_Click(object sender, EventArgs e)
        {
            int appointmentId = CurrentAppointmentId();
            int appointmentServiceId = CurrentAppointmentServiceId();
            if (appointmentId <= 0 || appointmentServiceId <= 0)
            {
                Messages.Warn("Select the specific service the client missed first.");
                return;
            }

            DataRowView selected = dgvDetailServices.CurrentRow == null
                ? null
                : dgvDetailServices.CurrentRow.DataBoundItem as DataRowView;
            string serviceName = selected == null ? "this service" : Db.Get<string>(selected.Row["service_name"], "this service");

            if (!Messages.Confirm("Mark " + serviceName + " as NO SHOW?" + Environment.NewLine + Environment.NewLine +
                "Only this service will be closed. Its proportional share of the verified reservation payment will be retained as the non-refundable no-show fee. " +
                "The client's other services in this appointment will remain available, and this service will create no staff commission."))
                return;

            try
            {
                decimal forfeited = AppointmentRepository.MarkServiceNoShow(appointmentServiceId);
                Messages.Info(serviceName + " marked No Show." +
                    (forfeited > 0m ? " " + Money(forfeited) + " was retained as its no-show fee." : " No verified reservation payment was available to forfeit.") +
                    " Other services remain active.");
                LoadAppointments(appointmentId);
            }
            catch (InvalidOperationException ex)
            {
                Messages.Warn(ex.Message);
                LoadAppointments(appointmentId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
        }

        private void btnCancelAppointment_Click(object sender, EventArgs e)
        {
            int appointmentId = CurrentAppointmentId();
            if (appointmentId <= 0) return;

            DataRow row;
            try
            {
                row = AppointmentRepository.GetById(appointmentId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (row == null)
            {
                LoadAppointments(0);
                return;
            }

            string clientName = Db.Get<string>(row["client_name"]);
            DateTime appointmentDate = Db.Get<DateTime>(row["appointment_date"]);

            // The 3-day rule: inside the notice window only an Admin may cancel, with a reason.
            int daysAway;
            bool insideWindow = AppointmentRepository.IsInsideNoticeWindow(appointmentDate, out daysAway);

            if (insideWindow && !Session.IsAdmin)
            {
                Messages.Warn("An appointment can only be cancelled at least " +
                    AppointmentRepository.NoticeDays + " days before its date. This one is in " +
                    Math.Max(daysAway, 0) + " day(s). Ask an Admin to cancel it.");
                return;
            }

            int linkedPackageSessions = AppointmentRepository.LinkedUpcomingPackageSessionCount(appointmentId);
            string packageWarning = linkedPackageSessions > 1
                ? "\n\nThis appointment belongs to a multi-session treatment plan. Cancelling it will also cancel the other " +
                  (linkedPackageSessions - 1) + " remaining scheduled session(s)."
                : string.Empty;

            if (!Messages.Confirm("Cancel the appointment of " + clientName + " on " +
                appointmentDate.ToString("MMM dd, yyyy") +
                "?\n\nThe money paid upfront is forfeited." + packageWarning))
            {
                return;
            }

            if (insideWindow)
            {
                Messages.Warn("This appointment is less than " + AppointmentRepository.NoticeDays +
                    " days away, so an Admin must type a reason for the cancellation.");
            }

            string reason = string.Empty;
            string heading = insideWindow
                ? "Reason for cancelling inside " + AppointmentRepository.NoticeDays + " days (required)"
                : "Reason for cancelling (optional)";

            if (!AppointmentForm.AskReason(this, heading, out reason)) return;

            if (insideWindow && string.IsNullOrWhiteSpace(reason))
            {
                Messages.Warn("A reason is required because this appointment is inside the " +
                    AppointmentRepository.NoticeDays + "-day window.");
                return;
            }

            try
            {
                AppointmentRepository.Cancel(appointmentId, reason);
            }
            catch (Exception ex)
            {
                Messages.Warn(ex.Message);
                LoadAppointments(appointmentId);
                return;
            }

            Messages.Info(linkedPackageSessions > 1 ? "The appointment and its remaining package sessions were cancelled." : "The appointment was cancelled and the rooms were released.");
            LoadAppointments(appointmentId);
        }

        private void dgvAppointments_SelectionChanged(object sender, EventArgs e)
        {
            if (_loading) return;

            // DataGridView briefly reports no selected row while moving between rows. Never clear
            // a valid detail pane during that transient state; the following CellClick/CellEnter
            // will load the exact row the user chose.
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvAppointments);
            int appointmentId = GridHelper.GetRowId(dgvAppointments, row, "colAppointmentId");
            if (appointmentId > 0) ShowDetails(appointmentId);
        }

        private void dgvAppointments_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading) return;

            DataGridViewRow row = GridHelper.SelectClickedRow(dgvAppointments, e.RowIndex, e.ColumnIndex);
            if (row == null) return;

            int appointmentId = GridHelper.GetRowId(dgvAppointments, row, "colAppointmentId");
            if (appointmentId > 0) ShowDetails(appointmentId);
        }

        private void dgvAppointments_CellEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.RowIndex >= dgvAppointments.Rows.Count) return;
            DataGridViewRow row = dgvAppointments.Rows[e.RowIndex];
            int appointmentId = GridHelper.GetRowId(dgvAppointments, row, "colAppointmentId");
            if (appointmentId > 0) ShowDetails(appointmentId);
        }

        private void dgvAppointments_CellMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.Button != MouseButtons.Left) return;

            DataGridViewRow row = GridHelper.SelectClickedRow(dgvAppointments, e.RowIndex, e.ColumnIndex);
            int appointmentId = GridHelper.GetRowId(dgvAppointments, row, "colAppointmentId");
            if (appointmentId <= 0) return;

            // Run once more after WinForms finishes its mouse/selection sequence. This prevents a
            // late SelectionChanged/CurrentCell change from clearing the detail pane after a click.
            BeginInvoke((MethodInvoker)delegate
            {
                if (!IsDisposed && appointmentId > 0) ShowDetails(appointmentId);
            });
        }


        private void dgvAppointments_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.Button != MouseButtons.Left) return;

            DataGridViewRow row = dgvAppointments.Rows[e.RowIndex];
            int appointmentId = GridHelper.GetRowId(dgvAppointments, row, "colAppointmentId");
            if (appointmentId <= 0) return;

            // MouseDown is the earliest reliable point in the WinForms selection sequence.
            // Showing from the row that was actually clicked avoids a temporary CurrentRow=0.
            ShowDetails(appointmentId);
        }

        private void dgvAppointments_RowEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.RowIndex >= dgvAppointments.Rows.Count) return;

            DataGridViewRow row = dgvAppointments.Rows[e.RowIndex];
            int appointmentId = GridHelper.GetRowId(dgvAppointments, row, "colAppointmentId");
            if (appointmentId <= 0) return;

            BeginInvoke((MethodInvoker)delegate
            {
                if (!IsDisposed && !_loading) ShowDetails(appointmentId);
            });
        }

        private void dgvAppointments_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.RowIndex >= dgvAppointments.Rows.Count) return;

            // A single click keeps this page focused and refreshes the appointment details below.
            // A deliberate double-click is the shortcut to the matching Billing record.
            DataGridViewRow row = GridHelper.SelectClickedRow(dgvAppointments, e.RowIndex, e.ColumnIndex);
            if (row == null) return;

            int appointmentId = GridHelper.GetRowId(dgvAppointments, row, "colAppointmentId");
            if (appointmentId <= 0) return;

            MainForm main = FindForm() as MainForm;
            if (main != null) main.OpenBilling(appointmentId);
        }

        // ---------------------------------------------------------------- grid colors

        private void dgvAppointments_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            string column = dgvAppointments.Columns[e.ColumnIndex].Name;
            if (column != "colStatus" && column != "colPayment") return;

            // Status colors come from Theme, so every screen uses the same green / amber / red.
            e.CellStyle.ForeColor = Theme.StatusColor(e.Value.ToString());
            // A selected row keeps white text on its highlight, where the color would be unreadable.
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }

        private void dgvDetailServices_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            if (dgvDetailServices.Columns[e.ColumnIndex].Name != "colDetailStatus") return;

            e.CellStyle.ForeColor = Theme.StatusColor(e.Value.ToString());
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }

        // ---------------------------------------------------------------- small helpers

        /// <summary>A time column read back safely whatever the provider hands over.</summary>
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
