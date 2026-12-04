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
        private bool _updatingSchedulingSplit;
        private Label _lblDetailStatus;
        private Label _lblAppointmentPaymentStatus;
        private Label _lblAppointmentPaymentDue;
        private Label _lblDetailTechnician;
        private TableLayoutPanel _detailsRoot;
        private Timer _statusTimer;
        private Panel _bookingHost;
        private AppointmentForm _embeddedBooking;
        private ServiceOperationsForm _embeddedInstant;
        private Button _btnCompleteEarly;
        private Button _btnCheckIn;
        private TableLayoutPanel _completionActionRow;
        private Button _btnServiceOperations;
        private Button _btnAppointmentActions;
        private DataTable _allAppointmentRows;
        private int _appointmentPageIndex;
        private const int AppointmentPageSize = 7;
        private string _lastFilterKey;
        private Button _btnPagePrevious;
        private Button _btnPageNext;
        private Label _lblPage;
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

            _btnCompleteEarly = new Button { Text = "Complete Appointment", Width = 198, Height = 38,
                Margin = new Padding(6, 5, 10, 0), Visible = true, Enabled = false,
                Anchor = AnchorStyles.Right };
            _btnCompleteEarly.FlatStyle = FlatStyle.Flat;
            _btnCompleteEarly.BackColor = Color.FromArgb(45, 126, 91);
            _btnCompleteEarly.ForeColor = Color.White;
            _btnCompleteEarly.Font = new Font("Segoe UI Semibold", 10F);
            _btnCompleteEarly.FlatAppearance.BorderColor = Color.FromArgb(33, 95, 70);
            _btnCompleteEarly.FlatAppearance.MouseOverBackColor = Color.FromArgb(36, 109, 80);
            _btnCompleteEarly.Click += delegate { CompleteSelectedAppointment(); };

            _btnServiceOperations = new Button { Text = "Walk-in Service", Width = 185, Height = 38,
                Margin = new Padding(0, 3, 10, 0), AutoSize = false };
            _btnServiceOperations.FlatStyle = FlatStyle.Flat;
            _btnServiceOperations.Font = new Font("Segoe UI Semibold", 10F);
            _btnServiceOperations.Cursor = Cursors.Hand;
            _btnServiceOperations.BackColor = Color.FromArgb(34, 107, 115);
            _btnServiceOperations.ForeColor = Color.White;
            _btnServiceOperations.FlatAppearance.BorderColor = Color.FromArgb(27, 80, 86);
            _btnServiceOperations.FlatAppearance.MouseOverBackColor = Color.FromArgb(43, 128, 135);
            _btnServiceOperations.Click += delegate
            {
                ShowEmbeddedInstant();
            };

            _btnCheckIn = new Button
            {
                Text = "Check-in", Width = 132, Height = 38,
                Margin = new Padding(0, 5, 5, 5), Enabled = false,
                AutoSize = false, Dock = DockStyle.Fill
            };
            Theme.StyleSecondaryButton(_btnCheckIn);
            _btnCheckIn.Click += delegate
            {
                int appointmentId = CurrentAppointmentId();
                if (appointmentId <= 0) { Messages.Warn("Select an appointment to check in."); return; }
                try
                {
                    ServiceOperationsRepository.CheckIn(appointmentId);
                    Messages.Info("Client checked in. Appointment is now In Progress.");
                    LoadAppointments(appointmentId);
                }
                catch (InvalidOperationException ex) { Messages.Warn(ex.Message); LoadAppointments(appointmentId); }
                catch (Exception ex) { Messages.DbError(ex); }
            };

            // Service-level actions select the service(s) explicitly instead of silently
            // using whichever grid row was last focused. Staff can record No Show;
            // only administrators may move services or release late reservations.
            _btnAppointmentActions = new Button { Text = "More Actions ▼", Width = 148, Height = 38,
                Margin = new Padding(0, 3, 2, 0), AutoSize = false };
            Theme.StyleSecondaryButton(_btnAppointmentActions);
            ContextMenuStrip appointmentActions = new ContextMenuStrip();
            ToolStripMenuItem rescheduleAction = new ToolStripMenuItem("Reschedule Booked Service(s)...");
            rescheduleAction.Click += delegate { RescheduleSelectedServices(); };
            ToolStripMenuItem releaseAction = new ToolStripMenuItem("Release Late Reservation (Admin)");
            releaseAction.Click += delegate
            {
                int id = CurrentAppointmentId(); string reason;
                if (id <= 0 || !AppointmentForm.AskReason(FindForm(), "Late arrival reason / contact attempts", out reason)) return;
                try { ServiceOperationsRepository.ReleaseLate(id, reason);
                    Messages.Info("The reserved slot was released. Reschedule unused services individually."); LoadAppointments(id); }
                catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
                catch (Exception ex) { Messages.DbError(ex); }
            };
            ToolStripMenuItem noShowAction = new ToolStripMenuItem("Mark Booked Service as No Show...");
            noShowAction.Click += btnNoShow_Click;
            appointmentActions.Items.Add(rescheduleAction);
            appointmentActions.Items.Add(releaseAction);
            appointmentActions.Items.Add(noShowAction);
            appointmentActions.Opening += delegate
            {
                rescheduleAction.Enabled = Session.IsAdmin && HasPendingServiceLines();
                releaseAction.Enabled = Session.IsAdmin && CurrentAppointmentId() > 0 && ServiceOperationsRepository.CanReleaseLateToday(CurrentAppointmentId());
                noShowAction.Enabled = (Session.IsAdmin || string.Equals(Session.Role, "Staff", StringComparison.OrdinalIgnoreCase))
                    && HasEligibleNoShowService();
            };
            _btnAppointmentActions.Click += delegate
            { appointmentActions.Show(_btnAppointmentActions, new Point(0, _btnAppointmentActions.Height)); };

            btnRefresh.Visible = false;
            ApplyAppointmentsToolbarLayout();
            BuildAppointmentPager();
            BuildSchedulingTabs();
            BuildWalkInOverview();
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

            // Initialize the default tab explicitly so toolbar actions and panel visibility
            // are identical to the state used after switching back from Walk-in.
            SetSchedulingMode(1);

            _statusTimer = new Timer();
            _statusTimer.Interval = 30000;
            _statusTimer.Tick += delegate
            {
                if (!Visible || _loading || _embeddedBooking != null || _embeddedInstant != null) return;
                if (_showingGeneral) LoadGeneralSchedule();
                else if (_showingWalkIns) LoadWalkInRecords(CurrentWalkInId());
                else LoadAppointments(CurrentAppointmentId());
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

            // Keep the primary actions in a fixed order and place completion at the far right.
            tlpToolbar.SuspendLayout();
            flpButtons.Controls.Clear();
            flpButtons.AutoSize = false;
            flpButtons.WrapContents = false;
            flpButtons.AutoScroll = true;
            flpButtons.Dock = DockStyle.Fill;
            flpButtons.Margin = new Padding(12, 2, 0, 0);
            btnNew.Text = "+ New Appointment";
            btnNew.Width = 170; btnNew.Height = 38; btnNew.Margin = new Padding(0, 3, 10, 0);
            btnReschedule.Width = 132; btnReschedule.Height = 38;
            btnReschedule.Margin = new Padding(0, 3, 10, 0);
            btnCancelAppointment.Width = 170; btnCancelAppointment.Height = 38;
            btnCancelAppointment.Margin = new Padding(0, 3, 2, 0);
            flpButtons.Controls.Add(btnNew);
            // Instant Service belongs to the dedicated Walk-in scheduling tab.
            btnReschedule.Visible = Session.IsAdmin;
            btnCancelAppointment.Visible = Session.IsAdmin;
            flpButtons.Controls.Add(btnReschedule);
            flpButtons.Controls.Add(btnCancelAppointment);

            // The top tab strip owns the More Actions menu; this row holds only the summary.
            tlpToolbar.Controls.Remove(lblSummary);
            tlpToolbar.ColumnStyles[1].SizeType = SizeType.Absolute;
            tlpToolbar.ColumnStyles[1].Width = 370F;
            lblSummary.Dock = DockStyle.Fill;
            lblSummary.TextAlign = ContentAlignment.MiddleRight;
            lblSummary.Margin = new Padding(0, 0, 8, 0);
            tlpToolbar.Controls.Add(lblSummary, 1, 0);
            _completionActionRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Theme.Surface
            };
            _completionActionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
            _completionActionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62F));
            _completionActionRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _btnCompleteEarly.Dock = DockStyle.Fill;
            _btnCompleteEarly.Margin = new Padding(3, 5, 8, 5);
            _completionActionRow.Controls.Add(_btnCheckIn, 0, 0);
            _completionActionRow.Controls.Add(_btnCompleteEarly, 1, 0);
            tlpToolbar.Controls.Add(_completionActionRow, 1, 1);
            tlpToolbar.RowStyles[0].Height = 48F;
            tlpToolbar.RowStyles[1].Height = 52F;
            pnlToolbar.Height = 100;
            tlpToolbar.ResumeLayout(true);
        }

        private void BuildAppointmentPager()
        {
            // A dedicated footer occupies its own row; it never floats over appointment records.
            TableLayoutPanel frame = new TableLayoutPanel { Dock = DockStyle.Fill,
                RowCount = 2, ColumnCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            // Reparent only once. Keep the appointment grid explicitly visible and
            // above the blank host panel (regression: records previously disappeared).
            dgvAppointments.Dock = DockStyle.Fill;
            dgvAppointments.Visible = true;
            dgvAppointments.ColumnHeadersVisible = true;
            frame.Controls.Add(dgvAppointments, 0, 0);
            Panel footer = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
            FlowLayoutPanel controls = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 352,
                WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 5, 0, 0) };
            _btnPagePrevious = new Button { Text = "Previous", Width = 94, Height = 30,
                Margin = new Padding(0, 0, 7, 0) };
            _btnPageNext = new Button { Text = "Next", Width = 88, Height = 30,
                Margin = new Padding(7, 0, 0, 0) };
            Theme.StyleSecondaryButton(_btnPagePrevious);
            Theme.StyleSecondaryButton(_btnPageNext);
            _lblPage = new Label { Text = "Page 1 of 1", AutoSize = false, Width = 116,
                Height = 30, TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI Semibold", 9F), ForeColor = Theme.TextDark };
            controls.Controls.Add(_btnPagePrevious);
            controls.Controls.Add(_lblPage);
            controls.Controls.Add(_btnPageNext);
            footer.Controls.Add(controls);
            frame.Controls.Add(footer, 0, 1);
            // Match the Walk-in host's inner alignment exactly.
            pnlGrid.Margin = Padding.Empty;
            pnlGrid.Padding = new Padding(1);
            dgvAppointments.Margin = Padding.Empty;
            pnlGrid.Controls.Clear();
            pnlGrid.Controls.Add(frame);
            frame.BringToFront();
            _btnPagePrevious.Click += delegate { if (_appointmentPageIndex > 0)
                { _appointmentPageIndex--; RenderAppointmentPage(0); } };
            _btnPageNext.Click += delegate { if (_allAppointmentRows != null &&
                (_appointmentPageIndex + 1) * AppointmentPageSize < _allAppointmentRows.Rows.Count)
                { _appointmentPageIndex++; RenderAppointmentPage(0); } };
        }

        private void CompleteSelectedAppointment()
        {
            if (_showingWalkIns)
            {
                CompleteSelectedWalkIn();
                return;
            }

            int appointmentId = CurrentAppointmentId();
            int serviceLineId = CurrentAppointmentServiceId();
            if (appointmentId <= 0 || serviceLineId <= 0)
            {
                Messages.Warn("Select an appointment and the specific service that has finished.");
                return;
            }
            try
            {
                DataTable lines = AppointmentRepository.GetServiceLines(appointmentId);
                DataRow selected = null;
                foreach (DataRow line in lines.Rows)
                {
                    if (Db.Get<int>(line["appointment_service_id"]) == serviceLineId)
                    { selected = line; break; }
                }
                if (selected == null || !string.Equals(Db.Get<string>(selected["stored_status"]),
                    "Pending", StringComparison.OrdinalIgnoreCase))
                {
                    Messages.Warn("Choose an unfinished service from the Services Availed list.");
                    return;
                }
                DateTime serviceDay = Db.Get<DateTime>(selected["appointment_date"]).Date;
                TimeSpan plannedStart = selected["scheduled_start_time"] == DBNull.Value
                    ? TimeSpan.Zero : (TimeSpan)selected["scheduled_start_time"];
                if (DateTime.Now < serviceDay.Add(plannedStart))
                {
                    Messages.Warn("The service cannot be finished before its scheduled start.");
                    return;
                }
                if (string.Equals(Db.Get<string>(selected["staff_name"]), "Unassigned", StringComparison.OrdinalIgnoreCase))
                {
                    Messages.Warn("Assign a qualified technician before checking out this service.");
                    return;
                }
                decimal amountDue = BillingRepository.GetPlanOutstanding(appointmentId);
                if (amountDue <= 0m)
                {
                    if (!Messages.Confirm("Complete the selected fully-paid appointment service and release its room and staff now?")) return;
                    BillingRepository.CompleteServiceEarly(serviceLineId);
                    Messages.Info("Appointment service completed. Its resources are now available and the dashboard will show the completion.");
                    LoadAppointments(appointmentId);
                    return;
                }
                if (!Messages.Confirm("The service has finished, but there is an Amount Due of ₱" +
                        amountDue.ToString("N2") + ". Open Billing to collect it before completion?")) return;
                MainForm shellForm = FindForm() as MainForm;
                if (shellForm == null) { Messages.Warn("Open Billing from the main window."); return; }
                shellForm.OpenBillingForCompletion(appointmentId, serviceLineId);
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void ucAppointments_ResponsiveResize(object sender, EventArgs e)
        {
            if (_updatingSchedulingSplit || splitMain == null || splitMain.IsDisposed) return;

            // SplitterDistance must remain inside the live panel bounds during initial
            // docking and every resize. Keep both panel minimums at zero, then clamp the
            // divider to the usable height/width (minus the splitter itself).
            int available = splitMain.Orientation == Orientation.Horizontal
                ? splitMain.ClientSize.Height : splitMain.ClientSize.Width;
            int splitter = Math.Max(1, splitMain.SplitterWidth);
            int maximum = available - splitter - 1;
            if (maximum < 1) return;

            int desired = (int)Math.Round((available - splitter) * 0.48);
            desired = Math.Max(1, Math.Min(desired, maximum));

            _updatingSchedulingSplit = true;
            try
            {
                if (splitMain.Panel1MinSize != 0) splitMain.Panel1MinSize = 0;
                if (splitMain.Panel2MinSize != 0) splitMain.Panel2MinSize = 0;
                if (splitMain.SplitterDistance != desired)
                    splitMain.SplitterDistance = desired;
            }
            finally { _updatingSchedulingSplit = false; }
        }

        private void ApplyDetailsCardPolish()
        {
            BackColor = Theme.AppBack;
            pnlToolbar.BackColor = Theme.Surface;
            pnlDetails.BackColor = Theme.AppBack;
            pnlDetails.Padding = new Padding(12);
            pnlDetails.Margin = Padding.Empty;
            splitMain.SplitterWidth = 8;
            splitMain.BackColor = Theme.AppBack;
            ucAppointments_ResponsiveResize(splitMain, EventArgs.Empty);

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
            lblDetailSchedule.Font = new Font("Segoe UI Semibold", 11F);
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
            BuildPaymentStatusCard(paymentCard, lblDetailPayment,
                out _lblAppointmentPaymentStatus, out _lblAppointmentPaymentDue);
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


        // Shared payment card for appointments and instant visits.
        // Status is prominent; the collected and due amounts are separate lines.
        private static void BuildPaymentStatusCard(Panel card, Label paidLabel,
            out Label statusLabel, out Label dueLabel)
        {
            card.Controls.Clear();
            TableLayoutPanel content = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
                Margin = Padding.Empty, Padding = new Padding(11, 4, 7, 3)
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 19F));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 25F));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 19F));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            card.Controls.Add(content);
            Label heading = new Label
            {
                Text = "Payment", Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.5F), ForeColor = Theme.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty
            };
            content.Controls.Add(heading, 0, 0);
            statusLabel = new Label
            {
                Text = "Status: —", Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 11.7F),
                ForeColor = Theme.TextDark, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, Margin = Padding.Empty
            };
            content.Controls.Add(statusLabel, 0, 1);
            paidLabel.Dock = DockStyle.Fill;
            paidLabel.Font = new Font("Segoe UI Semibold", 9.2F);
            paidLabel.ForeColor = Theme.TextDark;
            paidLabel.TextAlign = ContentAlignment.MiddleLeft;
            paidLabel.AutoEllipsis = false;
            paidLabel.Margin = Padding.Empty;
            paidLabel.Padding = Padding.Empty;
            content.Controls.Add(paidLabel, 0, 2);
            dueLabel = new Label
            {
                Text = "Amount Due: —", Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 9.2F),
                ForeColor = Theme.PrimaryDark, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = false, Margin = Padding.Empty
            };
            content.Controls.Add(dueLabel, 0, 3);
        }

        private static void SetPaymentStatusCard(Label status, Label paidLine,
            Label dueLine, string paymentStatus, decimal amountPaid, decimal total, decimal due)
        {
            // A cancelled or no-show booking may retain payment without performing a
            // service. Do not call its retained payment an ordinary completed sale.
            if (string.Equals(paymentStatus, "Forfeited", StringComparison.OrdinalIgnoreCase))
            {
                status.Text = "Status: Retained";
                status.ForeColor = Color.FromArgb(176, 95, 25);
                paidLine.Text = "Retained (non-refundable): " + Money(amountPaid);
                dueLine.Text = "Amount Due: " + Money(0m);
                dueLine.ForeColor = Theme.Success;
                return;
            }
            // Calculate from the amount due, not a possibly stale stored status.
            bool fullyPaid = due <= 0m;
            bool partiallyPaid = !fullyPaid && (amountPaid > 0m ||
                string.Equals(paymentStatus, "Partial", StringComparison.OrdinalIgnoreCase));
            string display = fullyPaid ? "Paid" : partiallyPaid ? "Partial" : "Unpaid";
            status.Text = "Status: " + display;
            status.ForeColor = fullyPaid ? Theme.Success :
                partiallyPaid ? Color.FromArgb(190, 111, 18) : Color.FromArgb(190, 50, 44);
            paidLine.Text = "Paid: " + Money(amountPaid) + " of " + Money(total);
            dueLine.Text = "Amount Due: " + Money(Math.Max(0m, due));
            dueLine.ForeColor = due > 0m ? Color.FromArgb(190, 111, 18) : Theme.Success;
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
            // Completion is a recorded staff action, not a side effect of viewing the schedule.
            string status = cboStatus.SelectedItem == null ? "All" : cboStatus.SelectedItem.ToString();
            string clientSearch = (txtSearch.Text ?? string.Empty).Trim();
            string filter = status + "|" + clientSearch + "|" + _dateFilterActive + "|" +
                (_dateFilterActive ? dtpDate.Value.Date.ToString("yyyy-MM-dd") : "all");
            if (!string.Equals(filter, _lastFilterKey, StringComparison.Ordinal))
            { _appointmentPageIndex = 0; _lastFilterKey = filter; }
            try
            {
                if (clientSearch.Length > 0)
                    _allAppointmentRows = AppointmentRepository.GetByClientSearch(status, clientSearch);
                else if (_dateFilterActive)
                    _allAppointmentRows = AppointmentRepository.GetByDate(dtpDate.Value.Date, status, string.Empty);
                else
                    _allAppointmentRows = AppointmentRepository.GetAll(status);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }
            if (keepAppointmentId > 0 && _allAppointmentRows != null)
            {
                for (int i = 0; i < _allAppointmentRows.Rows.Count; i++)
                {
                    if (Db.Get<int>(_allAppointmentRows.Rows[i]["appointment_id"]) == keepAppointmentId)
                    { _appointmentPageIndex = i / AppointmentPageSize; break; }
                }
            }
            RenderAppointmentPage(keepAppointmentId);
        }

        private void RenderAppointmentPage(int keepAppointmentId)
        {
            if (_allAppointmentRows == null) return;
            int total = _allAppointmentRows.Rows.Count;
            int pages = Math.Max(1, (total + AppointmentPageSize - 1) / AppointmentPageSize);
            _appointmentPageIndex = Math.Max(0, Math.Min(_appointmentPageIndex, pages - 1));
            DataTable visible = _allAppointmentRows.Clone();
            int first = _appointmentPageIndex * AppointmentPageSize;
            int last = Math.Min(first + AppointmentPageSize, total);
            for (int i = first; i < last; i++) visible.ImportRow(_allAppointmentRows.Rows[i]);
            _loading = true;
            try
            {
                dgvAppointments.DataSource = visible;
                GridHelper.StampRowIds(dgvAppointments, "colAppointmentId");
                dgvAppointments.ClearSelection();
                bool selected = GridHelper.SelectRowById(dgvAppointments, "colAppointmentId", keepAppointmentId);
                if (!selected && dgvAppointments.Rows.Count > 0)
                    GridHelper.SelectFirstRow(dgvAppointments, "colAppointmentId");
            }
            finally { _loading = false; }
            if (_lblPage != null) _lblPage.Text = "Page " + (_appointmentPageIndex + 1) + " of " + pages;
            if (_btnPagePrevious != null) _btnPagePrevious.Enabled = _appointmentPageIndex > 0;
            if (_btnPageNext != null) _btnPageNext.Enabled = _appointmentPageIndex < pages - 1;
            UpdateSummary();
            int id = CurrentAppointmentId();
            if (id > 0) ShowDetails(id); else ClearDetails();
        }

        /// <summary>The strip on the toolbar: how busy the day is (the example "3 appointments - 1 massage").</summary>
        private void UpdateSummary()
        {
            string clientSearch = (txtSearch.Text ?? string.Empty).Trim();
            if (clientSearch.Length > 0)
            {
                int shown = _allAppointmentRows == null ? 0 : _allAppointmentRows.Rows.Count;
                lblSummary.Text = shown + (shown == 1 ? " appointment" : " appointments") + " found for this client";
                return;
            }

            int total = _allAppointmentRows == null ? 0 : _allAppointmentRows.Rows.Count;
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
                total = _allAppointmentRows == null ? 0 : _allAppointmentRows.Rows.Count;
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

            // Date on the first line; time underneath. The source is already in the grid.
            lblDetailSchedule.Text = Db.Get<DateTime>(row["appointment_date"]).ToString("MMM dd, yyyy") +
                Environment.NewLine + Clock(start) + " – " + Clock(end);

            UpdateAppointmentPaymentCard(appointmentId);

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
            if (_btnCheckIn != null)
            {
                string storedStatus = Db.Get<string>(row["status"]);
                bool mayCheckIn = storedStatus == "Upcoming" || storedStatus == "Ongoing";
                try
                {
                    _btnCheckIn.Enabled = isToday && mayCheckIn && !ServiceOperationsRepository.HasCheckedIn(appointmentId);
                }
                catch (Exception) { _btnCheckIn.Enabled = false; }
            }
            btnReschedule.Enabled = Session.IsAdmin && upcoming;
            btnCancelAppointment.Enabled = Session.IsAdmin && upcoming;
            UpdateServiceNoShowButton();
        }

        /// <summary>Empties the card and switches off every action that needs an appointment.</summary>
        private void ClearDetails()
        {
            lblDetailClient.Text = "Select an appointment";
            lblDetailSchedule.Text = "-";
            lblDetailPayment.Text = "Paid: —";
            if (_lblAppointmentPaymentStatus != null) _lblAppointmentPaymentStatus.Text = "Status: —";
            if (_lblAppointmentPaymentDue != null) _lblAppointmentPaymentDue.Text = "Amount Due: —";
            if (_lblDetailStatus != null) _lblDetailStatus.Text = "-";
            if (_lblDetailTechnician != null) _lblDetailTechnician.Text = "-";
            txtDetailNotes.Text = string.Empty;
            tlpNotes.Visible = false;
            if (_detailsRoot != null && _detailsRoot.RowStyles.Count > 2) _detailsRoot.RowStyles[2].Height = 0F;
            dgvDetailServices.DataSource = null;

            btnStart.Enabled = false;
            btnReschedule.Enabled = false;
            btnCancelAppointment.Enabled = false;
            if (_btnCompleteEarly != null) _btnCompleteEarly.Enabled = false;
            if (_btnCheckIn != null) _btnCheckIn.Enabled = false;
        }

        private void UpdateAppointmentPaymentCard(int appointmentId)
        {
            if (_lblAppointmentPaymentStatus == null || _lblAppointmentPaymentDue == null) return;
            try
            {
                DataRow billing = BillingRepository.GetByAppointment(appointmentId);
                if (billing == null)
                {
                    _lblAppointmentPaymentStatus.Text = "Status: Unpaid";
                    _lblAppointmentPaymentStatus.ForeColor = Color.FromArgb(190, 50, 44);
                    lblDetailPayment.Text = "Paid: —";
                    _lblAppointmentPaymentDue.Text = "Amount Due: —";
                    return;
                }
                decimal total = Db.Get<decimal>(billing["total_amount"]);
                decimal paid = Db.Get<decimal>(billing["paid_amount"]);
                decimal due = Db.Get<decimal>(billing["balance_due"]);
                string status = Db.Get<string>(billing["payment_status"], "Unpaid");
                if (string.Equals(Db.Get<string>(billing["downpayment_status"]), "Forfeited",
                    StringComparison.OrdinalIgnoreCase)) status = "Forfeited";
                SetPaymentStatusCard(_lblAppointmentPaymentStatus, lblDetailPayment,
                    _lblAppointmentPaymentDue, status, paid, total, due);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                _lblAppointmentPaymentStatus.Text = "Status: —";
                lblDetailPayment.Text = "Paid: —";
                _lblAppointmentPaymentDue.Text = "Amount Due: —";
            }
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
            if (dtpDate.Value.Date == DateTime.Today)
            {
                if (_showingGeneral) LoadGeneralSchedule();
                else if (_showingWalkIns) LoadWalkInRecords(CurrentWalkInId());
                else LoadAppointments(0);
            }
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
            if (dtpDate.Value.Date == target)
            {
                if (_showingGeneral) LoadGeneralSchedule();
                else if (_showingWalkIns) LoadWalkInRecords(CurrentWalkInId());
                else LoadAppointments(0);
            }
            else dtpDate.Value = target;
        }

        private void dtpDate_ValueChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            _dateFilterActive = true;
            SetDateFilterDisplay();
            if (_showingGeneral) LoadGeneralSchedule();
            else if (_showingWalkIns) LoadWalkInRecords(0);
            else LoadAppointments(0);
        }

        private void dtpDate_CloseUp(object sender, EventArgs e)
        {
            if (_loading || _dateFilterActive) return;

            // In All Dates mode the picker can already contain today's value. Choosing today
            // therefore produces no ValueChanged event; closing the calendar is the user's
            // explicit request to use the displayed day as a filter.
            _dateFilterActive = true;
            SetDateFilterDisplay();
            if (_showingGeneral) LoadGeneralSchedule();
            else if (_showingWalkIns) LoadWalkInRecords(0);
            else LoadAppointments(0);
        }

        private void cboStatus_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            if (_showingGeneral) LoadGeneralSchedule();
            else if (_showingWalkIns) LoadWalkInRecords(0);
            else LoadAppointments(0);
        }

        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            UpdateDateFilterAvailability();
            if (_showingGeneral) LoadGeneralSchedule();
            else if (_showingWalkIns) LoadWalkInRecords(0);
            else LoadAppointments(0);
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

            SetSchedulingMode(_schedulingMode);
            if (_schedulingMode == 2) LoadAppointments(savedId);
        }

        private void ShowEmbeddedInstant()
        {
            MainForm shell = FindForm() as MainForm;
            if (shell != null) shell.SetAppointmentsHeader("Walk-in Service");
            pnlToolbar.Visible = false;
            splitMain.Visible = false;

            if (_bookingHost == null)
            {
                _bookingHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.AppBack };
                Controls.Add(_bookingHost);
            }
            _bookingHost.Controls.Clear();
            _bookingHost.Visible = true;
            _bookingHost.BringToFront();
            _embeddedInstant = new ServiceOperationsForm();
            _embeddedInstant.TopLevel = false;
            _embeddedInstant.WindowState = FormWindowState.Normal;
            _embeddedInstant.MinimumSize = Size.Empty;
            _embeddedInstant.FormBorderStyle = FormBorderStyle.None;
            _embeddedInstant.Dock = DockStyle.Fill;
            _embeddedInstant.FormClosed += EmbeddedInstant_FormClosed;
            _bookingHost.Controls.Add(_embeddedInstant);
            _embeddedInstant.Show();
        }

        // Called by the short-distance header navigation; the existing close handler
        // restores the scheduling toolbar and whichever schedule tab was open.
        public void ReturnFromInstantServiceToSchedules()
        {
            if (_embeddedInstant != null && !_embeddedInstant.IsDisposed)
                _embeddedInstant.Close();
        }

        private void EmbeddedInstant_FormClosed(object sender, FormClosedEventArgs e)
        {
            _embeddedInstant = null;
            if (_bookingHost != null)
            {
                _bookingHost.Controls.Clear();
                _bookingHost.Visible = false;
                _bookingHost.SendToBack();
            }
            pnlToolbar.Visible = true;
            splitMain.Visible = true;
            MainForm shell = FindForm() as MainForm;
            if (shell != null) shell.SetAppointmentsHeader(null);
            SetSchedulingMode(_schedulingMode);
        }

        private void btnReschedule_Click(object sender, EventArgs e)
        {
            if (!Session.IsAdmin) { Messages.Warn("Only an administrator can reschedule."); return; }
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

        private bool HasPendingServiceLines()
        {
            if (CurrentAppointmentId() <= 0) return false;
            if (_lblDetailStatus != null &&
                (_lblDetailStatus.Text == "Cancelled" || _lblDetailStatus.Text == "No Show" ||
                 _lblDetailStatus.Text == "Completed")) return false;
            foreach (DataGridViewRow gridRow in dgvDetailServices.Rows)
            {
                DataRowView view = gridRow.DataBoundItem as DataRowView;
                if (view != null && string.Equals(Db.Get<string>(view.Row["stored_status"]),
                    "Pending", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private bool HasEligibleNoShowService()
        {
            if (CurrentAppointmentId() <= 0) return false;
            int grace;
            try { grace = ServiceOperationsRepository.GraceMinutes(); }
            catch (Exception) { return false; }
            foreach (DataGridViewRow gridRow in dgvDetailServices.Rows)
            {
                DataRowView view = gridRow.DataBoundItem as DataRowView;
                if (view == null || !string.Equals(Db.Get<string>(view.Row["stored_status"]),
                    "Pending", StringComparison.OrdinalIgnoreCase)) continue;
                TimeSpan start = view.Row["scheduled_start_time"] == DBNull.Value
                    ? TimeSpan.Zero : (TimeSpan)view.Row["scheduled_start_time"];
                if (start <= TimeSpan.Zero) continue;
                DateTime date = Db.Get<DateTime>(view.Row["appointment_date"]).Date;
                if (DateTime.Now >= date.Add(start).AddMinutes(grace)) return true;
            }
            return false;
        }

        private void UpdateServiceNoShowButton()
        {
            // Completion remains service-level; the more-actions dropdown opens the
            // explicit selection dialog rather than depending on a current grid row.
            if (_btnCompleteEarly == null) return;
            _btnCompleteEarly.Enabled = HasPendingServiceLines();
        }

        private void dgvDetailServices_SelectionChanged(object sender, EventArgs e)
        {
            UpdateServiceNoShowButton();
        }

        private void dgvDetailServices_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0) UpdateServiceNoShowButton();
        }

        private void RescheduleSelectedServices()
        {
            if (!Session.IsAdmin) { Messages.Warn("Only the administrator may reschedule booked services."); return; }
            int appointmentId = CurrentAppointmentId();
            if (appointmentId <= 0) { Messages.Warn("Select an appointment first."); return; }
            try
            {
                DataTable lines = ServiceReschedulingRepository.GetBookedServices(appointmentId);
                System.Collections.Generic.List<ServiceMove> moves;
                string reason;
                if (!AppointmentServicePicker.PickReschedule(FindForm(), lines, out moves, out reason)) return;
                ServiceReschedulingRepository.Save(moves, reason);
                Messages.Info(moves.Count + (moves.Count == 1 ? " service" : " services") +
                    " rescheduled. Unselected services and existing payments are unchanged.");
                LoadAppointments(appointmentId);
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); LoadAppointments(appointmentId); }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void btnNoShow_Click(object sender, EventArgs e)
        {
            if (!Session.IsAdmin && !string.Equals(Session.Role, "Staff", StringComparison.OrdinalIgnoreCase))
            { Messages.Warn("Only signed-in staff or administrators may record a No Show."); return; }
            int appointmentId = CurrentAppointmentId();
            if (appointmentId <= 0) { Messages.Warn("Select an appointment first."); return; }
            try
            {
                DataTable lines = AppointmentRepository.GetServiceLines(appointmentId);
                int selectedLine; string selectedName;
                int graceMinutes = ServiceOperationsRepository.GraceMinutes();
                if (!AppointmentServicePicker.PickNoShow(FindForm(), lines, graceMinutes,
                    out selectedLine, out selectedName))
                {
                    if (!HasEligibleNoShowService())
                        Messages.Warn("No unused service is eligible for No Show yet. Wait until its scheduled start and the " +
                            graceMinutes + "-minute grace period have passed.");
                    return;
                }
                if (!Messages.Confirm("Mark " + selectedName + " as NO SHOW?" + Environment.NewLine + Environment.NewLine +
                    "Only this service will close. Its eligible reservation payment share is retained under the no-show policy; " +
                    "the other booked services remain unchanged.")) return;
                string reason;
                if (!AppointmentForm.AskReason(this, "No-show reason / contact attempts (required)", out reason)) return;
                if (string.IsNullOrWhiteSpace(reason)) { Messages.Warn("Enter the no-show reason."); return; }
                decimal forfeited = AppointmentRepository.MarkServiceNoShow(selectedLine, reason);
                Messages.Info("Service recorded as No Show." +
                    (forfeited > 0m ? " Retained fee: " + Money(forfeited) : " No verified payment was available for forfeiture.") +
                    " Other services are unchanged.");
                LoadAppointments(appointmentId);
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); LoadAppointments(appointmentId); }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void btnCancelAppointment_Click(object sender, EventArgs e)
        {
            if (!Session.IsAdmin) { Messages.Warn("Only an administrator can cancel an appointment."); return; }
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

            string reason = string.Empty;
            if (!AppointmentForm.AskReason(this, "Cancellation reason (required for audit)", out reason)) return;
            if (string.IsNullOrWhiteSpace(reason))
            {
                Messages.Warn("Enter a cancellation reason for the owner's records.");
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
