using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    /// <summary>
    /// Two clearly separated scheduling ledgers. Appointments keep their existing booking
    /// grid and service summary; walk-ins use their own database rows, but the same
    /// staff and treatment-room availability rules at the repository level.
    /// </summary>
    public partial class ucAppointments
    {
        private bool _showingWalkIns;
        private bool _showingGeneral;
        private int _schedulingMode = 1;  // Walk-in Service (1) or Appointments (2)
        private Button _generalTabButton;
        private Panel _generalListHost, _generalDetailsHost;
        private DataGridView _generalGrid;
        private Label _generalPageLabel;
        private Label _generalClientDetail, _generalScheduleDetail, _generalStatusDetail,
            _generalPaymentStatus, _generalPaidDetail, _generalDueDetail, _generalStaffDetail;
        private DataGridView _generalServicesGrid;
        private Button _generalPrev, _generalNext;
        private DataTable _generalRows;
        private int _generalPageIndex;
        private const int GeneralPageSize = 7;
        private bool _loadingWalkIns;
        private Panel _schedulingTabStrip;
        private Panel _schedulingActionsHost;
        private Button _appointmentsTabButton;
        private Button _walkInsTabButton;
        private Button _btnPrintWalkIn;
        private Panel _walkInListHost;
        private Panel _walkInDetailsHost;
        private TableLayoutPanel _schedulingRoot;
        private DataGridView _walkInGrid;
        private DataGridView _walkInDetailLines;
        private Label _walkInClientDetail;
        private Label _walkInTimeDetail;
        private Label _walkInStatusDetail;
        private Label _walkInPaymentDetail;
        private Label _walkInPaymentStatus;
        private Label _walkInPaymentDue;
        private Label _walkInStaffDetail;
        private DataTable _walkInAllRows;
        private int _walkInPageIndex;
        private const int WalkInPageSize = 7;
        private Button _walkInPrevious;
        private Button _walkInNext;
        private Label _walkInPageLabel;

        private static Button SchedulingButton(string caption, bool selected)
        {
            Button button = new Button
            {
                Text = caption, Height = 39, Width = 235, AutoSize = false,
                Font = new Font("Segoe UI Semibold", 10F), Cursor = Cursors.Hand,
                FlatStyle = FlatStyle.Flat,
                BackColor = selected ? Color.FromArgb(156, 113, 48) : Color.FromArgb(251, 247, 241),
                ForeColor = selected ? Color.White : Color.FromArgb(85, 59, 38),
                Margin = new Padding(0, 0, 6, 0)
            };
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(206, 181, 144);
            return button;
        }

        private void BuildSchedulingTabs()
        {
            // Both scheduling workflows share one SplitContainer. This guarantees that
            // their list, pager, lower summary and splitter position are identical.
            pnlToolbar.SuspendLayout();

            _schedulingTabStrip = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(12, 6, 12, 5),
                Margin = Padding.Empty
            };
            // Thin warm separator beneath either tab, matching the summary-panel divider.
            _schedulingTabStrip.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen line = new Pen(Theme.Border))
                    e.Graphics.DrawLine(line, 0, Math.Max(0, _schedulingTabStrip.Height - 1),
                        Math.Max(0, _schedulingTabStrip.Width - 1), Math.Max(0, _schedulingTabStrip.Height - 1));
            };
            FlowLayoutPanel tabs = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                Width = 365,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            _walkInsTabButton = SchedulingButton("Walk-in Service", true);
            _walkInsTabButton.Width = 178;
            _appointmentsTabButton = SchedulingButton("Appointments", false);
            _appointmentsTabButton.Width = 168;
            tabs.Controls.Add(_walkInsTabButton);
            tabs.Controls.Add(_appointmentsTabButton);
            _schedulingTabStrip.Controls.Add(tabs);

            // Low-frequency actions belong beside the scheduling tabs, not in the filters row.
            // A padded container preserves a full-height button without overlapping the grid.
            _schedulingActionsHost = new Panel
            {
                Dock = DockStyle.Right, Width = 185,
                BackColor = Color.White, Padding = new Padding(3, 1, 3, 1)
            };
            _btnAppointmentActions.Text = "More Actions  ▾";
            _btnAppointmentActions.Dock = DockStyle.Fill;
            _btnAppointmentActions.Margin = Padding.Empty;
            _btnAppointmentActions.Font = new Font("Segoe UI Semibold", 10F);
            _btnAppointmentActions.FlatStyle = FlatStyle.Flat;
            _btnAppointmentActions.FlatAppearance.BorderSize = 1;
            _btnAppointmentActions.FlatAppearance.BorderColor = Theme.InputBorder;
            _btnAppointmentActions.BackColor = Theme.InputBack;
            _btnAppointmentActions.ForeColor = Theme.PrimaryDark;
            _schedulingActionsHost.Controls.Add(_btnAppointmentActions);
            _schedulingTabStrip.Controls.Add(_schedulingActionsHost);
            _schedulingActionsHost.BringToFront();

            _walkInsTabButton.Click += delegate { SetSchedulingMode(1); };
            _appointmentsTabButton.Click += delegate { SetSchedulingMode(2); };

            // Walk-in creation is the leftmost action in its own tab, using the same
            // primary-button style and dimensions as New Appointment.
            _btnServiceOperations.Text = "+ Walk-in Service";
            _btnServiceOperations.Width = 170;
            _btnServiceOperations.Height = 38;
            _btnServiceOperations.Margin = new Padding(0, 3, 10, 0);
            Theme.StylePrimaryButton(_btnServiceOperations);

            _btnPrintWalkIn = new Button
            {
                Text = "Print Service Statement",
                Width = 174,
                Height = 38,
                Margin = new Padding(0, 3, 10, 0),
                AutoSize = false
            };
            Theme.StyleSecondaryButton(_btnPrintWalkIn);
            _btnPrintWalkIn.Click += delegate
            {
                int id = CurrentWalkInId();
                if (id <= 0) { Messages.Warn("Select a walk-in visit first."); return; }
                ServiceOperationsForm.PrintVisit(id);
            };

            if (flpButtons.Controls.Contains(_btnServiceOperations))
                flpButtons.Controls.Remove(_btnServiceOperations);

            _schedulingRoot = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Theme.AppBack,
                Margin = Padding.Empty,
                Padding = new Padding(10, 7, 10, 9)
            };
            _schedulingRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _schedulingRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 53F));
            _schedulingRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 102F));
            _schedulingRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(_schedulingRoot);
            _schedulingRoot.BringToFront();
            _schedulingRoot.Controls.Add(_schedulingTabStrip, 0, 0);

            pnlToolbar.Dock = DockStyle.Fill;
            pnlToolbar.Margin = Padding.Empty;
            pnlToolbar.Padding = Padding.Empty;
            tlpToolbar.Dock = DockStyle.Fill;
            tlpToolbar.Visible = true;
            _schedulingRoot.Controls.Add(pnlToolbar, 0, 1);

            // Reset the design-time divider before docking. A stale distance (300 px)
            // can be invalid during the brief zero-size layout pass on first display.
            splitMain.Panel1MinSize = 0;
            splitMain.Panel2MinSize = 0;
            splitMain.SplitterWidth = 9;
            splitMain.BackColor = Theme.AppBack;
            // A fine separator stays visible on both tabs because they share this splitter.
            splitMain.Paint += delegate(object sender, PaintEventArgs e)
            {
                Rectangle area = splitMain.SplitterRectangle;
                int y = area.Top + area.Height / 2;
                using (Pen line = new Pen(Theme.Border))
                    e.Graphics.DrawLine(line, 9, y, Math.Max(10, splitMain.ClientSize.Width - 10), y);
            };
            splitMain.SplitterDistance = 1;
            splitMain.Dock = DockStyle.Fill;
            splitMain.Margin = Padding.Empty;
            splitMain.Visible = true;
            _schedulingRoot.Controls.Add(splitMain, 0, 2);
            splitMain.SizeChanged -= ucAppointments_ResponsiveResize;
            splitMain.SizeChanged += ucAppointments_ResponsiveResize;
            _schedulingRoot.Layout += delegate
            {
                if (splitMain != null && !splitMain.IsDisposed)
                    ucAppointments_ResponsiveResize(splitMain, EventArgs.Empty);
            };

            pnlToolbar.ResumeLayout(true);
            _schedulingRoot.PerformLayout();
        }

        private void BuildWalkInOverview()
        {
            // The walk-in list and summary live in the same Panel1 / Panel2 as the
            // appointment list and summary. Match the appointment panels' exact
            // padding, borders and grid styles, so switching tabs does not shift them.
            pnlGrid.BackColor = Color.White;
            pnlGrid.BorderStyle = BorderStyle.FixedSingle;
            pnlGrid.Padding = new Padding(1);
            pnlGrid.Margin = Padding.Empty;
            pnlDetails.BackColor = Theme.AppBack;
            pnlDetails.BorderStyle = BorderStyle.FixedSingle;
            pnlDetails.Padding = new Padding(12);
            pnlDetails.Margin = Padding.Empty;
            _walkInListHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = pnlGrid.Padding,
                Margin = pnlGrid.Margin,
                Visible = false
            };
            splitMain.Panel1.Controls.Add(_walkInListHost);

            TableLayoutPanel listFrame = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                RowCount = 2,
                ColumnCount = 1,
                BackColor = Color.White,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            // Exactly the same two-row geometry as BuildAppointmentPager().
            listFrame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            listFrame.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            listFrame.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            _walkInListHost.Controls.Add(listFrame);

            _walkInGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Margin = dgvAppointments.Margin
            };
            Theme.StyleGrid(_walkInGrid);
            _walkInGrid.BorderStyle = dgvAppointments.BorderStyle;
            _walkInGrid.CellBorderStyle = dgvAppointments.CellBorderStyle;
            _walkInGrid.ColumnHeadersBorderStyle = dgvAppointments.ColumnHeadersBorderStyle;
            _walkInGrid.BackgroundColor = dgvAppointments.BackgroundColor;
            _walkInGrid.GridColor = dgvAppointments.GridColor;
            _walkInGrid.ColumnHeadersDefaultCellStyle = dgvAppointments.ColumnHeadersDefaultCellStyle;
            _walkInGrid.DefaultCellStyle = dgvAppointments.DefaultCellStyle;
            _walkInGrid.AlternatingRowsDefaultCellStyle = dgvAppointments.AlternatingRowsDefaultCellStyle;
            _walkInGrid.ColumnHeadersHeightSizeMode = dgvAppointments.ColumnHeadersHeightSizeMode;
            _walkInGrid.AllowUserToResizeRows = false;
            _walkInGrid.RowTemplate.Height = 34;
            _walkInGrid.ColumnHeadersHeight = 36;
            AddWalkInColumn("visit_id", "ID", 0F, true);
            AddWalkInColumn("Date", "Date", 12F, false);
            AddWalkInColumn("Time", "Time", 12F, false);
            AddWalkInColumn("Client", "Client", 18F, false);
            AddWalkInColumn("Services", "Services", 22F, false);
            AddWalkInColumn("Staff", "Technician", 15F, false);
            AddWalkInColumn("Room", "Room", 11F, false);
            AddWalkInColumn("Source", "Source", 10F, false);
            AddWalkInColumn("Status", "Status", 9F, false);
            AddWalkInColumn("Payment", "Payment", 9F, false);
            AddWalkInColumn("Total", "Total", 10F, false);
            // Match the fixed Date/Time widths of the Appointments tab; fill weights
            // alone made the Walk-in grid shift noticeably when switching tabs.
            _walkInGrid.Columns["Date"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            _walkInGrid.Columns["Date"].MinimumWidth = 100;
            _walkInGrid.Columns["Date"].Width = 108;
            _walkInGrid.Columns["Time"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            _walkInGrid.Columns["Time"].MinimumWidth = 135;
            _walkInGrid.Columns["Time"].Width = 145;
            _walkInGrid.SelectionChanged += delegate
            {
                if (!_loadingWalkIns) ShowWalkInDetails(CurrentWalkInId());
            };
            listFrame.Controls.Add(_walkInGrid, 0, 0);

            Panel pager = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Margin = Padding.Empty };
            FlowLayoutPanel pagerActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 352,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 5, 0, 0),
                Margin = Padding.Empty
            };
            _walkInPrevious = new Button { Text = "Previous", Width = 94, Height = 30, Margin = new Padding(0, 0, 7, 0) };
            _walkInNext = new Button { Text = "Next", Width = 88, Height = 30, Margin = new Padding(7, 0, 0, 0) };
            _walkInPageLabel = new Label
            {
                Text = "Page 1 of 1",
                AutoSize = false,
                Width = 116,
                Height = 30,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI Semibold", 9F),
                ForeColor = Theme.TextDark
            };
            Theme.StyleSecondaryButton(_walkInPrevious);
            Theme.StyleSecondaryButton(_walkInNext);
            pagerActions.Controls.Add(_walkInPrevious);
            pagerActions.Controls.Add(_walkInPageLabel);
            pagerActions.Controls.Add(_walkInNext);
            pager.Controls.Add(pagerActions);
            listFrame.Controls.Add(pager, 0, 1);
            _walkInPrevious.Click += delegate
            {
                if (_walkInPageIndex > 0) { _walkInPageIndex--; RenderWalkInPage(0); }
            };
            _walkInNext.Click += delegate
            {
                if (_walkInAllRows != null && (_walkInPageIndex + 1) * WalkInPageSize < _walkInAllRows.Rows.Count)
                { _walkInPageIndex++; RenderWalkInPage(0); }
            };

            _walkInDetailsHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.AppBack,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = pnlDetails.Padding,
                Margin = pnlDetails.Margin,
                Visible = false
            };
            splitMain.Panel2.Controls.Add(_walkInDetailsHost);

            // This is the same three-row detail card layout used by Appointments:
            // five summary cards, service lines, and the collapsed notes row.
            TableLayoutPanel detailRoot = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Theme.AppBack,
                Padding = Padding.Empty,
                Margin = Padding.Empty
            };
            detailRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            detailRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 110F));
            detailRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            detailRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));
            _walkInDetailsHost.Controls.Add(detailRoot);

            TableLayoutPanel cards = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 5,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 8)
            };
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23F));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19F));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14F));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16F));
            cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            detailRoot.Controls.Add(cards, 0, 0);

            Panel clientCard = DetailCard(Color.FromArgb(250, 248, 244));
            TableLayoutPanel clientLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            clientLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66F));
            clientLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            clientCard.Controls.Add(clientLayout);
            PictureBox avatar = new PictureBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(12, 14, 6, 14),
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = IconHelper.Load("UserIconYellowishColorTransparent", 46)
            };
            clientLayout.Controls.Add(avatar, 0, 0);
            _walkInClientDetail = new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 12F),
                ForeColor = Theme.TextDark,
                Padding = new Padding(0, 3, 8, 3),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Select a walk-in visit"
            };
            clientLayout.Controls.Add(_walkInClientDetail, 1, 0);
            cards.Controls.Add(clientCard, 0, 0);

            Panel scheduleCard = DetailCard(Theme.Surface);
            scheduleCard.Controls.Add(DetailSmallTitle("Schedule"));
            _walkInTimeDetail = new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 11F),
                ForeColor = Theme.TextDark,
                Padding = new Padding(12, 0, 10, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "—"
            };
            scheduleCard.Controls.Add(_walkInTimeDetail);
            cards.Controls.Add(scheduleCard, 1, 0);

            Panel statusCard = DetailCard(Color.FromArgb(242, 246, 243));
            statusCard.Controls.Add(DetailSmallTitle("Status"));
            _walkInStatusDetail = new Label
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 0, 10, 0),
                Font = new Font("Segoe UI Semibold", 14F),
                ForeColor = Theme.Success,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "—"
            };
            statusCard.Controls.Add(_walkInStatusDetail);
            cards.Controls.Add(statusCard, 2, 0);

            Panel paymentCard = DetailCard(Theme.Surface);
            _walkInPaymentDetail = new Label { Text = "Paid: —" };
            BuildPaymentStatusCard(paymentCard, _walkInPaymentDetail,
                out _walkInPaymentStatus, out _walkInPaymentDue);
            cards.Controls.Add(paymentCard, 3, 0);

            Panel staffCard = DetailCard(Theme.Surface);
            staffCard.Controls.Add(DetailSmallTitle("Assigned Staff"));
            _walkInStaffDetail = new Label
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 0, 10, 0),
                Font = new Font("Segoe UI Semibold", 10F),
                ForeColor = Theme.TextDark,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Text = "—"
            };
            staffCard.Controls.Add(_walkInStaffDetail);
            cards.Controls.Add(staffCard, 4, 0);

            Panel servicesCard = DetailCard(Theme.Surface);
            servicesCard.Margin = new Padding(0);
            servicesCard.Padding = new Padding(8, 6, 8, 8);
            detailRoot.Controls.Add(servicesCard, 0, 1);
            TableLayoutPanel servicesLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            servicesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            servicesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            servicesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            servicesCard.Controls.Add(servicesLayout);
            Label title = new Label
            {
                Dock = DockStyle.Fill,
                Text = "Services Availed",
                Font = new Font("Segoe UI Semibold", 12F),
                ForeColor = Theme.TextDark,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(4, 0, 0, 0)
            };
            servicesLayout.Controls.Add(title, 0, 0);

            _walkInDetailLines = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Margin = new Padding(0, 4, 0, 0)
            };
            Theme.StyleGrid(_walkInDetailLines);
            _walkInDetailLines.RowTemplate.Height = 36;
            _walkInDetailLines.ColumnHeadersHeight = 34;
            AddWalkInDetailColumn("Service", "Service", 25F, DataGridViewContentAlignment.MiddleLeft);
            AddWalkInDetailColumn("Time", "Time", 18F, DataGridViewContentAlignment.MiddleCenter);
            AddWalkInDetailColumn("Qty", "Qty", 8F, DataGridViewContentAlignment.MiddleCenter);
            AddWalkInDetailColumn("Price", "Price", 14F, DataGridViewContentAlignment.MiddleCenter);
            AddWalkInDetailColumn("Assigned Staff", "Assigned Staff", 21F, DataGridViewContentAlignment.MiddleCenter);
            AddWalkInDetailColumn("Status", "Status", 14F, DataGridViewContentAlignment.MiddleCenter);
            servicesLayout.Controls.Add(_walkInDetailLines, 0, 1);
        }

        private void AddWalkInDetailColumn(string name, string caption, float weight,
            DataGridViewContentAlignment alignment)
        {
            DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn
            {
                Name = name,
                DataPropertyName = name,
                HeaderText = caption,
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                FillWeight = weight,
                MinimumWidth = name == "Service" ? 150 : 70,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            column.DefaultCellStyle.Alignment = alignment;
            column.HeaderCell.Style.Alignment = alignment;
            _walkInDetailLines.Columns.Add(column);
        }

        private void AddWalkInColumn(string name, string caption, float weight, bool hidden)
        {
            DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn
            {
                DataPropertyName = name, Name = name, HeaderText = caption,
                Visible = !hidden, SortMode = DataGridViewColumnSortMode.NotSortable
            };
            if (!hidden) column.FillWeight = weight;
            _walkInGrid.Columns.Add(column);
        }

        private void SetSchedulingTab(bool showWalkIns)
        {
            SetSchedulingMode(showWalkIns ? 1 : 2);
        }

        private void SetSchedulingMode(int mode)
        {
            if (_embeddedBooking != null || _embeddedInstant != null) return;
            // The General tab was retired; only the two operational ledgers are visible.
            if (mode != 1 && mode != 2) mode = 1;
            _schedulingMode = mode;
            _showingGeneral = false;
            _showingWalkIns = mode == 1;
            bool showWalkIns = _showingWalkIns;
            if (_btnAppointmentActions != null) _btnAppointmentActions.Visible = mode == 2;
            if (_schedulingActionsHost != null) _schedulingActionsHost.Visible = mode == 2;

            Color gold = Color.FromArgb(156, 113, 48);
            Color paper = Color.FromArgb(251, 247, 241);
            Button[] tabButtons = { _walkInsTabButton, _appointmentsTabButton };
            for (int i = 0; i < tabButtons.Length; i++)
            {
                bool selected = mode == i + 1;
                tabButtons[i].BackColor = selected ? gold : paper;
                tabButtons[i].ForeColor = selected ? Color.White : Theme.TextDark;
            }

            bool wasLoading = _loading;
            _loading = true;
            try
            {
                cboStatus.Items.Clear();
                if (_showingGeneral)
                    cboStatus.Items.AddRange(new object[] { "All", "Upcoming", "Ongoing", "Completed", "Rescheduled" });
                else if (showWalkIns)
                    cboStatus.Items.AddRange(new object[] { "All", "In Progress", "Pending Payment", "Completed", "Cancelled" });
                else
                    cboStatus.Items.AddRange(new object[] { "All", "Upcoming", "In Progress", "Awaiting Outcome", "Completed", "No Show", "Cancelled" });
                cboStatus.SelectedIndex = 0;
                if (_showingGeneral)
                {
                    _dateFilterActive = true;
                    dtpDate.Value = dtpDate.Value.Date == DateTime.MinValue.Date ? DateTime.Today : dtpDate.Value.Date;
                }
                SetDateFilterDisplay();
            }
            finally { _loading = wasLoading; }

            flpButtons.SuspendLayout();
            flpButtons.Controls.Clear();
            if (_showingGeneral)
            {
                lblSummary.Text = "Today's active and completed services";
            }
            else if (showWalkIns)
            {
                _btnServiceOperations.Text = "+ Walk-in Service";
                _btnServiceOperations.Width = 170;
                _btnServiceOperations.Height = 38;
                _btnServiceOperations.Margin = new Padding(0, 3, 10, 0);
                Theme.StylePrimaryButton(_btnServiceOperations);
                _btnPrintWalkIn.Width = 174;
                _btnPrintWalkIn.Height = 38;
                _btnPrintWalkIn.Margin = new Padding(0, 3, 10, 0);
                Theme.StyleSecondaryButton(_btnPrintWalkIn);
                flpButtons.Controls.Add(_btnServiceOperations);
                flpButtons.Controls.Add(_btnPrintWalkIn);
                _btnCompleteEarly.Text = "Complete Selected Visit";
                _btnCompleteEarly.Enabled = false;
                lblSummary.Text = "0 walk-in services · All dates";
            }
            else
            {
                _btnCompleteEarly.Text = "Complete Appointment";
                flpButtons.Controls.Add(btnNew);
                flpButtons.Controls.Add(btnReschedule);
                flpButtons.Controls.Add(btnCancelAppointment);
                // More Actions remains beside the scheduling tabs.
            }
            flpButtons.ResumeLayout(true);

            // Keep the exact same SplitContainer on both tabs. Only the two panels' contents
            // are switched, so the list height, detail height, divider and pager stay matched.
            splitMain.Visible = true;
            pnlToolbar.Visible = true;
            pnlGrid.Visible = mode == 2;
            pnlDetails.Visible = mode == 2;
            _walkInListHost.Visible = mode == 1;
            _walkInDetailsHost.Visible = mode == 1;
            _btnCompleteEarly.Visible = true;
            if (_btnCheckIn != null) _btnCheckIn.Visible = mode == 2;
            if (_completionActionRow != null && _completionActionRow.ColumnStyles.Count >= 2)
            {
                _completionActionRow.ColumnStyles[0].Width = mode == 2 ? 38F : 0F;
                _completionActionRow.ColumnStyles[1].Width = mode == 2 ? 62F : 100F;
            }
            if (mode == 1)
            {
                _walkInListHost.BringToFront();
                _walkInDetailsHost.BringToFront();
                UpdateDateFilterAvailability();
                LoadWalkInRecords(0);
            }
            else
            {
                pnlGrid.BringToFront();
                pnlDetails.BringToFront();
                UpdateDateFilterAvailability();
                LoadAppointments(CurrentAppointmentId());
            }
            _schedulingRoot.PerformLayout();
        }

        private void BuildGeneralOverview()
        {
            _generalListHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle, Padding = pnlGrid.Padding,
                Margin = pnlGrid.Margin, Visible = false };
            splitMain.Panel1.Controls.Add(_generalListHost);
            TableLayoutPanel frame = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            _generalListHost.Controls.Add(frame);
            _generalGrid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true,
                AutoGenerateColumns = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                RowHeadersVisible = false, MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, Margin = Padding.Empty };
            Theme.StyleGrid(_generalGrid);
            _generalGrid.ScrollBars = ScrollBars.None;
            _generalGrid.BorderStyle = dgvAppointments.BorderStyle;
            _generalGrid.CellBorderStyle = dgvAppointments.CellBorderStyle;
            _generalGrid.ColumnHeadersDefaultCellStyle = dgvAppointments.ColumnHeadersDefaultCellStyle;
            _generalGrid.DefaultCellStyle = dgvAppointments.DefaultCellStyle;
            _generalGrid.AlternatingRowsDefaultCellStyle = dgvAppointments.AlternatingRowsDefaultCellStyle;
            _generalGrid.ColumnHeadersHeight = 36;
            _generalGrid.RowTemplate.Height = 34;
            _generalGrid.SelectionChanged += delegate { ShowGeneralSelection(); };
            _generalGrid.CellDoubleClick += delegate { OpenGeneralSelection(); };
            frame.Controls.Add(_generalGrid, 0, 0);
            Panel pager = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
            FlowLayoutPanel pageButtons = new FlowLayoutPanel { Dock = DockStyle.Right,
                Width = 352, WrapContents = false, Padding = new Padding(0, 5, 0, 0) };
            _generalPrev = new Button { Text = "Previous", Width = 94, Height = 30, Margin = new Padding(0, 0, 7, 0) };
            _generalNext = new Button { Text = "Next", Width = 88, Height = 30, Margin = new Padding(7, 0, 0, 0) };
            _generalPageLabel = new Label { Text = "Page 1 of 1", Width = 116, Height = 30,
                TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI Semibold", 9F) };
            Theme.StyleSecondaryButton(_generalPrev);
            Theme.StyleSecondaryButton(_generalNext);
            pageButtons.Controls.Add(_generalPrev);
            pageButtons.Controls.Add(_generalPageLabel);
            pageButtons.Controls.Add(_generalNext);
            pager.Controls.Add(pageButtons);
            frame.Controls.Add(pager, 0, 1);
            _generalPrev.Click += delegate { if (_generalPageIndex > 0) { _generalPageIndex--; RenderGeneralPage(); } };
            _generalNext.Click += delegate
            {
                if (_generalRows != null && (_generalPageIndex + 1) * GeneralPageSize < _generalRows.Rows.Count)
                { _generalPageIndex++; RenderGeneralPage(); }
            };

            // General reuses the same detailed card geometry as Appointments and Walk-in Service.
            // The overview is read-only; double-click a record to open its workflow.
            _generalDetailsHost = new Panel
            {
                Dock = DockStyle.Fill, BackColor = Theme.AppBack,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = pnlDetails.Padding, Margin = pnlDetails.Margin, Visible = false
            };
            splitMain.Panel2.Controls.Add(_generalDetailsHost);
            TableLayoutPanel detailRoot = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                BackColor = Theme.AppBack, Padding = Padding.Empty, Margin = Padding.Empty
            };
            detailRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            detailRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 110F));
            detailRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            detailRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));
            _generalDetailsHost.Controls.Add(detailRoot);

            TableLayoutPanel cards = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1,
                Margin = new Padding(0, 0, 0, 8)
            };
            foreach (float weight in new[] {23F, 19F, 14F, 28F, 16F})
                cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, weight));
            cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            detailRoot.Controls.Add(cards, 0, 0);

            Panel client = DetailCard(Color.FromArgb(250,248,244));
            TableLayoutPanel clientLayout = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            clientLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66F));
            clientLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            PictureBox avatar = new PictureBox { Dock = DockStyle.Fill,
                Margin = new Padding(12,14,6,14), SizeMode = PictureBoxSizeMode.Zoom,
                Image = IconHelper.Load("UserIconYellowishColorTransparent", 46) };
            clientLayout.Controls.Add(avatar, 0, 0);
            _generalClientDetail = GeneralValue("Select an appointment or walk-in", 12F);
            clientLayout.Controls.Add(_generalClientDetail, 1, 0);
            client.Controls.Add(clientLayout);
            cards.Controls.Add(client, 0, 0);

            Panel schedule = DetailCard(Theme.Surface);
            _generalScheduleDetail = GeneralValue("—", 11F);
            schedule.Controls.Add(DetailSmallTitle("Schedule"));
            schedule.Controls.Add(_generalScheduleDetail);
            cards.Controls.Add(schedule, 1, 0);

            Panel status = DetailCard(Color.FromArgb(242,246,243));
            _generalStatusDetail = GeneralValue("—", 14F);
            status.Controls.Add(DetailSmallTitle("Status"));
            status.Controls.Add(_generalStatusDetail);
            cards.Controls.Add(status, 2, 0);

            Panel payment = DetailCard(Theme.Surface);
            _generalPaidDetail = new Label { Text = "Paid: —" };
            BuildPaymentStatusCard(payment, _generalPaidDetail,
                out _generalPaymentStatus, out _generalDueDetail);
            cards.Controls.Add(payment, 3, 0);

            Panel staff = DetailCard(Theme.Surface);
            _generalStaffDetail = GeneralValue("—", 10F);
            staff.Controls.Add(DetailSmallTitle("Assigned Staff"));
            staff.Controls.Add(_generalStaffDetail);
            cards.Controls.Add(staff, 4, 0);

            Panel servicesCard = DetailCard(Theme.Surface);
            servicesCard.Margin = Padding.Empty;
            servicesCard.Padding = new Padding(8,6,8,8);
            detailRoot.Controls.Add(servicesCard, 0, 1);
            TableLayoutPanel services = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            services.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            services.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
            services.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            servicesCard.Controls.Add(services);
            services.Controls.Add(new Label { Text = "Services Availed", Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 11F), ForeColor = Theme.TextDark,
                Padding = new Padding(5,3,0,0), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            _generalServicesGrid = new DataGridView { Dock = DockStyle.Fill,
                AutoGenerateColumns = false, ReadOnly = true,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                RowHeadersVisible = false, MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Margin = new Padding(0,4,0,0) };
            Theme.StyleGrid(_generalServicesGrid);
            _generalServicesGrid.RowTemplate.Height = 36;
            _generalServicesGrid.ColumnHeadersHeight = 34;
            GeneralColumn("Service", 25F);
            GeneralColumn("Time", 18F);
            GeneralColumn("Qty", 8F);
            GeneralColumn("Price", 14F);
            GeneralColumn("Assigned Staff", 21F);
            GeneralColumn("Status", 14F);
            _generalServicesGrid.CellDoubleClick += delegate { OpenGeneralSelection(); };
            services.Controls.Add(_generalServicesGrid, 0, 1);
        }

        private static Label GeneralValue(string value, float size)
        {
            return new Label { Text = value, Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", size), ForeColor = Theme.TextDark,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12,3,8,3),
                AutoEllipsis = true };
        }

        private void GeneralColumn(string name, float weight)
        {
            DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn
            {
                Name = name, DataPropertyName = name, HeaderText = name,
                ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                FillWeight = weight, MinimumWidth = name == "Service" ? 150 : 70,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            _generalServicesGrid.Columns.Add(column);
        }

        private void LoadGeneralSchedule()
        {
            if (_generalGrid == null) return;
            try
            {
                DataTable source = AppointmentRepository.GetScheduleByDate(dtpDate.Value.Date);
                DataTable table = new DataTable();
                table.Columns.Add("Source", typeof(string));
                table.Columns.Add("Time", typeof(string));
                table.Columns.Add("Client", typeof(string));
                table.Columns.Add("Service", typeof(string));
                table.Columns.Add("Technician", typeof(string));
                table.Columns.Add("Status", typeof(string));
                table.Columns.Add("Payment", typeof(string));
                table.Columns.Add("entry_id", typeof(int));
                table.Columns.Add("PriceAmount", typeof(decimal));
                table.Columns.Add("Quantity", typeof(int));
                table.Columns.Add("PlanTotal", typeof(decimal));
                table.Columns.Add("AmountDue", typeof(decimal));
                string search = (txtSearch.Text ?? "").Trim();
                string status = cboStatus.SelectedItem == null ? "All" : Convert.ToString(cboStatus.SelectedItem);
                foreach (DataRow row in source.Rows)
                {
                    string client = Db.Get<string>(row["client_name"]);
                    string state = Db.Get<string>(row["status"]);
                    if (search.Length > 0 && client.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (status != "All" && !string.Equals(status, state, StringComparison.OrdinalIgnoreCase)) continue;
                    int id = Db.Get<int>(row["appointment_id"]);
                    table.Rows.Add(id < 0 ? "Walk-in Service" : "Appointment",
                        Db.Get<string>(row["time_range"]), client, Db.Get<string>(row["services"]),
                        Db.Get<string>(row["staff_names"]), state,
                        Db.Get<string>(row["payment_status"]), id,
                        Db.Get<decimal>(row["service_price"]), Db.Get<int>(row["service_quantity"]),
                        Db.Get<decimal>(row["plan_total"]), Db.Get<decimal>(row["amount_due"]));
                }
                _generalRows = table;
                _generalPageIndex = 0;
                int completed = 0;
                foreach (DataRow row in table.Rows)
                    if (Convert.ToString(row["Status"]) == "Completed") completed++;
                lblSummary.Text = (table.Rows.Count - completed) + " active / " + completed +
                    " completed · " + dtpDate.Value.ToString("MMM dd, yyyy");
                RenderGeneralPage();
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void RenderGeneralPage()
        {
            if (_generalRows == null) return;
            int total = _generalRows.Rows.Count;
            int pages = Math.Max(1, (total + GeneralPageSize - 1) / GeneralPageSize);
            _generalPageIndex = Math.Max(0, Math.Min(_generalPageIndex, pages - 1));
            DataTable page = _generalRows.Clone();
            for (int i = _generalPageIndex * GeneralPageSize;
                 i < Math.Min(total, (_generalPageIndex + 1) * GeneralPageSize); i++)
                page.ImportRow(_generalRows.Rows[i]);
            _generalGrid.DataSource = page;
            foreach (string hidden in new[] { "entry_id", "PriceAmount", "Quantity", "PlanTotal", "AmountDue" })
                if (_generalGrid.Columns[hidden] != null) _generalGrid.Columns[hidden].Visible = false;
            _generalGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _generalGrid.ClearSelection();
            if (_generalGrid.Rows.Count > 0)
            {
                _generalGrid.Rows[0].Selected = true;
                _generalGrid.CurrentCell = _generalGrid.Rows[0].Cells["Client"];
            }
            _generalPageLabel.Text = "Page " + (_generalPageIndex + 1) + " of " + pages;
            _generalPrev.Enabled = _generalPageIndex > 0;
            _generalNext.Enabled = _generalPageIndex < pages - 1;
            ShowGeneralSelection();
        }

        private void ShowGeneralSelection()
        {
            if (_generalClientDetail == null) return;
            DataRowView row = _generalGrid == null || _generalGrid.CurrentRow == null
                ? null : _generalGrid.CurrentRow.DataBoundItem as DataRowView;
            if (row == null)
            {
                _generalClientDetail.Text = "Select an appointment or walk-in";
                _generalScheduleDetail.Text = "—";
                _generalStatusDetail.Text = "—";
                _generalStaffDetail.Text = "—";
                SetPaymentStatusCard(_generalPaymentStatus, _generalPaidDetail,
                    _generalDueDetail, "—", 0m, 0m, 0m);
                _generalServicesGrid.DataSource = null;
                _generalPaymentStatus.Text = "Status: —";
                _generalPaidDetail.Text = "Paid: —";
                _generalDueDetail.Text = "Amount Due: —";
                return;
            }
            _generalClientDetail.Text = Convert.ToString(row["Client"]);
            _generalScheduleDetail.Text = dtpDate.Value.ToString("MMM dd, yyyy") +
                "\n" + Convert.ToString(row["Time"]);
            _generalStatusDetail.Text = Convert.ToString(row["Status"]);
            _generalStatusDetail.ForeColor = Theme.StatusColor(_generalStatusDetail.Text);
            _generalStaffDetail.Text = Convert.ToString(row["Technician"]);
            decimal total = Db.Get<decimal>(row["PlanTotal"]);
            decimal due = Db.Get<decimal>(row["AmountDue"]);
            SetPaymentStatusCard(_generalPaymentStatus, _generalPaidDetail,
                _generalDueDetail, Convert.ToString(row["Payment"]),
                Math.Max(0m,total-due), total, due);
            DataTable lines = new DataTable();
            foreach (string name in new[] { "Service", "Time", "Qty", "Price", "Assigned Staff", "Status" })
                lines.Columns.Add(name, typeof(string));
            lines.Rows.Add(Convert.ToString(row["Service"]), Convert.ToString(row["Time"]),
                Convert.ToString(row["Quantity"]), Money(Db.Get<decimal>(row["PriceAmount"])),
                Convert.ToString(row["Technician"]), Convert.ToString(row["Status"]));
            _generalServicesGrid.DataSource = lines;
        }

        private void OpenGeneralSelection()
        {
            DataRowView row = _generalGrid == null || _generalGrid.CurrentRow == null
                ? null : _generalGrid.CurrentRow.DataBoundItem as DataRowView;
            if (row == null) return;
            int id = Db.Get<int>(row["entry_id"]);
            if (id < 0)
            { SetSchedulingMode(1); LoadWalkInRecords(-id); }
            else if (id > 0)
            { SetSchedulingMode(2); LoadAppointments(id); }
        }

        private void LoadWalkInRecords(int selectedId)
        {
            if (_walkInGrid == null) return;
            try
            {
                string search = (txtSearch.Text ?? string.Empty).Trim();
                DataTable raw = (search.Length > 0 || !_dateFilterActive)
                    ? ServiceOperationsRepository.GetInstantVisitsForScheduling()
                    : ServiceOperationsRepository.GetInstantVisitsForScheduling(dtpDate.Value.Date);
                DataTable grouped = new DataTable();
                grouped.Columns.Add("visit_id", typeof(int));
                foreach (string name in new[] { "Date", "Time", "Client", "Services", "Staff", "Room", "Source", "Status", "Payment", "Total" })
                    grouped.Columns.Add(name, typeof(string));
                Dictionary<string, DataRow> index = new Dictionary<string, DataRow>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, HashSet<string>> serviceNames = new Dictionary<string, HashSet<string>>();
                Dictionary<string, HashSet<string>> staffNames = new Dictionary<string, HashSet<string>>();
                Dictionary<string, HashSet<string>> rooms = new Dictionary<string, HashSet<string>>();
                Dictionary<string, decimal> totals = new Dictionary<string, decimal>();
                Dictionary<string, DateTime> earliest = new Dictionary<string, DateTime>();
                foreach (DataRow visit in raw.Rows)
                {
                    string client = Convert.ToString(visit["client_name"]);
                    if (search.Length > 0 && client.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    int id = Db.Get<int>(visit["visit_id"]);
                    string batch = visit["batch_id"] == DBNull.Value ? "V" + id : "B" + Convert.ToString(visit["batch_id"]);
                    DataRow summary;
                    if (!index.TryGetValue(batch, out summary))
                    {
                        DateTime start = Db.Get<DateTime>(visit["planned_start"]);
                        summary = grouped.NewRow();
                        summary["visit_id"] = id;
                        summary["Date"] = start.ToString("MMM dd, yyyy");
                        summary["Time"] = start.ToString("h:mm tt");
                        summary["Client"] = client;
                        summary["Services"] = "";
                        summary["Staff"] = "";
                        summary["Room"] = "";
                        summary["Source"] = "Walk-in Service";
                        summary["Status"] = Db.Get<string>(visit["status"]);
                        summary["Payment"] = Db.Get<string>(visit["payment_method"]);
                        summary["Total"] = "";
                        grouped.Rows.Add(summary);
                        index.Add(batch, summary);
                        serviceNames.Add(batch, new HashSet<string>());
                        staffNames.Add(batch, new HashSet<string>());
                        rooms.Add(batch, new HashSet<string>());
                        totals.Add(batch, 0m);
                        earliest.Add(batch, start);
                    }
                    DateTime lineStart = Db.Get<DateTime>(visit["planned_start"]);
                    if (lineStart < earliest[batch])
                    {
                        earliest[batch] = lineStart;
                        summary["Date"] = lineStart.ToString("MMM dd, yyyy");
                        summary["Time"] = lineStart.ToString("h:mm tt");
                    }
                    string service = Db.Get<string>(visit["service_name"]);
                    string technician = Db.Get<string>(visit["technician"]);
                    string room = Db.Get<string>(visit["room_name"]);
                    serviceNames[batch].Add(service);
                    staffNames[batch].Add(technician);
                    rooms[batch].Add(room);
                    totals[batch] += Db.Get<decimal>(visit["price"]);
                    summary["Services"] = string.Join(", ", serviceNames[batch]);
                    summary["Staff"] = string.Join(", ", staffNames[batch]);
                    summary["Room"] = string.Join(", ", rooms[batch]);
                    summary["Total"] = "₱" + totals[batch].ToString("N2");
                    string previousStatus = Convert.ToString(summary["Status"]);
                    string currentStatus = Db.Get<string>(visit["status"]);
                    if (!string.Equals(previousStatus, currentStatus, StringComparison.OrdinalIgnoreCase))
                        summary["Status"] = "Mixed";
                }

                string statusFilter = cboStatus.SelectedItem == null ? "All" : cboStatus.SelectedItem.ToString();
                if (!string.Equals(statusFilter, "All", StringComparison.OrdinalIgnoreCase))
                {
                    for (int i = grouped.Rows.Count - 1; i >= 0; i--)
                        if (!string.Equals(Convert.ToString(grouped.Rows[i]["Status"]), statusFilter, StringComparison.OrdinalIgnoreCase))
                            grouped.Rows.RemoveAt(i);
                }

                _walkInAllRows = grouped;
                _walkInPageIndex = 0;
                lblSummary.Text = grouped.Rows.Count +
                    (grouped.Rows.Count == 1 ? " walk-in service" : " walk-in services") +
                    " · " + (_dateFilterActive && search.Length == 0 ? dtpDate.Value.ToString("MMM dd, yyyy") : "All dates");
                RenderWalkInPage(selectedId);
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void RenderWalkInPage(int selectedId)
        {
            if (_walkInAllRows == null) return;
            int total = _walkInAllRows.Rows.Count;
            int pageCount = Math.Max(1, (total + WalkInPageSize - 1) / WalkInPageSize);
            if (selectedId > 0)
            {
                for (int i = 0; i < total; i++)
                    if (Db.Get<int>(_walkInAllRows.Rows[i]["visit_id"]) == selectedId)
                    { _walkInPageIndex = i / WalkInPageSize; break; }
            }
            _walkInPageIndex = Math.Max(0, Math.Min(_walkInPageIndex, pageCount - 1));
            DataTable page = _walkInAllRows.Clone();
            int first = _walkInPageIndex * WalkInPageSize;
            for (int i = first; i < Math.Min(first + WalkInPageSize, total); i++)
                page.ImportRow(_walkInAllRows.Rows[i]);
            _loadingWalkIns = true;
            try
            {
                _walkInGrid.DataSource = page;
                _walkInGrid.ClearSelection();
                if (_walkInGrid.Rows.Count > 0)
                {
                    int selectRow = 0;
                    for (int i = 0; i < _walkInGrid.Rows.Count; i++)
                    {
                        DataRowView current = _walkInGrid.Rows[i].DataBoundItem as DataRowView;
                        if (current != null && Db.Get<int>(current.Row["visit_id"]) == selectedId)
                        { selectRow = i; break; }
                    }
                    _walkInGrid.Rows[selectRow].Selected = true;
                    _walkInGrid.CurrentCell = _walkInGrid.Rows[selectRow].Cells["Client"];
                }
            }
            finally { _loadingWalkIns = false; }
            _walkInPageLabel.Text = "Page " + (_walkInPageIndex + 1) + " of " + pageCount;
            _walkInPrevious.Enabled = _walkInPageIndex > 0;
            _walkInNext.Enabled = _walkInPageIndex < pageCount - 1;
            ShowWalkInDetails(CurrentWalkInId());
        }

        private int CurrentWalkInId()
        {
            if (_walkInGrid == null || _walkInGrid.CurrentRow == null) return 0;
            DataRowView selected = _walkInGrid.CurrentRow.DataBoundItem as DataRowView;
            return selected == null ? 0 : Db.Get<int>(selected.Row["visit_id"]);
        }

        private void ShowWalkInDetails(int visitId)
        {
            if (_walkInClientDetail == null) return;
            if (visitId <= 0)
            {
                _walkInClientDetail.Text = "Select a walk-in visit";
                _walkInTimeDetail.Text = "—";
                _walkInStatusDetail.Text = "—";
                _walkInPaymentDetail.Text = "Paid: —";
                _walkInPaymentStatus.Text = "Status: —";
                _walkInPaymentDue.Text = "Amount Due: —";
                _walkInStaffDetail.Text = "—";
                _walkInDetailLines.DataSource = null;
                _btnCompleteEarly.Enabled = false;
                return;
            }
            try
            {
                DataTable lines = ServiceOperationsRepository.GetInstantReceiptItems(visitId);
                if (lines.Rows.Count == 0) { ShowWalkInDetails(0); return; }
                DataRow first = lines.Rows[0];
                decimal total = 0m;
                DateTime earliest = DateTime.MaxValue;
                DateTime latest = DateTime.MinValue;
                HashSet<string> staff = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> statuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool allCompletable = true;
                bool hasInProgress = false;
                DataTable visibleLines = new DataTable();
                foreach (string title in new[] { "Service", "Time", "Qty", "Price", "Assigned Staff", "Status" })
                    visibleLines.Columns.Add(title, typeof(string));
                foreach (DataRow item in lines.Rows)
                {
                    decimal price = Db.Get<decimal>(item["price"]);
                    total += price;
                    DateTime start = Db.Get<DateTime>(item["planned_start"]);
                    DateTime end = item.Table.Columns.Contains("planned_end") && item["planned_end"] != DBNull.Value
                        ? Db.Get<DateTime>(item["planned_end"]) : start;
                    if (start < earliest) earliest = start;
                    if (end > latest) latest = end;
                    string lineStatus = Db.Get<string>(item["status"]);
                    statuses.Add(lineStatus);
                    staff.Add(Db.Get<string>(item["technician"]));
                    if (string.Equals(lineStatus, "In Progress", StringComparison.OrdinalIgnoreCase))
                        hasInProgress = true;
                    else if (!string.Equals(lineStatus, "Completed", StringComparison.OrdinalIgnoreCase))
                        allCompletable = false;
                    visibleLines.Rows.Add(Db.Get<string>(item["service_name"]),
                        start.ToString("MMM dd | h:mm tt"),
                        "1", "₱" + price.ToString("N2"),
                        Db.Get<string>(item["technician"]), lineStatus);
                }
                string statusText = statuses.Count == 1 ? First(statuses) : "Mixed";
                string staffText = string.Join(", ", staff);
                string timeText = earliest == DateTime.MaxValue ? "—" : earliest.ToString("MMM dd, yyyy\nh:mm tt");
                if (latest > earliest) timeText += " – " + latest.ToString("h:mm tt");

                _walkInClientDetail.Text = Db.Get<string>(first["last_name"]) + ", " + Db.Get<string>(first["first_name"]);
                _walkInTimeDetail.Text = timeText;
                _walkInStatusDetail.Text = statusText;
                _walkInStatusDetail.ForeColor = string.Equals(statusText, "Completed", StringComparison.OrdinalIgnoreCase)
                    ? Theme.Success : Theme.Primary;
                // Instant visits are prepaid. Only verified rows count as collected.
                decimal verifiedPaid = 0m;
                foreach (DataRow item in lines.Rows)
                    if (string.Equals(Db.Get<string>(item["verification_status"]), "Verified", StringComparison.OrdinalIgnoreCase))
                        verifiedPaid += Db.Get<decimal>(item["price"]);
                decimal due = Math.Max(0m, total - verifiedPaid);
                SetPaymentStatusCard(_walkInPaymentStatus, _walkInPaymentDetail,
                    _walkInPaymentDue, due <= 0m ? "Paid" : verifiedPaid > 0m ? "Partial" : "Unpaid",
                    verifiedPaid, total, due);
                _walkInStaffDetail.Text = staffText;
                _walkInDetailLines.DataSource = visibleLines;
                _walkInDetailLines.ClearSelection();
                _btnCompleteEarly.Enabled = hasInProgress && allCompletable;
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private static string First(HashSet<string> values)
        {
            foreach (string value in values) return value;
            return string.Empty;
        }

        private void CompleteSelectedWalkIn()
        {
            int visitId = CurrentWalkInId();
            if (visitId <= 0) { Messages.Warn("Select a walk-in visit first."); return; }
            try
            {
                DataTable lines = ServiceOperationsRepository.GetInstantReceiptItems(visitId);
                System.Collections.Generic.List<int> toComplete = new System.Collections.Generic.List<int>();
                foreach (DataRow line in lines.Rows)
                {
                    string status = Db.Get<string>(line["status"]);
                    if (string.Equals(status, "Pending Payment", StringComparison.OrdinalIgnoreCase))
                    {
                        Messages.Warn("This legacy walk-in service still has a pending transfer. Please reconcile its payment before completion.");
                        return;
                    }
                    if (string.Equals(status, "In Progress", StringComparison.OrdinalIgnoreCase))
                        toComplete.Add(Db.Get<int>(line["visit_id"]));
                }
                if (toComplete.Count == 0) { Messages.Warn("There are no started services to complete."); return; }
                if (!Messages.Confirm("Complete all " + toComplete.Count + " started service(s) in this walk-in visit?")) return;
                foreach (int id in toComplete)
                    ServiceOperationsRepository.CompleteInstantVisit(id);
                Messages.Info("Walk-in service completed.");
                LoadWalkInRecords(visitId);
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
            catch (Exception ex) { Messages.DbError(ex); }
        }
    }
}
