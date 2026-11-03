using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    public class ucStaffManagement : UserControl
    {
        private TextBox txtSearch;
        private ComboBox cboStatus;
        private DataGridView grid;
        private Label lblCount;
        private Button btnAdd;
        private Button btnEdit;
        private Button btnToggle;

        public ucStaffManagement()
        {
            BuildUi();
            Load += ucStaffManagement_Load;
        }

        private void BuildUi()
        {
            BackColor = Theme.AppBack;
            Dock = DockStyle.Fill;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Margin = Padding.Empty;
            root.Padding = new Padding(16, 14, 16, 16);
            root.ColumnCount = 1;
            root.RowCount = 2;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(root);

            TableLayoutPanel toolbar = new TableLayoutPanel();
            toolbar.Dock = DockStyle.Fill;
            toolbar.Margin = Padding.Empty;
            toolbar.Padding = Padding.Empty;
            toolbar.BackColor = Theme.AppBack;
            toolbar.ColumnCount = 8;
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            root.Controls.Add(toolbar, 0, 0);

            toolbar.Controls.Add(LabelFor("Search"), 0, 0);
            txtSearch = new TextBox { Dock = DockStyle.Fill, AutoSize = false, Margin = new Padding(0, 12, 12, 12), Font = new Font("Segoe UI", 9.5F), BackColor = Theme.InputBack, ForeColor = Theme.TextDark, BorderStyle = BorderStyle.FixedSingle };
            txtSearch.TextChanged += delegate { LoadGrid(0); };
            toolbar.Controls.Add(txtSearch, 1, 0);
            toolbar.Controls.Add(LabelFor("Status"), 2, 0);
            cboStatus = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 12, 12, 12), Font = new Font("Segoe UI", 9.5F), BackColor = Theme.InputBack, ForeColor = Theme.TextDark, FlatStyle = FlatStyle.Flat };
            cboStatus.Items.AddRange(new object[] { "All", "Active", "Inactive" });
            cboStatus.SelectedIndex = 0;
            cboStatus.SelectedIndexChanged += delegate { LoadGrid(0); };
            toolbar.Controls.Add(cboStatus, 3, 0);

            lblCount = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.TextMuted, Font = new Font("Segoe UI", 9F) };
            toolbar.Controls.Add(lblCount, 4, 0);
            btnAdd = new Button { Text = "Add Staff", Dock = DockStyle.Fill, Margin = new Padding(4, 7, 4, 7) };
            btnEdit = new Button { Text = "Edit", Dock = DockStyle.Fill, Margin = new Padding(4, 7, 4, 7) };
            btnToggle = new Button { Text = "Deactivate", Dock = DockStyle.Fill, Margin = new Padding(4, 7, 0, 7) };
            btnAdd.Click += btnAdd_Click;
            btnEdit.Click += btnEdit_Click;
            btnToggle.Click += btnToggle_Click;
            toolbar.Controls.Add(btnAdd, 5, 0);
            toolbar.Controls.Add(btnEdit, 6, 0);
            toolbar.Controls.Add(btnToggle, 7, 0);

            grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.Margin = Padding.Empty;
            grid.AutoGenerateColumns = false;
            grid.SelectionChanged += delegate { UpdateButtons(); };
            grid.CellDoubleClick += grid_CellDoubleClick;
            grid.Columns.Add(TextCol("full_name", "Full Name", 28));
            grid.Columns.Add(TextCol("specialty", "Specialty", 22));
            grid.Columns.Add(TextCol("contact_number", "Contact", 18));
            grid.Columns.Add(TextCol("status", "Status", 12));
            grid.Columns.Add(TextCol("created_at", "Created", 20));
            DataGridViewTextBoxColumn id = new DataGridViewTextBoxColumn();
            id.Name = "user_id";
            id.DataPropertyName = "user_id";
            id.Visible = false;
            grid.Columns.Add(id);
            root.Controls.Add(grid, 0, 1);
        }

        private static Label LabelFor(string text)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.TextDark, Font = new Font("Segoe UI Semibold", 9.5F) };
        }

        private static DataGridViewTextBoxColumn TextCol(string property, string header, float weight)
        {
            return new DataGridViewTextBoxColumn
            {
                DataPropertyName = property,
                Name = property,
                HeaderText = header,
                FillWeight = weight,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
            };
        }

        private void ucStaffManagement_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;
            if (!Session.IsAdmin)
            {
                Enabled = false;
                Messages.Warn("Only an Admin can manage staff profiles.");
                return;
            }
            Theme.StyleGrid(grid);
            Theme.StyleInputs(this);
            Theme.StylePrimaryButton(btnAdd);
            Theme.StyleSecondaryButton(btnEdit);
            Theme.StyleDangerButton(btnToggle);
            LoadGrid(0);
        }

        private void LoadGrid(int keepId)
        {
            if (!IsHandleCreated && !DesignTime.IsDesignMode) { }
            try
            {
                string status = cboStatus.SelectedItem == null ? "All" : cboStatus.SelectedItem.ToString();
                grid.DataSource = UserRepository.GetTechnicians(txtSearch.Text, status);
            }
            catch (Exception ex) { Messages.DbError(ex); return; }
            lblCount.Text = grid.Rows.Count + (grid.Rows.Count == 1 ? " staff profile" : " staff profiles");
            grid.ClearSelection();
            GridHelper.SelectRowById(grid, "user_id", keepId);
            UpdateButtons();
        }

        private int SelectedId()
        {
            return GridHelper.GetSelectedId(grid, "user_id");
        }

        private string SelectedStatus()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(grid);
            if (row == null) return string.Empty;
            object value = row.Cells["status"].Value;
            return Convert.ToString(value) ?? string.Empty;
        }

        private string SelectedName()
        {
            DataGridViewRow row = GridHelper.GetSelectedRow(grid);
            if (row == null) return string.Empty;
            return Convert.ToString(row.Cells["full_name"].Value) ?? string.Empty;
        }

        private void UpdateButtons()
        {
            bool selected = SelectedId() > 0;
            btnEdit.Enabled = selected;
            btnToggle.Enabled = selected;
            btnToggle.Text = string.Equals(SelectedStatus(), "Active", StringComparison.OrdinalIgnoreCase) ? "Deactivate" : "Reactivate";
        }


        private void grid_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count) return;
            DataGridViewRow row = grid.Rows[e.RowIndex];
            int id = GridHelper.GetRowId(grid, row, "user_id");
            if (id <= 0) return;
            using (TechnicianEditForm form = new TechnicianEditForm { EditId = id, ViewOnly = true })
            {
                form.ShowDialog(FindForm());
            }
        }

        private void btnAdd_Click(object sender, EventArgs e)
        {
            using (TechnicianEditForm form = new TechnicianEditForm())
            {
                if (form.ShowDialog(FindForm()) == DialogResult.OK) LoadGrid(form.SavedUserId);
            }
        }

        private void btnEdit_Click(object sender, EventArgs e) { EditSelected(); }

        private void EditSelected()
        {
            int id = SelectedId();
            if (id <= 0) return;
            using (TechnicianEditForm form = new TechnicianEditForm { EditId = id })
            {
                if (form.ShowDialog(FindForm()) == DialogResult.OK) LoadGrid(id);
            }
        }

        private void btnToggle_Click(object sender, EventArgs e)
        {
            int id = SelectedId();
            if (id <= 0) return;
            bool active = string.Equals(SelectedStatus(), "Active", StringComparison.OrdinalIgnoreCase);
            string next = active ? "Inactive" : "Active";
            string verb = active ? "deactivate" : "reactivate";
            if (!Messages.Confirm("Are you sure you want to " + verb + " " + SelectedName() + "?")) return;
            try
            {
                UserRepository.SetTechnicianStatus(id, next);
                ActivityRepository.Log(Session.UserId, active ? "Deactivate" : "Reactivate", "Staff Management", SelectedName());
                LoadGrid(id);
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }
    }
}
