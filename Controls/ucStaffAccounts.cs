using System;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    public partial class ucStaffAccounts : UserControl
    {
        // True while the screen fills its own controls, so the filter events do not reload twice.
        private bool _loading;

        public ucStaffAccounts()
        {
            InitializeComponent();
        }

        private void ucStaffAccounts_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            // Managing other people's accounts is an Admin job. MainForm already hides this page
            // for a Staff user; this is the second check the rules ask for.
            if (!Session.IsAdmin)
            {
                btnAdd.Visible = false;
                btnEdit.Visible = false;
                btnToggleStatus.Visible = false;
                btnResetPassword.Visible = false;
                btnRefresh.Visible = false;
                txtSearch.Enabled = false;
                cboStatus.Enabled = false;
                lblCount.Text = "0 login accounts";

                Messages.Warn("Only an Admin can manage staff accounts.");
                return;
            }

            Theme.StyleGrid(dgvStaff);
            Theme.StylePrimaryButton(btnAdd);
            Theme.StyleSecondaryButton(btnEdit);
            Theme.StyleDangerButton(btnToggleStatus);

            // Login Accounts only manages the two shared credentials. Passwords can still be
            // changed from Edit/Settings, so separate Reset Password and Refresh actions are redundant.
            btnResetPassword.Visible = false;
            btnRefresh.Visible = false;
            colContact.Visible = false;
            btnAdd.Text = "Add Account";
            ApplyStaffManagementSizing();
            ApplyCompactToolbarLayout();
            Theme.StyleInputs(this);

            _loading = true;
            try
            {
                cboStatus.SelectedIndex = 0; // "All" - an Admin wants to see everyone, including inactive
            }
            finally
            {
                _loading = false;
            }

            LoadGrid(0);
        }

        /// <summary>
        /// Reloads the grid from the database. keepUserId is selected again afterwards (0 = none),
        /// so the row the Admin just saved stays highlighted.
        /// </summary>
        private void LoadGrid(int keepUserId)
        {
            try
            {
                dgvStaff.DataSource = UserRepository.GetUsers(txtSearch.Text, SelectedStatus());
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            SelectUser(keepUserId);
            UpdateCount();
            UpdateButtons();
        }

        private string SelectedStatus()
        {
            return cboStatus.SelectedItem == null ? "All" : cboStatus.SelectedItem.ToString();
        }

        private void SelectUser(int userId)
        {
            dgvStaff.ClearSelection();
            // Selecting through the helper keeps the current cell on a VISIBLE column - setting it to
            // the hidden id column (Cells[0]) throws InvalidOperationException.
            GridHelper.SelectRowById(dgvStaff, "colUserId", userId);
        }

        private void UpdateCount()
        {
            int count = dgvStaff.Rows.Count;
            lblCount.Text = count + (count == 1 ? " login account" : " login accounts");
            // Keep Add Account interactive. The repository still enforces the one-Admin/one-Staff rule
            // when Save is clicked, so the button itself never appears broken or unresponsive.
            btnAdd.Enabled = true;
        }

        /// <summary>
        /// Enables Edit / Deactivate / Reset only when a row is selected, and makes the danger
        /// button say what it will do to the selected account.
        /// </summary>
        private void UpdateButtons()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvStaff);
            bool hasRow = row != null;

            bool inactive = hasRow && string.Equals(
                Db.Get<string>(row.Cells["colStatus"].Value), "Inactive", StringComparison.OrdinalIgnoreCase);

            btnEdit.Enabled = hasRow;
            btnToggleStatus.Enabled = hasRow;
            btnToggleStatus.Text = inactive ? "Activate" : "Deactivate";
        }

        private void ApplyStaffManagementSizing()
        {
            // Rebuild the page with the exact same two-row structure as Staff Management.
            // This removes the remaining Designer-panel offsets that made the two pages look different.
            SuspendLayout();

            BackColor = Theme.AppBack;
            Dock = DockStyle.Fill;

            Controls.Clear();

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Margin = Padding.Empty;
            root.Padding = new Padding(16, 14, 16, 16);
            root.ColumnCount = 1;
            root.RowCount = 2;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(root);

            TableLayoutPanel toolbar = CreateMatchingToolbar();
            root.Controls.Add(toolbar, 0, 0);

            dgvStaff.Parent = root;
            dgvStaff.Dock = DockStyle.Fill;
            dgvStaff.Margin = Padding.Empty;
            dgvStaff.BorderStyle = BorderStyle.FixedSingle;
            root.Controls.Add(dgvStaff, 0, 1);

            ResumeLayout(true);
        }

        private TableLayoutPanel CreateMatchingToolbar()
        {
            TableLayoutPanel toolbar = new TableLayoutPanel();
            toolbar.Dock = DockStyle.Fill;
            toolbar.Margin = Padding.Empty;
            toolbar.Padding = Padding.Empty;
            toolbar.BackColor = Theme.AppBack;
            toolbar.ColumnCount = 8;
            toolbar.RowCount = 1;
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));

            lblSearch.AutoSize = false;
            lblSearch.Dock = DockStyle.Fill;
            lblSearch.Margin = Padding.Empty;
            lblSearch.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            lblSearch.Font = new System.Drawing.Font("Segoe UI Semibold", 9.5F);
            lblSearch.ForeColor = Theme.TextDark;
            toolbar.Controls.Add(lblSearch, 0, 0);

            txtSearch.Dock = DockStyle.Fill;
            txtSearch.AutoSize = false;
            txtSearch.Margin = new Padding(0, 12, 12, 12);
            txtSearch.Font = new System.Drawing.Font("Segoe UI", 9.5F);
            toolbar.Controls.Add(txtSearch, 1, 0);

            lblStatus.AutoSize = false;
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.Margin = Padding.Empty;
            lblStatus.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            lblStatus.Font = new System.Drawing.Font("Segoe UI Semibold", 9.5F);
            lblStatus.ForeColor = Theme.TextDark;
            toolbar.Controls.Add(lblStatus, 2, 0);

            cboStatus.Dock = DockStyle.Fill;
            cboStatus.Margin = new Padding(0, 12, 12, 12);
            cboStatus.Font = new System.Drawing.Font("Segoe UI", 9.5F);
            toolbar.Controls.Add(cboStatus, 3, 0);

            lblCount.AutoSize = false;
            lblCount.Dock = DockStyle.Fill;
            lblCount.Margin = new Padding(0, 0, 8, 0);
            lblCount.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            lblCount.Font = new System.Drawing.Font("Segoe UI", 9F);
            lblCount.ForeColor = Theme.TextMuted;
            toolbar.Controls.Add(lblCount, 4, 0);

            btnAdd.Dock = DockStyle.Fill;
            btnAdd.Margin = new Padding(4, 7, 4, 7);
            toolbar.Controls.Add(btnAdd, 5, 0);

            btnEdit.Dock = DockStyle.Fill;
            btnEdit.Margin = new Padding(4, 7, 4, 7);
            toolbar.Controls.Add(btnEdit, 6, 0);

            btnToggleStatus.Dock = DockStyle.Fill;
            btnToggleStatus.Margin = new Padding(4, 7, 0, 7);
            toolbar.Controls.Add(btnToggleStatus, 7, 0);

            return toolbar;
        }

        private void ApplyCompactToolbarLayout()
        {
            // Use the same table proportions as Staff Management for the remaining columns.
            colFullName.FillWeight = 30F;
            colUsername.FillWeight = 24F;
            colRole.FillWeight = 14F;
            colStatus.FillWeight = 14F;
            colCreated.FillWeight = 18F;

            dgvStaff.BorderStyle = BorderStyle.FixedSingle;
            dgvStaff.Dock = DockStyle.Fill;
        }

        private int CurrentUserId()
        {
            return GridHelper.GetSelectedId(dgvStaff, "colUserId");
        }

        private string CurrentFullName()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvStaff);
            if (row == null) return string.Empty;
            return Db.Get<string>(row.Cells["colFullName"].Value);
        }

        private string CurrentStatus()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvStaff);
            if (row == null) return string.Empty;
            return Db.Get<string>(row.Cells["colStatus"].Value);
        }

        private void btnAdd_Click(object sender, EventArgs e)
        {
            using (StaffEditForm form = new StaffEditForm())
            {
                form.EditId = 0;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                // The new account is the one the Admin should see, so the grid selects it.
                LoadGrid(form.SavedUserId);
            }
        }

        private void btnEdit_Click(object sender, EventArgs e)
        {
            int userId = CurrentUserId();
            if (userId <= 0) return;

            using (StaffEditForm form = new StaffEditForm())
            {
                form.EditId = userId;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                LoadGrid(form.SavedUserId);
            }
        }

        private void btnResetPassword_Click(object sender, EventArgs e)
        {
            int userId = CurrentUserId();
            if (userId <= 0) return;

            using (StaffEditForm form = new StaffEditForm())
            {
                form.EditId = userId;
                form.PasswordOnly = true; // only the two password boxes stay usable
                if (form.ShowDialog(this) != DialogResult.OK) return;

                LoadGrid(form.SavedUserId);
            }
        }

        private void btnToggleStatus_Click(object sender, EventArgs e)
        {
            int userId = CurrentUserId();
            if (userId <= 0) return;

            string name = CurrentFullName();
            bool inactive = string.Equals(CurrentStatus(), "Inactive", StringComparison.OrdinalIgnoreCase);
            string newStatus = inactive ? "Active" : "Inactive";

            string question = inactive
                ? "Activate '" + name + "'? They will be able to sign in again."
                : "Deactivate '" + name + "'? They will no longer be able to sign in.";
            if (!Messages.Confirm(question)) return;

            try
            {
                UserRepository.SetStatus(userId, newStatus);
            }
            catch (InvalidOperationException ex)
            {
                // Business rule (own account / last active Admin): the message is already friendly.
                Messages.Warn(ex.Message);
                return;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            ActivityRepository.Log(Session.UserId, inactive ? "Activate" : "Deactivate",
                "Login Accounts", name);

            LoadGrid(userId);
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            LoadGrid(CurrentUserId());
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

        private void dgvStaff_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            DataGridViewRow row = dgvStaff.Rows[e.RowIndex];
            int userId = GridHelper.GetRowId(dgvStaff, row, "colUserId");
            if (userId <= 0) return;

            using (StaffEditForm form = new StaffEditForm { EditId = userId, ViewOnly = true })
            {
                form.ShowDialog(this);
            }
        }

        private void dgvStaff_SelectionChanged(object sender, EventArgs e)
        {
            UpdateButtons();
        }

        private void dgvStaff_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            if (dgvStaff.Columns[e.ColumnIndex].Name == "colStatus")
            {
                // Status colors come from Theme so every screen uses the same green / red.
                // A selected row keeps white text on its highlight, so the status color would be unreadable.
                e.CellStyle.ForeColor = Theme.StatusColor(e.Value.ToString());
                e.CellStyle.SelectionForeColor = System.Drawing.Color.White;
            }
        }
    }
}
