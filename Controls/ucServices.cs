using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    public partial class ucServices : UserControl
    {
        /// <summary>One entry of the category filter. Id 0 stands for "All categories".</summary>
        private sealed class CategoryItem
        {
            public int Id;
            public string Name;

            public CategoryItem(int id, string name)
            {
                Id = id;
                Name = name;
            }

            // The combo box shows this text, so the dropdown needs no DisplayMember wiring.
            public override string ToString()
            {
                return Name;
            }
        }

        // True while the screen fills its own controls, so the filter events do not reload twice.
        private bool _loading;
        private DataTable _serviceTable;
        private int _currentPage = 1;
        // Fill the visible list with as many complete rows as actually fit.
        // Page size remains bounded, and the pager stays below the list.
        private int PageSize
        {
            get
            {
                if (dgvServices == null) return 25;
                int rowHeight = Math.Max(1, dgvServices.RowTemplate.Height);
                int visibleHeight = Math.Max(0, dgvServices.ClientSize.Height - dgvServices.ColumnHeadersHeight - 4);
                return Math.Max(1, Math.Min(35, visibleHeight / rowHeight));
            }
        }
        private int _boundPageSize;
        private bool _updatingPage;
        private Panel _paginationPanel;
        private TableLayoutPanel _listColumn;
        private FlowLayoutPanel _toolbarActions;
        private Button _btnPreviousPage;
        private Button _btnNextPage;
        private Label _lblPage;
        private MaintenanceOverview _overview;
        private Label _serviceName, _serviceCategory, _servicePrice, _serviceDuration, _serviceStatus;
        private Button _overviewEdit, _overviewArchive;

        public ucServices()
        {
            InitializeComponent();
        }

        private void ucServices_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.StyleGrid(dgvServices);
            Theme.StylePrimaryButton(btnAdd);
            Theme.StyleSecondaryButton(btnEdit);
            Theme.StyleDangerButton(btnArchive);
            ApplyServicesLayout();
            EnsurePaginationControls();
            dgvServices.SizeChanged += delegate { RefreshPageForAvailableHeight(); };
            VisibleChanged += delegate { if (Visible) RefreshPageForAvailableHeight(); };
            BuildOverview();
            // Selection updates the inline overview; double-clicking no longer opens a dialog.
            dgvServices.CellDoubleClick -= dgvServices_CellDoubleClick;

            // Staff only look at the price list, so the actions are hidden.
            if (!Session.IsAdmin)
            {
                btnAdd.Visible = false;
                btnEdit.Visible = false;
                btnArchive.Visible = false;
                if (_overviewEdit != null) _overviewEdit.Visible = false;
                if (_overviewArchive != null) _overviewArchive.Visible = false;
            }

            _loading = true;
            try
            {
                FillCategories();
                cboStatus.SelectedIndex = 1; // "Active" is what the owner normally wants to see
            }
            finally
            {
                _loading = false;
            }

            LoadGrid(0);
        }

        private void ApplyServicesLayout()
        {
            btnRefresh.Visible = false;

            dgvServices.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvServices.MultiSelect = false;
            dgvServices.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            colCategory.FillWeight = 19F;
            colService.FillWeight = 31F;
            colPrice.FillWeight = 13F;
            colDuration.FillWeight = 13F;
            colSessions.Visible = false;
            colStatus.FillWeight = 14F;
            colPrice.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            colPrice.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            colDuration.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colDuration.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colSessions.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colSessions.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colStatus.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colStatus.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgvServices.RowTemplate.Height = 27;

            Color selection = Color.FromArgb(0xEA, 0xDE, 0xC8);
            foreach (DataGridViewColumn column in dgvServices.Columns)
            {
                if (!column.Visible) continue;
                column.DefaultCellStyle.SelectionBackColor = selection;
                column.DefaultCellStyle.SelectionForeColor = Theme.TextDark;
            }

            dgvServices.ScrollBars = ScrollBars.None;
            AlignServiceFilters();
            RepositionServiceActions();
            pnlToolbar.Resize -= pnlToolbar_ResizeClean;
            pnlToolbar.Resize += pnlToolbar_ResizeClean;
        }

        private void BuildOverview()
        {
            if (_overview != null) return;
            _overview = new MaintenanceOverview("Service Overview", "Select a service on the left; use Edit to modify its details.");
            _serviceName = _overview.AddValue("Service");
            _serviceCategory = _overview.AddValue("Category");
            _servicePrice = _overview.AddValue("Price");
            _serviceDuration = _overview.AddValue("Duration");
            _serviceStatus = _overview.AddValue("Status");
            _overviewEdit = _overview.AddAction("Edit Service", delegate { btnEdit_Click(this, EventArgs.Empty); }, true);
            _overviewArchive = _overview.AddAction("Archive", delegate { btnArchive_Click(this, EventArgs.Empty); }, false);

            // Reuse the existing list/pager and toolbar; only their presentation is moved.
            Controls.Remove(pnlGrid);
            Controls.Remove(pnlToolbar);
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
            if (_paginationPanel != null)
            {
                Controls.Remove(_paginationPanel);
                _paginationPanel.Dock = DockStyle.Fill;
                _paginationPanel.Margin = Padding.Empty;
                _listColumn.Controls.Add(_paginationPanel, 0, 1);
            }
            shell.Controls.Add(MaintenanceOverview.TwoPane(_listColumn, _overview, 56F), 0, 1);
            dgvServices.ScrollBars = ScrollBars.None;
            btnEdit.Visible = false;
            btnArchive.Visible = false;
            _overview.HideActionRow();
            _toolbarActions = MaintenanceActionLayout.Attach(pnlToolbar, btnAdd, _overviewEdit, _overviewArchive);
            RepositionServiceActions();
        }

        private void UpdateOverview()
        {
            if (_overview == null) return;
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvServices);
            bool selected = row != null;
            _overviewEdit.Enabled = selected && Session.IsAdmin;
            _overviewArchive.Enabled = selected && Session.IsAdmin;
            _serviceName.Text = selected ? Convert.ToString(row.Cells["colService"].Value) : "Select a service";
            _serviceCategory.Text = selected ? Convert.ToString(row.Cells["colCategory"].Value) : "—";
            _servicePrice.Text = selected ? "₱" + Db.Get<decimal>(row.Cells["colPrice"].Value).ToString("N2") : "—";
            _serviceDuration.Text = selected ? Convert.ToString(row.Cells["colDuration"].Value) + " minutes" : "—";
            string status = selected ? Convert.ToString(row.Cells["colStatus"].Value) : "—";
            _serviceStatus.Text = status;
            _serviceStatus.ForeColor = selected ? Theme.StatusColor(status) : Theme.TextDark;
            _overviewArchive.Text = string.Equals(status, "Archived", StringComparison.OrdinalIgnoreCase) ? "Restore" : "Archive";
            if (_overviewArchive.Text == "Restore") Theme.StyleSuccessButton(_overviewArchive);
            else Theme.StyleDangerButton(_overviewArchive);
        }

        private void pnlToolbar_ResizeClean(object sender, EventArgs e)
        {
            AlignServiceFilters();
            RepositionServiceActions();
        }

        private void AlignServiceFilters()
        {
            // Use the same vertical baseline for all labels, textbox and dropdowns.
            int y = Math.Max(7, (pnlToolbar.ClientSize.Height - 29) / 2);
            int freeWidth = Math.Max(650, pnlToolbar.ClientSize.Width - 430);
            int searchWidth = 245;
            lblSearch.AutoSize = false;
            lblSearch.SetBounds(15, y, 55, 29);
            txtSearch.AutoSize = false;
            txtSearch.SetBounds(73, y, searchWidth, 29);
            lblCategory.AutoSize = false;
            int categoryX = 73 + searchWidth + 14;
            lblCategory.SetBounds(categoryX, y, 72, 29);
            cboCategory.SetBounds(categoryX + 75, y + 1, 134, 27);
            lblStatus.AutoSize = false;
            int statusX = categoryX + 75 + 134 + 12;
            lblStatus.SetBounds(statusX, y, 53, 29);
            cboStatus.SetBounds(statusX + 55, y + 1, 105, 27);
            txtSearch.BackColor = Theme.InputBack;
            txtSearch.BorderStyle = BorderStyle.FixedSingle;
        }

        private void RepositionServiceActions()
        {
            int right = pnlToolbar.ClientSize.Width - 16;
            if (_toolbarActions != null)
            {
                int left = _toolbarActions.Left - lblCount.Width - 12;
                lblCount.Visible = left > cboStatus.Right + 12;
                if (lblCount.Visible) lblCount.Left = left;
                return;
            }
            btnArchive.Left = right - btnArchive.Width;
            btnEdit.Left = btnArchive.Left - 8 - btnEdit.Width;
            btnAdd.Left = btnEdit.Left - 8 - btnAdd.Width;
            lblCount.Left = Math.Max(548, btnAdd.Left - lblCount.Width - 14);
        }

        /// <summary>Fills the category filter with "All categories" plus every category.</summary>
        private void FillCategories()
        {
            cboCategory.Items.Clear();
            cboCategory.Items.Add(new CategoryItem(0, "All categories"));

            try
            {
                DataTable table = ServiceRepository.GetCategories();
                foreach (DataRow row in table.Rows)
                {
                    cboCategory.Items.Add(new CategoryItem(
                        Db.Get<int>(row["category_id"]),
                        Db.Get<string>(row["category_name"])));
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            if (cboCategory.Items.Count > 0) cboCategory.SelectedIndex = 0;
        }

        /// <summary>
        /// Reloads the grid from the database. keepServiceId is selected again afterwards (0 = none),
        /// so the row the user just edited or archived stays highlighted.
        /// </summary>
        private void LoadGrid(int keepServiceId)
        {
            try
            {
                _serviceTable = ServiceRepository.GetServices(
                    txtSearch.Text, SelectedCategoryId(), SelectedStatus());
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            _currentPage = FindPageOfService(keepServiceId);
            if (_currentPage <= 0) _currentPage = 1;
            BindCurrentPage(keepServiceId);
        }


        private void EnsurePaginationControls()
        {
            if (_paginationPanel != null) return;

            _paginationPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                BackColor = Theme.Surface,
                Padding = new Padding(12, 7, 12, 7)
            };

            _btnPreviousPage = new Button { Text = "Previous", Width = 94, Height = 30 };
            _btnNextPage = new Button { Text = "Next", Width = 94, Height = 30 };
            _lblPage = new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9.5F),
                ForeColor = Theme.TextDark,
                TextAlign = ContentAlignment.MiddleCenter,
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
                BackColor = Color.Transparent,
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
            if (_updatingPage || _serviceTable == null || !IsHandleCreated) return;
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
            int count = _serviceTable == null ? 0 : _serviceTable.Rows.Count;
            return Math.Max(1, (count + PageSize - 1) / PageSize);
        }

        private int FindPageOfService(int serviceId)
        {
            if (_serviceTable == null || _serviceTable.Rows.Count == 0 || serviceId <= 0) return 1;
            for (int i = 0; i < _serviceTable.Rows.Count; i++)
            {
                if (Db.Get<int>(_serviceTable.Rows[i]["service_id"]) == serviceId)
                    return (i / PageSize) + 1;
            }
            return 1;
        }

        private void BindCurrentPage(int keepServiceId)
        {
            _boundPageSize = PageSize;
            if (_serviceTable == null)
            {
                dgvServices.DataSource = null;
                UpdateCount();
                UpdatePagination();
                UpdateButtons();
                return;
            }

            int totalPages = TotalPages();
            if (_currentPage > totalPages) _currentPage = totalPages;
            if (_currentPage < 1) _currentPage = 1;

            DataTable page = _serviceTable.Clone();
            int start = (_currentPage - 1) * PageSize;
            int end = Math.Min(start + PageSize, _serviceTable.Rows.Count);
            for (int i = start; i < end; i++) page.ImportRow(_serviceTable.Rows[i]);
            dgvServices.DataSource = page;

            SelectService(keepServiceId);
            if (GridHelper.GetSelectedRow(dgvServices) == null && dgvServices.Rows.Count > 0)
            {
                dgvServices.Rows[0].Selected = true;
                foreach (DataGridViewCell cell in dgvServices.Rows[0].Cells)
                    if (cell.OwningColumn.Visible) { dgvServices.CurrentCell = cell; break; }
            }

            UpdateCount();
            UpdatePagination();
            UpdateButtons();
        }

        private void UpdatePagination()
        {
            if (_paginationPanel == null) return;
            int totalRows = _serviceTable == null ? 0 : _serviceTable.Rows.Count;
            int totalPages = TotalPages();
            _lblPage.Text = totalRows == 0 ? "Page 0 of 0" : "Page " + _currentPage + " of " + totalPages;
            _btnPreviousPage.Enabled = _currentPage > 1;
            _btnNextPage.Enabled = _currentPage < totalPages;
            _paginationPanel.Visible = true;
            if (_listColumn != null)
            {
                // The list always occupies the full height, like Staff Accounts.
                _listColumn.RowStyles[0].SizeType = SizeType.Percent;
                _listColumn.RowStyles[0].Height = 100F;
                _listColumn.RowStyles[1].SizeType = SizeType.Absolute;
                _listColumn.RowStyles[1].Height = 48F;
            }
        }

        private int SelectedCategoryId()
        {
            CategoryItem item = cboCategory.SelectedItem as CategoryItem;
            return item == null ? 0 : item.Id;
        }

        private string SelectedStatus()
        {
            return cboStatus.SelectedItem == null ? "All" : cboStatus.SelectedItem.ToString();
        }

        private void SelectService(int serviceId)
        {
            dgvServices.ClearSelection();
            // Selecting through the helper keeps the current cell on a VISIBLE column - setting it to
            // the hidden id column (Cells[0]) throws InvalidOperationException.
            GridHelper.SelectRowById(dgvServices, "colServiceId", serviceId);
        }

        private void UpdateCount()
        {
            int total = _serviceTable == null ? dgvServices.Rows.Count : _serviceTable.Rows.Count;
            lblCount.Text = total + (total == 1 ? " service" : " services");
        }

        /// <summary>Enables Edit / Archive only when a row is selected, and flips Archive to Restore for archived rows.</summary>
        private void UpdateButtons()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvServices);
            bool hasRow = row != null;

            bool archived = hasRow && string.Equals(
                Db.Get<string>(row.Cells["colStatus"].Value), "Archived", StringComparison.OrdinalIgnoreCase);

            btnEdit.Enabled = hasRow;
            btnArchive.Enabled = hasRow;
            btnArchive.Text = archived ? "Restore" : "Archive";
            if (archived) Theme.StyleSuccessButton(btnArchive);
            else Theme.StyleDangerButton(btnArchive);
            UpdateOverview();
        }

        private int CurrentServiceId()
        {
            return GridHelper.GetSelectedId(dgvServices, "colServiceId");
        }

        private string CurrentServiceName()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvServices);
            if (row == null) return string.Empty;
            return Db.Get<string>(row.Cells["colService"].Value);
        }

        private void btnAdd_Click(object sender, EventArgs e)
        {
            using (ServiceEditForm form = new ServiceEditForm())
            {
                form.EditId = 0;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                // The new service is the one the user should see, so the grid selects it.
                LoadGrid(form.SavedServiceId);
            }
        }

        private void btnEdit_Click(object sender, EventArgs e)
        {
            int serviceId = CurrentServiceId();
            if (serviceId <= 0) return;

            using (ServiceEditForm form = new ServiceEditForm())
            {
                form.EditId = serviceId;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                LoadGrid(form.SavedServiceId);
            }
        }

        private void btnArchive_Click(object sender, EventArgs e)
        {
            int serviceId = CurrentServiceId();
            if (serviceId <= 0) return;

            string name = CurrentServiceName();
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvServices);
            string status = Db.Get<string>(row.Cells["colStatus"].Value);
            bool archived = string.Equals(status, "Archived", StringComparison.OrdinalIgnoreCase);

            string newStatus = archived ? "Active" : "Archived";
            string question = archived
                ? "Restore '" + name + "' and make it bookable again?"
                : "Archive '" + name + "'? It will no longer be offered for booking.";

            if (!Messages.Confirm(question)) return;

            try
            {
                ServiceRepository.SetStatus(serviceId, newStatus);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            ActivityRepository.Log(Session.UserId, archived ? "Restore" : "Archive", "Services", name);
            LoadGrid(serviceId);
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            LoadGrid(CurrentServiceId());
        }

        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            LoadGrid(0);
        }

        private void cboCategory_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            LoadGrid(0);
        }

        private void cboStatus_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            LoadGrid(0);
        }

        private void dgvServices_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            int serviceId = CurrentServiceId();
            if (serviceId <= 0) return;

            using (ServiceDetailsForm form = new ServiceDetailsForm { ServiceId = serviceId })
            {
                form.ShowDialog(FindForm());
            }
        }

        private void dgvServices_SelectionChanged(object sender, EventArgs e)
        {
            UpdateButtons();
        }

        private void dgvServices_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            string column = dgvServices.Columns[e.ColumnIndex].Name;

            if (column == "colStatus")
            {
                // Status colors come from Theme so every screen uses the same green / red / gray.
                // A selected row keeps white text on its highlight, so the status color would be unreadable.
                e.CellStyle.ForeColor = Theme.StatusColor(e.Value.ToString());
                e.CellStyle.SelectionForeColor = Theme.TextDark;
            }
            else if (column == "colDuration")
            {
                // "60 min" reads better than a bare number in the Duration column.
                e.Value = e.Value + " min";
                e.FormattingApplied = true;
            }
        }
    }
}
