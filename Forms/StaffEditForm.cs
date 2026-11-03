using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    public partial class StaffEditForm : Form
    {
        /// <summary>
        /// 0 = adding a new account. Any other value is the account being edited.
        /// The caller sets this before ShowDialog().
        /// </summary>
        public int EditId { get; set; }

        /// <summary>
        /// True when the Admin only wants to set a new password for an existing account.
        /// Only the two password boxes stay usable and the title becomes "Reset Password".
        /// </summary>
        public bool PasswordOnly { get; set; }
        public bool ViewOnly { get; set; }

        /// <summary>The account that was saved (the new id after an Add), so the grid can select it.</summary>
        public int SavedUserId { get; private set; }

        public StaffEditForm()
        {
            InitializeComponent();
        }

        private void StaffEditForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.ApplyFormDefaults(this);

            Style();
            Text = EditId > 0 ? "Edit Login Account" : "Add Login Account";
            lblTitle.Text = EditId > 0 ? "Edit Login Account" : "Add Login Account";

            cboStatus.SelectedIndex = 0; // "Active" for a new account
            cboRole.SelectedIndex = 1;   // Shared Staff is the normal second login.
            lblSpecialty.Visible = false;
            cboSpecialty.Visible = false;
            // Contact belongs to technician profiles, not the two shared login credentials.
            lblContact.Visible = false;
            txtContact.Visible = false;
            ApplyAccountLayout();

            if (EditId > 0) LoadUser(EditId);

            if (PasswordOnly) ApplyPasswordOnlyMode();
            else if (ViewOnly) ApplyViewOnlyMode();
        }

        private void ApplyAccountLayout()
        {
            ClientSize = new Size(620, 520);
            MinimumSize = new Size(600, 500);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;

            pnlHeader.Height = 76;
            pnlHeader.BackColor = Theme.Surface;
            lblTitle.Location = new Point(28, 16);
            lblTitle.Size = new Size(540, 44);
            lblTitle.Font = new Font("Segoe UI Semibold", 18F, FontStyle.Regular);

            pnlFooter.Height = 72;
            pnlFooter.BackColor = Theme.Surface;
            btnSave.Size = new Size(112, 38);
            btnCancel.Size = new Size(112, 38);
            btnSave.Location = new Point(ClientSize.Width - 28 - btnSave.Width, 17);
            btnCancel.Location = new Point(btnSave.Left - 10 - btnCancel.Width, 17);
            btnSave.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnCancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            pnlContent.Controls.Clear();
            pnlContent.Padding = new Padding(28, 22, 28, 20);
            pnlContent.BackColor = Theme.AppBack;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 2;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 226F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.BackColor = Theme.AppBack;
            pnlContent.Controls.Add(root);

            GroupBox account = new GroupBox();
            account.Text = "Account Information";
            account.Dock = DockStyle.Fill;
            account.Margin = new Padding(0, 0, 0, 14);
            account.Padding = new Padding(16, 14, 16, 14);
            account.Font = new Font("Segoe UI Semibold", 9.5F);
            account.ForeColor = Theme.TextDark;
            root.Controls.Add(account, 0, 0);

            TableLayoutPanel accountGrid = new TableLayoutPanel();
            accountGrid.Dock = DockStyle.Fill;
            accountGrid.ColumnCount = 2;
            accountGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
            accountGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            accountGrid.RowCount = 6;
            accountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            accountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
            accountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            accountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
            accountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            accountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
            account.Controls.Add(accountGrid);

            PrepareFieldLabel(lblFullName, "Full name");
            PrepareFieldLabel(lblUsername, "Username");
            PrepareFieldLabel(lblRole, "Role");
            PrepareFieldLabel(lblStatus, "Status");
            PrepareField(txtFullName);
            PrepareField(txtUsername);
            PrepareCombo(cboRole);
            PrepareCombo(cboStatus);

            accountGrid.Controls.Add(lblFullName, 0, 0);
            accountGrid.SetColumnSpan(lblFullName, 2);
            accountGrid.Controls.Add(txtFullName, 0, 1);
            accountGrid.SetColumnSpan(txtFullName, 2);
            accountGrid.Controls.Add(lblUsername, 0, 2);
            accountGrid.Controls.Add(lblRole, 1, 2);
            accountGrid.Controls.Add(txtUsername, 0, 3);
            accountGrid.Controls.Add(cboRole, 1, 3);
            accountGrid.Controls.Add(lblStatus, 0, 4);
            accountGrid.Controls.Add(cboStatus, 0, 5);

            GroupBox security = new GroupBox();
            security.Text = EditId > 0 ? "Password (optional)" : "Password";
            security.Dock = DockStyle.Fill;
            security.Margin = new Padding(0);
            security.Padding = new Padding(16, 14, 16, 12);
            security.Font = new Font("Segoe UI Semibold", 9.5F);
            security.ForeColor = Theme.TextDark;
            root.Controls.Add(security, 0, 1);

            TableLayoutPanel passwordGrid = new TableLayoutPanel();
            passwordGrid.Dock = DockStyle.Fill;
            passwordGrid.ColumnCount = 2;
            passwordGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            passwordGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            passwordGrid.RowCount = 3;
            passwordGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            passwordGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            passwordGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            security.Controls.Add(passwordGrid);

            PrepareFieldLabel(lblPassword, EditId > 0 ? "New password" : "Password");
            PrepareFieldLabel(lblConfirm, EditId > 0 ? "Confirm new password" : "Confirm password");
            PrepareField(txtPassword);
            PrepareField(txtConfirmPassword);
            lblPasswordHint.Dock = DockStyle.Fill;
            lblPasswordHint.Margin = new Padding(0, 6, 0, 0);
            lblPasswordHint.Font = new Font("Segoe UI", 8.5F);
            lblPasswordHint.ForeColor = Theme.TextMuted;
            lblPasswordHint.Text = EditId > 0
                ? "Leave both password fields blank to keep the current password. New passwords need at least 8 characters with a letter and a number."
                : "At least 8 characters with a letter and a number.";
            lblPasswordHint.AutoSize = false;

            passwordGrid.Controls.Add(lblPassword, 0, 0);
            passwordGrid.Controls.Add(lblConfirm, 1, 0);
            passwordGrid.Controls.Add(txtPassword, 0, 1);
            passwordGrid.Controls.Add(txtConfirmPassword, 1, 1);
            passwordGrid.Controls.Add(lblPasswordHint, 0, 2);
            passwordGrid.SetColumnSpan(lblPasswordHint, 2);

            lblSpecialty.Visible = false;
            cboSpecialty.Visible = false;
            lblContact.Visible = false;
            txtContact.Visible = false;
        }

        private static void PrepareFieldLabel(Label label, string text)
        {
            label.Text = text;
            label.Dock = DockStyle.Fill;
            label.Margin = new Padding(0, 0, 12, 0);
            label.AutoSize = false;
            label.Font = new Font("Segoe UI", 9F);
            label.ForeColor = Theme.TextMuted;
            label.TextAlign = ContentAlignment.BottomLeft;
        }

        private static void PrepareField(TextBox box)
        {
            box.Dock = DockStyle.Fill;
            box.Margin = new Padding(0, 2, 12, 6);
            box.Font = new Font("Segoe UI", 10F);
        }

        private static void PrepareCombo(ComboBox box)
        {
            box.Dock = DockStyle.Fill;
            box.Margin = new Padding(0, 2, 0, 6);
            box.Font = new Font("Segoe UI", 10F);
        }

        /// <summary>Applies the shared Theme styles (the Designer keeps the same colors as literals).</summary>
        private void Style()
        {
            Theme.StylePrimaryButton(btnSave);
            Theme.StyleSecondaryButton(btnCancel);
        }

        /// <summary>Fills the fields of an existing account.</summary>
        private void LoadUser(int userId)
        {
            DataRow row;
            try
            {
                row = UserRepository.GetById(userId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (row == null)
            {
                Messages.Warn("This account no longer exists.");
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            Text = "Edit Login Account";
            lblTitle.Text = "Edit Login Account";

            txtFullName.Text = Db.Get<string>(row["full_name"]);
            txtUsername.Text = Db.Get<string>(row["username"]);
            txtContact.Text = Db.Get<string>(row["contact_number"]);

            // The username identifies the account and is never changed, so it is read-only when editing.
            txtUsername.ReadOnly = true;
            txtUsername.TabStop = false;

            SelectComboText(cboRole, Db.Get<string>(row["role"], "Staff"));
            SelectComboText(cboStatus, Db.Get<string>(row["status"], "Active"));

            // Editing: leaving both password boxes empty keeps the current password.
            lblPassword.Text = "New password (optional)";
            lblConfirm.Text = "Confirm new password";
        }

        private void ApplySpecialtyState()
        {
            lblSpecialty.Visible = false;
            cboSpecialty.Visible = false;
        }

        /// <summary>Selects a combo box entry by its text, without throwing when it is missing.</summary>
        private static void SelectComboText(ComboBox box, string text)
        {
            box.SelectedItem = text;
            if (box.SelectedIndex < 0) box.SelectedIndex = 0;
        }

        /// <summary>
        /// Reset Password mode: everything except the two password boxes is locked, so a password
        /// reset can never change a name, a role or a status by accident.
        /// </summary>

        private void ApplyViewOnlyMode()
        {
            Text = "Login Account Details";
            lblTitle.Text = "Login Account Details";

            txtFullName.ReadOnly = true;
            txtUsername.ReadOnly = true;
            cboRole.Enabled = false;
            cboStatus.Enabled = false;
            txtPassword.ReadOnly = true;
            txtConfirmPassword.ReadOnly = true;
            txtPassword.Clear();
            txtConfirmPassword.Clear();
            lblPasswordHint.Text = "Passwords are hidden for security.";

            btnSave.Visible = false;
            btnCancel.Text = "Close";
            btnCancel.Location = new Point(ClientSize.Width - 28 - btnCancel.Width, 17);
            AcceptButton = null;
        }

        private void ApplyPasswordOnlyMode()
        {
            Text = "Reset Password";
            lblTitle.Text = "Reset Password";

            cboStatus.Enabled = false;
            txtFullName.ReadOnly = true;
            txtUsername.ReadOnly = true;
            cboRole.Enabled = false;
            cboSpecialty.Enabled = false;
            txtContact.ReadOnly = true;
            lblStatus.Enabled = false;
            lblFullName.Enabled = false;
            lblUsername.Enabled = false;
            lblRole.Enabled = false;
            lblSpecialty.Enabled = false;
            lblContact.Enabled = false;

            // In this mode a password is not optional any more, so the labels say what is expected.
            lblPassword.Text = "New password";
            lblConfirm.Text = "Confirm new password";
            txtPassword.Focus();
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            errorProvider1.Clear();

            if (PasswordOnly)
            {
                SavePasswordOnly();
                return;
            }

            if (!ValidateFields()) return;

            try
            {
                string fullName = txtFullName.Text.Trim();
                string contact = string.Empty;
                string role = cboRole.SelectedItem.ToString();
                string status = cboStatus.SelectedItem.ToString();
                string specialty = null;

                if (EditId > 0)
                {
                    UserRepository.Update(EditId, fullName, role, specialty, contact, status);
                    SavedUserId = EditId;

                    // A blank password box means "keep the current password".
                    if (Validators.IsRequired(txtPassword.Text))
                    {
                        UserRepository.SetPassword(EditId, txtPassword.Text);
                    }

                    ActivityRepository.Log(Session.UserId, "Edit", "Staff Accounts", fullName);
                }
                else
                {
                    SavedUserId = UserRepository.Create(fullName, txtUsername.Text.Trim(),
                        txtPassword.Text, role, specialty, contact);

                    ActivityRepository.Log(Session.UserId, "Add", "Staff Accounts", fullName);
                }
            }
            catch (InvalidOperationException ex)
            {
                // Business rule (own account / last active Admin): friendly message, not a database error.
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

        /// <summary>Reset Password mode: check the two boxes and store the new password.</summary>
        private void SavePasswordOnly()
        {
            if (!ValidatePasswords(true)) return;

            try
            {
                UserRepository.SetPassword(EditId, txtPassword.Text);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            // The password itself is never written to the audit trail.
            ActivityRepository.Log(Session.UserId, "Reset Password", "Staff Accounts",
                "Password reset for " + txtFullName.Text.Trim());

            SavedUserId = EditId;
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>Shows the red error icons and returns false when something is still wrong.</summary>
        private bool ValidateFields()
        {
            bool ok = true;

            // 1. The full name must look like a name.
            string fullName = txtFullName.Text.Trim();
            if (!Validators.IsValidName(fullName))
            {
                Validators.SetError(errorProvider1, txtFullName, "Enter a valid full name.");
                ok = false;
            }

            // 2. A new account needs a username in the agreed shape and it must still be free.
            if (EditId <= 0)
            {
                string username = txtUsername.Text.Trim();
                if (!Validators.IsValidUsername(username))
                {
                    Validators.SetError(errorProvider1, txtUsername,
                        "Use 3 to 20 letters, digits or underscores (no spaces).");
                    ok = false;
                }
                else
                {
                    try
                    {
                        if (UserRepository.UsernameExists(username))
                        {
                            Validators.SetError(errorProvider1, txtUsername, "This username is already taken.");
                            ok = false;
                        }
                    }
                    catch (Exception ex)
                    {
                        Messages.DbError(ex);
                        return false;
                    }
                }
            }

            // 3. A role must be picked (the list is filled in Load).
            if (cboRole.SelectedIndex < 0)
            {
                Validators.SetError(errorProvider1, cboRole, "Choose a role.");
                ok = false;
            }

            // 4. Login credentials do not need a contact number; technician contact details
            // are maintained separately in Staff Management.

            // 5. The password: required for a new account, optional when editing.
            if (!ValidatePasswords(EditId <= 0)) ok = false;

            return ok;
        }

        /// <summary>
        /// Checks the password and its confirmation. When required is false an empty password
        /// means "keep the current one" and is accepted.
        /// </summary>
        private bool ValidatePasswords(bool required)
        {
            bool ok = true;
            string password = txtPassword.Text;

            if (!Validators.IsRequired(password))
            {
                if (required)
                {
                    Validators.SetError(errorProvider1, txtPassword, "Enter a password.");
                    ok = false;
                }
            }
            else if (!Validators.IsValidPassword(password))
            {
                Validators.SetError(errorProvider1, txtPassword,
                    "At least 8 characters with a letter and a number.");
                ok = false;
            }

            // The second box must match, whether the password is required or optional.
            if (!string.Equals(password, txtConfirmPassword.Text, StringComparison.Ordinal))
            {
                Validators.SetError(errorProvider1, txtConfirmPassword, "The two passwords do not match.");
                ok = false;
            }

            return ok;
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }
}
