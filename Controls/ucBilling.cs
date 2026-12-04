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
        private bool _updatingBillingSplit;
        private TextBox _txtQueueSearch;
        private TextBox _txtInlinePayment;
        private TextBox _txtInlineTendered;
        private Label _lblInlineChange;
        private Label _lblInlineRemaining;
        private Label _lblInlineHint;
        private TableLayoutPanel _billLayout;
        private TableLayoutPanel _billPaymentGrid;
        private Panel _billPaymentCard;
        private ComboBox _cboInlineMethod;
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
        private int _historyPage = 1;
        private const int HistoryPageSize = 25;
        private Label _historyPageInfo;
        private Button _historyPrevious;
        private Button _historyNext;
        private Button _btnPrintInvoice;
        private Panel _invoiceHeaderActions;
        private Button _btnPrintPayment;

        /// <summary>Appointment to focus when this page is opened from a newly saved booking.</summary>
        public int StartAppointmentId { get; set; }
        public int CheckoutServiceLineId { get; set; }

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
            SetupPaymentHistoryPaging();
            SetupInvoicePrintButtons();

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
            root.Padding = new Padding(11, 6, 11, 8);
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 1;
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tabCheckout.Controls.Add(root);

            // This SplitContainer is also reparented into a fresh table cell. Clear
            // Designer minimums before its first zero-size layout pass, then restore
            // safe responsive limits from the resize handler.
            splitMain.Panel1MinSize = 0;
            splitMain.Panel2MinSize = 0;
            splitMain.Parent = root;
            splitMain.Dock = DockStyle.Fill;
            splitMain.SplitterWidth = 10;
            splitMain.BackColor = Theme.AppBack;
            splitMain.SizeChanged -= ucBilling_ResponsiveResize;
            splitMain.SizeChanged += ucBilling_ResponsiveResize;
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
            colQueueBalance.HeaderText = "Amount Due";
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
            if (_updatingBillingSplit || splitMain == null || splitMain.IsDisposed) return;
            int available = splitMain.ClientSize.Width;
            int splitter = Math.Max(1, splitMain.SplitterWidth);
            int panelSpace = available - splitter;
            if (panelSpace < 2) return;

            // Preserve the intended queue/bill proportions at normal sizes, but let
            // both sides shrink proportionally on compact windows instead of asking
            // WinForms to place the divider outside the legal range.
            int panel1Minimum = Math.Min(300, (int)(panelSpace * 0.47));
            int panel2Minimum = Math.Min(340, panelSpace - panel1Minimum);
            if (panel1Minimum + panel2Minimum > panelSpace)
                panel2Minimum = Math.Max(0, panelSpace - panel1Minimum);

            int maximum = panelSpace - panel2Minimum;
            int desired = (int)Math.Round(available * 0.54);
            desired = Math.Max(panel1Minimum, Math.Min(desired, maximum));
            if (desired < 1 || desired > panelSpace) return;

            _updatingBillingSplit = true;
            try
            {
                splitMain.Panel1MinSize = 0;
                splitMain.Panel2MinSize = 0;
                if (splitMain.SplitterDistance != desired)
                    splitMain.SplitterDistance = desired;
                splitMain.Panel1MinSize = panel1Minimum;
                splitMain.Panel2MinSize = panel2Minimum;
            }
            finally { _updatingBillingSplit = false; }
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

        // Match the lighter textbox fill so the billing cards feel softer and less heavy.
        // Keep these purely presentational helpers isolated from payment calculations.
        private static readonly Color BillingHighlightBackground = Theme.InputBack;

        // Subtle one-pixel treatment that matches the outline of the services table.
        // Paint only the card edge; do not draw borders around the editable payment inputs.
        private static void OutlineBillingHighlight(Control card)
        {
            if (card == null) return;
            card.Paint += delegate(object sender, PaintEventArgs e)
            {
                Rectangle edge = card.ClientRectangle;
                if (edge.Width < 2 || edge.Height < 2) return;
                edge.Width--;
                edge.Height--;
                using (Pen pen = new Pen(Color.FromArgb(215, 201, 179)))
                    e.Graphics.DrawRectangle(pen, edge);
            };
        }

        private static void ApplyServiceInfoCard(Control root, Label primaryValueLabel, Color valueColor)
        {
            if (root == null) return;
            Stack<Control> pending = new Stack<Control>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                Control current = pending.Pop();
                if (!(current is TextBox) && !(current is ComboBox) && !(current is DataGridView))
                    current.BackColor = BillingHighlightBackground;
                Label label = current as Label;
                if (label != null)
                    label.ForeColor = Object.ReferenceEquals(label, primaryValueLabel) ? valueColor : Theme.TextDark;
                foreach (Control child in current.Controls)
                    pending.Push(child);
            }
        }

        private static void ApplyServiceSubtotalHighlight(Control root, Label captionLabel, Label amountLabel)
        {
            if (root == null) return;
            root.BackColor = BillingHighlightBackground;
            foreach (Control child in root.Controls)
                child.BackColor = BillingHighlightBackground;
            if (captionLabel != null) captionLabel.ForeColor = Theme.TextDark;
            if (amountLabel != null)
            {
                amountLabel.ForeColor = Theme.Success;
                amountLabel.Font = new Font("Segoe UI Semibold", 12F);
            }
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
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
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
            // On shorter screens the payment section (Cash Tendered, Change, etc.) does not
            // fit, so the right pane scrolls vertically. AutoScrollMinSize is kept at the
            // height the sections need (see UpdateBillScrollMinSize); when the pane is taller
            // than that, no scrollbar appears and the layout stretches as before.
            pnlBill.AutoScroll = true;
            pnlBill.AutoScrollMinSize = Size.Empty;
            pnlBill.SizeChanged -= pnlBill_SizeChanged;
            pnlBill.SizeChanged += pnlBill_SizeChanged;

            TableLayoutPanel right = new TableLayoutPanel();
            _billLayout = right;
            right.Dock = DockStyle.Fill;
            right.AutoScroll = false;
            right.ColumnCount = 1;
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            right.RowCount = 5;
            // The identity block needs enough vertical space for the title, client
            // name and two-line schedule at increased Windows display scaling.
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 98F));
            // Preserve the total payment area while making the header readable.
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 150F));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 172F));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            pnlBill.Controls.Add(right);

            Panel clientCard = BillingPageCard();
            clientCard.Padding = new Padding(10, 5, 10, 5);
            right.Controls.Add(clientCard, 0, 0);

            TableLayoutPanel headerLayout = new TableLayoutPanel();
            headerLayout.Dock = DockStyle.Fill;
            headerLayout.Margin = Padding.Empty;
            headerLayout.Padding = Padding.Empty;
            headerLayout.ColumnCount = 3;
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54F));
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 178F));
            headerLayout.RowCount = 1;
            headerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            clientCard.Controls.Add(headerLayout);

            PictureBox clientAvatar = new PictureBox();
            clientAvatar.Dock = DockStyle.Fill;
            clientAvatar.Margin = new Padding(0, 0, 5, 0);
            clientAvatar.Padding = new Padding(3);
            clientAvatar.SizeMode = PictureBoxSizeMode.Zoom;
            clientAvatar.Image = IconHelper.Load("UserIconYellowishColorTransparent", 44);
            headerLayout.Controls.Add(clientAvatar, 0, 0);

            TableLayoutPanel identityLayout = new TableLayoutPanel();
            identityLayout.Dock = DockStyle.Fill;
            identityLayout.Margin = Padding.Empty;
            identityLayout.Padding = Padding.Empty;
            identityLayout.ColumnCount = 1;
            identityLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            identityLayout.RowCount = 3;
            identityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            identityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            identityLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            headerLayout.Controls.Add(identityLayout, 1, 0);

            Label paymentDetails = new Label();
            paymentDetails.Dock = DockStyle.Fill;
            paymentDetails.Margin = Padding.Empty;
            paymentDetails.Text = "Payment Details";
            paymentDetails.Font = new Font("Segoe UI Semibold", 10.5F, FontStyle.Regular);
            paymentDetails.ForeColor = Theme.TextDark;
            paymentDetails.TextAlign = ContentAlignment.MiddleLeft;
            identityLayout.Controls.Add(paymentDetails, 0, 0);

            lblBillClient.Parent = identityLayout;
            lblBillClient.Dock = DockStyle.Fill;
            lblBillClient.Margin = Padding.Empty;
            lblBillClient.Padding = Padding.Empty;
            lblBillClient.Font = new Font("Segoe UI Semibold", 10.5F);
            lblBillClient.ForeColor = Theme.TextDark;
            lblBillClient.TextAlign = ContentAlignment.MiddleLeft;
            lblBillClient.AutoEllipsis = true;
            identityLayout.Controls.Add(lblBillClient, 0, 1);

            lblBillSchedule.Parent = identityLayout;
            lblBillSchedule.Dock = DockStyle.Fill;
            lblBillSchedule.Margin = Padding.Empty;
            lblBillSchedule.Padding = Padding.Empty;
            lblBillSchedule.Font = new Font("Segoe UI", 8F);
            lblBillSchedule.ForeColor = Theme.TextMuted;
            lblBillSchedule.TextAlign = ContentAlignment.MiddleLeft;
            lblBillSchedule.AutoEllipsis = false;
            lblBillSchedule.UseMnemonic = false;
            identityLayout.Controls.Add(lblBillSchedule, 0, 2);

            _invoiceHeaderActions = new Panel { Dock = DockStyle.Fill,
                Margin = new Padding(5, 0, 0, 0), Padding = new Padding(5, 7, 0, 7),
                BackColor = Theme.Surface };
            headerLayout.Controls.Add(_invoiceHeaderActions, 2, 0);

            Panel servicesCard = BillingPageCard();
            servicesCard.Margin = new Padding(0, 5, 0, 5);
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
            dgvBillLines.RowTemplate.Height = 38;
            dgvBillLines.Margin = new Padding(0, 3, 0, 0);
            linesLayout.Controls.Add(dgvBillLines, 0, 1);

            Panel totalsCard = BillingPageCard();
            totalsCard.BorderStyle = BorderStyle.None;
            totalsCard.Padding = new Padding(10, 5, 10, 4);
            totalsCard.Margin = new Padding(0, 0, 0, 4);
            right.Controls.Add(totalsCard, 0, 2);

            TableLayoutPanel summaryRoot = new TableLayoutPanel();
            summaryRoot.Dock = DockStyle.Fill;
            summaryRoot.ColumnCount = 1;
            summaryRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            summaryRoot.RowCount = 4;
            summaryRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            summaryRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            summaryRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            summaryRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 27F));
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
            metricGrid.Margin = new Padding(0, 0, 0, 2);
            summaryRoot.Controls.Add(metricGrid, 0, 1);

            Panel totalMetric = BillingValueMetric("Plan Total", out _lblSummaryTotalValue, false);
            Panel paidMetric = BillingValueMetric("Plan Paid", out _lblSummaryPaidValue, false);
            Panel balanceMetric = BillingValueMetric("Plan Amount Due", out _lblSummaryBalanceValue, true);
            totalMetric.BorderStyle = BorderStyle.None;
            paidMetric.BorderStyle = BorderStyle.None;
            balanceMetric.BorderStyle = BorderStyle.None;
            totalMetric.Margin = new Padding(0, 2, 5, 2);
            paidMetric.Margin = new Padding(5, 2, 5, 2);
            balanceMetric.Margin = new Padding(5, 2, 0, 2);
            metricGrid.Controls.Add(totalMetric, 0, 0);
            metricGrid.Controls.Add(paidMetric, 1, 0);
            metricGrid.Controls.Add(balanceMetric, 2, 0);

            ApplyServiceInfoCard(totalMetric, _lblSummaryTotalValue, Theme.TextDark);
            ApplyServiceInfoCard(paidMetric, _lblSummaryPaidValue, Theme.Success);
            ApplyServiceInfoCard(balanceMetric, _lblSummaryBalanceValue, Theme.TextDark);
            OutlineBillingHighlight(totalMetric);
            OutlineBillingHighlight(paidMetric);
            OutlineBillingHighlight(balanceMetric);

            TableLayoutPanel subtotalRow = new TableLayoutPanel();
            subtotalRow.Dock = DockStyle.Fill;
            subtotalRow.ColumnCount = 2;
            subtotalRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
            subtotalRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
            subtotalRow.BackColor = Color.FromArgb(249, 246, 241);
            subtotalRow.Padding = new Padding(8, 2, 8, 1);
            summaryRoot.Controls.Add(subtotalRow, 0, 2);
            Label subtotalCaption = new Label();
            subtotalCaption.Dock = DockStyle.Fill;
            subtotalCaption.Text = "Services Subtotal";
            subtotalCaption.Font = new Font("Segoe UI Semibold", 9.6F);
            subtotalCaption.ForeColor = Theme.TextMuted;
            subtotalCaption.TextAlign = ContentAlignment.MiddleLeft;
            subtotalRow.Controls.Add(subtotalCaption, 0, 0);
            lblSubtotal.Parent = subtotalRow;
            lblSubtotal.Dock = DockStyle.Fill;
            lblSubtotal.Font = new Font("Segoe UI Semibold", 11.8F);
            lblSubtotal.ForeColor = Theme.Success;
            lblSubtotal.TextAlign = ContentAlignment.MiddleRight;
            lblSubtotal.Visible = true;
            subtotalRow.Controls.Add(lblSubtotal, 1, 0);
            ApplyServiceSubtotalHighlight(subtotalRow, subtotalCaption, lblSubtotal);
            OutlineBillingHighlight(subtotalRow);

            _lblSummaryHandlers = new Label();
            _lblSummaryHandlers.Dock = DockStyle.Fill;
            _lblSummaryHandlers.Padding = new Padding(8, 2, 8, 0);
            _lblSummaryHandlers.Font = new Font("Segoe UI", 8.3F);
            _lblSummaryHandlers.ForeColor = Theme.TextMuted;
            _lblSummaryHandlers.TextAlign = ContentAlignment.MiddleLeft;
            _lblSummaryHandlers.AutoEllipsis = true;
            _lblSummaryHandlers.Text = "Appointment created by: -   •   Last payment received by: -";
            summaryRoot.Controls.Add(_lblSummaryHandlers, 0, 3);

            // The input section no longer needs an outer framed card. Give it a little
            // vertical separation from Billing Summary instead of another outline.
            Panel paymentCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                BorderStyle = BorderStyle.None,
                Padding = new Padding(10, 7, 10, 3),
                Margin = new Padding(0, 10, 0, 2)
            };
            right.Controls.Add(paymentCard, 0, 3);
            _billPaymentCard = paymentCard;

            TableLayoutPanel paymentGrid = new TableLayoutPanel();
            _billPaymentGrid = paymentGrid;
            paymentGrid.Dock = DockStyle.Fill;
            paymentGrid.ColumnCount = 2;
            paymentGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            paymentGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            paymentGrid.RowCount = 6;
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 27F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
            paymentGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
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

            Panel remainingBox = InlineFieldPanel("Amount Due", out _lblInlineRemaining);
            remainingBox.BorderStyle = BorderStyle.None;
            remainingBox.BackColor = BillingHighlightBackground;
            remainingBox.Padding = new Padding(4, 2, 4, 2);
            _lblInlineRemaining.Font = new Font("Segoe UI Semibold", 13.5F);
            _lblInlineRemaining.ForeColor = Theme.TextDark;
            remainingBox.Margin = new Padding(0, 2, 6, 2);
            paymentGrid.Controls.Add(remainingBox, 0, 1);
            ApplyServiceInfoCard(remainingBox, _lblInlineRemaining, Theme.TextDark);
            OutlineBillingHighlight(remainingBox);

            _txtInlinePayment = new TextBox();
            _txtInlinePayment.ReadOnly = false;
            Panel paymentBox = InlineFieldPanel("Payment Amount *", _txtInlinePayment);
            paymentBox.Margin = new Padding(6, 2, 0, 2);
            paymentGrid.Controls.Add(paymentBox, 1, 1);
            _txtInlinePayment.TextChanged += delegate { UpdateInlineChange(); };

            _cboInlineMethod = new ComboBox();
            _cboInlineMethod.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboInlineMethod.Items.AddRange(new object[] { "Cash", "E-Wallet", "Bank Transfer" });
            if (_cboInlineMethod.Items.Count > 0) _cboInlineMethod.SelectedIndex = 0;
            Panel methodBox = InlineFieldPanel("Payment Method *", _cboInlineMethod);
            methodBox.Margin = new Padding(0, 2, 6, 2);
            paymentGrid.Controls.Add(methodBox, 0, 2);
            _cboInlineMethod.SelectedIndexChanged += delegate { ApplyInlineMethod(); };

            _txtInlineReference = new TextBox();
            Panel referenceBox = InlineFieldPanel("Reference No. (E-Wallet / Bank) *", _txtInlineReference);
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
            _lblInlineChange.Font = new Font("Segoe UI Semibold", 13.5F);
            _lblInlineChange.ForeColor = Theme.Success;
            Panel changeBox = InlineFieldPanel("Change", _lblInlineChange);
            changeBox.BorderStyle = BorderStyle.None;
            changeBox.Padding = new Padding(4, 2, 4, 2);
            changeBox.Margin = new Padding(6, 2, 0, 2);
            changeBox.BackColor = BillingHighlightBackground;
            paymentGrid.Controls.Add(changeBox, 1, 3);
            ApplyServiceInfoCard(changeBox, _lblInlineChange, Theme.Success);
            OutlineBillingHighlight(changeBox);

            Label signedInProcessor = new Label { Text = Session.FullName + " (signed-in account)",
                Font = new Font("Segoe UI Semibold", 9F), ForeColor = Theme.TextDark, TextAlign = ContentAlignment.MiddleLeft };
            Panel handledByBox = InlineFieldPanel("Recorded by (automatic)", signedInProcessor);
            handledByBox.Margin = new Padding(0, 2, 0, 2);
            paymentGrid.Controls.Add(handledByBox, 0, 4);
            paymentGrid.SetColumnSpan(handledByBox, 2);

            TableLayoutPanel verifyRow = new TableLayoutPanel();
            verifyRow.Dock = DockStyle.Fill;
            verifyRow.ColumnCount = 2;
            verifyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0F));
            verifyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            verifyRow.Margin = new Padding(2, 3, 2, 1);
            paymentGrid.Controls.Add(verifyRow, 0, 5);
            paymentGrid.SetColumnSpan(verifyRow, 2);

            _chkInlineVerified = new CheckBox();
            _chkInlineVerified.Text = "Reference recorded";
            _chkInlineVerified.Visible = false;
            _chkInlineVerified.AutoSize = true;
            _chkInlineVerified.Dock = DockStyle.Fill;
            _chkInlineVerified.Font = new Font("Segoe UI", 8.5F);
            verifyRow.Controls.Add(_chkInlineVerified, 0, 0);

            _lblInlineHint = new Label();
            _lblInlineHint.Dock = DockStyle.Fill;
            _lblInlineHint.Font = new Font("Segoe UI", 8F);
            _lblInlineHint.ForeColor = Theme.TextMuted;
            _lblInlineHint.TextAlign = ContentAlignment.MiddleLeft;
            _lblInlineHint.AutoEllipsis = true;
            verifyRow.Controls.Add(_lblInlineHint, 1, 0);
            ApplyInlineMethod();

            Panel actions = new Panel();
            actions.Dock = DockStyle.Fill;
            actions.BackColor = Theme.AppBack;
            actions.Padding = new Padding(0, 4, 0, 0);
            right.Controls.Add(actions, 0, 4);
            btnCollect.Parent = actions;
            btnCollect.Dock = DockStyle.Right;
            btnCollect.Width = 190;
            Theme.StylePrimaryButton(btnCollect);
            actions.Controls.Add(btnCollect);
            UpdateBillScrollMinSize();
        }

        private void pnlBill_SizeChanged(object sender, EventArgs e)
        {
            UpdateBillScrollMinSize();
        }

        /// <summary>
        /// Sets the minimum scrollable height of the right billing pane to the height its
        /// sections need, so a vertical scrollbar appears only when the screen is too short
        /// to show every payment field (for example Cash Tendered).
        /// Row heights are read at runtime because Windows display scaling enlarges them.
        /// </summary>
        private void UpdateBillScrollMinSize()
        {
            if (_billLayout == null || _billLayout.IsDisposed) return;

            float needed = _billLayout.Padding.Vertical;
            foreach (RowStyle style in _billLayout.RowStyles)
            {
                if (style.SizeType == SizeType.Absolute) needed += style.Height;
            }
            foreach (Control child in _billLayout.Controls)
            {
                needed += child.Margin.Vertical;
            }

            if (_billPaymentGrid != null && _billPaymentCard != null)
            {
                float payment = _billPaymentCard.Padding.Vertical + _billPaymentGrid.Padding.Vertical;
                foreach (RowStyle style in _billPaymentGrid.RowStyles)
                {
                    if (style.SizeType == SizeType.Absolute) payment += style.Height;
                }
                // Room for the hint / verification line in the last (percent) row.
                payment += _billPaymentGrid.Font.Height + 12;
                needed += payment;
            }

            int minHeight = (int)Math.Ceiling(needed);
            if (pnlBill.AutoScrollMinSize.Height != minHeight)
            {
                pnlBill.AutoScrollMinSize = new Size(0, minHeight);
            }
        }

        private static Panel InlineFieldPanel(string caption, Control valueControl)
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.BorderStyle = BorderStyle.None;
            panel.BackColor = Theme.Surface;
            panel.Padding = new Padding(4, 2, 4, 2);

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
            bool required = caption.EndsWith(" *", StringComparison.Ordinal);
            label.Text = required ? caption.Substring(0, caption.Length - 2) : caption;
            label.AutoSize = true;
            label.Font = new Font("Segoe UI", 7.8F);
            label.ForeColor = Theme.TextMuted;
            label.TextAlign = ContentAlignment.MiddleLeft;
            FlowLayoutPanel captionLine = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false,
                Margin = Padding.Empty, Padding = Padding.Empty };
            captionLine.Controls.Add(label);
            if (required) captionLine.Controls.Add(new Label { Text = "*", AutoSize = true,
                ForeColor = Color.Firebrick, Font = new Font("Segoe UI Semibold", 9F), Margin = new Padding(2, 0, 0, 0) });
            layout.Controls.Add(captionLine, 0, 0);

            valueControl.Parent = layout;
            valueControl.Dock = DockStyle.Fill;
            valueControl.Margin = new Padding(0, 2, 0, 1);
            if (valueControl is TextBox)
            {
                TextBox textBox = (TextBox)valueControl;
                textBox.AutoSize = false;
                textBox.Height = 27;
                textBox.MinimumSize = new Size(0, 26);
                textBox.BorderStyle = BorderStyle.FixedSingle;
                textBox.Font = new Font("Segoe UI", 9.5F);
                textBox.BackColor = Color.White;
                textBox.ForeColor = Theme.TextDark;
                textBox.ReadOnly = false;
            }
            else if (valueControl is ComboBox)
            {
                ComboBox combo = (ComboBox)valueControl;
                combo.IntegralHeight = false;
                combo.Height = 27;
                combo.MinimumSize = new Size(0, 26);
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

        private int SelectedPaymentHandlerId()
        {
            return Session.UserId;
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
            verified = true;  // signed-in cashier records a valid reference as confirmed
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
                // The reference and signed-in cashier are retained for audit.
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

        // Manual finish/check-out: do not mark an unpaid service completed. The selected
        // line is completed immediately after its bill becomes fully paid, freeing its room.
        public void CompleteIfAlreadyPaid()
        {
            if (CheckoutServiceLineId > 0) TryFinishCheckoutService();
        }

        private bool TryFinishCheckoutService()
        {
            int lineId = CheckoutServiceLineId;
            if (lineId <= 0) return false;
            int appointmentId = CurrentAppointmentId();
            if (appointmentId <= 0) return false;
            object settled = Db.Scalar(@"SELECT COUNT(*) FROM AppointmentServices line
INNER JOIN Billing bill ON bill.appointment_id=line.appointment_id
WHERE line.appointment_service_id=@line_id AND line.appointment_id=@appointment_id
AND line.status='Pending' AND bill.balance_due<=0 AND bill.payment_status='Paid'",
                Db.P("@line_id", lineId), Db.P("@appointment_id", appointmentId));
            if (settled == null || Convert.ToInt32(settled) != 1) return false;
            try
            {
                BillingRepository.CompleteServiceEarly(lineId);
                CheckoutServiceLineId = 0;
                Messages.Info("Selected service completed and its room/staff released. The associated installment is fully paid.");
                LoadQueue(appointmentId);
                return true;
            }
            catch (Exception ex)
            {
                Messages.Warn("Payment was recorded, but the service was not completed: " + ex.Message);
                return false;
            }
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
                if (TryFinishCheckoutService()) return;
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
                    Messages.Warn("Please sign in with your personal account to process a payment.");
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

            if (TryFinishCheckoutService()) return;
            if (remaining > 0m)
            {
                string partialMessage = "Payment recorded. Plan Amount Due: " + remaining.ToString(MoneyFormat) + ".";
                if (change > 0m) partialMessage += " Change: " + change.ToString(MoneyFormat) + ".";
                Messages.Info(partialMessage);
                LoadQueue(appointmentId);
                return;
            }

            // Recording full payment alone is not proof that a treatment was delivered.
            // A staff member must explicitly complete the service in Scheduling.
            string message = "Payment recorded. The plan is fully paid; complete each service from Scheduling after it has been performed.";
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
                DataRow totals = BillingRepository.GetTransactionsTotals(
                    dtpFrom.Value.Date, dtpTo.Value.Date, txtSearch.Text, method);
                int count = Db.Get<int>(totals["transaction_count"]);
                decimal amount = Db.Get<decimal>(totals["payment_total"]);
                int pages = Math.Max(1, (count + HistoryPageSize - 1) / HistoryPageSize);
                _historyPage = Math.Max(1, Math.Min(_historyPage, pages));
                dgvTransactions.DataSource = BillingRepository.GetTransactionsPage(
                    dtpFrom.Value.Date, dtpTo.Value.Date, txtSearch.Text, method, _historyPage, HistoryPageSize);
                if (_historyPageInfo != null) _historyPageInfo.Text = "Page " + _historyPage + " of " + pages;
                if (_historyPrevious != null) _historyPrevious.Enabled = _historyPage > 1;
                if (_historyNext != null) _historyNext.Enabled = _historyPage < pages;
                lblTotals.Text = count + " payments  •  " + amount.ToString(MoneyFormat) + " collected";
                dgvTransactions.ClearSelection();
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
        }

        private void btnSearch_Click(object sender, EventArgs e)
        {
            if (dtpFrom.Value.Date > dtpTo.Value.Date)
            {
                Messages.Warn("The 'From' date must be before the 'To' date.");
                return;
            }

            _historyPage = 1;
            LoadTransactions();
        }

        private void dgvTransactions_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            if (dgvTransactions.Columns[e.ColumnIndex].Name != "colTranStatus") return;

            e.CellStyle.ForeColor = Theme.StatusColor(e.Value.ToString());
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }

        private void SetupPaymentHistoryPaging()
        {
            // All history actions sit in the existing toolbar, never over the DataGridView.
            // The separate bottom footer is reserved for pagination only.
            Panel footer = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Theme.Surface,
                Padding = new Padding(6, 6, 6, 6) };
            _historyPrevious = new Button { Text = "Previous", Width = 96, Height = 30 };
            _historyNext = new Button { Text = "Next", Width = 96, Height = 30 };
            _historyPageInfo = new Label { Text = "Page 1 of 1", Width = 125, Height = 30,
                TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.TextDark };
            FlowLayoutPanel paging = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 336, Height = 32,
                FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
            Theme.StyleSecondaryButton(_historyPrevious);
            Theme.StyleSecondaryButton(_historyNext);
            paging.Controls.Add(_historyPrevious);
            paging.Controls.Add(_historyPageInfo);
            paging.Controls.Add(_historyNext);
            footer.Controls.Add(paging);
            // pnlTranGrid contains the grid and honors docking space for this footer.
            pnlTranGrid.Controls.Add(footer);
            pnlTranGrid.Controls.SetChildIndex(footer, 0);
            _historyPrevious.Click += delegate { if (_historyPage > 1) { _historyPage--; LoadTransactions(); } };
            _historyNext.Click += delegate { _historyPage++; LoadTransactions(); };
        }

        private void SetupInvoicePrintButtons()
        {
            _btnPrintInvoice = new Button { Text = "Print Service Statement", Dock = DockStyle.Fill };
            Theme.StyleSecondaryButton(_btnPrintInvoice);
            _invoiceHeaderActions.Controls.Add(_btnPrintInvoice);
            _btnPrintInvoice.Click += delegate
            {
                if (_bill == null) { Messages.Warn("Select a bill first."); return; }
                ReceiptPrinter.Print(Db.Get<int>(_bill["billing_id"]), true);
            };

            // Reuse the Designer's payment-history button row. These buttons remain ABOVE the
            // payment grid so no record is covered even with many results.
            _btnPrintPayment = new Button { Text = "Print Selected Payment", Width = 174, Height = 30,
                Margin = new Padding(6, 3, 4, 3) };
            Theme.StyleSecondaryButton(_btnPrintPayment);
            flpTranButtons.Controls.Add(_btnPrintPayment);
            _btnPrintPayment.Click += delegate
            {
                DataGridViewRow row = GridHelper.GetSelectedRow(dgvTransactions);
                if (row == null) { Messages.Warn("Select a payment first."); return; }
                DataRowView selectedPayment = row.DataBoundItem as DataRowView;
                int id = selectedPayment == null ? 0 : Db.Get<int>(selectedPayment["payment_id"]);
                if (id > 0) ReceiptPrinter.PrintPayment(id, true);
                else if (id < 0) ServiceOperationsForm.PrintVisit(-id);
            };

            // Keep the toolbar tall enough for its buttons, and scroll horizontally when narrow.
            flpTranButtons.AutoScroll = true;
            flpTranButtons.WrapContents = false;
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
