using System;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>
    /// The payment dialog of the Billing screen: it only collects how the balance was paid.
    /// The money itself is saved by BillingRepository.Checkout after this dialog returns OK, so
    /// nothing here touches the database.
    /// </summary>
    public partial class PaymentForm : Form
    {
        // Money in the project format: peso sign + #,##0.00.
        private const string MoneyFormat = "\u20B1#,##0.00";

        /// <summary>What the client still owes. The caller sets it before ShowDialog().</summary>
        public decimal AmountDue { get; set; }
        public decimal MinimumPayment { get; set; }

        /// <summary>
        /// True when the booking must be settled in full at appointment creation.
        /// The booking form currently uses this for same-day Walk-ins.
        /// </summary>
        public bool FullPaymentOnly { get; set; }

        /// <summary>Shown at the top, so the desk can read the name back to the client.</summary>
        public string ClientName { get; set; }
        public string ServiceSummary { get; set; }
        public decimal TotalCost { get; set; }

        private Label _lblServiceSummary;
        private Label _lblTotalCost;
        private Label _lblDownpayment;
        private Label _lblRequiredAmountTitle;
        private Label _lblPaymentHint;
        private RadioButton _rbFullPayment;
        private RadioButton _rbDownpayment;

        /// <summary>The chosen method: Cash, GCash or Bank Transfer.</summary>
        public string Method { get; private set; }

        /// <summary>The GCash / bank reference (empty for cash).</summary>
        public string Reference { get; private set; }

        /// <summary>The "I checked it in the app" tick.</summary>
        public bool Verified { get; private set; }

        /// <summary>The amount applied to the bill in this transaction.</summary>
        public decimal PaymentAmount { get; private set; }

        /// <summary>The cash handed over by the client (0 for GCash / bank).</summary>
        public decimal Tendered { get; private set; }

        public PaymentForm()
        {
            InitializeComponent();
        }

        private void PaymentForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.ApplyFormDefaults(this);

            Theme.StylePrimaryButton(btnConfirm);
            Theme.StyleSecondaryButton(btnCancel);
            ApplyBillingDesign();

            lblClientName.Text = string.IsNullOrWhiteSpace(ClientName) ? "-" : ClientName;
            ApplyBookingSummary();

            cboPaymentType.Items.Clear();
            if (FullPaymentOnly)
            {
                cboPaymentType.Items.Add("Full Payment");
                cboPaymentType.SelectedIndex = 0;
                cboPaymentType.Enabled = false;
            }
            else if (MinimumPayment > 0m)
            {
                cboPaymentType.Items.Add("Full Payment");
                cboPaymentType.Items.Add("Downpayment");
                cboPaymentType.SelectedIndex = 1;
                cboPaymentType.Enabled = true;
            }
            else
            {
                cboPaymentType.Items.Add("Balance Payment");
                cboPaymentType.SelectedIndex = 0;
                cboPaymentType.Enabled = false;
            }
            ApplyPaymentType();
            SyncPaymentTypeRadios();

            // Cash is the normal case, so it is picked and the change row is already filled in.
            cboMethod.SelectedIndex = 0;
            ApplyMethod();
        }

        private void ApplyBillingDesign()
        {
            SuspendLayout();

            ClientSize = new Size(700, 780);
            MinimumSize = new Size(660, 740);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.AppBack;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            Controls.Clear();

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 3;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70F));
            Controls.Add(root);

            Panel header = new Panel();
            header.Dock = DockStyle.Fill;
            header.BackColor = Theme.Surface;
            header.Padding = new Padding(26, 14, 26, 8);
            root.Controls.Add(header, 0, 0);

            lblTitle.Parent = header;
            lblTitle.Dock = DockStyle.Top;
            lblTitle.Height = 38;
            lblTitle.Font = new Font("Segoe UI Semibold", 21F, FontStyle.Regular);
            lblTitle.ForeColor = Theme.TextDark;
            lblTitle.TextAlign = ContentAlignment.MiddleLeft;
            header.Controls.Add(lblTitle);

            Label subtitle = new Label();
            subtitle.Dock = DockStyle.Fill;
            subtitle.Text = "Review the selected services and record the client's payment.";
            subtitle.Font = new Font("Segoe UI", 9.5F);
            subtitle.ForeColor = Theme.TextMuted;
            subtitle.TextAlign = ContentAlignment.TopLeft;
            header.Controls.Add(subtitle);

            Panel canvas = new Panel();
            canvas.Dock = DockStyle.Fill;
            canvas.Padding = new Padding(20, 14, 20, 10);
            canvas.BackColor = Theme.AppBack;
            root.Controls.Add(canvas, 0, 1);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowCount = 7;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 118F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 74F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 106F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            canvas.Controls.Add(layout);

            // Client + selected services. Keep this text-first so multiple services remain readable.
            Panel serviceCard = BillingCard();
            serviceCard.Padding = new Padding(16, 10, 16, 10);
            layout.Controls.Add(serviceCard, 0, 0);

            TableLayoutPanel serviceLayout = new TableLayoutPanel();
            serviceLayout.Dock = DockStyle.Fill;
            serviceLayout.ColumnCount = 1;
            serviceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            serviceLayout.RowCount = 2;
            serviceLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            serviceLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            serviceCard.Controls.Add(serviceLayout);

            lblClientName.Parent = serviceLayout;
            lblClientName.Dock = DockStyle.Fill;
            lblClientName.Margin = Padding.Empty;
            lblClientName.Font = new Font("Segoe UI Semibold", 11F);
            lblClientName.ForeColor = Theme.TextDark;
            lblClientName.TextAlign = ContentAlignment.MiddleLeft;
            serviceLayout.Controls.Add(lblClientName, 0, 0);

            _lblServiceSummary = new Label();
            _lblServiceSummary.Dock = DockStyle.Fill;
            _lblServiceSummary.Margin = Padding.Empty;
            _lblServiceSummary.Padding = new Padding(0, 4, 0, 0);
            _lblServiceSummary.Font = new Font("Segoe UI", 9.2F);
            _lblServiceSummary.ForeColor = Theme.TextMuted;
            _lblServiceSummary.TextAlign = ContentAlignment.TopLeft;
            _lblServiceSummary.AutoEllipsis = false;
            serviceLayout.Controls.Add(_lblServiceSummary, 0, 1);

            // Payment type choices.
            Panel paymentTypeCard = BillingCard();
            paymentTypeCard.Padding = new Padding(14, 7, 14, 7);
            layout.Controls.Add(paymentTypeCard, 0, 1);
            Label typeLabel = BillingLabel("Payment Type *");
            typeLabel.Dock = DockStyle.Top;
            typeLabel.Height = 22;
            paymentTypeCard.Controls.Add(typeLabel);

            TableLayoutPanel paymentChoices = new TableLayoutPanel();
            paymentChoices.Dock = DockStyle.Fill;
            paymentChoices.ColumnCount = 2;
            paymentChoices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            paymentChoices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            paymentChoices.Padding = new Padding(0, 22, 0, 0);
            paymentTypeCard.Controls.Add(paymentChoices);

            _rbFullPayment = new RadioButton();
            _rbFullPayment.Dock = DockStyle.Fill;
            _rbFullPayment.Text = "Full Payment";
            _rbFullPayment.Font = new Font("Segoe UI Semibold", 9.5F);
            _rbFullPayment.ForeColor = Theme.TextDark;
            _rbFullPayment.Padding = new Padding(8, 0, 0, 0);
            _rbFullPayment.CheckedChanged += delegate
            {
                if (_rbFullPayment.Checked && cboPaymentType.Items.Count > 0) cboPaymentType.SelectedIndex = 0;
            };
            paymentChoices.Controls.Add(_rbFullPayment, 0, 0);

            _rbDownpayment = new RadioButton();
            _rbDownpayment.Dock = DockStyle.Fill;
            _rbDownpayment.Text = "Downpayment";
            _rbDownpayment.Font = new Font("Segoe UI Semibold", 9.5F);
            _rbDownpayment.ForeColor = Theme.TextDark;
            _rbDownpayment.Padding = new Padding(8, 0, 0, 0);
            _rbDownpayment.CheckedChanged += delegate
            {
                if (_rbDownpayment.Checked && cboPaymentType.Items.Count > 1) cboPaymentType.SelectedIndex = 1;
            };
            paymentChoices.Controls.Add(_rbDownpayment, 1, 0);
            cboPaymentType.Visible = false;

            // Cost / required payment summary. Right-hand title changes with the payment type.
            Panel costCard = BillingCard();
            costCard.Padding = new Padding(16, 10, 16, 10);
            costCard.BackColor = Color.FromArgb(247, 243, 235);
            layout.Controls.Add(costCard, 0, 2);

            TableLayoutPanel costGrid = new TableLayoutPanel();
            costGrid.Dock = DockStyle.Fill;
            costGrid.ColumnCount = 2;
            costGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            costGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            costCard.Controls.Add(costGrid);

            Panel totalBox = new Panel();
            totalBox.Dock = DockStyle.Fill;
            Label totalTitle = new Label();
            totalTitle.Dock = DockStyle.Top;
            totalTitle.Height = 24;
            totalTitle.Text = "Total Cost";
            totalTitle.Font = new Font("Segoe UI", 9.5F);
            totalTitle.ForeColor = Theme.TextMuted;
            totalBox.Controls.Add(totalTitle);
            _lblTotalCost = new Label();
            _lblTotalCost.Dock = DockStyle.Fill;
            _lblTotalCost.Font = new Font("Segoe UI Semibold", 20F);
            _lblTotalCost.ForeColor = Theme.PrimaryDark;
            _lblTotalCost.TextAlign = ContentAlignment.MiddleLeft;
            totalBox.Controls.Add(_lblTotalCost);
            costGrid.Controls.Add(totalBox, 0, 0);

            Panel requiredBox = new Panel();
            requiredBox.Dock = DockStyle.Fill;
            requiredBox.Padding = new Padding(18, 0, 0, 0);
            _lblRequiredAmountTitle = new Label();
            _lblRequiredAmountTitle.Dock = DockStyle.Top;
            _lblRequiredAmountTitle.Height = 24;
            _lblRequiredAmountTitle.Text = "Downpayment Required (50%)";
            _lblRequiredAmountTitle.Font = new Font("Segoe UI", 9.5F);
            _lblRequiredAmountTitle.ForeColor = Theme.TextMuted;
            requiredBox.Controls.Add(_lblRequiredAmountTitle);
            _lblDownpayment = new Label();
            _lblDownpayment.Dock = DockStyle.Fill;
            _lblDownpayment.Font = new Font("Segoe UI Semibold", 18F);
            _lblDownpayment.ForeColor = Theme.PrimaryDark;
            _lblDownpayment.TextAlign = ContentAlignment.MiddleLeft;
            requiredBox.Controls.Add(_lblDownpayment);
            costGrid.Controls.Add(requiredBox, 1, 0);

            // Payment method and amount.
            TableLayoutPanel paymentRow = new TableLayoutPanel();
            paymentRow.Dock = DockStyle.Fill;
            paymentRow.ColumnCount = 2;
            paymentRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            paymentRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            paymentRow.Controls.Add(BillingField(lblMethod, cboMethod, "Payment Method *"), 0, 0);
            paymentRow.Controls.Add(BillingField(lblPaymentAmount, txtPaymentAmount, "Payment Amount *"), 1, 0);
            layout.Controls.Add(paymentRow, 0, 3);

            cboMethod.DropDownStyle = ComboBoxStyle.DropDownList;
            cboMethod.Items.Clear();
            cboMethod.Items.AddRange(new object[] { "Cash", "GCash", "Bank Transfer" });

            // Cash tendered + computed change.
            TableLayoutPanel cashRow = new TableLayoutPanel();
            cashRow.Dock = DockStyle.Fill;
            cashRow.ColumnCount = 2;
            cashRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            cashRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            cashRow.Controls.Add(BillingField(lblTendered, txtTendered, "Cash Tendered *"), 0, 0);

            Panel changeBox = BillingCard();
            changeBox.Padding = new Padding(12, 6, 12, 6);
            lblChangeTitle.Parent = changeBox;
            lblChangeTitle.Dock = DockStyle.Top;
            lblChangeTitle.Height = 22;
            lblChangeTitle.Text = "Change";
            lblChangeTitle.Font = new Font("Segoe UI", 9F);
            lblChangeTitle.ForeColor = Theme.TextMuted;
            changeBox.Controls.Add(lblChangeTitle);
            lblChange.Parent = changeBox;
            lblChange.Dock = DockStyle.Fill;
            lblChange.Font = new Font("Segoe UI Semibold", 15F);
            lblChange.ForeColor = Theme.Success;
            lblChange.TextAlign = ContentAlignment.MiddleLeft;
            changeBox.Controls.Add(lblChange);
            cashRow.Controls.Add(changeBox, 1, 0);
            layout.Controls.Add(cashRow, 0, 4);

            // Reference number is only required for GCash / Bank Transfer.
            Panel referenceBox = BillingCard();
            referenceBox.Padding = new Padding(12, 6, 12, 6);
            layout.Controls.Add(referenceBox, 0, 5);
            TableLayoutPanel referenceLayout = new TableLayoutPanel();
            referenceLayout.Dock = DockStyle.Fill;
            referenceLayout.ColumnCount = 3;
            referenceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105F));
            referenceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            referenceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155F));
            referenceBox.Controls.Add(referenceLayout);

            lblReference.Parent = referenceLayout;
            lblReference.Dock = DockStyle.Fill;
            lblReference.Margin = new Padding(0, 0, 8, 0);
            lblReference.Text = "Reference No.";
            lblReference.Font = new Font("Segoe UI", 9F);
            lblReference.ForeColor = Theme.TextMuted;
            lblReference.TextAlign = ContentAlignment.MiddleLeft;
            referenceLayout.Controls.Add(lblReference, 0, 0);

            txtReference.Parent = referenceLayout;
            txtReference.Dock = DockStyle.Fill;
            txtReference.Margin = new Padding(0, 7, 10, 7);
            referenceLayout.Controls.Add(txtReference, 1, 0);

            chkVerified.Parent = referenceLayout;
            chkVerified.Dock = DockStyle.Fill;
            chkVerified.Margin = Padding.Empty;
            chkVerified.Text = "Payment verified";
            chkVerified.TextAlign = ContentAlignment.MiddleLeft;
            referenceLayout.Controls.Add(chkVerified, 2, 0);

            _lblPaymentHint = lblNote;
            _lblPaymentHint.Parent = layout;
            _lblPaymentHint.Dock = DockStyle.Fill;
            _lblPaymentHint.Margin = new Padding(0, 8, 0, 0);
            _lblPaymentHint.Padding = new Padding(12, 8, 12, 8);
            _lblPaymentHint.BackColor = Color.FromArgb(241, 246, 241);
            _lblPaymentHint.ForeColor = Theme.Success;
            _lblPaymentHint.Font = new Font("Segoe UI", 8.8F);
            _lblPaymentHint.TextAlign = ContentAlignment.TopLeft;
            layout.Controls.Add(_lblPaymentHint, 0, 6);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Fill;
            footer.BackColor = Theme.Surface;
            footer.Padding = new Padding(20, 14, 20, 14);
            root.Controls.Add(footer, 0, 2);

            btnConfirm.Parent = footer;
            btnConfirm.Dock = DockStyle.Right;
            btnConfirm.Width = 210;
            btnConfirm.Text = "Record Payment   →";
            Theme.StylePrimaryButton(btnConfirm);
            footer.Controls.Add(btnConfirm);

            btnCancel.Parent = footer;
            btnCancel.Dock = DockStyle.Right;
            btnCancel.Width = 120;
            btnCancel.Margin = new Padding(0, 0, 8, 0);
            Theme.StyleSecondaryButton(btnCancel);
            footer.Controls.Add(btnCancel);

            ResumeLayout(true);
        }

        private static Panel BillingCard()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.Margin = new Padding(0, 4, 0, 4);
            panel.BackColor = Color.White;
            panel.BorderStyle = BorderStyle.FixedSingle;
            return panel;
        }

        private static Label BillingLabel(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.Font = new Font("Segoe UI Semibold", 9.5F);
            label.ForeColor = Theme.TextDark;
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private static Panel BillingField(Label existingLabel, Control input, string caption)
        {
            Panel panel = BillingCard();
            panel.Padding = new Padding(10, 5, 10, 5);

            TableLayoutPanel fieldLayout = new TableLayoutPanel();
            fieldLayout.Dock = DockStyle.Fill;
            fieldLayout.ColumnCount = 1;
            fieldLayout.RowCount = 2;
            fieldLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            fieldLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            panel.Controls.Add(fieldLayout);

            existingLabel.Parent = fieldLayout;
            existingLabel.Dock = DockStyle.Fill;
            existingLabel.Margin = Padding.Empty;
            existingLabel.Text = caption;
            existingLabel.Font = new Font("Segoe UI", 9F);
            existingLabel.ForeColor = Theme.TextMuted;
            existingLabel.TextAlign = ContentAlignment.MiddleLeft;
            fieldLayout.Controls.Add(existingLabel, 0, 0);

            input.Parent = fieldLayout;
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 2, 0, 0);
            input.Font = new Font("Segoe UI", 10F);
            fieldLayout.Controls.Add(input, 0, 1);
            return panel;
        }

        private void ApplyBookingSummary()
        {
            bool showBookingSummary = !string.IsNullOrWhiteSpace(ServiceSummary);
            decimal totalCost = TotalCost > 0m ? TotalCost : AmountDue;

            lblAmountDueTitle.Text = showBookingSummary ? "Total cost" : "Remaining balance";
            lblAmountDue.Text = (showBookingSummary ? totalCost : AmountDue).ToString(MoneyFormat);
            if (_lblTotalCost != null) _lblTotalCost.Text = totalCost.ToString(MoneyFormat);
            if (_lblDownpayment != null) _lblDownpayment.Text = MinimumPayment > 0m ? MinimumPayment.ToString(MoneyFormat) : "—";
            if (_lblServiceSummary != null)
            {
                if (showBookingSummary)
                {
                    string services = (ServiceSummary ?? string.Empty).Trim();
                    services = services.Replace(", ", Environment.NewLine + "• ");
                    _lblServiceSummary.Text = "Availed Service/s" + Environment.NewLine + "• " + services;
                }
                else
                {
                    _lblServiceSummary.Text = "Remaining balance can be paid anytime, even on a different day.";
                }
            }

            if (!showBookingSummary)
            {
                lblTitle.Text = "Record Payment";
                Text = "Record Payment";
                btnConfirm.Text = "Record Payment   →";
                if (_lblPaymentHint != null)
                {
                    _lblPaymentHint.Text = "Enter the amount the client wants to pay now. Cash change is computed automatically. GCash and bank transfers require a verified reference number.";
                }
                return;
            }

            lblTitle.Text = "Billing";
            Text = "Billing";
            btnConfirm.Text = "Record Billing   →";
            if (_lblPaymentHint != null)
            {
                _lblPaymentHint.Text = FullPaymentOnly
                    ? "Same-day walk-in appointments must be paid in full before the appointment is saved."
                    : "A 50% downpayment or full payment may be recorded. Multi-session treatment plans may keep a remaining balance in Billing.";
            }
        }

        private void cboPaymentType_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;
            ApplyPaymentType();
            SyncPaymentTypeRadios();
        }

        private void SyncPaymentTypeRadios()
        {
            if (_rbFullPayment == null || _rbDownpayment == null) return;
            string paymentType = cboPaymentType.SelectedItem == null ? string.Empty : cboPaymentType.SelectedItem.ToString();
            bool balanceOnly = string.Equals(paymentType, "Balance Payment", StringComparison.OrdinalIgnoreCase);
            _rbFullPayment.Enabled = !balanceOnly;
            _rbDownpayment.Enabled = !balanceOnly && !FullPaymentOnly && MinimumPayment > 0m;
            _rbFullPayment.Visible = !balanceOnly;
            _rbDownpayment.Visible = !balanceOnly && !FullPaymentOnly;
            if (balanceOnly) return;

            _rbFullPayment.Checked = string.Equals(paymentType, "Full Payment", StringComparison.OrdinalIgnoreCase);
            _rbDownpayment.Checked = string.Equals(paymentType, "Downpayment", StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyPaymentType()
        {
            string paymentType = cboPaymentType.SelectedItem == null ? string.Empty : cboPaymentType.SelectedItem.ToString();
            if (string.Equals(paymentType, "Full Payment", StringComparison.OrdinalIgnoreCase))
            {
                if (_lblRequiredAmountTitle != null) _lblRequiredAmountTitle.Text = "Payment Amount Required";
                if (_lblDownpayment != null) _lblDownpayment.Text = AmountDue.ToString(MoneyFormat);
                txtPaymentAmount.Text = AmountDue.ToString("0.00");
                txtPaymentAmount.ReadOnly = true;
            }
            else if (string.Equals(paymentType, "Downpayment", StringComparison.OrdinalIgnoreCase))
            {
                if (_lblRequiredAmountTitle != null) _lblRequiredAmountTitle.Text = "Downpayment Required (50%)";
                if (_lblDownpayment != null) _lblDownpayment.Text = MinimumPayment.ToString(MoneyFormat);
                txtPaymentAmount.Text = MinimumPayment.ToString("0.00");
                txtPaymentAmount.ReadOnly = false;
            }
            else
            {
                if (_lblRequiredAmountTitle != null) _lblRequiredAmountTitle.Text = "Remaining Balance";
                if (_lblDownpayment != null) _lblDownpayment.Text = AmountDue.ToString(MoneyFormat);
                txtPaymentAmount.Text = AmountDue.ToString("0.00");
                txtPaymentAmount.ReadOnly = false;
            }
            UpdateChange();
        }

        // ---------------------------------------------------------------- the method

        private void cboMethod_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;
            ApplyMethod();
        }

        /// <summary>
        /// Cash needs the amount handed over, GCash and bank transfers need a reference and the
        /// "verified" tick. The other boxes are cleared and switched off so nothing is half filled.
        /// </summary>
        private void ApplyMethod()
        {
            string method = SelectedMethod();
            bool cash = string.Equals(method, "Cash", StringComparison.OrdinalIgnoreCase);

            txtTendered.Enabled = cash;
            chkVerified.Enabled = !cash;
            txtReference.Enabled = !cash;

            if (cash)
            {
                chkVerified.Checked = false;
                txtReference.Text = string.Empty;
            }
            else
            {
                txtTendered.Text = string.Empty;
            }

            Validators.ClearError(errorProvider1, txtPaymentAmount);
            Validators.ClearError(errorProvider1, txtTendered);
            Validators.ClearError(errorProvider1, txtReference);

            UpdateChange();
        }

        private string SelectedMethod()
        {
            return cboMethod.SelectedItem == null ? "Cash" : cboMethod.SelectedItem.ToString();
        }

        /// <summary>
        /// The change label follows what is typed. It never goes negative: while the amount is too
        /// small the label simply says nothing is handed over yet.
        /// </summary>
        private void txtTendered_TextChanged(object sender, EventArgs e)
        {
            UpdateChange();
        }

        private void UpdateChange()
        {
            decimal amount;
            if (!Validators.TryMoney(txtTendered.Text, out amount))
            {
                lblChange.Text = 0m.ToString(MoneyFormat);
                return;
            }

            decimal paymentAmount;
            if (!Validators.TryMoney(txtPaymentAmount.Text, out paymentAmount)) paymentAmount = 0m;

            decimal change = amount - paymentAmount;
            if (change < 0m) change = 0m;

            lblChange.Text = change.ToString(MoneyFormat);
        }

        // ---------------------------------------------------------------- buttons

        private void btnConfirm_Click(object sender, EventArgs e)
        {
            if (!ValidateInput()) return;

            Method = SelectedMethod();
            Reference = string.Equals(Method, "Cash", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : txtReference.Text.Trim();
            Verified = chkVerified.Checked;

            decimal paymentAmount;
            PaymentAmount = Validators.TryMoney(txtPaymentAmount.Text, out paymentAmount) ? paymentAmount : 0m;

            decimal tendered;
            Tendered = Validators.TryMoney(txtTendered.Text, out tendered) ? tendered : 0m;

            DialogResult = DialogResult.OK;
            Close();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        /// <summary>
        /// Cash: a real number that reaches the amount due. GCash / bank: a reference number and
        /// the tick, because the system never checks a bank or GCash account by itself.
        /// </summary>
        private bool ValidateInput()
        {
            bool valid = true;

            string method = SelectedMethod();

            decimal paymentAmount;
            if (!Validators.TryMoney(txtPaymentAmount.Text, out paymentAmount) || paymentAmount <= 0m)
            {
                Validators.SetError(errorProvider1, txtPaymentAmount, "Enter the amount the client wants to pay now.");
                valid = false;
            }
            else if (paymentAmount > AmountDue)
            {
                Validators.SetError(errorProvider1, txtPaymentAmount,
                    "Payment cannot exceed the remaining balance of " + AmountDue.ToString(MoneyFormat) + ".");
                valid = false;
            }
            else if (FullPaymentOnly && paymentAmount != AmountDue)
            {
                Validators.SetError(errorProvider1, txtPaymentAmount,
                    "Same-day walk-in appointments must be paid in full (" + AmountDue.ToString(MoneyFormat) + ").");
                valid = false;
            }
            else if (MinimumPayment > 0m && paymentAmount < MinimumPayment)
            {
                Validators.SetError(errorProvider1, txtPaymentAmount,
                    "The first payment must be at least the required 50% downpayment of " + MinimumPayment.ToString(MoneyFormat) + ".");
                valid = false;
            }
            else
            {
                string paymentType = cboPaymentType.SelectedItem == null ? string.Empty : cboPaymentType.SelectedItem.ToString();
                if (string.Equals(paymentType, "Full Payment", StringComparison.OrdinalIgnoreCase) && paymentAmount != AmountDue)
                {
                    Validators.SetError(errorProvider1, txtPaymentAmount, "Full Payment must settle the entire remaining balance.");
                    valid = false;
                }
                else if (string.Equals(paymentType, "Downpayment", StringComparison.OrdinalIgnoreCase) && paymentAmount >= AmountDue)
                {
                    Validators.SetError(errorProvider1, txtPaymentAmount, "Choose Full Payment when paying the entire balance.");
                    valid = false;
                }
                else
                {
                    Validators.ClearError(errorProvider1, txtPaymentAmount);
                }
            }

            if (string.Equals(method, "Cash", StringComparison.OrdinalIgnoreCase))
            {
                Validators.ClearError(errorProvider1, txtReference);

                decimal tendered;
                if (!Validators.TryMoney(txtTendered.Text, out tendered))
                {
                    Validators.SetError(errorProvider1, txtTendered, "Type the amount the client handed over.");
                    valid = false;
                }
                else if (Validators.TryMoney(txtPaymentAmount.Text, out paymentAmount) && tendered < paymentAmount)
                {
                    Validators.SetError(errorProvider1, txtTendered,
                        "The cash tendered must cover the payment amount of " + paymentAmount.ToString(MoneyFormat) + ".");
                    valid = false;
                }
                else
                {
                    Validators.ClearError(errorProvider1, txtTendered);
                }
            }
            else
            {
                Validators.ClearError(errorProvider1, txtTendered);

                if (!Validators.IsValidReference(txtReference.Text))
                {
                    Validators.SetError(errorProvider1, txtReference,
                        "Type the " + method + " reference number (6 to 30 letters or digits).");
                    valid = false;
                }
                else
                {
                    Validators.ClearError(errorProvider1, txtReference);
                }

                if (!chkVerified.Checked)
                {
                    Validators.SetError(errorProvider1, chkVerified,
                        "Tick this box after you check the payment in the GCash / bank app.");
                    valid = false;
                }
                else
                {
                    Validators.ClearError(errorProvider1, chkVerified);
                }
            }

            return valid;
        }
    }
}
