using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    /// <summary>
    /// Commissions page (Admin only): the money each staff member earned in a period, the rows
    /// behind it and the payout action. The 10 % rule itself lives in BillingRepository.Checkout;
    /// this screen only groups, shows and marks as paid.
    /// </summary>
    public partial class ucCommissions : UserControl
    {
        // Money in the project format: peso sign + #,##0.00.
        private const string MoneyFormat = "\u20B1#,##0.00";

        // True while the screen fills its own controls, so the selection events do not run twice.
        private bool _loading;

        // The details always follow the Staff dropdown; there is no second technician selector.
        private int _detailUserId;
        private Label _lblServiceCount;

        public ucCommissions()
        {
            InitializeComponent();
        }

        private void ucCommissions_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            // Managing payouts and seeing other people's earnings is an Admin job. MainForm already
            // hides this page for a Staff user; this is the second check the rules ask for.
            if (!Session.IsAdmin)
            {
                ClearAll();
                // The message only appears for a signed-in user: the smoke test and the preview
                // tool build every screen without one, and a modal box would stop them.
                if (Session.IsLoggedIn) Messages.Warn("Commissions are only available to the owner account.");
                return;
            }

            Theme.StyleGrid(dgvDetails);

            // The detail grid must allow several rows to be marked paid at once.
            dgvDetails.MultiSelect = true;

            btnSearch.Visible = false;
            Theme.StylePrimaryButton(btnMarkPaid);
            Theme.StyleSecondaryButton(btnExport);
            Theme.StyleSecondaryButton(btnPrint);
            btnExport.Text = "Export CSV";
            btnPrint.Text = "Print";
            ApplyCommissionLayout();

            // The Designer only says "N2"; money shows the peso sign at runtime as everywhere else.
            colSumTotal.DefaultCellStyle.Format = MoneyFormat;
            colSumUnpaid.DefaultCellStyle.Format = MoneyFormat;
            colSumPaid.DefaultCellStyle.Format = MoneyFormat;
            colDetBase.DefaultCellStyle.Format = MoneyFormat;
            colDetAmount.DefaultCellStyle.Format = MoneyFormat;

            _loading = true;
            try
            {
                dtpFrom.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                dtpTo.Value = DateTime.Today;

                LoadStaffCombo();

                // Unpaid first: the usual reason to open this page is "who do I still owe?".
                cboPayout.SelectedIndex = 1;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
            finally
            {
                _loading = false;
            }

            dtpFrom.ValueChanged += FiltersChanged;
            dtpTo.ValueChanged += FiltersChanged;
            cboStaff.SelectedIndexChanged += FiltersChanged;
            cboPayout.SelectedIndexChanged += FiltersChanged;

            LoadAll(0);
        }

        private void ApplyCommissionLayout()
        {
            // Filters on the first row; actions grouped on the second row.
            pnlToolbar.Height = 88;
            tlpToolbar.RowStyles[0].Height = 44F;
            tlpToolbar.RowStyles[1].Height = 42F;
            flpButtons.Controls.SetChildIndex(btnMarkPaid, 0);
            flpButtons.Controls.SetChildIndex(btnExport, 1);
            flpButtons.Controls.SetChildIndex(btnPrint, 2);
            btnMarkPaid.Width = 176;
            btnExport.Width = 108;
            btnPrint.Width = 86;

            // The technician summary grid was a second selector and duplicated the Staff dropdown.
            // Collapse it: only the detail rows remain interactive.
            splitMain.Panel1Collapsed = true;
            splitMain.IsSplitterFixed = true;
            pnlSummaryGrid.Visible = false;

            dgvDetails.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            colDetDate.FillWeight = 11F;
            colDetStaff.FillWeight = 15F;
            colDetClient.FillWeight = 16F;
            colDetService.FillWeight = 23F;
            colDetBase.FillWeight = 13F;
            colDetRate.FillWeight = 8F;
            colDetAmount.FillWeight = 13F;
            colDetStatus.FillWeight = 9F;
            RightAlign(colDetBase);
            RightAlign(colDetRate);
            RightAlign(colDetAmount);
            colDetStatus.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colDetStatus.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgvDetails.RowTemplate.Height = 32;
            dgvDetails.ColumnHeadersHeight = 36;

            // Rebuild the summary strip as four equal cards: Services, Total, Unpaid, Paid.
            pnlSummary.Height = 92;
            tlpSummary.Controls.Clear();
            tlpSummary.ColumnStyles.Clear();
            tlpSummary.ColumnCount = 4;
            for (int i = 0; i < 4; i++)
                tlpSummary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));

            _lblServiceCount = AddSummaryCard(tlpSummary, 0, "Services", Theme.TextDark);
            lblTotalEarned = AddSummaryCard(tlpSummary, 1, "Total Commission", Theme.TextDark);
            lblUnpaid = AddSummaryCard(tlpSummary, 2, "Unpaid", Theme.Danger);
            lblPaid = AddSummaryCard(tlpSummary, 3, "Paid", Theme.Success);
        }

        private static Label AddSummaryCard(TableLayoutPanel host, int column, string title, Color valueColor)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(column == 0 ? 0 : 6, 0, column == 3 ? 0 : 6, 0);
            card.BackColor = Theme.Surface;
            card.BorderStyle = BorderStyle.FixedSingle;
            card.Padding = new Padding(14, 10, 14, 8);

            Label titleLabel = new Label();
            titleLabel.Dock = DockStyle.Top;
            titleLabel.Height = 22;
            titleLabel.Text = title;
            titleLabel.Font = new Font("Segoe UI", 9F);
            titleLabel.ForeColor = Theme.TextMuted;
            card.Controls.Add(titleLabel);

            Label value = new Label();
            value.Dock = DockStyle.Fill;
            value.Text = title == "Services" ? "0" : 0m.ToString(MoneyFormat);
            value.Font = new Font("Segoe UI Semibold", 17F);
            value.ForeColor = valueColor;
            value.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(value);
            value.BringToFront();

            host.Controls.Add(card, column, 0);
            return value;
        }

        private static void RightAlign(DataGridViewColumn column)
        {
            column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        }

        private void FiltersChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            if (dtpFrom.Value.Date > dtpTo.Value.Date) return;
            LoadAll(0);
        }

        // ---------------------------------------------------------------- the filters

        /// <summary>"All staff" (id 0) plus every Active technician.</summary>
        private void LoadStaffCombo()
        {
            DataTable items = new DataTable();
            items.Columns.Add("user_id", typeof(int));
            items.Columns.Add("full_name", typeof(string));
            items.Rows.Add(0, "All staff");

            foreach (DataRow row in UserRepository.GetActiveStaff().Rows)
            {
                items.Rows.Add(Db.Get<int>(row["user_id"]), Db.Get<string>(row["full_name"]));
            }

            cboStaff.DataSource = items;
            cboStaff.DisplayMember = "full_name";
            cboStaff.ValueMember = "user_id";
            cboStaff.SelectedIndex = 0;
        }

        private int SelectedUserId()
        {
            if (cboStaff.SelectedValue == null) return 0;
            return Db.Get<int>(cboStaff.SelectedValue);
        }

        private string SelectedPayout()
        {
            return cboPayout.SelectedItem == null ? "All" : cboPayout.SelectedItem.ToString();
        }

        // ---------------------------------------------------------------- loading

        /// <summary>
        /// Reloads the summary grid, the three cards and the details of the staff member that was
        /// selected before (keepUserId 0 = no staff row selected, so all details show).
        /// </summary>
        private void LoadAll(int keepUserId)
        {
            _detailUserId = SelectedUserId();
            DataTable summary;
            try
            {
                summary = CommissionRepository.GetSummary(dtpFrom.Value.Date, dtpTo.Value.Date,
                    _detailUserId, "All");
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            LoadSummaryCards(summary);
            LoadDetails();
        }

        /// <summary>
        /// The three cards at the top. They add up the summary grid (not the details), so the owner
        /// sees the whole period even while one staff member is selected below.
        /// </summary>
        private void LoadSummaryCards(DataTable summary)
        {
            int services = 0;
            decimal total = 0m;
            decimal unpaid = 0m;
            decimal paid = 0m;

            foreach (DataRow row in summary.Rows)
            {
                services += Db.Get<int>(row["services_count"]);
                total += Db.Get<decimal>(row["total_commission"]);
                unpaid += Db.Get<decimal>(row["unpaid_amount"]);
                paid += Db.Get<decimal>(row["paid_amount"]);
            }

            if (_lblServiceCount != null) _lblServiceCount.Text = services.ToString("N0");
            lblTotalEarned.Text = total.ToString(MoneyFormat);
            lblUnpaid.Text = unpaid.ToString(MoneyFormat);
            lblPaid.Text = paid.ToString(MoneyFormat);
        }

        /// <summary>
        /// The single commission rows: the selected staff member only while a summary row is
        /// selected, otherwise every staff member of the period.
        /// </summary>
        private void LoadDetails()
        {
            try
            {
                dgvDetails.DataSource = CommissionRepository.GetDetails(dtpFrom.Value.Date,
                    dtpTo.Value.Date, _detailUserId, SelectedPayout());
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            dgvDetails.ClearSelection();
        }

        private void btnSearch_Click(object sender, EventArgs e)
        {
            if (dtpFrom.Value.Date > dtpTo.Value.Date)
            {
                Messages.Warn("The 'From' date must be before the 'To' date.");
                return;
            }

            // A new search starts from the whole period, because the previously selected staff
            // member may have no rows in the new one.
            LoadAll(0);
        }

        private void dgvSummary_SelectionChanged(object sender, EventArgs e)
        {
            // Technician filtering is intentionally handled only by the Staff dropdown.
        }

        // ---------------------------------------------------------------- mark as paid

        private void btnMarkPaid_Click(object sender, EventArgs e)
        {
            List<int> commissionIds = new List<int>();
            decimal total = 0m;
            int alreadyPaid = 0;

            foreach (DataGridViewRow row in dgvDetails.SelectedRows)
            {
                if (row.IsNewRow) continue;

                string status = Db.Get<string>(row.Cells["colDetStatus"].Value);
                if (string.Equals(status, "Paid", StringComparison.OrdinalIgnoreCase))
                {
                    alreadyPaid++;
                    continue;
                }

                int id = Db.Get<int>(row.Cells["colDetCommissionId"].Value);
                if (id <= 0) continue;

                commissionIds.Add(id);
                total += Db.Get<decimal>(row.Cells["colDetAmount"].Value);
            }

            if (commissionIds.Count == 0)
            {
                Messages.Warn(alreadyPaid > 0
                    ? "The selected commission(s) are already marked as paid."
                    : "Select the unpaid commission rows you want to mark as paid.");
                return;
            }

            string question = "Mark " + commissionIds.Count + " commission(s) totalling " +
                total.ToString(MoneyFormat) + " as paid?";
            if (alreadyPaid > 0)
            {
                question += Environment.NewLine + alreadyPaid +
                    " selected row(s) are already paid and will be skipped.";
            }

            if (!Messages.Confirm(question)) return;

            int updated;
            try
            {
                updated = CommissionRepository.MarkPaid(commissionIds);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            ActivityRepository.Log(Session.UserId, "Commission payout", "Commissions",
                updated + " commission(s) marked as paid, " + total.ToString(MoneyFormat));

            Messages.Info(updated + " commission(s) marked as paid.");

            // The same staff member stays selected, so the owner can carry on with the next one.
            LoadAll(_detailUserId);
        }

        // ---------------------------------------------------------------- export and print

        private void btnExport_Click(object sender, EventArgs e)
        {
            RunWithReportRows(delegate
            {
                string scope = SelectedUserId() == 0 ? "all-staff" : "staff";
                CsvExporter.Export(dgvDetails, "commissions-" + scope + "-" + RangeText());
            });
        }

        private void btnPrint_Click(object sender, EventArgs e)
        {
            RunWithReportRows(delegate
            {
                string title = SelectedUserId() == 0 ? "All staff commissions" : "Staff commissions";
                GridPrinter.Print(dgvDetails, title);
            });
        }

        private void RunWithReportRows(Action action)
        {
            DataTable current = dgvDetails.DataSource as DataTable;
            try
            {
                // Export/Print follows the toolbar Staff filter, not a row clicked in the summary.
                // Therefore All staff really exports/prints every technician in the chosen period.
                dgvDetails.DataSource = CommissionRepository.GetDetails(dtpFrom.Value.Date,
                    dtpTo.Value.Date, SelectedUserId(), SelectedPayout());
                dgvDetails.ClearSelection();
                action();
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
            finally
            {
                dgvDetails.DataSource = current;
                dgvDetails.ClearSelection();
            }
        }

        /// <summary>The range as "yyyyMMdd-yyyyMMdd" for the file name of an export.</summary>
        private string RangeText()
        {
            return dtpFrom.Value.ToString("yyyyMMdd") + "-" + dtpTo.Value.ToString("yyyyMMdd");
        }

        // ---------------------------------------------------------------- cells and roles

        private void dgvDetails_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            if (dgvDetails.Columns[e.ColumnIndex].Name != "colDetStatus") return;

            string status = e.Value.ToString();
            e.CellStyle.ForeColor = string.Equals(status, "Paid", StringComparison.OrdinalIgnoreCase)
                ? Theme.Success
                : Theme.Warning;

            // A selected row keeps white text on its highlight, where the colour is unreadable.
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }

        /// <summary>Empties the page for a user who is not allowed to see it.</summary>
        private void ClearAll()
        {
            _loading = true;
            try
            {
                dgvSummary.DataSource = null;
                dgvDetails.DataSource = null;
                cboStaff.Enabled = false;
                cboPayout.Enabled = false;
                dtpFrom.Enabled = false;
                dtpTo.Enabled = false;
                btnSearch.Enabled = false;
                btnMarkPaid.Enabled = false;
                btnExport.Enabled = false;
                btnPrint.Enabled = false;
            }
            finally
            {
                _loading = false;
            }

            if (_lblServiceCount != null) _lblServiceCount.Text = "0";
            lblTotalEarned.Text = 0m.ToString(MoneyFormat);
            lblUnpaid.Text = 0m.ToString(MoneyFormat);
            lblPaid.Text = 0m.ToString(MoneyFormat);
        }
    }
}
