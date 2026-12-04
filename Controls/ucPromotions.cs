using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    public partial class ucPromotions : UserControl
    {
        // True while the screen fills its own controls, so the filter events do not reload twice.
        private bool _loading;

        // How many service names the summary lists before it adds " +N more".
        private const int SummaryNameLimit = 3;
        private DataTable _promotionTable;
        private int _currentPage = 1;
        // Fill the visible list area with up to 21 rows, without clipping on
        // smaller windows or high-DPI displays. The pager remains below the list.
        private int PageSize
        {
            get
            {
                if (dgvPromotions == null) return 21;
                int rowHeight = Math.Max(1, dgvPromotions.RowTemplate.Height);
                int visibleHeight = Math.Max(0, dgvPromotions.ClientSize.Height - dgvPromotions.ColumnHeadersHeight - 4);
                return Math.Max(1, Math.Min(21, visibleHeight / rowHeight));
            }
        }
        private int _boundPageSize;
        private bool _updatingPage;
        private Panel _paginationPanel;
        private TableLayoutPanel _listColumn;
        private FlowLayoutPanel _toolbarActions;
        private Label _emptyState;
        private Button _btnPreviousPage;
        private Button _btnNextPage;
        private Label _lblPage;
        private MaintenanceOverview _overview;
        private Label _promoName, _promoPrice, _promoStart, _promoEnd, _promoStatus, _promoServices, _promoDescription;
        private Button _overviewEdit, _overviewToggle;

        public ucPromotions()
        {
            InitializeComponent();
        }

        private void ucPromotions_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.StyleGrid(dgvPromotions);
            Theme.StylePrimaryButton(btnAdd);
            Theme.StyleSecondaryButton(btnEdit);
            Theme.StyleSecondaryButton(btnRefresh);
            Theme.StyleDangerButton(btnToggle);
            EnsurePaginationControls();
            dgvPromotions.SizeChanged += delegate { RefreshPageForAvailableHeight(); };
            VisibleChanged += delegate { if (Visible) RefreshPageForAvailableHeight(); };
            AlignPromotionFilters();
            BuildOverview();
            // Inline selection shows the details; double-click is no longer needed.
            dgvPromotions.CellDoubleClick -= dgvPromotions_CellDoubleClick;
            dgvPromotions.ScrollBars = ScrollBars.None;
            colType.Visible = false;
            colAppliesTo.Visible = false; // Full included-service list appears in the right overview.
            colConditions.Visible = false; // Description appears in the right overview.
            dgvPromotions.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            colName.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            colValue.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            colStart.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            colEnd.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            colStatus.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            colName.FillWeight = 35F;
            colValue.FillWeight = 18F;
            colStart.FillWeight = 16F;
            colEnd.FillWeight = 16F;
            colStatus.FillWeight = 15F;
            dgvPromotions.RowTemplate.Height = 30;
            colValue.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            colValue.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            colStart.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colStart.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colEnd.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colEnd.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colStatus.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colStatus.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colValue.HeaderText = "Promo Price";
            colAppliesTo.HeaderText = "Services Included";
            colConditions.HeaderText = "Description";

            // Staff may only see the promotions they can offer today, and they cannot change anything.
            if (!Session.IsAdmin)
            {
                btnAdd.Visible = false;
                btnEdit.Visible = false;
                btnToggle.Visible = false;
                if (_overviewEdit != null) _overviewEdit.Visible = false;
                if (_overviewToggle != null) _overviewToggle.Visible = false;
                lblStatus.Visible = false;
                cboStatus.Visible = false;
            }

            try
            {
                // Move yesterday's promotions to 'Expired' before anything is shown,
                // so the owner never sees an active promo that has already ended.
                PromotionRepository.RefreshExpired();
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            _loading = true;
            try
            {
                cboStatus.SelectedIndex = 1; // "Active"
            }
            finally
            {
                _loading = false;
            }

            LoadGrid(0);
        }

        /// <summary>
        /// Reloads the grid. keepPromoId is selected again afterwards (0 = none) so the row the user
        /// just edited or deactivated stays highlighted.
        /// Staff get GetActiveValid() instead of the full list.
        /// </summary>
        private void LoadGrid(int keepPromoId)
        {
            try
            {
                if (Session.IsAdmin)
                {
                    _promotionTable = PromotionRepository.GetPromotions(
                        txtSearch.Text, SelectedStatus());
                }
                else
                {
                    _promotionTable = PromotionRepository.GetActiveValid();
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            _currentPage = FindPageOfPromotion(keepPromoId);
            if (_currentPage <= 0) _currentPage = 1;
            BindCurrentPage(keepPromoId);
        }


        private void BuildOverview()
        {
            if (_overview != null) return;
            _overview = new MaintenanceOverview("Promotion Overview", "Select a promotion for pricing, dates and included services.");
            _promoName = _overview.AddValue("Promotion");
            _promoPrice = _overview.AddValue("Promo Price");
            _promoStart = _overview.AddValue("Start Date");
            _promoEnd = _overview.AddValue("End Date");
            _promoStatus = _overview.AddValue("Status");
            _promoServices = _overview.AddValue("Services Included");
            _promoDescription = _overview.AddValue("Description");
            _overviewEdit = _overview.AddAction("Edit Promo", delegate { btnEdit_Click(this, EventArgs.Empty); }, true);
            _overviewToggle = _overview.AddAction("Deactivate", delegate { btnToggle_Click(this, EventArgs.Empty); }, false);

            Controls.Remove(pnlGrid);
            Controls.Remove(pnlToolbar);
            Controls.Remove(pnlSummary);
            TableLayoutPanel shell = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Theme.Surface
            };
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(shell);
            shell.Controls.Add(pnlToolbar, 0, 0);
            // The pager is part of the LEFT list, immediately below its last visible row.
            // It no longer sits below the full two-column workspace.
            _listColumn = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Theme.Surface
            };
            _listColumn.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _listColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _listColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
            _listColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));
            _listColumn.Controls.Add(pnlGrid, 0, 0);
            _emptyState = new Label
            {
                Text = "No promotions match the selected filters.\nUse + Add Promotion to create a promotion.",
                Dock = DockStyle.None, AutoSize = false,
                TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
                ForeColor = Theme.TextMuted, Font = new System.Drawing.Font("Segoe UI", 10F),
                BackColor = Theme.Surface, Height = 94,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Visible = false
            };
            pnlGrid.Controls.Add(_emptyState);
            pnlGrid.Resize += delegate
            {
                if (_emptyState == null) return;
                _emptyState.Left = 12;
                _emptyState.Top = Math.Max(40, dgvPromotions.ColumnHeadersHeight + 6);
                _emptyState.Width = Math.Max(0, pnlGrid.ClientSize.Width - 24);
            };
            _emptyState.BringToFront();
            if (_paginationPanel != null)
            {
                Controls.Remove(_paginationPanel);
                _paginationPanel.Dock = DockStyle.Fill;
                _paginationPanel.Margin = Padding.Empty;
                _listColumn.Controls.Add(_paginationPanel, 0, 1);
            }
            shell.Controls.Add(MaintenanceOverview.TwoPane(_listColumn, _overview, 56F), 0, 1);
            // Include the existing explanatory calculation in the overview instead of
            // an extra full-width strip under the entire list.
            _overview.Subtitle.Text = "Select a promotion; the overview updates without double-clicking.";
            btnEdit.Visible = false;
            btnToggle.Visible = false;
            btnRefresh.Visible = false;
            _overview.HideActionRow();
            _toolbarActions = MaintenanceActionLayout.Attach(pnlToolbar, btnAdd, _overviewEdit, _overviewToggle);
            pnlToolbar.Resize -= RepositionToolbarActions;
            pnlToolbar.Resize += RepositionToolbarActions;
            pnlToolbar.Resize -= AlignPromotionFiltersOnResize;
            pnlToolbar.Resize += AlignPromotionFiltersOnResize;
            AlignPromotionFilters();
            RepositionToolbarActions(pnlToolbar, EventArgs.Empty);
        }

        private void AlignPromotionFiltersOnResize(object sender, EventArgs e)
        {
            AlignPromotionFilters();
        }

        private void AlignPromotionFilters()
        {
            int y = Math.Max(7, (pnlToolbar.ClientSize.Height - 29) / 2);
            int available = Math.Max(540, pnlToolbar.ClientSize.Width - 390);
            int searchWidth = 245;
            lblSearch.AutoSize = false;
            lblSearch.SetBounds(15, y, 55, 29);
            txtSearch.AutoSize = false;
            txtSearch.SetBounds(73, y, searchWidth, 29);
            lblStatus.AutoSize = false;
            int statusX = 73 + searchWidth + 15;
            lblStatus.SetBounds(statusX, y, 57, 29);
            cboStatus.SetBounds(statusX + 58, y + 1, 118, 27);
            txtSearch.BackColor = Theme.InputBack;
            txtSearch.BorderStyle = BorderStyle.FixedSingle;
        }

        private void RepositionToolbarActions(object sender, EventArgs e)
        {
            if (pnlToolbar == null || _overview == null) return;
            int edge = pnlToolbar.ClientSize.Width - 16;
            if (_toolbarActions != null)
            {
                int left = _toolbarActions.Left - lblCount.Width - 14;
                lblCount.Visible = left > cboStatus.Right + 12;
                if (lblCount.Visible) lblCount.Left = left;
            }
        }

        private void UpdateOverview()
        {
            if (_overview == null) return;
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvPromotions);
            bool selected = row != null;
            _overviewEdit.Enabled = selected && Session.IsAdmin;
            _overviewToggle.Enabled = selected && Session.IsAdmin;
            _promoName.Text = selected ? Convert.ToString(row.Cells["colName"].Value) : "Select a promotion";
            if (selected)
            {
                decimal amount = Db.Get<decimal>(row.Cells["colValue"].Value);
                string discountType = Convert.ToString(row.Cells["colType"].Value);
                _promoPrice.Text = string.Equals(discountType, "Percentage", StringComparison.OrdinalIgnoreCase)
                    ? amount.ToString("0.##") + "%" : "₱" + amount.ToString("N2");
            }
            else _promoPrice.Text = "—";
            _promoStart.Text = selected ? Convert.ToDateTime(row.Cells["colStart"].Value).ToString("MMM dd, yyyy") : "—";
            _promoEnd.Text = selected ? Convert.ToDateTime(row.Cells["colEnd"].Value).ToString("MMM dd, yyyy") : "—";
            string status = selected ? Convert.ToString(row.Cells["colStatus"].Value) : "—";
            _promoStatus.Text = status;
            _promoStatus.ForeColor = selected ? Theme.StatusColor(status) : Theme.TextDark;
            _promoServices.Text = selected ? Convert.ToString(row.Cells["colAppliesTo"].Value) : "—";
            _promoDescription.Text = selected ? Convert.ToString(row.Cells["colConditions"].Value) : "—";
            _overviewToggle.Text = string.Equals(status, "Inactive", StringComparison.OrdinalIgnoreCase) ? "Reactivate" : "Deactivate";
            _overviewToggle.Enabled = selected && Session.IsAdmin && !string.Equals(status, "Expired", StringComparison.OrdinalIgnoreCase);
            if (_overviewToggle.Text == "Reactivate") Theme.StyleSuccessButton(_overviewToggle);
            else Theme.StyleDangerButton(_overviewToggle);
        }

        private void EnsurePaginationControls()
        {
            if (_paginationPanel != null) return;

            _paginationPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 48,
                BackColor = Theme.Surface,
                Padding = new Padding(12, 6, 12, 6)
            };
            _btnPreviousPage = new Button { Text = "Previous", Width = 94, Height = 30 };
            _btnNextPage = new Button { Text = "Next", Width = 94, Height = 30 };
            _lblPage = new Label
            {
                AutoSize = true,
                Font = new System.Drawing.Font("Segoe UI Semibold", 9.5F),
                ForeColor = Theme.TextDark,
                TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
                Margin = new Padding(14, 8, 14, 0)
            };
            Theme.StyleSecondaryButton(_btnPreviousPage);
            Theme.StyleSecondaryButton(_btnNextPage);
            FlowLayoutPanel host = new FlowLayoutPanel
            {
                Dock = DockStyle.None,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = true,
                BackColor = System.Drawing.Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            host.Controls.Add(_btnPreviousPage);
            host.Controls.Add(_lblPage);
            host.Controls.Add(_btnNextPage);
            _paginationPanel.Controls.Add(host);
            Action alignPageButtons = delegate
            {
                int width = host.PreferredSize.Width;
                int height = host.PreferredSize.Height;
                host.SetBounds(Math.Max(0, (_paginationPanel.ClientSize.Width - width) / 2),
                    Math.Max(0, (_paginationPanel.ClientSize.Height - height) / 2), width, height);
            };
            _paginationPanel.Resize += delegate { alignPageButtons(); };
            _lblPage.TextChanged += delegate { alignPageButtons(); };
            alignPageButtons();
            Controls.Add(_paginationPanel);
            _paginationPanel.BringToFront();

            _btnPreviousPage.Click += delegate
            {
                if (_currentPage <= 1) return;
                _currentPage--;
                BindCurrentPage(0);
            };
            _btnNextPage.Click += delegate
            {
                if (_currentPage >= TotalPages()) return;
                _currentPage++;
                BindCurrentPage(0);
            };
        }

        private void RefreshPageForAvailableHeight()
        {
            if (_updatingPage || _promotionTable == null || !IsHandleCreated) return;
            int newSize = PageSize;
            if (newSize == _boundPageSize) return;
            int previousSize = Math.Max(1, _boundPageSize);
            int firstRow = Math.Max(0, (_currentPage - 1) * previousSize);
            _currentPage = (firstRow / newSize) + 1;
            try
            {
                _updatingPage = true;
                BindCurrentPage(0);
            }
            finally { _updatingPage = false; }
        }

        private int TotalPages()
        {
            int count = _promotionTable == null ? 0 : _promotionTable.Rows.Count;
            return Math.Max(1, (count + PageSize - 1) / PageSize);
        }

        private int FindPageOfPromotion(int promoId)
        {
            if (_promotionTable == null || _promotionTable.Rows.Count == 0 || promoId <= 0) return 1;
            for (int i = 0; i < _promotionTable.Rows.Count; i++)
            {
                if (Db.Get<int>(_promotionTable.Rows[i]["promo_id"]) == promoId)
                    return (i / PageSize) + 1;
            }
            return 1;
        }

        private void BindCurrentPage(int keepPromoId)
        {
            _boundPageSize = PageSize;
            if (_promotionTable == null)
            {
                dgvPromotions.DataSource = null;
                UpdateCount();
                UpdatePagination();
                UpdateButtons();
                UpdateSummary();
                return;
            }

            int totalPages = TotalPages();
            if (_currentPage > totalPages) _currentPage = totalPages;
            if (_currentPage < 1) _currentPage = 1;

            DataTable page = _promotionTable.Clone();
            int start = (_currentPage - 1) * PageSize;
            int end = Math.Min(start + PageSize, _promotionTable.Rows.Count);
            for (int i = start; i < end; i++) page.ImportRow(_promotionTable.Rows[i]);
            dgvPromotions.DataSource = page;

            SelectPromotion(keepPromoId);
            if (GridHelper.GetSelectedRow(dgvPromotions) == null && dgvPromotions.Rows.Count > 0)
            {
                dgvPromotions.ClearSelection();
                dgvPromotions.Rows[0].Selected = true;
                foreach (DataGridViewCell cell in dgvPromotions.Rows[0].Cells)
                    if (cell.OwningColumn.Visible) { dgvPromotions.CurrentCell = cell; break; }
            }
            UpdateCount();
            UpdatePagination();
            UpdateButtons();
            UpdateSummary();
            UpdateOverview();
        }

        private void UpdatePagination()
        {
            if (_paginationPanel == null) return;
            int totalRows = _promotionTable == null ? 0 : _promotionTable.Rows.Count;
            int totalPages = TotalPages();
            _lblPage.Text = totalRows == 0 ? "Page 0 of 0" : "Page " + _currentPage + " of " + totalPages;
            _btnPreviousPage.Enabled = _currentPage > 1;
            _btnNextPage.Enabled = _currentPage < totalPages;
            _paginationPanel.Visible = true;
            if (_emptyState != null) _emptyState.Visible = totalRows == 0;
            if (_listColumn != null)
            {
                // The list always occupies the full height, like Staff Accounts.
                _listColumn.RowStyles[0].SizeType = SizeType.Percent;
                _listColumn.RowStyles[0].Height = 100F;
                _listColumn.RowStyles[1].SizeType = SizeType.Absolute;
                _listColumn.RowStyles[1].Height = 48F;
            }
        }

        private string SelectedStatus()
        {
            return cboStatus.SelectedItem == null ? "All" : cboStatus.SelectedItem.ToString();
        }

        private void SelectPromotion(int promoId)
        {
            dgvPromotions.ClearSelection();
            // Selecting through the helper keeps the current cell on a VISIBLE column - the old code
            // used Cells[1], which breaks as soon as the first visible column changes.
            GridHelper.SelectRowById(dgvPromotions, "colPromoId", promoId);
        }

        private void UpdateCount()
        {
            int count = _promotionTable == null ? dgvPromotions.Rows.Count : _promotionTable.Rows.Count;
            lblCount.Text = count + (count == 1 ? " promotion" : " promotions");
        }

        /// <summary>
        /// The toggle button follows the selected row: "Deactivate" for Active, "Activate" for
        /// Inactive, and disabled for Expired (an expired promo can only be edited before it runs again).
        /// </summary>
        private void UpdateButtons()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvPromotions);
            bool hasRow = row != null;

            string status = hasRow ? Db.Get<string>(row.Cells["colStatus"].Value) : string.Empty;

            btnEdit.Enabled = hasRow;

            if (!hasRow || string.Equals(status, "Expired", StringComparison.OrdinalIgnoreCase))
            {
                btnToggle.Enabled = false;
                btnToggle.Text = string.Equals(SelectedStatus(), "Inactive", StringComparison.OrdinalIgnoreCase)
                    ? "Reactivate" : "Deactivate";
                if (btnToggle.Text == "Reactivate") Theme.StyleSuccessButton(btnToggle);
                else Theme.StyleDangerButton(btnToggle);
                return;
            }

            bool active = string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase);
            btnToggle.Enabled = true;
            btnToggle.Text = active ? "Deactivate" : "Reactivate";
            if (active) Theme.StyleDangerButton(btnToggle);
            else Theme.StyleSuccessButton(btnToggle);
        }

        private int CurrentPromoId()
        {
            return GridHelper.GetSelectedId(dgvPromotions, "colPromoId");
        }

        private string CurrentPromoName()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvPromotions);
            if (row == null) return string.Empty;
            return Db.Get<string>(row.Cells["colName"].Value);
        }

        private void btnAdd_Click(object sender, EventArgs e)
        {
            using (PromotionEditForm form = new PromotionEditForm())
            {
                form.EditId = 0;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                LoadGrid(form.SavedPromoId);
            }
        }

        private void btnEdit_Click(object sender, EventArgs e)
        {
            int promoId = CurrentPromoId();
            if (promoId <= 0) return;

            using (PromotionEditForm form = new PromotionEditForm())
            {
                form.EditId = promoId;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                LoadGrid(form.SavedPromoId);
            }
        }

        private void btnToggle_Click(object sender, EventArgs e)
        {
            int promoId = CurrentPromoId();
            if (promoId <= 0) return;

            string name = CurrentPromoName();
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvPromotions);
            string status = Db.Get<string>(row.Cells["colStatus"].Value);
            bool active = string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase);

            string newStatus = active ? "Inactive" : "Active";
            string question = active
                ? "Deactivate '" + name + "'? Staff will no longer be able to apply it."
                : "Reactivate '" + name + "'?";

            if (!Messages.Confirm(question)) return;

            try
            {
                PromotionRepository.SetStatus(promoId, newStatus);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            ActivityRepository.Log(Session.UserId, newStatus == "Active" ? "Reactivate" : "Deactivate",
                "Promotions", name);
            LoadGrid(promoId);
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            // A refresh also re-checks which promotions have just expired.
            try
            {
                PromotionRepository.RefreshExpired();
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            LoadGrid(CurrentPromoId());
        }

        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            LoadGrid(0);
        }

        private void cboStatus_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            LoadGrid(0);
        }

        private void dgvPromotions_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            if (!Session.IsAdmin) return;
            btnEdit_Click(sender, EventArgs.Empty);
        }

        private void dgvPromotions_SelectionChanged(object sender, EventArgs e)
        {
            UpdateButtons();
            UpdateSummary();
            UpdateOverview();
        }

        /// <summary>
        /// Fills the summary strip under the grid for the selected promotion. Staff see exactly the
        /// same sentence as an Admin. An empty summary means "nothing selected".
        /// The money of a promo with linked services is the regular total of those services and the
        /// discount the promotion gives them, computed with PromotionRepository.ComputeDiscount.
        /// </summary>
        private void UpdateSummary()
        {
            int promoId = CurrentPromoId();
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvPromotions);
            if (promoId <= 0 || row == null) { lblPromoSummary.Text = string.Empty; return; }

            decimal promoPrice = Db.Get<decimal>(row.Cells["colValue"].Value);
            List<string> names = new List<string>();
            decimal regularTotal = 0m;
            try
            {
                DataTable pick = PromotionRepository.GetPickList(promoId);
                foreach (DataRow pickRow in pick.Rows)
                {
                    if (!Db.Get<bool>(pickRow["is_selected"])) continue;
                    names.Add(Db.Get<string>(pickRow["service_name"]));
                    regularTotal += Db.Get<decimal>(pickRow["price"]);
                }
            }
            catch (Exception ex) { Messages.DbError(ex); lblPromoSummary.Text = string.Empty; return; }

            lblPromoSummary.Text = names.Count == 0
                ? "No services are included in this promotion yet."
                : "[PROMO] " + ShortNameList(names) + " · Regular " + Money(regularTotal) +
                  " -> Promo " + Money(promoPrice) + " · Save " + Money(Math.Max(0m, regularTotal - promoPrice));
        }

        /// <summary>The first few service names plus " +N more", so the strip stays one line of text.</summary>
        private static string ShortNameList(List<string> names)
        {
            List<string> shown = names.GetRange(0, Math.Min(names.Count, SummaryNameLimit));
            string text = string.Join(", ", shown.ToArray());

            if (names.Count > SummaryNameLimit)
            {
                text += " +" + (names.Count - SummaryNameLimit) + " more";
            }

            return text;
        }

        /// <summary>Money in the project format: peso sign + #,##0.00.</summary>
        private static string Money(decimal amount)
        {
            return "\u20B1" + amount.ToString("N2", CultureInfo.CurrentCulture);
        }

        private void dgvPromotions_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            string column = dgvPromotions.Columns[e.ColumnIndex].Name;

            if (column == "colStatus")
            {
                // A selected row keeps white text on its highlight, so the status color would be unreadable.
                e.CellStyle.ForeColor = Theme.StatusColor(e.Value.ToString());
                e.CellStyle.SelectionForeColor = System.Drawing.Color.White;
            }
            else if (column == "colValue")
            {
                // A percentage shown as "15.00" looks like money, so the type decides the wording.
                string type = Db.Get<string>(dgvPromotions.Rows[e.RowIndex].Cells["colType"].Value);
                decimal amount = Db.Get<decimal>(e.Value);

                if (string.Equals(type, "Percentage", StringComparison.OrdinalIgnoreCase))
                {
                    e.Value = amount.ToString("0.##", CultureInfo.InvariantCulture) + " %";
                }
                else
                {
                    e.Value = amount.ToString("N2", CultureInfo.CurrentCulture);
                }

                e.FormattingApplied = true;
            }
        }
    }
}
