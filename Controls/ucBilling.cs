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
    /// Billing page: the day's queue on the left, the bill of the selected appointment on the
    /// right (Checkout tab) and the list of payments already taken (Transactions tab).
    /// Every money rule lives in BillingRepository; this screen only decides what is shown and
    /// which buttons are allowed.
    /// </summary>
    public partial class ucBilling : UserControl
    {
        // Money in the project format: peso sign + #,##0.00.
        private const string MoneyFormat = "\u20B1#,##0.00";

        // The bill of the selected appointment (see BillingRepository.GetBillHeader), or null.
        private DataRow _bill;

        // True while the screen fills its own controls, so the change events do not run twice.
        private bool _loading;
        private TextBox _txtQueueSearch;
        private TextBox _txtInlinePayment;
        private TextBox _txtInlineTendered;
        private Label _lblInlineChange;
        private Label _lblInlineRemaining;
        private Label _lblInlineHint;
        private ComboBox _cboInlineMethod;
        private ComboBox _cboInlineHandledBy;
        private TextBox _txtInlineReference;
        private CheckBox _chkInlineVerified;
        private Label _lblSummaryTotalValue;
        private Label _lblSummaryPaidValue;
        private Label _lblSummaryBalanceValue;
        private Label _lblSummaryHandlers;
        private ComboBox _cboQueuePaymentStatus;
        private Button _btnQueueAllDates;
        private Timer _statusTimer;
        // False means the Billing queue is showing every appointment date. Selecting a date
        // turns this on; the All Dates button returns to the complete billing history.
        private bool _queueDateFilterActive;

        /// <summary>Appointment to focus when this page is opened from a newly saved booking.</summary>
        public int StartAppointmentId { get; set; }

        public ucBilling()
        {
            InitializeComponent();
            dgvQueue.CellClick += dgvQueue_CellClick;
            dgvQueue.CellEnter += dgvQueue_CellEnter;
            // In All Dates mode the picker still carries today's underlying value. Closing the
            // drop-down is treated as an explicit request to filter by the chosen date.
            dtpQueueDate.CloseUp += dtpQueueDate_CloseUp;
        }

        private void ucBilling_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.StyleGrid(dgvQueue);
            Theme.StyleGrid(dgvBillLines);
            Theme.StyleGrid(dgvTransactions);

            // Technician assignment belongs to the appointment workflow, not Billing.
            // Billing only displays the technician that was locked in when the appointment
            // was booked/rescheduled. The bound technician_id is still retained so checkout
            // and commission logic can use the correct staff record.
            dgvBillLines.ReadOnly = true;
            colLineTech.ReadOnly = true;
            colLineTech.DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing;

            // If an older/inactive staff id is encountered, suppress the grid's raw .NET
            // combo-box error dialog. The stored assignment itself is never changed here.
            dgvBillLines.DataError += delegate { };

            btnQueueToday.Visible = false;
            btnRefresh.Visible = false;
            Theme.StylePrimaryButton(btnCollect);
            Theme.StylePrimaryButton(btnSearch);
            ApplyBillingRedesign();

            // The Designer only says "N2"; at runtime money shows the peso sign as everywhere else.
            colQueueBalance.DefaultCellStyle.Format = MoneyFormat;
            colLinePrice.DefaultCellStyle.Format = MoneyFormat;
            colTranTotal.DefaultCellStyle.Format = MoneyFormat;
            colTranPaid.DefaultCellStyle.Format = MoneyFormat;
            colTranStatus.HeaderText = "Type";
            AlignPaymentHistoryGrid();

            // Payment History is an audit trail, so refresh it whenever the user opens that tab.
            tabBilling.SelectedIndexChanged -= tabBilling_SelectedIndexChangedRefreshHistory;
            tabBilling.SelectedIndexChanged += tabBilling_SelectedIndexChangedRefreshHistory;

            _loading = true;
            try
            {
                _queueDateFilterActive = false;
                dtpQueueDate.Value = DateTime.Today;
                SetQueueDateFilterDisplay();

                // Staff only see today's payments; an Admin starts on the whole month.
                if (Session.IsAdmin)
                {
                    dtpFrom.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                    dtpTo.Value = DateTime.Today;
                }
                else
                {
                    dtpFrom.Value = DateTime.Today;
                    dtpTo.Value = DateTime.Today;
                    dtpFrom.Enabled = false;
                    dtpTo.Enabled = false;
                }

                if (cboMethod.Items.Count > 0) cboMethod.SelectedIndex = 0;   // "All"
                LoadStaffColumn();
            }
            finally
            {
                _loading = false;
            }

            if (StartAppointmentId > 0)
            {
                try
                {
                    DataRow startBill = BillingRepository.GetBillHeader(StartAppointmentId);
                    if (startBill != null)
                    {
                        _queueDateFilterActive = true;
                        dtpQueueDate.Value = Db.Get<DateTime>(startBill["appointment_date"]).Date;
                        SetQueueDateFilterDisplay();
                    }
                }
                catch (Exception ex)
                {
                    Messages.DbError(ex);
                }
            }

            LoadQueue(StartAppointmentId);
            LoadTransactions();

            // Keep Billing synchronized with the real clock while the page stays open.
            // Fully paid services automatically become Completed after their own end time.
            _statusTimer = new Timer();
            _statusTimer.Interval = 30000;
            _statusTimer.Tick += delegate
            {
                if (!Visible || _loading || IsDisposed) return;
                LoadQueue(CurrentAppointmentId());
            };
            _statusTimer.Start();
            Disposed += delegate
            {
                if (_statusTimer == null) return;
                _statusTimer.Stop();
                _statusTimer.Dispose();
                _statusTimer = null;
            };
        }

        private void tabBilling_DrawItem(object sender, DrawItemEventArgs e)
        {
            bool selected = e.Index == tabBilling.SelectedIndex;
            Rectangle bounds = e.Bounds;
            Color back = selected ? Theme.PrimaryDark : Color.FromArgb(232, 221, 205);
            Color fore = selected ? Color.White : Theme.PrimaryDark;

            using (SolidBrush background = new SolidBrush(back))
            {
                e.Graphics.FillRectangle(background, bounds);
            }

            string text = tabBilling.TabPages[e.Index].Text;
            TextRenderer.DrawText(e.Graphics, text, Theme.BoldFont, bounds, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

            using (Pen border = new Pen(selected ? Theme.Primary : Theme.Border))
            {
                e.Graphics.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            }
        }

        private void ApplyBillingRedesign()
        {
            BackColor = Theme.AppBack;
            tabBilling.Appearance = TabAppearance.Normal;
            tabBilling.DrawMode = TabDrawMode.OwnerDrawFixed;
            tabBilling.ItemSize = new Size(150, 36);
            tabBilling.SizeMode = TabSizeMode.Fixed;
            tabBilling.Padding = new Point(14, 4);
            tabCheckout.Text = "Client Billing";
            tabTransactions.Text = "Payment History";
            tabCheckout.BackColor = Theme.AppBack;
            tabTransactions.BackColor = Theme.AppBack;
            tabBilling.DrawItem -= tabBilling_DrawItem;
            tabBilling.DrawItem += tabBilling_DrawItem;

            tabCheckout.Controls.Clear();

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(16, 8, 16, 14);
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 1;
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tabCheckout.Controls.Add(root);

            splitMain.Parent = root;
            splitMain.Dock = DockStyle.Fill;
            splitMain.SplitterWidth = 10;
            splitMain.SplitterDistance = 590;
            splitMain.BackColor = Theme.AppBack;
            root.Controls.Add(splitMain, 0, 0);

            pnlQueueToolbar.BackColor = Theme.Surface;
            pnlQueueToolbar.Height = 76;
            pnlQueueGrid.BackColor = Theme.Surface;
            pnlQueueGrid.Padding = new Padding(1);
            dgvQueue.RowTemplate.Height = 44;
            dgvQueue.ColumnHeadersHeight = 36;

            if (dgvQueue.Columns["colQueueTotal"] == null)
            {
                DataGridViewTextBoxColumn total = new DataGridViewTextBoxColumn();
                total.Name = "colQueueTotal";
                total.DataPropertyName = "total_amount";
                total.HeaderText = "Total Cost";
                total.DefaultCellStyle.Format = MoneyFormat;
                total.FillWeight = 13F;
                dgvQueue.Columns.Add(total);
            }
            if (dgvQueue.Columns["colQueuePaid"] == null)
            {
                DataGridViewTextBoxColumn paid = new DataGridViewTextBoxColumn();
                paid.Name = "colQueuePaid";
                paid.DataPropertyName = "paid_so_far";
                paid.HeaderText = "Paid";
                paid.DefaultCellStyle.Format = MoneyFormat;
                paid.FillWeight = 12F;
                dgvQueue.Columns.Add(paid);
            }

            colQueueTime.HeaderText = "DATE - TIME";
            colQueueClient.HeaderText = "Client";
            colQueueServices.HeaderText = "Availed Service(s)";
            colQueueBalance.HeaderText = "Remaining Balance";
            colQueuePayment.HeaderText = "Status";
            colQueueStatus.Visible = false;

            colQueueTime.DisplayIndex = 0;
            colQueueTime.MinimumWidth = 150;
            colQueueTime.FillWeight = 27F;
            colQueueTime.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            colQueueTime.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
            colQueueClient.DisplayIndex = 1;
            colQueueServices.DisplayIndex = 2;
            dgvQueue.Columns["colQueueTotal"].DisplayIndex = 3;
            dgvQueue.Columns["colQueuePaid"].DisplayIndex = 4;
            colQueueBalance.DisplayIndex = 5;
            colQueuePayment.DisplayIndex = 6;

            colQueueClient.MinimumWidth = 100;
            colQueueClient.FillWeight = 18F;
            colQueueServices.MinimumWidth = 110;
            colQueueServices.FillWeight = 20F;
            dgvQueue.Columns["colQueueTotal"].MinimumWidth = 72;
            dgvQueue.Columns["colQueueTotal"].FillWeight = 9F;
            dgvQueue.Columns["colQueuePaid"].MinimumWidth = 68;
            dgvQueue.Columns["colQueuePaid"].FillWeight = 8F;
            colQueueBalance.MinimumWidth = 88;
            colQueueBalance.FillWeight = 10F;
            colQueuePayment.MinimumWidth = 70;
            colQueuePayment.FillWeight = 8F;

            dgvQueue.Columns["colQueueTotal"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            dgvQueue.Columns["colQueuePaid"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            colQueueBalance.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            colQueuePayment.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

            _txtQueueSearch = new TextBox();
            _txtQueueSearch.Font = new Font("Segoe UI", 9.5F);
            _txtQueueSearch.AutoSize = false;
            _txtQueueSearch.Height = 28;
            _txtQueueSearch.Width = 220;
            _txtQueueSearch.Margin = new Padding(0, 1, 14, 0);
            _txtQueueSearch.TextChanged += delegate
            {
                if (_loading) return;
                ApplyQueueSearch();
                RefreshQueueFilterState();
            };

            Label searchLabel = new Label();
            searchLabel.AutoSize = true;
            searchLabel.Text = "Client / Service";
            searchLabel.Font = new Font("Segoe UI Semibold", 9F);
            searchLabel.ForeColor = Theme.TextDark;
            searchLabel.Margin = new Padding(0, 6, 6, 0);

            _cboQueuePaymentStatus = new ComboBox();
            _cboQueuePaymentStatus.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboQueuePaymentStatus.Font = new Font("Segoe UI", 9.5F);
            _cboQueuePaymentStatus.Width = 120;
            _cboQueuePaymentStatus.Items.AddRange(new object[] { "All", "Unpaid", "Partial", "Paid", "Forfeited" });
            _cboQueuePaymentStatus.SelectedIndex = 0;
            _cboQueuePaymentStatus.Margin = new Padding(4, 1, 0, 0);
            _cboQueuePaymentStatus.SelectedIndexChanged += delegate
            {
                if (_loading) return;
                ApplyQueueSearch();
                RefreshQueueFilterState();
            };

            Label statusLabel = new Label();
            statusLabel.AutoSize = true;
            statusLabel.Text = "Status";
            statusLabel.Font = new Font("Segoe UI Semibold", 9F);
            statusLabel.ForeColor = Theme.TextDark;
            statusLabel.Margin = new Padding(14, 6, 6, 0);

            lblQueueDate.Font = new Font("Segoe UI Semibold", 9F);
            lblQueueDate.Margin = new Padding(0, 6, 6, 0);
            dtpQueueDate.Font = new Font("Segoe UI", 9.5F);
            dtpQueueDate.Margin = new Padding(0, 1, 4, 0);

            _btnQueueAllDates = new Button();
            _btnQueueAllDates.Text = "All Dates";
            _btnQueueAllDates.AutoSize = false;
            _btnQueueAllDates.Width = 76;
            _btnQueueAllDates.Height = 28;
            _btnQueueAllDates.Margin = new Padding(2, 1, 0, 0);
            _btnQueueAllDates.Click += delegate
            {
                if (_loading) return;
                _queueDateFilterActive = false;
                SetQueueDateFilterDisplay();
                LoadQueue(0);
            };
            Theme.StyleSecondaryButton(_btnQueueAllDates);

            flpQueueTop.SuspendLayout();
            flpQueueTop.Controls.Clear();
            flpQueueTop.WrapContents = false;
            flpQueueTop.Controls.Add(searchLabel);
            flpQueueTop.Controls.Add(_txtQueueSearch);
            flpQueueTop.Controls.Add(lblQueueDate);
            flpQueueTop.Controls.Add(dtpQueueDate);
            flpQueueTop.Controls.Add(_btnQueueAllDates);
            flpQueueTop.Controls.Add(statusLabel);
            flpQueueTop.Controls.Add(_cboQueuePaymentStatus);
            Theme.StyleInputs(flpQueueTop);
            flpQueueTop.ResumeLayout(true);
            btnQueueToday.Visible = false;
            btnRefresh.Visible = false;

            RebuildBillPanel();
            AutoScaleMode = AutoScaleMode.Font;
            Resize -= ucBilling_ResponsiveResize;
            Resize += ucBilling_ResponsiveResize;

            // Promotions are selected as service/category choices before Billing, so Billing
            // only shows the resulting amounts and does not repeat promo controls here.
            flpPromo.Visible = false;
            lblPromoNote.Visible = false;
            lblDiscountTitle.Visible = false;
            lblDiscount.Visible = false;
            cboPromo.Enabled = false;

            pnlTranToolbar.BackColor = Theme.Surface;
            pnlTranGrid.BackColor = Theme.Surface;
            dgvTransactions.RowTemplate.Height = 36;
        }


        private void AlignPaymentHistoryGrid()
        {
            // Keep the payment audit trail visually stable: descriptive fields are left-aligned,
            // money is right-aligned, and short categorical fields are centered.
            dgvTransactions.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            dgvTransactions.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;

            colTranDate.FillWeight = 16F;
            colTranClient.FillWeight = 15F;
            colTranServices.FillWeight = 18F;
            colTranTotal.FillWeight = 10F;
            colTranPaid.FillWeight = 10F;
            colTranMethod.FillWeight = 9F;
            colTranRef.FillWeight = 11F;
            colTranStaff.FillWeight = 12F;
            colTranStatus.FillWeight = 9F;

            colTranTotal.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            colTranPaid.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            colTranTotal.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            colTranPaid.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;

            colTranMethod.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colTranStatus.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colTranMethod.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colTranStatus.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

            foreach (DataGridViewColumn column in dgvTransactions.Columns)
            {
                column.DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
                column.HeaderCell.Style.Padding = new Padding(8, 0, 8, 0);
            }

            colTranDate.MinimumWidth = 175;
            colTranClient.MinimumWidth = 150;
            colTranServices.MinimumWidth = 170;
            colTranTotal.MinimumWidth = 105;
            colTranPaid.MinimumWidth = 105;
            colTranMethod.MinimumWidth = 90;
            colTranRef.MinimumWidth = 110;
            colTranStaff.MinimumWidth = 130;
            colTranStatus.MinimumWidth = 100;

            dgvTransactions.RowTemplate.Height = 38;
            dgvTransactions.ColumnHeadersHeight = 38;
        }

        private void ucBilling_ResponsiveResize(object sender, EventArgs e)
        {
            if (splitMain.Width <= 0) return;
            int desired = (int)(splitMain.Width * 0.54);
            int maximum = splitMain.Width - splitMain.Panel2MinSize - splitMain.SplitterWidth;
            if (desired < splitMain.Panel1MinSize) desired = splitMain.Panel1MinSize;
            if (desired > maximum) desired = maximum;
            if (desired > 0) splitMain.SplitterDistance = desired;
        }

        private static Panel BillingSummaryMetric(Label title, Label value, bool highlight)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(3);
            card.Padding = new Padding(8, 4, 8, 4);
            card.BackColor = highlight ? Color.FromArgb(245, 238, 226) : Color.FromArgb(251, 248, 243);
            card.BorderStyle = BorderStyle.FixedSingle;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowCount = 2;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            card.Controls.Add(layout);

            title.Parent = layout;
            title.Dock = DockStyle.Fill;
            title.Margin = new Padding(0);
            title.Font = new Font("Segoe UI", 8.2F);
            title.ForeColor = Theme.TextMuted;
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Visible = true;
            layout.Controls.Add(title, 0, 0);

            value.Parent = layout;
            value.AutoSize = false;
            value.Dock = DockStyle.Fill;
            value.Margin = new Padding(0);
            value.Padding = new Padding(0, 2, 0, 0);
            value.Font = new Font("Segoe UI Semibold", highlight ? 14F : 12F);
            value.ForeColor = highlight ? Theme.PrimaryDark : Theme.TextDark;
            value.TextAlign = ContentAlignment.MiddleLeft;
            value.Visible = true;
            layout.Controls.Add(value, 0, 1);
            value.BringToFront();

            return card;
        }

        private static Panel BillingValueMetric(string caption, out Label valueLabel, bool highlight)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(10, 7, 10, 7);
            card.BackColor = highlight ? Color.FromArgb(244, 236, 222) : Color.FromArgb(251, 248, 243);
            card.BorderStyle = BorderStyle.FixedSingle;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowCount = 2;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));
            card.Controls.Add(layout);

            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Text = caption;
            title.Font = new Font("Segoe UI", 8.3F);
            title.ForeColor = Theme.TextMuted;
            title.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(title, 0, 0);

            valueLabel = new Label();
            valueLabel.Dock = DockStyle.Fill;
            valueLabel.Text = 0m.ToString(MoneyFormat);
            valueLabel.Font = new Font("Segoe UI Semibold", highlight ? 13.5F : 12.5F);
            valueLabel.ForeColor = highlight ? Theme.PrimaryDark : Theme.TextDark;
            valueLabel.TextAlign = ContentAlignment.MiddleLeft;
            valueLabel.AutoEllipsis = false;
            valueLabel.Padding = new Padding(0, 1, 0, 0);
            layout.Controls.Add(valueLabel, 0, 1);
            return card;
        }

        private void RebuildBillPanel()
        {
            pnlBill.Controls.Clear();
            pnlBill.BackColor = Theme.AppBack;
            pnlBill.Padding = new Padding(0);

            TableLayoutPanel right = new TableLayoutPanel();
            right.Dock = DockStyle.Fill;
            right.ColumnCount = 1;
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            right.RowCount = 5;
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 82F));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 198F));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 362F));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
            pnlBill.Controls.Add(right);

            Panel clientCard = BillingPageCard();
            clientCard.Padding = new Padding(14, 8, 14, 8);
            right.Controls.Add(clientCard, 0, 0);
            Label paymentDetails = new Label();
            paymentDetails.Dock = DockStyle.Top;
            paymentDetails.Height = 22;
            paymentDetails.Text = "Payment Details";
            paymentDetails.Font = new Font("Segoe UI Semibold", 11.5F, FontStyle.Regular);
            paymentDetails.ForeColor = Theme.TextDark;
            clientCard.Controls.Add(paymentDetails);

            PictureBox clientAvatar = new PictureBox();
            clientAvatar.Dock = DockStyle.Left;
            clientAvatar.Width = 58;
            clientAvatar.Padding = new Padding(6, 22, 6, 6);
            clientAvatar.SizeMode = PictureBoxSizeMode.Zoom;
            clientAvatar.Image = IconHelper.Load("UserIconYellowishColorTransparent", 44);
            clientCard.Controls.Add(clientAvatar);

            lblBillClient.Parent = clientCard;
            lblBillClient.Dock = DockStyle.Top;
            lblBillClient.Height = 28;
            lblBillClient.Padding = new Padding(8, 2, 0, 0);
            lblBillClient.Font = new Font("Segoe UI Semibold", 11F);
            lblBillClient.ForeColor = Theme.TextDark;
            clientCard.Controls.Add(lblBillClient);
            lblBillClient.BringToFront();

            lblBillSchedule.Parent = clientCard;
            lblBillSchedule.Dock = DockStyle.Fill;
            lblBillSchedule.Padding = new Padding(8, 0, 0, 0);
            lblBillSchedule.Font = new Font("Segoe UI", 8.2F);
            lblBillSchedule.ForeColor = Theme.TextMuted;
            clientCard.Controls.Add(lblBillSchedule);

            Panel servicesCard = BillingPageCard();
            servicesCard.Margin = new Padding(0, 8, 0, 6);
            servicesCard.Padding = new Padding(8, 6, 8, 6);
            right.Controls.Add(servicesCard, 0, 1);
            TableLayoutPanel linesLayout = new TableLayoutPanel();
            linesLayout.Dock = DockStyle.Fill;
            linesLayout.ColumnCount = 1;
            linesLayout.RowCount = 2;
            linesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            linesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            servicesCard.Controls.Add(linesLayout);
            Label availed = new Label();
            availed.Dock = DockStyle.Fill;
            availed.Text = "Availed Service(s)";
            availed.Font = new Font("Segoe UI Semibold", 9.5F);
            availed.ForeColor = Theme.TextDark;
            linesLayout.Controls.Add(availed, 0, 0);
            dgvBillLines.Parent = linesLayout;
            dgvBillLines.Dock = DockStyle.Fill;
            dgvBillLines.RowTemplate.Height = 34;
            dgvBillLines.Margin = new Padding(0, 3, 0, 0);
            linesLayout.Controls.Add(dgvBillLines, 0, 1);

            Panel totalsCard = BillingPageCard();
            totalsCard.Padding = new Padding(12, 10, 12, 10);
            totalsCard.Margin = new Padding(0, 0, 0, 4);
            right.Controls.Add(totalsCard, 0, 2);

            TableLayoutPanel summaryRoot = new TableLayoutPanel();
            summaryRoot.Dock = DockStyle.Fill;
            summaryRoot.ColumnCount = 1;
            summaryRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            summaryRoot.RowCount = 4;
            summaryRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            summaryRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            summaryRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            summaryRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            totalsCard.Controls.Add(summaryRoot);

            Label summaryHeading = new Label();
            summaryHeading.Dock = DockStyle.Fill;
            summaryHeading.Text = "Billing Summary";
            summaryHeading.Font = new Font("Segoe UI Semibold", 11F);
            summaryHeading.ForeColor = Theme.TextDark;
            summaryHeading.TextAlign = ContentAlignment.MiddleLeft;
            summaryRoot.Controls.Add(summaryHeading, 0, 0);

            TableLayoutPanel metricGrid = new TableLayoutPanel();
            metricGrid.Dock = DockStyle.Fill;
            metricGrid.ColumnCount = 3;
            metricGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            metricGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            metricGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            metricGrid.RowCount = 1;
            metricGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            metricGrid.Margin = new Padding(0, 2, 0, 6);
            summaryRoot.Controls.Add(metricGrid, 0, 1);

            Panel totalMetric = BillingValueMetric("Plan Total", out _lblSummaryTotalValue, false);
            Panel paidMetric = BillingValueMetric("Plan Paid", out _lblSummaryPaidValue, false);
            Panel balanceMetric = BillingValueMetric("Plan Remaining", out _lblSummaryBalanceValue, true);
            totalMetric.Margin = new Padding(0, 2, 5, 2);
            paidMetric.Margin = new Padding(5, 2, 5, 2);
            balanceMetric.Margin = new Padding(5, 2, 0, 2);
            metricGrid.Controls.Add(totalMetric, 0, 0);
            metricGrid.Controls.Add(paidMetric, 1, 0);
            metricGrid.Controls.Add(balanceMetric, 2, 0);

            _lblSummaryPaidValue.ForeColor = Theme.Success;
            _lblSummaryBalanceValue.ForeColor = Theme.PrimaryDark;

            TableLayoutPanel subtotalRow = new TableLayoutPanel();
            subtotalRow.Dock = DockStyle.Fill;
            subtotalRow.ColumnCount = 2;
            subtotalRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
            subtotalRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
            subtotalRow.BackColor = Color.FromArgb(249, 246, 241);
            subtotalRow.Padding = new Padding(8, 0, 8, 0);
            summaryRoot.Controls.Add(subtotalRow, 0, 2);
            Label subtotalCaption = new Label();
            subtotalCaption.Dock = DockStyle.Fill;
            subtotalCaption.Text = "Services Subtotal";
            subtotalCaption.Font = new Font("Segoe UI", 8.5F);
            subtotalCaption.ForeColor = Theme.TextMuted;
            subtotalCaption.TextAlign = ContentAlignment.MiddleLeft;
            subtotalRow.Controls.Add(subtotalCaption, 0, 0);
            lblSubtotal.Parent = subtotalRow;
            lblSubtotal.Dock = DockStyle.Fill;
            lblSubtotal.Font = new Font("Segoe UI Semibold", 9F);
            lblSubtotal.ForeColor = Theme.TextDark;
            lblSubtotal.TextAlign = ContentAlignment.MiddleRight;
            lblSubtotal.Visible = true;
            subtotalRow.Controls.Add(lblSubtotal, 1, 0);

            _lblSummaryHandlers = new Label();
            _lblSummaryHandlers.Dock = DockStyle.Fill;
            _lblSummaryHandlers.Padding = new Padding(8, 0, 8, 0);
            _lblSummaryHandlers.Font = new Font("Segoe UI", 8.3F);
            _lblSummaryHandlers.ForeColor = Theme.TextMuted;
            _lblSummaryHandlers.TextAlign = ContentAlignment.MiddleLeft;
            _lblSummaryHandlers.AutoEllipsis = true;
            _lblSummaryHandlers.Text = "Appointment created by: -   •   Last payment received by: -";
            summaryRoot.Controls.Add(_lblSummaryHandlers, 0, 3);

            Panel paymentCard = BillingPageCard();
            paymentCard.Padding = new Padding(12, 10, 12, 14);
            paymentCard.Margin = new Padding(0, 5, 0, 5);
            right.Controls.Add(paymentCard, 0, 3);

            TableLayoutPanel paymentGrid = new TableLayoutPanel();
            paymentGrid.Dock = DockStyle.Fill;
            paymentGrid.ColumnCount = 2;
            paymentGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            paymentGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            paymentGrid.RowCount = 6;
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 66F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 66F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 66F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 66F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            paymentCard.Controls.Add(paymentGrid);

            Label completeTitle = new Label();
            completeTitle.Dock = DockStyle.Fill;
            completeTitle.Text = "Record Payment";
            completeTitle.Font = new Font("Segoe UI Semibold", 11F, FontStyle.Regular);
            completeTitle.ForeColor = Theme.TextDark;
            completeTitle.TextAlign = ContentAlignment.MiddleLeft;
            paymentGrid.Controls.Add(completeTitle, 0, 0);
            paymentGrid.SetColumnSpan(completeTitle, 2);

            Panel remainingBox = InlineFieldPanel("Remaining Balance", out _lblInlineRemaining);
            remainingBox.Margin = new Padding(0, 2, 6, 2);
            paymentGrid.Controls.Add(remainingBox, 0, 1);

            _txtInlinePayment = new TextBox();
            _txtInlinePayment.ReadOnly = false;
            Panel paymentBox = InlineFieldPanel("Payment Amount *", _txtInlinePayment);
            paymentBox.Margin = new Padding(6, 2, 0, 2);
            paymentGrid.Controls.Add(paymentBox, 1, 1);
            _txtInlinePayment.TextChanged += delegate { UpdateInlineChange(); };

            _cboInlineMethod = new ComboBox();
            _cboInlineMethod.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboInlineMethod.Items.AddRange(new object[] { "Cash", "GCash", "Bank Transfer" });
            if (_cboInlineMethod.Items.Count > 0) _cboInlineMethod.SelectedIndex = 0;
            Panel methodBox = InlineFieldPanel("Payment Method *", _cboInlineMethod);
            methodBox.Margin = new Padding(0, 2, 6, 2);
            paymentGrid.Controls.Add(methodBox, 0, 2);
            _cboInlineMethod.SelectedIndexChanged += delegate { ApplyInlineMethod(); };

            _txtInlineReference = new TextBox();
            Panel referenceBox = InlineFieldPanel("Reference No.", _txtInlineReference);
            referenceBox.Margin = new Padding(6, 2, 0, 2);
            paymentGrid.Controls.Add(referenceBox, 1, 2);

            _txtInlineTendered = new TextBox();
            _txtInlineTendered.ReadOnly = false;
            Panel tenderedBox = InlineFieldPanel("Cash Tendered *", _txtInlineTendered);
            tenderedBox.Margin = new Padding(0, 2, 6, 2);
            paymentGrid.Controls.Add(tenderedBox, 0, 3);
            _txtInlineTendered.TextChanged += delegate { UpdateInlineChange(); };

            _lblInlineChange = new Label();
            _lblInlineChange.Text = 0m.ToString(MoneyFormat);
            _lblInlineChange.Font = new Font("Segoe UI Semibold", 12F);
            _lblInlineChange.ForeColor = Theme.Success;
            Panel changeBox = InlineFieldPanel("Change", _lblInlineChange);
            changeBox.Margin = new Padding(6, 2, 0, 2);
            changeBox.BackColor = Color.FromArgb(240, 245, 241);
            paymentGrid.Controls.Add(changeBox, 1, 3);

            _cboInlineHandledBy = new ComboBox();
            _cboInlineHandledBy.DropDownStyle = ComboBoxStyle.DropDownList;
            Panel handledByBox = InlineFieldPanel("Payment Received / Processed By *", _cboInlineHandledBy);
            handledByBox.Margin = new Padding(0, 2, 0, 2);
            paymentGrid.Controls.Add(handledByBox, 0, 4);
            paymentGrid.SetColumnSpan(handledByBox, 2);
            FillPaymentHandlers();

            TableLayoutPanel verifyRow = new TableLayoutPanel();
            verifyRow.Dock = DockStyle.Fill;
            verifyRow.ColumnCount = 2;
            verifyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125F));
            verifyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            verifyRow.Margin = new Padding(2, 6, 2, 2);
            paymentGrid.Controls.Add(verifyRow, 0, 5);
            paymentGrid.SetColumnSpan(verifyRow, 2);

            _chkInlineVerified = new CheckBox();
            _chkInlineVerified.Text = "Payment verified";
            _chkInlineVerified.AutoSize = true;
            _chkInlineVerified.Dock = DockStyle.Fill;
            _chkInlineVerified.Font = new Font("Segoe UI", 8.5F);
            verifyRow.Controls.Add(_chkInlineVerified, 0, 0);

            _lblInlineHint = new Label();
            _lblInlineHint.Dock = DockStyle.Fill;
            _lblInlineHint.Font = new Font("Segoe UI", 8F);
            _lblInlineHint.ForeColor = Theme.TextMuted;
            _lblInlineHint.TextAlign = ContentAlignment.MiddleLeft;
            verifyRow.Controls.Add(_lblInlineHint, 1, 0);
            ApplyInlineMethod();

            Panel actions = new Panel();
            actions.Dock = DockStyle.Fill;
            actions.BackColor = Theme.AppBack;
            actions.Padding = new Padding(0, 6, 0, 0);
            right.Controls.Add(actions, 0, 4);
            btnCollect.Parent = actions;
            btnCollect.Dock = DockStyle.Right;
            btnCollect.Width = 190;
            Theme.StylePrimaryButton(btnCollect);
            actions.Controls.Add(btnCollect);
        }

        private static Panel InlineFieldPanel(string caption, Control valueControl)
        {
            Panel panel = BillingPageCard();
            panel.Padding = new Padding(8, 5, 8, 10);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowCount = 2;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 19F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            panel.Controls.Add(layout);

            Label label = new Label();
            label.Dock = DockStyle.Fill;
            label.Text = caption;
            label.Font = new Font("Segoe UI", 7.8F);
            label.ForeColor = Theme.TextMuted;
            label.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(label, 0, 0);

            valueControl.Parent = layout;
            valueControl.Dock = DockStyle.Fill;
            valueControl.Margin = new Padding(0, 2, 0, 1);
            if (valueControl is TextBox)
            {
                TextBox textBox = (TextBox)valueControl;
                textBox.BorderStyle = BorderStyle.FixedSingle;
                textBox.Font = new Font("Segoe UI", 9.5F);
                textBox.BackColor = Color.White;
                textBox.ForeColor = Theme.TextDark;
                textBox.ReadOnly = false;
            }
            else if (valueControl is ComboBox)
            {
                ComboBox combo = (ComboBox)valueControl;
                combo.Font = new Font("Segoe UI", 9.5F);
                combo.BackColor = Color.White;
                combo.ForeColor = Theme.TextDark;
            }
            layout.Controls.Add(valueControl, 0, 1);
            return panel;
        }

        private static Panel InlineFieldPanel(string caption, out Label valueLabel)
        {
            valueLabel = new Label();
            valueLabel.Font = new Font("Segoe UI Semibold", 12F);
            valueLabel.ForeColor = Theme.PrimaryDark;
            valueLabel.TextAlign = ContentAlignment.MiddleLeft;
            return InlineFieldPanel(caption, valueLabel);
        }

        private void FillPaymentHandlers()
        {
            if (_cboInlineHandledBy == null) return;
            try
            {
                DataTable people = UserRepository.GetActivePaymentHandlers();
                _cboInlineHandledBy.DisplayMember = "display_name";
                _cboInlineHandledBy.ValueMember = "user_id";
                _cboInlineHandledBy.DataSource = people;
                if (Session.UserId > 0) _cboInlineHandledBy.SelectedValue = Session.UserId;
                if (_cboInlineHandledBy.SelectedIndex < 0 && _cboInlineHandledBy.Items.Count > 0)
                    _cboInlineHandledBy.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
        }

        private int SelectedPaymentHandlerId()
        {
            if (_cboInlineHandledBy == null || _cboInlineHandledBy.SelectedValue == null) return 0;
            return Db.Get<int>(_cboInlineHandledBy.SelectedValue);
        }

        private void ApplyInlineMethod()
        {
            if (_cboInlineMethod == null) return;
            string method = _cboInlineMethod.SelectedItem == null ? "Cash" : _cboInlineMethod.SelectedItem.ToString();
            bool cash = string.Equals(method, "Cash", StringComparison.OrdinalIgnoreCase);
            if (_txtInlineTendered != null) _txtInlineTendered.Enabled = cash;
            if (_txtInlineReference != null) _txtInlineReference.Enabled = !cash;
            if (_chkInlineVerified != null) _chkInlineVerified.Enabled = !cash;
            if (cash)
            {
                if (_txtInlineReference != null) _txtInlineReference.Clear();
                if (_chkInlineVerified != null) _chkInlineVerified.Checked = false;
            }
            else if (_txtInlineTendered != null)
            {
                _txtInlineTendered.Clear();
            }
            UpdateInlineChange();
        }

        private void UpdateInlineChange()
        {
            if (_lblInlineChange == null) return;
            decimal payment = 0m;
            decimal tendered = 0m;
            if (_txtInlinePayment != null) Validators.TryMoney(_txtInlinePayment.Text, out payment);
            if (_txtInlineTendered != null) Validators.TryMoney(_txtInlineTendered.Text, out tendered);
            decimal change = tendered - payment;
            if (change < 0m) change = 0m;
            _lblInlineChange.Text = change.ToString(MoneyFormat);
        }

        private void RefreshInlinePaymentPanel(DataRow header)
        {
            if (header == null || _lblInlineRemaining == null) return;
            int appointmentId = Db.Get<int>(header["appointment_id"]);
            decimal planOutstanding = BillingRepository.GetPlanOutstanding(appointmentId);
            decimal currentBalance = Db.Get<decimal>(header["balance_due"]);
            decimal paid = Db.Get<decimal>(header["paid_so_far"]);
            _lblInlineRemaining.Text = planOutstanding.ToString(MoneyFormat);

            string appointmentStatus = Db.Get<string>(header["appointment_status"]);
            bool noShow = string.Equals(appointmentStatus, "No Show", StringComparison.OrdinalIgnoreCase);
            bool canPay = planOutstanding > 0m && !noShow;
            if (_txtInlinePayment != null) _txtInlinePayment.Enabled = canPay;
            if (_cboInlineMethod != null) _cboInlineMethod.Enabled = canPay;
            if (_cboInlineHandledBy != null) _cboInlineHandledBy.Enabled = canPay;
            if (_txtInlineTendered != null) _txtInlineTendered.Enabled = canPay && string.Equals(Convert.ToString(_cboInlineMethod.SelectedItem), "Cash", StringComparison.OrdinalIgnoreCase);
            if (_txtInlineReference != null) _txtInlineReference.Enabled = canPay && !string.Equals(Convert.ToString(_cboInlineMethod.SelectedItem), "Cash", StringComparison.OrdinalIgnoreCase);
            if (_chkInlineVerified != null) _chkInlineVerified.Enabled = canPay && !string.Equals(Convert.ToString(_cboInlineMethod.SelectedItem), "Cash", StringComparison.OrdinalIgnoreCase);

            if (_txtInlinePayment != null)
            {
                _txtInlinePayment.Clear();
                DateTime sessionDateForDefault = Db.Get<DateTime>(header["appointment_date"]).Date;
                if (canPay && currentBalance > 0m && sessionDateForDefault <= DateTime.Today)
                    _txtInlinePayment.Text = currentBalance.ToString("0.00");
            }
            if (_txtInlineTendered != null) _txtInlineTendered.Clear();
            if (_txtInlineReference != null) _txtInlineReference.Clear();
            if (_chkInlineVerified != null) _chkInlineVerified.Checked = false;
            if (_cboInlineMethod != null && _cboInlineMethod.Items.Count > 0) _cboInlineMethod.SelectedIndex = 0;
            ApplyInlineMethod();

            if (_lblInlineHint != null)
            {
                if (noShow)
                {
                    decimal forfeited = header.Table.Columns.Contains("forfeited_amount") ? Db.Get<decimal>(header["forfeited_amount"]) : paid;
                    _lblInlineHint.Text = "No Show - " + forfeited.ToString(MoneyFormat) + " retained as non-refundable no-show fee.";
                }
                else if (planOutstanding <= 0m)
                {
                    _lblInlineHint.Text = "The selected session plan is fully paid. Service status follows its scheduled time.";
                }
                else if (currentBalance <= 0m)
                {
                    _lblInlineHint.Text = "This session is paid. The client may pay early toward future weekly sessions; the amount will reduce the next session balance(s).";
                }
                else
                {
                    DateTime sessionDate = Db.Get<DateTime>(header["appointment_date"]).Date;
                    if (sessionDate <= DateTime.Today)
                    {
                        _lblInlineHint.Text = "Required for this session now: " + currentBalance.ToString(MoneyFormat) +
                            ". Advance payments already made are deducted; any excess paid now goes to the next weekly session(s).";
                    }
                    else
                    {
                        _lblInlineHint.Text = "Session installment remaining: " + currentBalance.ToString(MoneyFormat) +
                            ". Early partial payment is allowed; any amount above this installment goes to the next weekly session(s).";
                    }
                }
            }
            UpdateInlineChange();
        }

        private bool TryReadInlinePayment(decimal planRemaining, out decimal payment, out string method,
            out string reference, out bool verified, out decimal tendered)
        {
            payment = 0m;
            method = _cboInlineMethod == null || _cboInlineMethod.SelectedItem == null ? "Cash" : _cboInlineMethod.SelectedItem.ToString();
            reference = _txtInlineReference == null ? string.Empty : (_txtInlineReference.Text ?? string.Empty).Trim();
            verified = _chkInlineVerified != null && _chkInlineVerified.Checked;
            tendered = 0m;

            if (_txtInlinePayment == null || !Validators.TryMoney(_txtInlinePayment.Text, out payment) || payment <= 0m)
            {
                Messages.Warn("Enter the payment amount.");
                if (_txtInlinePayment != null) _txtInlinePayment.Focus();
                return false;
            }
            if (payment > planRemaining)
            {
                Messages.Warn("Payment cannot exceed the remaining plan balance of " + planRemaining.ToString(MoneyFormat) + ".");
                return false;
            }

            if (string.Equals(method, "Cash", StringComparison.OrdinalIgnoreCase))
            {
                if (_txtInlineTendered == null || !Validators.TryMoney(_txtInlineTendered.Text, out tendered) || tendered < payment)
                {
                    Messages.Warn("Cash tendered must cover the payment amount.");
                    if (_txtInlineTendered != null) _txtInlineTendered.Focus();
                    return false;
                }
            }
            else
            {
                if (!Validators.IsValidReference(reference))
                {
                    Messages.Warn("Enter a valid " + method + " reference number.");
                    if (_txtInlineReference != null) _txtInlineReference.Focus();
                    return false;
                }
                if (!verified)
                {
                    Messages.Warn("Verify the " + method + " payment before recording it.");
                    return false;
                }
            }

            return true;
        }

        private static Panel BillingPageCard()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.BackColor = Color.White;
            panel.BorderStyle = BorderStyle.FixedSingle;
            return panel;
        }

        private void ApplyQueueSearch()
        {
            DataView view = dgvQueue.DataSource as DataView;
            DataTable table = dgvQueue.DataSource as DataTable;
            if (view == null && table != null) view = table.DefaultView;
            if (view == null) return;

            List<string> filters = new List<string>();
            string search = _txtQueueSearch == null ? string.Empty : (_txtQueueSearch.Text ?? string.Empty).Trim();
            if (search.Length > 0)
            {
                string safe = search.Replace("'", "''").Replace("[", "[[]");
                filters.Add("(client_name LIKE '%" + safe + "%' OR services LIKE '%" + safe + "%')");
            }

            string paymentStatus = _cboQueuePaymentStatus == null || _cboQueuePaymentStatus.SelectedItem == null
                ? "All"
                : _cboQueuePaymentStatus.SelectedItem.ToString();
            if (!string.Equals(paymentStatus, "All", StringComparison.OrdinalIgnoreCase))
            {
                string safeStatus = paymentStatus.Replace("'", "''");
                filters.Add("payment_status = '" + safeStatus + "'");
            }

            view.RowFilter = string.Join(" AND ", filters.ToArray());
            GridHelper.StampRowIds(dgvQueue, "colQueueAppointmentId");
        }

        private void RefreshQueueFilterState()
        {
            if (dgvQueue == null) return;
            lblQueueCount.Text = dgvQueue.Rows.Count + " client billing record" + (dgvQueue.Rows.Count == 1 ? "" : "s") + " shown";

            dgvQueue.ClearSelection();
            if (dgvQueue.Rows.Count > 0)
            {
                int appointmentId = GridHelper.SelectFirstRow(dgvQueue, "colQueueAppointmentId");
                if (appointmentId > 0) ShowBill(appointmentId);
                else ClearBill();
            }
            else
            {
                ClearBill();
            }
        }

        // ---------------------------------------------------------------- combo boxes

        /// <summary>
        /// Lookup used only to DISPLAY the technician already assigned to each appointment
        /// service. Billing cannot change the assignment; technician changes belong in the
        /// appointment/reschedule workflow.
        /// </summary>
        private void LoadStaffColumn()
        {
            try
            {
                DataTable staff = UserRepository.GetTechnicians(string.Empty, "All");

                DataTable items = new DataTable();
                items.Columns.Add("user_id", typeof(int));
                items.Columns.Add("full_name", typeof(string));
                items.Rows.Add(0, "Unassigned");

                foreach (DataRow row in staff.Rows)
                {
                    items.Rows.Add(Db.Get<int>(row["user_id"]), Db.Get<string>(row["full_name"]));
                }

                colLineTech.DataSource = items;
                colLineTech.DisplayMember = "full_name";
                colLineTech.ValueMember = "user_id";
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
        }

        /// <summary>
        /// The promotion list: "No promo" (id 0) plus every promotion that is Active and valid
        /// today. The caption already says what the promotion gives, so the desk does not have to
        /// open another screen.
        /// </summary>
        private void LoadPromoCombo()
        {
            _loading = true;
            try
            {
                DataTable items = new DataTable();
                items.Columns.Add("promo_id", typeof(int));
                items.Columns.Add("display_name", typeof(string));
                items.Rows.Add(0, "No promo");

                foreach (DataRow row in PromotionRepository.GetActiveValid().Rows)
                {
                    int promoId = Db.Get<int>(row["promo_id"]);
                    string type = Db.Get<string>(row["discount_type"], "Percentage");
                    decimal value = Db.Get<decimal>(row["discount_value"]);

                    string promoName = Db.Get<string>(row["promo_name"]);
                    string caption;
                    if (string.Equals(type, "Promo Price", StringComparison.OrdinalIgnoreCase))
                        caption = "[PROMO] " + promoName + " - " + value.ToString(MoneyFormat);
                    else
                        caption = promoName + " - " +
                            (string.Equals(type, "Percentage", StringComparison.OrdinalIgnoreCase)
                                ? value.ToString("0.##") + " % off"
                                : value.ToString(MoneyFormat) + " off");

                    items.Rows.Add(promoId, caption);
                }

                cboPromo.DataSource = items;
                cboPromo.DisplayMember = "display_name";
                cboPromo.ValueMember = "promo_id";
                if (cboPromo.Items.Count > 0) cboPromo.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
            finally
            {
                _loading = false;
            }
        }

        private int SelectedPromoId()
        {
            if (cboPromo.SelectedValue == null) return 0;
            return Db.Get<int>(cboPromo.SelectedValue);
        }

        /// <summary>Points the promotion box at one promotion id (0 = "No promo").</summary>
        private void SelectPromo(int promoId)
        {
            _loading = true;
            try
            {
                cboPromo.SelectedValue = promoId;
                // A promotion that is no longer valid today is not in the list, so the box falls
                // back to "No promo"; the note under it still names the promotion of the bill.
                if (Db.Get<int>(cboPromo.SelectedValue) != promoId && cboPromo.Items.Count > 0) cboPromo.SelectedIndex = 0;
            }
            finally
            {
                _loading = false;
            }
        }

        // ---------------------------------------------------------------- the queue

        /// <summary>
        /// Reloads the queue of the chosen day. keepAppointmentId is selected again afterwards
        /// (0 = the first row), so a row does not jump away after a payment.
        /// </summary>
        private void LoadQueue(int keepAppointmentId)
        {
            int appointmentId = 0;

            _loading = true;
            try
            {
                try
                {
                    dgvQueue.DataSource = _queueDateFilterActive
                        ? BillingRepository.GetQueue(dtpQueueDate.Value.Date)
                        : BillingRepository.GetQueue((DateTime?)null);
                    ApplyQueueSearch();
                    GridHelper.StampRowIds(dgvQueue, "colQueueAppointmentId");
                }
                catch (Exception ex)
                {
                    Messages.DbError(ex);
                    return;
                }

                dgvQueue.ClearSelection();

                if (keepAppointmentId > 0 &&
                    GridHelper.SelectRowById(dgvQueue, "colQueueAppointmentId", keepAppointmentId))
                    appointmentId = keepAppointmentId;

                if (appointmentId <= 0 && dgvQueue.Rows.Count > 0)
                    appointmentId = GridHelper.SelectFirstRow(dgvQueue, "colQueueAppointmentId");
            }
            finally
            {
                _loading = false;
            }

            lblQueueCount.Text = dgvQueue.Rows.Count + " client billing record" + (dgvQueue.Rows.Count == 1 ? "" : "s") + " shown";

            if (appointmentId > 0) ShowBill(appointmentId);
            else ClearBill();
        }

        private int CurrentAppointmentId()
        {
            return GridHelper.GetCurrentId(dgvQueue, "colQueueAppointmentId");
        }

        // ---------------------------------------------------------------- the bill card

        /// <summary>Fills the bill card with the bill of one appointment (0 clears it).</summary>
        private void ShowBill(int appointmentId)
        {
            if (appointmentId <= 0)
            {
                ClearBill();
                return;
            }

            DataRow header;
            try
            {
                header = BillingRepository.GetBillHeader(appointmentId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (header == null)
            {
                ClearBill();
                return;
            }

            _bill = header;

            string status = Db.Get<string>(header["appointment_status"]);

            lblBillClient.Text = Db.Get<string>(header["client_name"], "-");

            lblBillSchedule.Text = "Schedule: " +
                Db.Get<DateTime>(header["appointment_date"]).ToString("MMM dd, yyyy") + "   " +
                Clock(ReadTime(header["start_time"])) + " - " + Clock(ReadTime(header["end_time"])) +
                "   (" + status + ")";

            _loading = true;
            try
            {
                try
                {
                    dgvBillLines.DataSource = BillingRepository.GetBillLines(appointmentId);
                }
                catch (Exception ex)
                {
                    Messages.DbError(ex);
                    return;
                }

                // Promo selection is handled before Billing. Do not touch the legacy hidden
                // promo ComboBox here; it may have no items after the Billing UI rebuild.
            }
            finally
            {
                _loading = false;
            }

            ShowTotals(header);
            UpdateControls(header);
            RefreshInlinePaymentPanel(header);
        }

        /// <summary>The five money rows under the lines.</summary>
        private void ShowTotals(DataRow header)
        {
            decimal subtotal = Db.Get<decimal>(header["subtotal"]);
            decimal paid = Db.Get<decimal>(header["paid_so_far"]);
            decimal total = Db.Get<decimal>(header["total_amount"]);
            decimal balance = Db.Get<decimal>(header["balance_due"]);
            decimal forfeited = header.Table.Columns.Contains("forfeited_amount") ? Db.Get<decimal>(header["forfeited_amount"]) : 0m;
            int appointmentId = Db.Get<int>(header["appointment_id"]);
            decimal planTotal = BillingRepository.GetPlanTotalDue(appointmentId);
            decimal planPaid = BillingRepository.GetPlanPaid(appointmentId);
            decimal planRemaining = BillingRepository.GetPlanOutstanding(appointmentId);

            lblSubtotal.Text = (forfeited > 0m ? total : subtotal).ToString(MoneyFormat);
            lblPaid.Text = paid.ToString(MoneyFormat);
            lblTotal.Text = total.ToString(MoneyFormat);
            lblBalance.Text = balance.ToString(MoneyFormat);
            lblDiscountTitle.Visible = false;
            lblDiscount.Visible = false;

            if (_lblSummaryTotalValue != null) _lblSummaryTotalValue.Text = planTotal.ToString(MoneyFormat);
            if (_lblSummaryPaidValue != null) _lblSummaryPaidValue.Text = planPaid.ToString(MoneyFormat);
            if (_lblSummaryBalanceValue != null) _lblSummaryBalanceValue.Text = planRemaining.ToString(MoneyFormat);
            if (_lblSummaryHandlers != null)
            {
                _lblSummaryHandlers.Text = "Appointment created by: " + Db.Get<string>(header["appointment_created_by"], "-") +
                    "   •   Last payment received by: " + Db.Get<string>(header["last_payment_received_by"], "No payment yet");
            }
        }

        /// <summary>
        /// The promo note and the two buttons. A promotion may only be chosen while the bill has
        /// none, nothing has been paid and the appointment is not finished: a promotion is paid in
        /// full, so it can never be added on top of an installment.
        /// </summary>
        private void UpdateControls(DataRow header)
        {
            string status = Db.Get<string>(header["appointment_status"]);
            bool completed = string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase);
            bool cancelled = string.Equals(status, "Cancelled", StringComparison.OrdinalIgnoreCase);
            bool noShow = string.Equals(status, "No Show", StringComparison.OrdinalIgnoreCase);

            // Promotions are chosen from the service/promo catalog before Billing. Billing only
            // reflects the final totals and collects payments.
            cboPromo.Enabled = false;
            flpPromo.Visible = false;
            lblPromoNote.Visible = false;
            dgvBillLines.ReadOnly = true;

            decimal planOutstanding = BillingRepository.GetPlanOutstanding(Db.Get<int>(header["appointment_id"]));
            btnCollect.Text = "Record Payment";
            btnCollect.Visible = planOutstanding > 0m && !cancelled && !noShow;
            btnCollect.Enabled = btnCollect.Visible;
        }

        /// <summary>Empties the bill card and switches off both buttons.</summary>
        private void ClearBill()
        {
            _bill = null;

            lblBillClient.Text = "Select an appointment";
            lblBillSchedule.Text = "Schedule: -";
            lblPromoNote.Text = "No promo applied.";

            _loading = true;
            try
            {
                dgvBillLines.DataSource = null;
                cboPromo.Enabled = false;
            }
            finally
            {
                _loading = false;
            }

            lblSubtotal.Text = 0m.ToString(MoneyFormat);
            lblDiscount.Text = 0m.ToString(MoneyFormat);
            lblDiscountTitle.Visible = false;
            lblDiscount.Visible = false;
            lblPaid.Text = 0m.ToString(MoneyFormat);
            lblTotal.Text = 0m.ToString(MoneyFormat);
            lblBalance.Text = 0m.ToString(MoneyFormat);
            if (_lblSummaryTotalValue != null) _lblSummaryTotalValue.Text = 0m.ToString(MoneyFormat);
            if (_lblSummaryPaidValue != null) _lblSummaryPaidValue.Text = 0m.ToString(MoneyFormat);
            if (_lblSummaryBalanceValue != null) _lblSummaryBalanceValue.Text = 0m.ToString(MoneyFormat);
            if (_lblSummaryHandlers != null) _lblSummaryHandlers.Text = "Appointment created by: -   •   Last payment received by: -";

            btnCollect.Enabled = false;
            btnCollect.Visible = false;
            if (_lblInlineRemaining != null) _lblInlineRemaining.Text = 0m.ToString(MoneyFormat);
            if (_txtInlinePayment != null) _txtInlinePayment.Clear();
            if (_txtInlineTendered != null) _txtInlineTendered.Clear();
            if (_lblInlineChange != null) _lblInlineChange.Text = 0m.ToString(MoneyFormat);
        }

        // ---------------------------------------------------------------- checkout actions

        private void btnCollect_Click(object sender, EventArgs e)
        {
            int appointmentId = CurrentAppointmentId();
            if (appointmentId <= 0 || _bill == null) return;

            string status = Db.Get<string>(_bill["appointment_status"]);
            if (string.Equals(status, "Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                Messages.Warn("This appointment is cancelled.");
                return;
            }
            if (string.Equals(status, "No Show", StringComparison.OrdinalIgnoreCase))
            {
                Messages.Info("This appointment is closed as No Show. Its retained payment is recorded as a non-refundable no-show fee.");
                return;
            }

            decimal planOutstanding = BillingRepository.GetPlanOutstanding(appointmentId);
            if (planOutstanding <= 0m)
            {
                BillingRepository.SyncAutomaticPaidServiceCompletion();
                LoadQueue(appointmentId);
                return;
            }

            string method;
            string reference;
            bool verified;
            decimal tendered;
            decimal paidNow;
            if (!TryReadInlinePayment(planOutstanding, out paidNow, out method, out reference, out verified, out tendered)) return;

            try
            {
                int receivedBy = SelectedPaymentHandlerId();
                if (receivedBy <= 0)
                {
                    Messages.Warn("Choose the staff member who received/processed the payment.");
                    return;
                }
                BillingRepository.AddBalancePayment(appointmentId, paidNow, method, reference, verified, tendered, receivedBy);
            }
            catch (InvalidOperationException ex)
            {
                Messages.Warn(ex.Message);
                return;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            DataRow refreshed = BillingRepository.GetBillHeader(appointmentId);
            decimal remaining = BillingRepository.GetPlanOutstanding(appointmentId);
            decimal change = string.Equals(method, "Cash", StringComparison.OrdinalIgnoreCase) && tendered > paidNow
                ? tendered - paidNow
                : 0m;

            if (remaining > 0m)
            {
                string partialMessage = "Payment recorded. Remaining plan balance: " + remaining.ToString(MoneyFormat) + ".";
                if (change > 0m) partialMessage += " Change: " + change.ToString(MoneyFormat) + ".";
                Messages.Info(partialMessage);
                LoadQueue(appointmentId);
                return;
            }

            // The bill just became fully paid. If any service in it has already reached its
            // scheduled end time it is completed now; future/current services remain live and
            // will complete automatically when their own end times arrive.
            int autoCompleted = 0;
            try
            {
                autoCompleted = BillingRepository.SyncAutomaticPaidServiceCompletion();
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            string message = autoCompleted > 0
                ? "Payment recorded. Fully paid service(s) whose scheduled time already ended were completed automatically."
                : "Payment recorded. The selected session plan is fully paid. Service status will update automatically according to each scheduled time.";
            if (change > 0m) message += " Change: " + change.ToString(MoneyFormat) + ".";
            Messages.Info(message);
            LoadQueue(appointmentId);
        }

        private void dgvBillLines_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            // Billing is intentionally read-only for service/technician assignment.
        }

        private void dgvBillLines_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            // Billing is intentionally read-only for service/technician assignment.
        }

        // ---------------------------------------------------------------- promo

        private void cboPromo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading || _bill == null) return;

            int previousId = Db.Get<int>(_bill["promo_id"]);
            int selectedId = SelectedPromoId();

            if (selectedId == previousId) return;

            int appointmentId = Db.Get<int>(_bill["appointment_id"]);

            string message;
            try
            {
                message = BillingRepository.ApplyPromo(appointmentId, selectedId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                SelectPromo(previousId);
                return;
            }

            if (!string.IsNullOrEmpty(message))
            {
                Messages.Warn(message);
                SelectPromo(previousId);
                return;
            }

            Messages.Info("The promotion was applied. The whole total is now due.");
            ShowBill(appointmentId);
        }

        // ---------------------------------------------------------------- queue and transactions

        private void SetQueueDateFilterDisplay()
        {
            if (_queueDateFilterActive)
            {
                dtpQueueDate.Format = DateTimePickerFormat.Short;
                dtpQueueDate.CustomFormat = string.Empty;
            }
            else
            {
                dtpQueueDate.Format = DateTimePickerFormat.Custom;
                dtpQueueDate.CustomFormat = "'All Dates'";
            }

            if (_btnQueueAllDates != null)
                _btnQueueAllDates.Enabled = _queueDateFilterActive;
        }

        private void dtpQueueDate_ValueChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            _queueDateFilterActive = true;
            SetQueueDateFilterDisplay();
            LoadQueue(0);
        }

        private void dtpQueueDate_CloseUp(object sender, EventArgs e)
        {
            if (_loading || _queueDateFilterActive) return;

            // The user opened the calendar while All Dates was displayed. Even if the chosen
            // date equals today's existing value (so ValueChanged does not fire), closing the
            // picker activates that date as the Billing filter.
            _queueDateFilterActive = true;
            SetQueueDateFilterDisplay();
            LoadQueue(0);
        }

        private void btnQueueToday_Click(object sender, EventArgs e)
        {
            // The Today button is no longer part of the Billing toolbar.
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            LoadQueue(CurrentAppointmentId());
        }

        private void dgvQueue_SelectionChanged(object sender, EventArgs e)
        {
            if (_loading) return;

            // Ignore the momentary empty selection WinForms raises while changing rows. Clearing
            // here was what made a successfully loaded bill immediately disappear again.
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvQueue);
            int appointmentId = GridHelper.GetRowId(dgvQueue, row, "colQueueAppointmentId");
            if (appointmentId > 0) ShowBill(appointmentId);
        }

        private void dgvQueue_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading) return;
            DataGridViewRow row = GridHelper.SelectClickedRow(dgvQueue, e.RowIndex, e.ColumnIndex);
            if (row == null) return;

            int appointmentId = GridHelper.GetRowId(dgvQueue, row, "colQueueAppointmentId");
            if (appointmentId > 0) ShowBill(appointmentId);
        }

        private void dgvQueue_CellEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.RowIndex >= dgvQueue.Rows.Count) return;
            DataGridViewRow row = dgvQueue.Rows[e.RowIndex];
            int appointmentId = GridHelper.GetRowId(dgvQueue, row, "colQueueAppointmentId");
            if (appointmentId > 0) ShowBill(appointmentId);
        }

        private void dgvQueue_CellMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.Button != MouseButtons.Left) return;

            DataGridViewRow row = GridHelper.SelectClickedRow(dgvQueue, e.RowIndex, e.ColumnIndex);
            int appointmentId = GridHelper.GetRowId(dgvQueue, row, "colQueueAppointmentId");
            if (appointmentId <= 0) return;

            BeginInvoke((MethodInvoker)delegate
            {
                if (!IsDisposed && appointmentId > 0) ShowBill(appointmentId);
            });
        }


        private void dgvQueue_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.Button != MouseButtons.Left) return;

            DataGridViewRow row = dgvQueue.Rows[e.RowIndex];
            int appointmentId = GridHelper.GetRowId(dgvQueue, row, "colQueueAppointmentId");
            if (appointmentId <= 0) return;

            ShowBill(appointmentId);
        }

        private void dgvQueue_RowEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.RowIndex >= dgvQueue.Rows.Count) return;

            DataGridViewRow row = dgvQueue.Rows[e.RowIndex];
            int appointmentId = GridHelper.GetRowId(dgvQueue, row, "colQueueAppointmentId");
            if (appointmentId <= 0) return;

            BeginInvoke((MethodInvoker)delegate
            {
                if (!IsDisposed && !_loading) ShowBill(appointmentId);
            });
        }

        private void dgvQueue_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            string column = dgvQueue.Columns[e.ColumnIndex].Name;
            if (column != "colQueueStatus" && column != "colQueuePayment") return;

            e.CellStyle.ForeColor = Theme.StatusColor(e.Value.ToString());
            // A selected row keeps white text on its highlight, where the colour is unreadable.
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }

        private void tabBilling_SelectedIndexChangedRefreshHistory(object sender, EventArgs e)
        {
            if (_loading || tabBilling.SelectedTab != tabTransactions) return;
            LoadTransactions();
        }

        /// <summary>
        /// Loads the payments of the chosen range. Staff are locked to today (the dates are
        /// disabled), an Admin may search any month.
        /// </summary>
        private void LoadTransactions()
        {
            string method = cboMethod.SelectedItem == null ? "All" : cboMethod.SelectedItem.ToString();

            try
            {
                dgvTransactions.DataSource = BillingRepository.GetTransactions(
                    dtpFrom.Value.Date, dtpTo.Value.Date, txtSearch.Text, method);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            dgvTransactions.ClearSelection();

            decimal total = 0m;
            foreach (DataGridViewRow row in dgvTransactions.Rows)
            {
                if (row.IsNewRow) continue;
                total += Db.Get<decimal>(row.Cells["colTranPaid"].Value);
            }

            lblTotals.Text = dgvTransactions.Rows.Count +
                (dgvTransactions.Rows.Count == 1 ? " transaction - " : " transactions - ") +
                total.ToString(MoneyFormat);
        }

        private void btnSearch_Click(object sender, EventArgs e)
        {
            if (dtpFrom.Value.Date > dtpTo.Value.Date)
            {
                Messages.Warn("The 'From' date must be before the 'To' date.");
                return;
            }

            LoadTransactions();
        }

        private void dgvTransactions_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            if (dgvTransactions.Columns[e.ColumnIndex].Name != "colTranStatus") return;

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
    }
}
