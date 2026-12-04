using System;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    /// <summary>Personal staff accounts with an inline read-only profile and separate credential reset.</summary>
    public class ucStaffManagement : UserControl
    {
        private TextBox txtSearch;
        private ComboBox cboStatus;
        private DataGridView grid;
        private Label lblCount;
        private Button btnAdd, btnEdit, btnToggle, btnResetPassword;
        private Label lblProfileTitle, lblProfileHint;
        private Label lblName, lblUsername, lblType, lblSpecialties, lblContact, lblState;

        public ucStaffManagement()
        {
            BuildUi();
            Load += ucStaffManagement_Load;
        }

        private void BuildUi()
        {
            BackColor = Theme.AppBack;
            Dock = DockStyle.Fill;
            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                Padding = new Padding(5, 0, 5, 9), Margin = Padding.Empty
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(root);

            // Keep Search, Status and the action strip on one common centre line.
            // The former auto-sized TableLayoutPanel pushed the captions below the inputs.
            Panel toolbar = new Panel
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty,
                BackColor = Theme.Surface
            };
            root.Controls.Add(toolbar, 0, 0);
            Label searchCaption = Caption("Search");
            searchCaption.AutoSize = false;
            searchCaption.Dock = DockStyle.None;
            searchCaption.TextAlign = ContentAlignment.MiddleLeft;
            toolbar.Controls.Add(searchCaption);
            txtSearch = new TextBox
            {
                AutoSize = false, Height = 29,
                Font = new Font("Segoe UI", 10F),
                BackColor = Theme.InputBack,
                BorderStyle = BorderStyle.FixedSingle
            };
            txtSearch.TextChanged += delegate { LoadGrid(0); };
            toolbar.Controls.Add(txtSearch);
            Label statusCaption = Caption("Status");
            statusCaption.AutoSize = false;
            statusCaption.Dock = DockStyle.None;
            statusCaption.TextAlign = ContentAlignment.MiddleLeft;
            toolbar.Controls.Add(statusCaption);
            cboStatus = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 9.5F),
                BackColor = Theme.InputBack
            };
            cboStatus.Items.AddRange(new object[] { "All", "Active", "Inactive" });
            cboStatus.SelectedIndex = 1;
            cboStatus.SelectedIndexChanged += delegate { LoadGrid(0); };
            toolbar.Controls.Add(cboStatus);
            lblCount = new Label
            {
                AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Theme.TextMuted, Font = new Font("Segoe UI", 9F)
            };
            toolbar.Controls.Add(lblCount);
            Action alignStaffFilters = delegate
            {
                int centre = toolbar.ClientSize.Height / 2;
                int actionStart = Math.Max(510, toolbar.ClientSize.Width - 570);
                int searchWidth = 245;
                searchCaption.SetBounds(15, centre - 15, 55, 30);
                txtSearch.SetBounds(73, centre - 15, searchWidth, 29);
                int statusStart = 73 + searchWidth + 15;
                statusCaption.SetBounds(statusStart, centre - 15, 57, 30);
                cboStatus.SetBounds(statusStart + 58, centre - 14, 118, 27);
                int countLeft = statusStart + 185;
                int countRight = toolbar.ClientSize.Width - 580;
                lblCount.Visible = countRight - countLeft > 60;
                if (lblCount.Visible)
                    lblCount.SetBounds(countLeft, centre - 15, countRight - countLeft, 30);
            };
            toolbar.Resize += delegate { alignStaffFilters(); };
            alignStaffFilters();
            btnAdd = ToolbarButton("+ Add Staff");
            btnAdd.Click += delegate { AddStaff(); };
            // Action strip is inserted after the overview buttons are created.

            TableLayoutPanel workspace = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = Padding.Empty, BackColor = Theme.AppBack
            };
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56F));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));
            root.Controls.Add(workspace, 0, 1);

            Panel listPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface,
                BorderStyle = BorderStyle.FixedSingle, Padding = Padding.Empty,
                Margin = new Padding(0, 0, 7, 0) };
            grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, ReadOnly = true,
                MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false, AllowUserToResizeRows = false };
            grid.RowTemplate.Height = 34;
            grid.Columns.Add(TextCol("full_name", "Staff Member", 48));
            grid.Columns.Add(TextCol("username", "Username", 32));
            DataGridViewTextBoxColumn staffStatusColumn = TextCol("status", "Status", 20);
            staffStatusColumn.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            staffStatusColumn.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.Columns.Add(staffStatusColumn);
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "user_id", DataPropertyName = "user_id", Visible = false });
            grid.SelectionChanged += delegate { UpdateDetails(); };
            listPanel.Controls.Add(grid);
            workspace.Controls.Add(MaintenanceOverview.ListWithFooter(listPanel), 0, 0);

            // One shared inspector for all File Maintenance master records. This
            // prevents the staff panel from drifting visually from Services and Promos.
            MaintenanceOverview overview = new MaintenanceOverview("Staff Overview",
                "Select a staff member to review their account and manage access.");
            overview.Margin = new Padding(7, 0, 0, 0);
            workspace.Controls.Add(overview, 1, 0);
            lblProfileTitle = overview.TitleLabel;
            lblProfileHint = overview.Subtitle;

            btnEdit = overview.AddAction("Edit Details", delegate { EditSelected(); }, true);
            btnResetPassword = overview.AddAction("Reset Password", delegate { ResetSelectedPassword(); }, false);
            btnToggle = overview.AddAction("Deactivate", delegate { ToggleSelected(); }, false);
            btnEdit.Width = 119;
            btnResetPassword.Width = 150;
            btnToggle.Width = 119;

            lblName = overview.AddValue("Full Name");
            lblUsername = overview.AddValue("Login Username");
            lblState = overview.AddValue("Account Status");
            lblType = overview.AddValue("Staff Type");
            lblSpecialties = overview.AddValue("Specializations");
            lblContact = overview.AddValue("Contact Number");
            overview.HideActionRow();
            Panel actionHost = new Panel
            {
                Dock = DockStyle.Right, Width = 565,
                Margin = Padding.Empty, BackColor = Theme.Surface
            };
            toolbar.Controls.Add(actionHost);
            actionHost.BringToFront();
            MaintenanceActionLayout.Attach(actionHost, btnAdd, btnEdit, btnResetPassword, btnToggle);
            alignStaffFilters();
            ClearDetails();
        }

        private static Label Caption(string text)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI Semibold", 9.5F), ForeColor = Theme.TextDark };
        }
        private static Button ToolbarButton(string text)
        {
            return new Button { Text = text, Dock = DockStyle.Fill,
                MinimumSize = new Size(0, 34), Margin = new Padding(3, 4, 3, 4),
                Font = new Font("Segoe UI Semibold", 9.5F), AutoEllipsis = true };
        }
        private static DataGridViewTextBoxColumn TextCol(string data, string label, float weight)
        {
            return new DataGridViewTextBoxColumn { Name = data, DataPropertyName = data,
                HeaderText = label, FillWeight = weight, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill };
        }
        private void ucStaffManagement_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;
            if (!Session.IsAdmin) { Enabled = false; Messages.Warn("Only an Admin can manage staff profiles."); return; }
            Theme.StyleGrid(grid);
            Theme.StyleInputs(this);
            Theme.StylePrimaryButton(btnAdd);
            Theme.StylePrimaryButton(btnEdit);
            Theme.StyleDangerButton(btnToggle);
            Theme.StyleSecondaryButton(btnResetPassword);
            LoadGrid(0);
        }
        private int SelectedId() { return GridHelper.GetSelectedId(grid, "user_id"); }
        private string SelectedStatus()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(grid);
            return row == null ? "" : Convert.ToString(row.Cells["status"].Value) ?? "";
        }
        private string SelectedName()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(grid);
            return row == null ? "" : Convert.ToString(row.Cells["full_name"].Value) ?? "";
        }
        private void LoadGrid(int keepId)
        {
            if (txtSearch == null || cboStatus == null || grid == null) return;
            try
            {
                string status = Convert.ToString(cboStatus.SelectedItem) ?? "All";
                grid.DataSource = UserRepository.GetStaffManagementUsers(txtSearch.Text, status);
                lblCount.Text = grid.Rows.Count + (grid.Rows.Count == 1 ? " staff profile" : " staff profiles");
                grid.ClearSelection();
                GridHelper.SelectRowById(grid, "user_id", keepId);
                UpdateDetails();
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }
        private void ClearDetails()
        {
            if (lblName == null) return;
            foreach (Label item in new[] { lblName, lblUsername, lblType,
                lblSpecialties, lblContact, lblState }) item.Text = "—";
            lblProfileTitle.Text = "Staff Overview";
            lblProfileHint.Text = "Select a staff member to review their account and manage access.";
            if (lblState != null) lblState.ForeColor = Theme.TextDark;
            if (btnResetPassword != null) btnResetPassword.Enabled = false;
        }
        private void UpdateDetails()
        {
            if (btnEdit == null || lblName == null) return;
            int id = SelectedId();
            btnEdit.Enabled = id > 0;
            btnToggle.Enabled = id > 0;
            btnResetPassword.Enabled = id > 0;
            bool active = string.Equals(SelectedStatus(), "Active", StringComparison.OrdinalIgnoreCase);
            btnToggle.Text = active ? "Deactivate" : "Reactivate";
            if (active) Theme.StyleDangerButton(btnToggle);
            else Theme.StyleSuccessButton(btnToggle);
            if (id <= 0) { ClearDetails(); return; }
            try
            {
                DataRow info = UserRepository.GetById(id);
                if (info == null) { ClearDetails(); return; }
                lblName.Text = Db.Get<string>(info["full_name"]);
                lblUsername.Text = Db.Get<string>(info["username"]);
                bool provider = Db.Get<bool>(info["is_technician"]);
                lblType.Text = provider ? "Service Provider" : "Front Desk";
                lblContact.Text = Db.Get<string>(info["contact_number"]);
                if (string.IsNullOrWhiteSpace(lblContact.Text)) lblContact.Text = "Not provided";
                lblState.Text = SelectedStatus();
                lblState.ForeColor = string.Equals(lblState.Text, "Active", StringComparison.OrdinalIgnoreCase)
                    ? Theme.Success : Theme.Danger;
                DataTable assigned = UserRepository.GetStaffSpecialties(id);
                string specializations = string.Join(", ", assigned.Rows.Cast<DataRow>()
                    .Select(row => Convert.ToString(row["specialty"])).ToArray());
                lblSpecialties.Text = provider ? (specializations.Length > 0 ? specializations :
                    Db.Get<string>(info["specialty"], "Not assigned")) : "Not required";
                lblProfileTitle.Text = "Staff Overview";
                lblProfileHint.Text = "Changes to account details and passwords are managed separately.";
            }
            catch (Exception ex) { ClearDetails(); Messages.DbError(ex); }
        }
        private void AddStaff()
        {
            using (TechnicianEditForm form = new TechnicianEditForm())
                if (form.ShowDialog(FindForm()) == DialogResult.OK) LoadGrid(form.SavedUserId);
        }
        private void EditSelected()
        {
            int id = SelectedId();
            if (id <= 0) return;
            using (TechnicianEditForm form = new TechnicianEditForm { EditId = id })
                if (form.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    LoadGrid(id);
                    Messages.Info("Staff profile changes have been saved. Passwords are changed using Reset Password.");
                }
        }
        private void ToggleSelected()
        {
            int id = SelectedId();
            if (id <= 0) return;
            bool active = string.Equals(SelectedStatus(), "Active", StringComparison.OrdinalIgnoreCase);
            string next = active ? "Inactive" : "Active";
            if (!Messages.Confirm("Are you sure you want to " + (active ? "deactivate " : "reactivate ") + SelectedName() + "?")) return;
            try
            {
                UserRepository.SetStaffAccountStatus(id, next);
                ActivityRepository.Log(Session.UserId, active ? "Deactivate" : "Reactivate", "Staff Management", SelectedName());
                LoadGrid(id);
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }
        private void ResetSelectedPassword()
        {
            int id = SelectedId();
            if (id <= 0) return;
            string person = SelectedName();
            using (Form dialog = new Form { Text = "Reset Staff Password | Little Erese's",
                ClientSize = new Size(465, 295), MinimumSize = new Size(460, 295),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false,
                MinimizeBox = false, StartPosition = FormStartPosition.CenterParent,
                BackColor = Theme.AppBack, Font = new Font("Segoe UI", 10F) })
            {
                Label heading = new Label { Text = "Reset password", Dock = DockStyle.Top,
                    Height = 65, BackColor = Color.FromArgb(77, 49, 34), ForeColor = Color.White,
                    Font = new Font("Segoe UI Semibold", 19F), Padding = new Padding(22, 12, 0, 0) };
                dialog.Controls.Add(heading);
                Label description = new Label { Text = "Account: " + person,
                    Location = new Point(25, 78), Size = new Size(412, 26),
                    ForeColor = Theme.TextMuted };
                dialog.Controls.Add(description);
                Label newLabel = new Label { Text = "New password *", Location = new Point(25, 112), Width = 180 };
                Label confirmLabel = new Label { Text = "Confirm password *", Location = new Point(238, 112), Width = 180 };
                dialog.Controls.Add(newLabel); dialog.Controls.Add(confirmLabel);
                TextBox newPassword = new TextBox { Location = new Point(25, 139), Width = 194,
                    UseSystemPasswordChar = true };
                TextBox confirmPassword = new TextBox { Location = new Point(238, 139), Width = 195,
                    UseSystemPasswordChar = true };
                dialog.Controls.Add(newPassword); dialog.Controls.Add(confirmPassword);
                Label hint = new Label { Text = "At least 8 characters with a letter and number.",
                    Location = new Point(25, 184), Size = new Size(410, 25), ForeColor = Theme.TextMuted };
                dialog.Controls.Add(hint);
                Button cancel = new Button { Text = "Cancel", Location = new Point(216, 235),
                    Size = new Size(95, 39), DialogResult = DialogResult.Cancel };
                Button save = new Button { Text = "Save Password", Location = new Point(320, 235),
                    Size = new Size(114, 39) };
                Theme.StyleSecondaryButton(cancel); Theme.StylePrimaryButton(save);
                dialog.Controls.Add(cancel); dialog.Controls.Add(save);
                dialog.AcceptButton = save; dialog.CancelButton = cancel;
                save.Click += delegate
                {
                    if (!Validators.IsValidPassword(newPassword.Text))
                    { Messages.Warn("Use at least 8 characters with a letter and a number."); return; }
                    if (!string.Equals(newPassword.Text, confirmPassword.Text, StringComparison.Ordinal))
                    { Messages.Warn("Password confirmation does not match."); return; }
                    try
                    {
                        if (!Messages.Confirm("Reset the password for " + person + "? The previous password and recovery key will no longer work.")) return;
                        UserRepository.ResetManagedStaffPassword(id, newPassword.Text);
                        ActivityRepository.Log(Session.UserId, "Reset Password", "Staff Management", "Password reset for staff account #" + id);
                        dialog.DialogResult = DialogResult.OK;
                        dialog.Close();
                    }
                    catch (Exception ex) { Messages.DbError(ex); }
                };
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    LoadGrid(id);
                    Messages.Info("Password updated successfully for " + person + "." + Environment.NewLine +
                        "The staff member can now sign in with the new password. A new recovery key will be issued at sign-in.");
                }
            }
        }
    }
}
