using System;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>One entry point for creating and editing individually authenticated staff members.</summary>
    public sealed class TechnicianEditForm : Form
    {
        public int EditId { get; set; }
        public int SavedUserId { get; private set; }
        public bool PasswordChanged { get; private set; }
        public bool ViewOnly { get; set; }

        private readonly TextBox name = new TextBox();
        private readonly TextBox username = new TextBox();
        private readonly TextBox contact = new TextBox();
        private readonly TextBox password = new TextBox { UseSystemPasswordChar = true };
        private readonly TextBox confirm = new TextBox { UseSystemPasswordChar = true };
        private Panel passwordTile;
        private Panel confirmTile;
        private TableLayoutPanel staffFields;
        private readonly ComboBox staffType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckedListBox specialties = new CheckedListBox { CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle };
        private readonly Label specialtyHint = new Label();
        private readonly Button save = new Button { Text = "Save Staff", Width = 132, Height = 39 };
        private readonly Button cancel = new Button { Text = "Cancel", Width = 112, Height = 39, DialogResult = DialogResult.Cancel };
        private readonly ErrorProvider errors = new ErrorProvider { BlinkStyle = ErrorBlinkStyle.NeverBlink };
        private bool loading;

        public TechnicianEditForm()
        {
            Text = "Add Staff";
            ClientSize = new Size(700, 548);
            MinimumSize = new Size(680, 525);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 10F);
            BackColor = Theme.AppBack;
            errors.ContainerControl = this;
            BuildUi();
            staffType.SelectedIndexChanged += delegate { UpdateStaffType(); };
            save.Click += Save_Click;
            Load += TechnicianEditForm_Load;
            AcceptButton = save;
            CancelButton = cancel;
        }

        private static Control Caption(string text)
        {
            bool required = text.EndsWith(" *", StringComparison.Ordinal);
            FlowLayoutPanel panel = new FlowLayoutPanel { Dock = DockStyle.Fill,
                WrapContents = false, Padding = Padding.Empty, Margin = Padding.Empty };
            panel.Controls.Add(new Label { Text = required ? text.Substring(0, text.Length - 2) : text,
                AutoSize = true, ForeColor = Theme.TextMuted, Font = new Font("Segoe UI", 9F),
                Margin = new Padding(0, 3, 0, 0) });
            if (required) panel.Controls.Add(new Label { Text = "*", AutoSize = true,
                ForeColor = Color.Firebrick, Font = new Font("Segoe UI Semibold", 9F),
                Margin = new Padding(2, 2, 0, 0) });
            return panel;
        }

        private static Panel StaffTile(string label, Control input, bool required = false)
        {
            Panel tile = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(250, 247, 241),
                Margin = new Padding(5), Padding = new Padding(13, 8, 13, 8) };
            TableLayoutPanel inner = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                Margin = Padding.Empty };
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 27F));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tile.Controls.Add(inner);
            inner.Controls.Add(Caption(label + (required ? " *" : "")), 0, 0);
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 0, 0, 2);
            inner.Controls.Add(input, 0, 1);
            return tile;
        }

        private void BuildUi()
        {
            ClientSize = new Size(790, 644);
            MinimumSize = new Size(760, 610);
            TableLayoutPanel shell = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 3, Padding = Padding.Empty };
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 110F));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));
            Controls.Add(shell);

            Panel banner = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(77, 49, 34) };
            Label heading = new Label { Name = "StaffHeading", Text = "Add Staff", Dock = DockStyle.Top,
                Height = 68, Padding = new Padding(32, 12, 12, 0),
                TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent,
                ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 23F) };
            Label overline = new Label { Dock = DockStyle.Bottom, Height = 31,
                Text = "STAFF  /  ACCOUNT DETAILS", Padding = new Padding(33, 0, 0, 8),
                Font = new Font("Segoe UI Semibold", 9F), ForeColor = Color.FromArgb(239, 197, 125) };
            banner.Controls.Add(heading);
            banner.Controls.Add(overline);
            shell.Controls.Add(banner, 0, 0);

            Panel main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(17, 13, 17, 13),
                AutoScroll = true, BackColor = Theme.Surface };
            shell.Controls.Add(main, 0, 1);
            TableLayoutPanel fields = new TableLayoutPanel { Dock = DockStyle.Top, Height = 427,
                ColumnCount = 2, RowCount = 4, Margin = Padding.Empty };
            staffFields = fields;
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 89F));
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 89F));
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 89F));
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 160F));
            main.Controls.Add(fields);

            FormatInput(name); FormatInput(username); FormatInput(contact);
            contact.MaxLength = 11;
            FormatInput(password); FormatInput(confirm);
            staffType.Items.AddRange(new object[] { "Service Provider", "Front Desk" });
            staffType.SelectedIndex = 0;
            staffType.DropDownStyle = ComboBoxStyle.DropDownList;
            fields.Controls.Add(StaffTile("Full name", name, true), 0, 0);
            fields.Controls.Add(StaffTile("Staff type", staffType, true), 1, 0);
            fields.Controls.Add(StaffTile("Login username", username, true), 0, 1);
            fields.Controls.Add(StaffTile("Contact number (09XXXXXXXXX)", contact, true), 1, 1);
            passwordTile = StaffTile("Initial password", password, true);
            confirmTile = StaffTile("Confirm password", confirm, true);
            fields.Controls.Add(passwordTile, 0, 2);
            fields.Controls.Add(confirmTile, 1, 2);
            specialties.IntegralHeight = false;
            Panel qualification = StaffTile("Specializations (choose one or more)", specialties);
            fields.Controls.Add(qualification, 0, 3);
            fields.SetColumnSpan(qualification, 2);
            specialtyHint.Visible = false;

            Panel footer = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface,
                Padding = new Padding(18, 12, 20, 10) };
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 275,
                WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
            cancel.Margin = new Padding(0, 0, 12, 0);
            save.Margin = Padding.Empty;
            actions.Controls.Add(cancel);
            actions.Controls.Add(save);
            footer.Controls.Add(actions);
            shell.Controls.Add(footer, 0, 2);
        }

        private static void FormatInput(TextBox box)
        {
            box.Dock = DockStyle.Fill;
            box.Margin = new Padding(0,3,10,5);
            box.Font = new Font("Segoe UI",10F);
        }

        private void TechnicianEditForm_Load(object sender,EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;
            Theme.ApplyFormDefaults(this);
            Theme.StylePrimaryButton(save);
            Theme.StyleSecondaryButton(cancel);
            loading = true;
            try
            {
                DataTable catalog = UserRepository.GetSpecializationCatalog();
                foreach (DataRow row in catalog.Rows)
                    if (Db.Get<bool>(row["is_active"])) specialties.Items.Add(Db.Get<string>(row["specialty"]));
                if (EditId > 0)
                {
                    // Keep credentials out of the profile editor. Reset Password is a
                    // separate authenticated and audited workflow in Staff Accounts.
                    passwordTile.Visible = false;
                    confirmTile.Visible = false;
                    staffFields.RowStyles[2].SizeType = SizeType.Absolute;
                    staffFields.RowStyles[2].Height = 0;
                    staffFields.Height = 338;
                    DataRow record = UserRepository.GetById(EditId);
                    if (record == null || !string.Equals(Db.Get<string>(record["role"]),"Staff",StringComparison.OrdinalIgnoreCase))
                    { Messages.Warn("The selected staff account no longer exists.");Close();return; }
                    name.Text = Db.Get<string>(record["full_name"]);
                    username.Text = Db.Get<string>(record["username"]);
                    contact.Text = Db.Get<string>(record["contact_number"]);
                    staffType.SelectedIndex = Db.Get<bool>(record["is_technician"]) ? 0 : 1;
                    DataTable assigned = UserRepository.GetStaffSpecialties(EditId);
                    foreach (DataRow qualification in assigned.Rows)
                    {
                        int index = specialties.Items.IndexOf(Convert.ToString(qualification["specialty"]));
                        if (index >= 0) specialties.SetItemChecked(index,true);
                    }
                    if (assigned.Rows.Count == 0 && staffType.SelectedIndex == 0)
                    {
                        int index = specialties.Items.IndexOf(Db.Get<string>(record["specialty"]));
                        if (index >= 0) specialties.SetItemChecked(index,true);
                    }
                    Text = "Edit Staff";
                    Controls.Find("StaffHeading",true)[0].Text = "Edit Staff";
                }
                else
                {
                    Text = "Add Staff";
                    int initial = specialties.Items.IndexOf("Aesthetician");
                    if (initial >= 0) specialties.SetItemChecked(initial,true);
                }
            }
            catch(Exception ex) { Messages.DbError(ex); Close(); }
            finally
            {
                loading = false;
                UpdateStaffType();
            }
        }

        private void UpdateStaffType()
        {
            if (loading) return;
            bool provider = staffType.SelectedIndex != 1;
            specialties.Enabled = provider;
            specialtyHint.Text = string.Empty;
        }

        private void Save_Click(object sender,EventArgs e)
        {
            errors.Clear();
            // Credential updates are intentionally not handled by Edit Staff.
            // Use Reset Password on the overview to change an existing account.
            if (!Validators.IsValidName(name.Text)) { errors.SetError(name,"Enter a valid full name.");return; }
            if (!Validators.IsValidUsername(username.Text)) { errors.SetError(username,"Use 3 to 20 letters, numbers or underscores.");return; }
            string mobile = contact.Text.Trim();
            if (mobile.Length != 11 || !mobile.StartsWith("09", StringComparison.Ordinal) || !mobile.All(char.IsDigit))
            {
                errors.SetError(contact,"Enter exactly 11 digits, starting with 09 (e.g., 09171234567).");
                return;
            }
            bool newAccount = EditId <= 0;
            if (newAccount && !Validators.IsValidPassword(password.Text))
            { errors.SetError(password,"At least 8 characters, including a letter and a number.");return; }
            if (newAccount && !string.Equals(password.Text,confirm.Text,StringComparison.Ordinal))
            { errors.SetError(confirm,"The passwords do not match.");return; }
            bool provider = staffType.SelectedIndex != 1;
            string[] qualifications = provider
                ? specialties.CheckedItems.Cast<object>().Select(item=>Convert.ToString(item)).ToArray()
                : new string[0];
            if (provider && qualifications.Length == 0)
            { errors.SetError(specialties,"Select at least one specialization.");return; }
            try
            {
                if (newAccount)
                    SavedUserId = UserRepository.CreateManagedStaff(name.Text,username.Text,password.Text,
                        mobile,provider,qualifications);
                else
                {
                    UserRepository.UpdateManagedStaff(EditId,name.Text,username.Text,string.Empty,
                        mobile,provider,qualifications);
                    SavedUserId = EditId;
                }
                PasswordChanged = newAccount;
                // A new account or changed password gets its own freshly issued key.
                // Show it once so the administrator can give it securely to the employee.
                if (newAccount)
                {
                    try
                    {
                        string key = RecoveryRepository.IssueForLogin(SavedUserId, true);
                        using (RecoveryCodeForm recovery = new RecoveryCodeForm(key, name.Text.Trim()))
                            recovery.ShowDialog(this);
                    }
                    catch (Exception ex)
                    {
                        Messages.DbError(ex);
                        Messages.Warn("The staff profile was saved, but its recovery key could not be issued. " +
                            "The employee should sign in and save a recovery key.");
                    }
                }
                DialogResult = DialogResult.OK;
                Close();
            }
            catch(InvalidOperationException ex) { Messages.Warn(ex.Message); }
            catch(Exception ex) { Messages.DbError(ex); }
        }
    }

    /// <summary>Read-only, card-based staff profile; no editable cursor or password disclosure.</summary>
    public sealed class StaffDetailsForm : Form
    {
        public StaffDetailsForm(int staffId)
        {
            DataRow staff = UserRepository.GetById(staffId);
            if (staff == null) throw new InvalidOperationException("Staff account not found.");
            DataTable assigned = UserRepository.GetStaffSpecialties(staffId);
            string qualifications = string.Join(", ", assigned.Rows.Cast<DataRow>()
                .Select(row => Convert.ToString(row["specialty"])).ToArray());
            if (string.IsNullOrWhiteSpace(qualifications))
                qualifications = Db.Get<bool>(staff["is_technician"])
                    ? Db.Get<string>(staff["specialty"], "Not assigned") : "Front Desk";
            string status = Db.Get<string>(staff["status"]);
            string fullName = Db.Get<string>(staff["full_name"]);

            Text = "Staff Profile | Little Erese's";
            ClientSize = new Size(624, 544);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false; ShowIcon = false;
            Font = new Font("Segoe UI", 10F); BackColor = Theme.AppBack;
            TableLayoutPanel shell = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 3, Padding = Padding.Empty };
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 125F));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));
            Controls.Add(shell);

            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(80, 52, 35),
                Padding = new Padding(26, 12, 26, 10) };
            header.Controls.Add(new Label { Text = "STAFF  /  ACCOUNT PROFILE", Dock = DockStyle.Top,
                Font = new Font("Segoe UI Semibold", 8.7F), ForeColor = Color.FromArgb(226, 190, 126),
                Height = 25 });
            header.Controls.Add(new Label { Text = fullName, Dock = DockStyle.Top,
                Font = new Font("Segoe UI Semibold", 22F), ForeColor = Color.White,
                Height = 51, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft });
            header.Controls.Add(new Label { Text = "View-only profile  •  Managed through Staff Management",
                Dock = DockStyle.Bottom, Height = 23, ForeColor = Color.FromArgb(240, 223, 202),
                Font = new Font("Segoe UI", 9F) });
            shell.Controls.Add(header, 0, 0);

            Panel card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface,
                Padding = new Padding(20, 13, 20, 13), Margin = new Padding(20, 15, 20, 13),
                BorderStyle = BorderStyle.FixedSingle };
            shell.Controls.Add(card, 0, 1);
            TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 3, Margin = Padding.Empty };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            for (int i = 0; i < 3; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333F));
            card.Controls.Add(grid);
            AddInfo(grid, 0, 0, "Login username", Db.Get<string>(staff["username"]));
            AddInfo(grid, 1, 0, "Password", "●●●●●●●●");
            AddInfo(grid, 0, 1, "Staff type", Db.Get<bool>(staff["is_technician"]) ? "Service Provider" : "Front Desk");
            AddInfo(grid, 1, 1, "Account status", status);
            AddInfo(grid, 0, 2, "Specializations", qualifications);
            AddInfo(grid, 1, 2, "Contact number", Db.Get<string>(staff["contact_number"], "—"));

            Panel footer = new Panel { Dock = DockStyle.Fill, BackColor = Theme.AppBack, Padding = new Padding(20, 10, 20, 13) };
            Button close = new Button { Text = "Close Profile", Dock = DockStyle.Right,
                Width = 148, Height = 40, DialogResult = DialogResult.OK,
                FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 10F),
                ForeColor = Color.White, BackColor = Color.FromArgb(159, 112, 43), Cursor = Cursors.Hand };
            close.FlatAppearance.BorderColor = Color.FromArgb(159, 112, 43);
            footer.Controls.Add(close);
            shell.Controls.Add(footer, 0, 2);
            AcceptButton = close; CancelButton = close;
        }

        private static void AddInfo(TableLayoutPanel grid, int column, int row, string title, string value)
        {
            TableLayoutPanel cell = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2,
                ColumnCount = 1, Margin = new Padding(6, 6, 8, 6), Padding = new Padding(11, 5, 9, 6),
                BackColor = Color.FromArgb(250, 246, 239) };
            cell.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            cell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            cell.Controls.Add(new Label { Text = title.ToUpperInvariant(), Dock = DockStyle.Fill,
                ForeColor = Theme.TextMuted, Font = new Font("Segoe UI Semibold", 8F),
                TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            cell.Controls.Add(new Label { Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
                Dock = DockStyle.Fill, ForeColor = Theme.TextDark,
                Font = new Font("Segoe UI Semibold", 11F), TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true }, 0, 1);
            grid.Controls.Add(cell, column, row);
        }
    }
}
