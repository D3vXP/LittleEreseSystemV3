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
    /// Reports page (Admin only): sales, top services, commissions and appointment counters for a
    /// chosen period. Every number comes from ReportRepository; this screen only picks the range,
    /// shows the tables and exports or prints the one the owner is looking at.
    /// </summary>
    public partial class ucReports : UserControl
    {
        // Money in the project format: peso sign + #,##0.00.
        private const string MoneyFormat = "\u20B1#,##0.00";

        // How many services the "Top Services" tab lists.
        private const int TopServiceCount = 25;

        // True while the screen sets its own controls, so the change events do not run twice.
        private bool _loading;
        // The printed period must describe the data actually fetched, not unsubmitted picker edits.
        private DateTime _generatedFrom;
        private DateTime _generatedTo;
        private bool _readyForRefresh;

        // The Sales tab figures of the last generated period. Export and Print reuse them, so
        // the file, the paper and the screen always show the same numbers.
        private int _servicesCount;
        private decimal _gross, _savings, _netSales, _collected;
        private decimal _retainedCancellation, _retainedNoShow, _outstanding;
        private Label _tileGross, _tileSavings, _tileCollected, _tileCancellation, _tileNoShow, _tileOutstanding;

        public ucReports()
        {
            InitializeComponent();
        }

        private void ucReports_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            // Sales figures are the owner's business. MainForm already hides this page for a Staff
            // user; this is the second check the rules ask for.
            if (!Session.IsAdmin)
            {
                ClearAll();
                // The message only appears for a signed-in user: the smoke test and the preview
                // tool build every screen without one, and a modal box would stop them.
                if (Session.IsLoggedIn) Messages.Warn("Reports are only available to the owner account.");
                return;
            }

            Theme.StyleGrid(dgvSales);
            Theme.StyleGrid(dgvSalesByMethod);
            Theme.StyleGrid(dgvTopServices);
            Theme.StyleGrid(dgvCommissionReport);
            Theme.StyleGrid(dgvAppointmentStatus);
            Theme.StyleGrid(dgvAppointmentSource);

            Theme.StylePrimaryButton(btnGenerate);
            Theme.StyleSecondaryButton(btnExport);
            Theme.StyleSecondaryButton(btnPrint);

            BuildSalesSummaryStrip();

            // The Designer only says "N2"; money shows the peso sign at runtime as everywhere else.
            colSalesGross.DefaultCellStyle.Format = MoneyFormat;
            colSalesDiscount.DefaultCellStyle.Format = MoneyFormat;
            colSalesNet.DefaultCellStyle.Format = MoneyFormat;
            colSalesNet.HeaderText = "Net Sales";
            colMethodAmount.HeaderText = "Payments Collected";
            colMethodAmount.DefaultCellStyle.Format = MoneyFormat;
            colTopRevenue.DefaultCellStyle.Format = MoneyFormat;
            colRepTotal.DefaultCellStyle.Format = MoneyFormat;
            colRepUnpaid.DefaultCellStyle.Format = MoneyFormat;
            colRepPaid.DefaultCellStyle.Format = MoneyFormat;

            _loading = true;
            try
            {
                // "This Month" is the preset the owner reaches for most often.
                cboPreset.SelectedIndex = 2;
            }
            finally
            {
                _loading = false;
            }

            ApplyPreset();
            Generate();
            _readyForRefresh = true;
        }

        // ---------------------------------------------------------------- the period

        private void cboPreset_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;

            ApplyPreset();
        }

        /// <summary>
        /// Moves the two date pickers to the chosen preset. Only "Custom" lets the owner type a
        /// date; the other presets keep the pickers locked, so a range always matches the caption.
        /// </summary>
        private void ApplyPreset()
        {
            string preset = SelectedPreset();
            DateTime today = DateTime.Today;

            DateTime from = today;
            DateTime to = today;

            if (preset == "This Week")
            {
                // The week starts on Monday, as in the shop's paper calendar.
                int offset = ((int)today.DayOfWeek + 6) % 7;
                from = today.AddDays(-offset);
                to = from.AddDays(6);  // The whole calendar week, including future bookings.
            }
            else if (preset == "This Month")
            {
                from = new DateTime(today.Year, today.Month, 1);
                to = from.AddMonths(1).AddDays(-1);  // Do not omit upcoming/cancelled dates.
            }
            else if (preset == "Last Month")
            {
                DateTime firstOfThisMonth = new DateTime(today.Year, today.Month, 1);
                from = firstOfThisMonth.AddMonths(-1);
                to = firstOfThisMonth.AddDays(-1);
            }

            _loading = true;
            try
            {
                dtpFrom.Value = from;
                dtpTo.Value = to;

                bool custom = preset == "Custom";
                dtpFrom.Enabled = custom;
                dtpTo.Enabled = custom;
            }
            finally
            {
                _loading = false;
            }
        }

        private string SelectedPreset()
        {
            return cboPreset.SelectedItem == null ? "This Month" : cboPreset.SelectedItem.ToString();
        }

        // ---------------------------------------------------------------- generating

        private void btnGenerate_Click(object sender, EventArgs e)
        {
            if (dtpFrom.Value.Date > dtpTo.Value.Date)
            {
                Messages.Warn("The 'From' date must be before the 'To' date.");
                return;
            }

            Generate();
        }

        /// <summary>
        /// Loads all four tabs at once, so switching tabs is instant and the numbers of every tab
        /// always describe the same period.
        /// </summary>
        private void Generate()
        {
            DateTime from = dtpFrom.Value.Date;
            DateTime to = dtpTo.Value.Date;

            try
            {
                dgvSales.DataSource = ReportRepository.GetSalesByCategory(from, to);
                dgvSalesByMethod.DataSource = ReportRepository.GetPaymentsByMethod(from, to);
                dgvTopServices.DataSource = ReportRepository.GetTopServices(from, to, TopServiceCount);
                dgvCommissionReport.DataSource = ReportRepository.GetCommissionReport(from, to);
                dgvAppointmentStatus.DataSource = ReportRepository.GetAppointmentStatusCounts(from, to);
                dgvAppointmentSource.DataSource = ReportRepository.GetAppointmentSourceCounts(from, to);
                DataRow summary = ReportRepository.GetSalesSummary(from, to);
                _retainedCancellation = Db.Get<decimal>(summary["retained_cancellation"]);
                _retainedNoShow = Db.Get<decimal>(summary["retained_no_show"]);
                _outstanding = Db.Get<decimal>(summary["outstanding_balance"]);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            _generatedFrom = from;
            _generatedTo = to;
            dgvSales.ClearSelection();
            dgvSalesByMethod.ClearSelection();
            dgvTopServices.ClearSelection();
            dgvCommissionReport.ClearSelection();
            dgvAppointmentStatus.ClearSelection();
            dgvAppointmentSource.ClearSelection();

            FillTotals();
        }

        /// <summary>
        /// The four headline numbers. Every label reads "caption  amount", so an empty period shows
        /// a zero instead of a blank line.
        /// </summary>
        private void FillTotals()
        {
            _servicesCount = 0;
            _gross = 0m;
            _savings = 0m;
            _netSales = 0m;
            foreach (DataGridViewRow row in dgvSales.Rows)
            {
                if (row.IsNewRow) continue;
                _servicesCount += Db.Get<int>(row.Cells["colSalesCount"].Value);
                _gross += Db.Get<decimal>(row.Cells["colSalesGross"].Value);
                _savings += Db.Get<decimal>(row.Cells["colSalesDiscount"].Value);
                _netSales += Db.Get<decimal>(row.Cells["colSalesNet"].Value);
            }

            _collected = 0m;
            int payments = 0;
            foreach (DataGridViewRow row in dgvSalesByMethod.Rows)
            {
                if (row.IsNewRow) continue;
                payments += Db.Get<int>(row.Cells["colMethodCount"].Value);
                _collected += Db.Get<decimal>(row.Cells["colMethodAmount"].Value);
            }

            decimal commission = 0m;
            foreach (DataGridViewRow row in dgvCommissionReport.Rows)
            {
                if (row.IsNewRow) continue;
                commission += Db.Get<decimal>(row.Cells["colRepTotal"].Value);
            }

            lblSalesTotal.Text = "Completed service sales " + _netSales.ToString(MoneyFormat);
            lblMethodTitle.Text = "Collected by payment method  -  " + _collected.ToString(MoneyFormat) +
                " from " + payments + (payments == 1 ? " payment" : " payments");
            if (_tileGross != null)
            {
                _tileGross.Text = _gross.ToString(MoneyFormat);
                _tileSavings.Text = _savings.ToString(MoneyFormat);
                _tileCollected.Text = _collected.ToString(MoneyFormat);
                _tileCancellation.Text = _retainedCancellation.ToString(MoneyFormat);
                _tileNoShow.Text = _retainedNoShow.ToString(MoneyFormat);
                _tileOutstanding.Text = _outstanding.ToString(MoneyFormat);
            }
            lblCommissionTotal.Text = "Total commission " + commission.ToString(MoneyFormat);

            int completed = 0;
            int cancelled = 0;
            int rescheduled = 0;
            int total = 0;

            foreach (DataGridViewRow row in dgvAppointmentStatus.Rows)
            {
                if (row.IsNewRow) continue;

                string label = Db.Get<string>(row.Cells["colStatusName"].Value);
                int count = Db.Get<int>(row.Cells["colStatusTotal"].Value);

                // The four appointment statuses add up to the headline number; a reschedule is a
                // history event and is shown in its own card, not counted twice.
                if (string.Equals(label, "Rescheduled", StringComparison.OrdinalIgnoreCase)) rescheduled = count;
                else total += count;

                if (string.Equals(label, "Completed", StringComparison.OrdinalIgnoreCase)) completed = count;
                if (string.Equals(label, "Cancelled", StringComparison.OrdinalIgnoreCase)) cancelled = count;
            }

            lblTotalAppointments.Text = total.ToString();
            lblCompletedCount.Text = completed.ToString();
            lblCancelledCount.Text = cancelled.ToString();
            lblRescheduledCount.Text = rescheduled.ToString();
        }

        // ---------------------------------------------------------------- export and print

        private void btnExport_Click(object sender, EventArgs e)
        {
            DataGridView grid = GridForSelectedTab();
            if (tabReports.SelectedTab == tabSales)
            {
                string[] labels, values;
                SalesSummaryLines(true, out labels, out values);
                CsvExporter.Export(grid, FileNameForSelectedTab(), labels, values);
                return;
            }
            CsvExporter.Export(grid, FileNameForSelectedTab());
        }

        private void btnPrint_Click(object sender, EventArgs e)
        {
            // These amounts are drawn from the same generated grids as the on-screen report.
            // Completed-service sales and cash collections use different dates by design.
            if (tabReports.SelectedTab == tabSales)
            {
                // All displayed totals and the print summary must reconcile to the cent.
                if (Math.Abs((_gross - _savings) - _netSales) > 0.01m)
                {
                    Messages.Warn("The service sales totals do not reconcile. Refresh the report before printing.");
                    return;
                }
                string[] labels, values;
                SalesSummaryLines(false, out labels, out values);
                GridPrinter.Print(dgvSales, "Sales report", new GridPrinter.PrintSummary
                {
                    Period = "Reporting period: " + _generatedFrom.ToString("MMM dd, yyyy") +
                             "  -  " + _generatedTo.ToString("MMM dd, yyyy"),
                    Labels = labels,
                    Values = values,
                    Note = "Completed services are not the same as collected cash. " +
                           "Cancellation retention is dated when the booking was cancelled, no-show fees on the missed service date; " +
                           "collections are dated when paid. Retained money is already inside collections, not added again."
                });
            }
            else
                GridPrinter.Print(GridForSelectedTab(), TitleForSelectedTab());
        }

        /// <summary>
        /// The Sales tab summary for the CSV file (with the period and a note) and for the printout:
        /// sales, promo savings, collections per payment method, retained money and what is still owed.
        /// </summary>
        private void SalesSummaryLines(bool forFile, out string[] labels, out string[] values)
        {
            List<string> l = new List<string>();
            List<string> v = new List<string>();
            if (forFile)
            {
                l.Add("Period");
                v.Add(_generatedFrom.ToString("yyyy-MM-dd") + " to " + _generatedTo.ToString("yyyy-MM-dd"));
            }
            l.Add("Completed services"); v.Add(_servicesCount.ToString("N0"));
            l.Add("Gross completed service value"); v.Add(_gross.ToString(MoneyFormat));
            l.Add("Promo savings"); v.Add(_savings.ToString(MoneyFormat));
            l.Add("Completed service sales"); v.Add(_netSales.ToString(MoneyFormat));
            l.Add("Payments collected"); v.Add(_collected.ToString(MoneyFormat));
            foreach (DataGridViewRow row in dgvSalesByMethod.Rows)
            {
                if (row.IsNewRow) continue;
                l.Add("Collected - " + Db.Get<string>(row.Cells["colMethodName"].Value));
                v.Add(Db.Get<decimal>(row.Cells["colMethodAmount"].Value).ToString(MoneyFormat));
            }
            l.Add("Retained cancellation payments"); v.Add(_retainedCancellation.ToString(MoneyFormat));
            l.Add("Retained no-show fees"); v.Add(_retainedNoShow.ToString(MoneyFormat));
            l.Add("Outstanding balance (bookings in period)"); v.Add(_outstanding.ToString(MoneyFormat));
            if (forFile)
            {
                l.Add("Accounting note");
                v.Add("Retention is dated at cancellation / missed service; collections by payment date. No double counting.");
            }
            labels = l.ToArray();
            values = v.ToArray();
        }

        /// <summary>
        /// The grid the owner is looking at. The Sales tab has two grids and the totals one is a
        /// detail of the other, so the sales grid itself is the one exported and printed.
        /// </summary>
        private DataGridView GridForSelectedTab()
        {
            TabPage page = tabReports.SelectedTab;
            if (page == null) return dgvSales;

            if (page == tabTopServices) return dgvTopServices;
            if (page == tabCommission) return dgvCommissionReport;
            if (page == tabAppointments) return dgvAppointmentStatus;

            return dgvSales;
        }

        private string TitleForSelectedTab()
        {
            TabPage page = tabReports.SelectedTab;
            if (page == null) return "Sales report";

            if (page == tabTopServices) return "Top services";
            if (page == tabCommission) return "Commission report";
            if (page == tabAppointments) return "Appointments report";

            return "Sales report";
        }

        private string FileNameForSelectedTab()
        {
            TabPage page = tabReports.SelectedTab;
            string caption = page == null ? "sales" : page.Text.Trim().ToLowerInvariant().Replace(" ", "-");

            // The generated period, not unsubmitted picker edits, names the file.
            return caption + "-" + _generatedFrom.ToString("yyyyMMdd") + "-" +
                _generatedTo.ToString("yyyyMMdd");
        }

        // ---------------------------------------------------------------- cells and roles

        private void tabReports_SelectedIndexChanged(object sender, EventArgs e)
        {
            // A cancelled/rescheduled booking may have changed while this form stayed open.
            if (!_loading && _readyForRefresh && Session.IsAdmin) Generate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            // MainForm reuses controls. Re-query after returning from Scheduling; otherwise
            // Appointments and the monthly status cards display the last generated snapshot.
            if (Visible && !DesignTime.IsDesignMode && _readyForRefresh && Session.IsAdmin)
                Generate();
        }

        private void dgvReports_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;

            DataGridView grid = sender as DataGridView;
            if (grid == null || grid.Columns[e.ColumnIndex] == null) return;

            // Money is already formatted by the column style; this makes sure the text is right
            // aligned even if a column style was ever reset.
            string column = grid.Columns[e.ColumnIndex].Name;

            if (column == "colSalesGross" || column == "colSalesDiscount" || column == "colSalesNet" ||
                column == "colMethodAmount" || column == "colTopRevenue" ||
                column == "colRepTotal" || column == "colRepUnpaid" || column == "colRepPaid")
            {
                e.CellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            }

            // A selected row keeps white text on its highlight in every grid.
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }

        /// <summary>
        /// The row of figures under the Sales headline: gross value, promo savings, payments
        /// collected, retained cancellation payments, retained no-show fees and what is still owed.
        /// </summary>
        private void BuildSalesSummaryStrip()
        {
            TableLayoutPanel strip = new TableLayoutPanel
            {
                Dock = DockStyle.Top, Height = 58, ColumnCount = 6, RowCount = 1,
                Margin = Padding.Empty, Padding = new Padding(0, 0, 0, 8), BackColor = tabSales.BackColor
            };
            for (int i = 0; i < 6; i++) strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 6));
            strip.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _tileGross = SummaryTile(strip, 0, "Gross service value");
            _tileSavings = SummaryTile(strip, 1, "Promo savings");
            _tileCollected = SummaryTile(strip, 2, "Payments collected");
            _tileCancellation = SummaryTile(strip, 3, "Retained cancellations");
            _tileNoShow = SummaryTile(strip, 4, "No-show fees retained");
            _tileOutstanding = SummaryTile(strip, 5, "Outstanding balance");

            tabSales.Controls.Add(strip);
            // Docked after the headline and the payment panel but before the Fill grid, so it
            // gets its own space (the old retained-cancellation line was docked last and vanished).
            tabSales.Controls.SetChildIndex(strip, tabSales.Controls.GetChildIndex(dgvSales) + 1);
        }

        private static Label SummaryTile(TableLayoutPanel strip, int column, string caption)
        {
            Panel tile = new Panel
            {
                Dock = DockStyle.Fill, BackColor = Theme.Surface,
                Margin = new Padding(column == 0 ? 0 : 6, 0, 0, 0), Padding = new Padding(9, 4, 6, 2)
            };
            Label value = new Label
            {
                Dock = DockStyle.Fill, Font = new Font("Segoe UI Semibold", 11F), ForeColor = Theme.TextDark,
                TextAlign = ContentAlignment.MiddleLeft, Text = 0m.ToString(MoneyFormat)
            };
            Label title = new Label
            {
                Dock = DockStyle.Top, Height = 17, Font = new Font("Segoe UI", 8.5F),
                ForeColor = Theme.TextMuted, Text = caption
            };
            tile.Controls.Add(value);
            tile.Controls.Add(title);
            strip.Controls.Add(tile, column, 0);
            return value;
        }

        /// <summary>Empties the page for a user who is not allowed to see it.</summary>
        private void ClearAll()
        {
            _loading = true;
            try
            {
                dgvSales.DataSource = null;
                dgvSalesByMethod.DataSource = null;
                dgvTopServices.DataSource = null;
                dgvCommissionReport.DataSource = null;
                dgvAppointmentStatus.DataSource = null;
                dgvAppointmentSource.DataSource = null;

                cboPreset.Enabled = false;
                dtpFrom.Enabled = false;
                dtpTo.Enabled = false;
                btnGenerate.Enabled = false;
                btnExport.Enabled = false;
                btnPrint.Enabled = false;
            }
            finally
            {
                _loading = false;
            }

            lblSalesTotal.Text = "Completed service sales " + 0m.ToString(MoneyFormat);
            lblCommissionTotal.Text = "Total commission " + 0m.ToString(MoneyFormat);
            lblTotalAppointments.Text = "0";
            lblCompletedCount.Text = "0";
            lblCancelledCount.Text = "0";
            lblRescheduledCount.Text = "0";
        }
    }
}
