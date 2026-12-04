using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    public partial class PromotionEditForm : Form
    {
        /// <summary>0 = adding a new promotion. The caller sets this before ShowDialog().</summary>
        public int EditId { get; set; }

        /// <summary>The promotion that was saved (the new id after an Add), so the grid can select it.</summary>
        public int SavedPromoId { get; private set; }

        // The peso format used by the preview and the totals.
        private const string MoneyFormat = "\u20B1#,##0.00";
        private const string AllCategories = "All categories";

        // The ticked service ids live here, NOT in the grid, so a tick survives the search and
        // the category filter (the grid only shows the services that match them right now).
        private readonly HashSet<int> _selectedServiceIds = new HashSet<int>();

        // Every Active service (service_id, service_name, category_name, price). The grid shows a
        // filtered copy of this table.
        private DataTable _pickMaster;

        private bool _loading;      // true while the form fills its own controls
        private bool _loadingGrid;  // true while the pick grid is being (re)bound

        // Discount percentage (default) or fixed promo price. They replace the old type combo.
        private RadioButton _rdoPercent;
        private RadioButton _rdoFixed;

        // The owner's allowed discount range (%) per number of selected services, index 1 to 3.
        private int[] _minPercent;
        private int[] _maxPercent;

        private bool IsPercentMode { get { return _rdoPercent.Checked; } }

        public PromotionEditForm()
        {
            InitializeComponent();
        }

        private void PromotionEditForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.ApplyFormDefaults(this);

            Theme.StylePrimaryButton(btnSave);
            Theme.StyleSecondaryButton(btnCancel);
            lblConditions.Text = "Description";
            chkApplyAll.Visible = false;
            BuildDiscountTypeChoice();

            try
            {
                PromotionRepository.GetDiscountLimits(out _minPercent, out _maxPercent);
            }
            catch (Exception ex)
            {
                // Without the limits no promotion can be validated, so the dialog cannot be used.
                Messages.DbError(ex);
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            // The money columns of the preview show the peso sign (the designer only sets N2).
            colPrevRegular.DefaultCellStyle.Format = MoneyFormat;
            colPrevPromo.DefaultCellStyle.Format = MoneyFormat;
            colPrevSaving.DefaultCellStyle.Format = MoneyFormat;
            colPickPrice.DefaultCellStyle.Format = MoneyFormat;

            _loading = true;
            try
            {
                cboStatus.SelectedIndex = 0; // "Active"

                // A new promo starts today and runs for a month; the owner can change both.
                dtpStart.Value = DateTime.Today;
                dtpEnd.Value = DateTime.Today.AddMonths(1);

                LoadCategories();
                LoadPickList(EditId);

                if (EditId > 0)
                {
                    LoadPromotion(EditId);
                }

                // A brand-new promotion starts as "applies to all services"; an existing one keeps
                // its saved links.
                chkApplyAll.Checked = false;
            }
            finally
            {
                _loading = false;
            }

            ApplyApplyAllState();
            UpdateSelectedCount();
            UpdateValueCaption();
            UpdatePreview();
        }

        /// <summary>
        /// Puts the "Discount percentage / Fixed price" radio buttons in the cell of the old
        /// (hidden) promo type combo. Discount percentage is the default.
        /// </summary>
        private void BuildDiscountTypeChoice()
        {
            lblType.Text = "Discount type";
            lblType.Visible = true;
            // The caption row was hidden before; make room for it so Status is not cut off.
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + 36);
            tlpLeft.Controls.Remove(cboType);
            cboType.Dispose();

            FlowLayoutPanel choice = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, WrapContents = false,
                Margin = new Padding(0), Padding = new Padding(0)
            };
            _rdoPercent = new RadioButton { Text = "Discount percentage", AutoSize = true, Checked = true,
                Font = new Font("Segoe UI", 10F), Margin = new Padding(0, 2, 24, 0) };
            _rdoFixed = new RadioButton { Text = "Fixed price", AutoSize = true,
                Font = new Font("Segoe UI", 10F), Margin = new Padding(0, 2, 0, 0) };
            choice.Controls.Add(_rdoPercent);
            choice.Controls.Add(_rdoFixed);
            tlpLeft.Controls.Add(choice, 0, 5);

            // One handler is enough: the two buttons always change together.
            _rdoPercent.CheckedChanged += delegate { if (!_loading) SwitchDiscountType(); };
        }

        /// <summary>
        /// Converts the typed value to the other mode, so switching never loses the owner's number:
        /// a promo price becomes its discount %, and a discount % becomes its promo price.
        /// </summary>
        private void SwitchDiscountType()
        {
            errorProvider1.Clear();
            decimal regular = RegularTotalOfSelected();
            decimal value;
            _loading = true;
            try
            {
                if (regular > 0m && Validators.TryMoney(txtValue.Text, out value) && value > 0m)
                {
                    txtValue.Text = IsPercentMode
                        ? Math.Round((regular - value) * 100m / regular, 2, MidpointRounding.AwayFromZero).ToString("0.##")
                        : PromotionRepository.PriceAfterDiscount(regular, value).ToString("0.00");
                }
                else if (IsPercentMode)
                {
                    txtValue.Text = string.Empty;
                }
            }
            finally
            {
                _loading = false;
            }

            ApplyDefaultDiscount();
            UpdateValueCaption();
            UpdatePreview();
        }

        /// <summary>
        /// In percentage mode, fills in the lowest allowed discount for the number of selected
        /// services (2 services = 20%, 3 = 30% by default) unless the typed value already fits.
        /// </summary>
        private void ApplyDefaultDiscount()
        {
            if (!IsPercentMode) return;
            int low, high;
            if (!TryGetRange(out low, out high)) return;

            decimal value;
            if (!Validators.TryMoney(txtValue.Text, out value) || value < low || value > high || value <= 0m)
            {
                _loading = true;
                try { txtValue.Text = Math.Max(low, 1).ToString(); }
                finally { _loading = false; }
            }
        }

        /// <summary>The allowed discount range (%) for the current number of ticked services.</summary>
        private bool TryGetRange(out int low, out int high)
        {
            int count = _selectedServiceIds.Count;
            low = 0;
            high = 0;
            if (_minPercent == null || count < 1 || count > PromotionRepository.MaxServicesPerPromo) return false;
            low = _minPercent[count];
            high = _maxPercent[count];
            return true;
        }

        /// <summary>The value caption and the allowed-range hint under the value box.</summary>
        private void UpdateValueCaption()
        {
            lblValue.Text = IsPercentMode ? "Discount (%)" : "Promo price (\u20B1)";

            int low, high;
            if (!TryGetRange(out low, out high))
            {
                lblHint.Text = "Select 1 to 3 services. The allowed discount depends on how many.";
                return;
            }

            int count = _selectedServiceIds.Count;
            string services = count + (count == 1 ? " service" : " services");
            decimal regular = RegularTotalOfSelected();
            lblHint.Text = IsPercentMode
                ? "Allowed for " + services + ": " + low + "% to " + high + "% off."
                : "Allowed for " + services + ": " + Money(PromotionRepository.PriceAfterDiscount(regular, high)) +
                  " to " + Money(PromotionRepository.PriceAfterDiscount(regular, low)) +
                  " (" + low + "% to " + high + "% off).";
        }

        /// <summary>Fills the category filter with "All categories" and the real category names.</summary>
        private void LoadCategories()
        {
            cboServiceCategory.Items.Clear();
            cboServiceCategory.Items.Add(AllCategories);

            try
            {
                DataTable categories = ServiceRepository.GetCategories();
                foreach (DataRow row in categories.Rows)
                {
                    cboServiceCategory.Items.Add(Db.Get<string>(row["category_name"]));
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            cboServiceCategory.SelectedIndex = 0;
        }

        /// <summary>
        /// Loads every Active service for the pick grid and remembers which ones are already linked
        /// to this promotion. promoId 0 (a new promotion) has no links yet.
        /// </summary>
        private void LoadPickList(int promoId)
        {
            _selectedServiceIds.Clear();
            _pickMaster = null;

            try
            {
                _pickMaster = PromotionRepository.GetPickList(promoId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            foreach (DataRow row in _pickMaster.Rows)
            {
                if (Db.Get<bool>(row["is_selected"]))
                {
                    _selectedServiceIds.Add(Db.Get<int>(row["service_id"]));
                }
            }

            ApplyServiceFilter();
        }

        /// <summary>
        /// Puts the services that match the search box and the category filter into the grid, and
        /// ticks the ones in the selected set. A COPY is bound, so ticking a row never changes the
        /// master list and the ticks survive a filter change.
        /// </summary>
        private void ApplyServiceFilter()
        {
            if (_pickMaster == null) return;

            string search = txtServiceSearch.Text.Trim();
            string category = cboServiceCategory.SelectedItem == null
                ? AllCategories
                : cboServiceCategory.SelectedItem.ToString();

            DataTable view = _pickMaster.Clone();

            foreach (DataRow row in _pickMaster.Rows)
            {
                string serviceName = Db.Get<string>(row["service_name"]);
                string categoryName = Db.Get<string>(row["category_name"]);

                // The search matches the service name or its category, like the Services screen.
                if (search.Length > 0
                    && serviceName.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0
                    && categoryName.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (!string.Equals(category, AllCategories, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(categoryName, category, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DataRow copy = view.NewRow();
                copy["service_id"] = row["service_id"];
                copy["service_name"] = row["service_name"];
                copy["category_name"] = row["category_name"];
                copy["price"] = row["price"];
                copy["is_selected"] = _selectedServiceIds.Contains(Db.Get<int>(row["service_id"]));
                view.Rows.Add(copy);
            }

            _loadingGrid = true;
            try
            {
                dgvServicePick.DataSource = view;
                dgvServicePick.ClearSelection();
            }
            finally
            {
                _loadingGrid = false;
            }
        }

        /// <summary>Puts an existing promotion into the fields, for editing.</summary>
        private void LoadPromotion(int promoId)
        {
            DataRow row;
            try
            {
                row = PromotionRepository.GetById(promoId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (row == null)
            {
                Messages.Warn("This promotion no longer exists.");
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            Text = "Edit Promotion";
            lblTitle.Text = "Edit Promotion";

            txtName.Text = Db.Get<string>(row["promo_name"]);
            txtConditions.Text = Db.Get<string>(row["description"]);

            // A promo saved as a percentage reopens as one; older promos were all fixed prices.
            decimal savedPercent = Db.Get<decimal>(row["discount_value"]);
            bool percent = string.Equals(Db.Get<string>(row["discount_type"]), "Percentage",
                StringComparison.OrdinalIgnoreCase) && savedPercent > 0m;
            _rdoPercent.Checked = percent;
            _rdoFixed.Checked = !percent;
            decimal savedPromoPrice = row.Table.Columns.Contains("promo_price") && row["promo_price"] != DBNull.Value
                ? Db.Get<decimal>(row["promo_price"])
                : Math.Max(0m, RegularTotalOfSelected() - savedPercent);
            txtValue.Text = percent ? savedPercent.ToString("0.##") : savedPromoPrice.ToString("0.00");

            DateTime start = Db.Get<DateTime>(row["start_date"], DateTime.Today);
            DateTime end = Db.Get<DateTime>(row["end_date"], start);
            dtpStart.Value = start;
            dtpEnd.Value = end;

            string status = Db.Get<string>(row["status"], "Active");
            cboStatus.SelectedItem = status;
            if (cboStatus.SelectedIndex < 0) cboStatus.SelectedIndex = 0;
        }

        /// <summary>
        /// "Apply to all services" locks the picker, because a promotion without linked services
        /// applies to the whole bill.
        /// </summary>
        private void ApplyApplyAllState()
        {
            bool applyAll = chkApplyAll.Checked;

            txtServiceSearch.Enabled = !applyAll;
            cboServiceCategory.Enabled = !applyAll;
            dgvServicePick.Enabled = !applyAll;

            if (!applyAll) return;

            // Nothing is ticked while it applies to everything, so the count cannot lie.
            lblSelectedCount.Text = "Applies to every service";
            dgvServicePick.ClearSelection();
        }

        /// <summary>The "N services selected" line under the pick grid.</summary>
        private void UpdateSelectedCount()
        {
            if (chkApplyAll.Checked) return;

            int count = _selectedServiceIds.Count;
            lblSelectedCount.Text = count + " of " + PromotionRepository.MaxServicesPerPromo +
                " services selected (minimum 1)";
        }

        /// <summary>
        /// Works out the promo price from the typed value (a percent or a price, by the chosen
        /// discount type) and checks it against the owner's range for this many services.
        /// Returns null when the value is allowed, otherwise the sentence to show.
        /// The preview and Save both use this, so they can never disagree.
        /// </summary>
        private string CheckValue(out decimal promoPrice)
        {
            promoPrice = 0m;
            int low, high;
            if (!TryGetRange(out low, out high))
                return "A promotion must include 1 to " + PromotionRepository.MaxServicesPerPromo + " services.";

            decimal value;
            if (!Validators.TryMoney(txtValue.Text, out value) || value <= 0m)
                return IsPercentMode ? "Enter the discount percentage." : "Enter a promo price greater than 0.";

            int count = _selectedServiceIds.Count;
            string services = count + (count == 1 ? " service" : " services");
            decimal regular = RegularTotalOfSelected();
            if (IsPercentMode)
            {
                promoPrice = Math.Max(0m, PromotionRepository.PriceAfterDiscount(regular, value));
                if (value < low || value > high)
                    return "For " + services + ", the discount must be from " + low + "% to " + high + "%.";
            }
            else
            {
                promoPrice = value;
                decimal lowest = PromotionRepository.PriceAfterDiscount(regular, high);
                decimal highest = PromotionRepository.PriceAfterDiscount(regular, low);
                if (value < lowest || value > highest || value >= regular)
                    return "For " + services + ", the promo price must be from " + Money(lowest) + " to " +
                        Money(highest) + " (" + low + "% to " + high + "% off).";
            }

            return null;
        }

        /// <summary>
        /// Rebuilds the price preview and the three totals from the ticked services, the discount
        /// type and the value. The promo price is spread over the lines by their share of the
        /// regular total, the same way Billing spreads a bill discount.
        /// </summary>
        private void UpdatePreview()
        {
            DataTable preview = new DataTable();
            preview.Columns.Add("service_name", typeof(string));
            preview.Columns.Add("regular_price", typeof(decimal));
            preview.Columns.Add("promo_price", typeof(object));
            preview.Columns.Add("saving", typeof(object));

            decimal regularTotal = 0m;
            if (_pickMaster != null)
            {
                foreach (DataRow row in _pickMaster.Rows)
                {
                    int serviceId = Db.Get<int>(row["service_id"]);
                    if (!_selectedServiceIds.Contains(serviceId)) continue;
                    decimal price = Db.Get<decimal>(row["price"]);
                    regularTotal += price;
                    DataRow line = preview.NewRow();
                    line["service_name"] = Db.Get<string>(row["service_name"]);
                    line["regular_price"] = price;
                    line["promo_price"] = DBNull.Value;
                    line["saving"] = DBNull.Value;
                    preview.Rows.Add(line);
                }
            }

            decimal promoPrice;
            string problem = CheckValue(out promoPrice);
            decimal saving = regularTotal > promoPrice ? regularTotal - promoPrice : 0m;

            if (regularTotal > 0m && promoPrice > 0m)
            {
                foreach (DataRow line in preview.Rows)
                {
                    decimal price = Db.Get<decimal>(line["regular_price"]);
                    decimal linePromo = Math.Round(price * promoPrice / regularTotal, 2, MidpointRounding.AwayFromZero);
                    line["promo_price"] = linePromo;
                    line["saving"] = price - linePromo;
                }
            }

            dgvPreview.DataSource = preview;
            dgvPreview.ClearSelection();
            lblRegularTotal.Text = Money(regularTotal);
            lblDropTitle.Text = "Savings";
            lblDropTotal.Text = Money(saving);
            lblPromoTotal.Text = Money(promoPrice);
            ShowTotals(true);

            if (_selectedServiceIds.Count == 0)
            {
                lblPreviewNote.ForeColor = Theme.TextMuted;
                lblPreviewNote.Text = "Select 1 to " + PromotionRepository.MaxServicesPerPromo +
                    " services to start a promotion.";
            }
            else if (problem != null)
            {
                lblPreviewNote.ForeColor = Color.Firebrick;
                lblPreviewNote.Text = problem;
            }
            else
            {
                decimal percentOff = Math.Round(saving * 100m / regularTotal, 2, MidpointRounding.AwayFromZero);
                lblPreviewNote.ForeColor = Theme.TextMuted;
                lblPreviewNote.Text = "Valid promo: " + percentOff.ToString("0.##") + "% off, promo price " +
                    Money(promoPrice) + ".";
            }
        }

        /// <summary>Hides the totals block while the promotion applies to the whole bill.</summary>
        private void ShowTotals(bool visible)
        {
            lblRegularTitle.Visible = visible;
            lblRegularTotal.Visible = visible;
            lblDropTitle.Visible = visible;
            lblDropTotal.Visible = visible;
            lblPromoTitle.Visible = visible;
            lblPromoTotal.Visible = visible;
        }

        /// <summary>The regular (undiscounted) total of the ticked services.</summary>
        private decimal RegularTotalOfSelected()
        {
            decimal total = 0m;
            if (_pickMaster == null) return total;

            foreach (DataRow row in _pickMaster.Rows)
            {
                if (!_selectedServiceIds.Contains(Db.Get<int>(row["service_id"]))) continue;
                total += Db.Get<decimal>(row["price"]);
            }

            return total;
        }

        private static string Money(decimal amount)
        {
            return "\u20B1" + amount.ToString("N2", CultureInfo.CurrentCulture);
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            errorProvider1.Clear();
            if (!ValidateFields()) return;

            try
            {
                string name = txtName.Text.Trim();
                string conditions = txtConditions.Text.Trim();
                // Percentage sends the percent (the repository computes the price); Fixed sends the price.
                string type = IsPercentMode ? "Percentage" : "Fixed";

                decimal value;
                Validators.TryMoney(txtValue.Text, out value);

                DateTime start = dtpStart.Value.Date;
                DateTime end = dtpEnd.Value.Date;
                string status = cboStatus.SelectedItem.ToString();

                // "Applies to all services" is stored as NO links at all.
                List<int> serviceIds = new List<int>(_selectedServiceIds);

                // The promotion AND its links are written in one transaction inside the repository,
                // so a half saved promotion can never reach the database.
                SavedPromoId = PromotionRepository.SavePromotion(
                    EditId, name, conditions, type, value, start, end, status, serviceIds);

                ActivityRepository.Log(Session.UserId,
                    EditId > 0 ? "Edit Promotion" : "Add Promotion",
                    "Promotions",
                    name + " (" + serviceIds.Count + " linked " +
                    (serviceIds.Count == 1 ? "service" : "services") + ")");
            }
            catch (InvalidOperationException ex)
            {
                // A friendly repository rule (for example a duplicate name) is a warning, not a crash.
                Messages.Warn(ex.Message);
                return;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>Shows the red error icons and returns false when something is still wrong.</summary>
        private bool ValidateFields()
        {
            bool ok = true;

            // 1. The name is required and unique.
            string name = txtName.Text.Trim();
            if (!Validators.IsLengthBetween(name, 2, 100))
            {
                Validators.SetError(errorProvider1, txtName, "Enter a promotion name of 2 to 100 characters.");
                ok = false;
            }
            else
            {
                try
                {
                    if (PromotionRepository.PromoNameExists(name, EditId > 0 ? EditId : 0))
                    {
                        Validators.SetError(errorProvider1, txtName,
                            "A promotion with this name already exists.");
                        ok = false;
                    }
                }
                catch (Exception ex)
                {
                    Messages.DbError(ex);
                    return false;
                }
            }

            // 2. Little Erese promotions include 1 to 3 services.
            int count = _selectedServiceIds.Count;
            if (count < 1 || count > PromotionRepository.MaxServicesPerPromo)
            {
                Validators.SetError(errorProvider1, dgvServicePick,
                    "A promotion must include 1 to " + PromotionRepository.MaxServicesPerPromo + " services.");
                ok = false;
            }
            else
            {
                // 3. The discount (percent or promo price) must be inside the owner's range for
                // this many services (File Maintenance > Promos).
                decimal promoPrice;
                string problem = CheckValue(out promoPrice);
                if (problem != null)
                {
                    Validators.SetError(errorProvider1, txtValue, problem);
                    ok = false;
                }
            }

            // 4. The end date may not be before the start date.
            if (dtpEnd.Value.Date < dtpStart.Value.Date)
            {
                Validators.SetError(errorProvider1, dtpEnd, "The end date must be on or after the start date.");
                ok = false;
            }
            else if (dtpEnd.Value.Date > dtpStart.Value.Date.AddDays(120))
            {
                Validators.SetError(errorProvider1, dtpEnd, "A promotion can last at most 120 days.");
                ok = false;
            }
            else if (EditId == 0 && dtpEnd.Value.Date < DateTime.Today)
            {
                // A brand-new promo that already ended would never show up, so it is refused.
                Validators.SetError(errorProvider1, dtpEnd, "A new promotion cannot end in the past.");
                ok = false;
            }

            return ok;
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void chkApplyAll_CheckedChanged(object sender, EventArgs e)
        {
            if (_loading) return;

            errorProvider1.Clear();
            ApplyApplyAllState();
            UpdateSelectedCount();
            UpdatePreview();
        }

        private void txtServiceSearch_TextChanged(object sender, EventArgs e)
        {
            if (_loading) return;

            ApplyServiceFilter();
        }

        private void cboServiceCategory_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;

            ApplyServiceFilter();
        }

        private void dgvServicePick_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            // A check box needs the edit committed, otherwise CellValueChanged never fires and the
            // tick would only be counted when the user leaves the row.
            if (!dgvServicePick.IsCurrentCellDirty) return;

            DataGridViewCheckBoxCell checkCell = dgvServicePick.CurrentCell as DataGridViewCheckBoxCell;
            if (checkCell == null) return;

            dgvServicePick.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void dgvServicePick_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || _loadingGrid) return;
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (dgvServicePick.Columns[e.ColumnIndex].Name != "colPickCheck") return;

            DataGridViewRow row = dgvServicePick.Rows[e.RowIndex];
            int serviceId = Db.Get<int>(row.Cells["colPickServiceId"].Value);
            if (serviceId <= 0) return;

            if (Db.Get<bool>(row.Cells["colPickCheck"].Value))
            {
                if (!_selectedServiceIds.Contains(serviceId) && _selectedServiceIds.Count >= 3)
                {
                    _loadingGrid = true;
                    try { row.Cells["colPickCheck"].Value = false; }
                    finally { _loadingGrid = false; }
                    Messages.Warn("A promotion can include a maximum of 3 services.");
                    return;
                }
                _selectedServiceIds.Add(serviceId);
            }
            else
            {
                _selectedServiceIds.Remove(serviceId);
            }

            errorProvider1.Clear();
            UpdateSelectedCount();
            ApplyDefaultDiscount();
            UpdateValueCaption();
            UpdatePreview();
        }

        private void cboType_SelectedIndexChanged(object sender, EventArgs e)
        {
            // The combo is replaced by the radio buttons in BuildDiscountTypeChoice.
        }

        private void txtValue_TextChanged(object sender, EventArgs e)
        {
            if (_loading) return;

            UpdatePreview();
        }
    }
}
