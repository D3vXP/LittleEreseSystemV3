using System;
using System.Data;
using System.Data.SqlClient;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    public partial class ucSettings : UserControl
    {
        public ucSettings()
        {
            InitializeComponent();
        }

        private void ucSettings_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.StylePrimaryButton(btnChangePassword);

            picAvatar.Image = IconHelper.Load("UserIconYellowishColorTransparent", 96);

            // Who is signed in comes from Session; the contact number is the only field
            // that is not remembered there, so it is read from the database.
            lblFullName.Text = Session.FullName;
            lblRole.Text = Session.IsAdmin ? "Administrator account" : "Shared front-desk staff account";
            lblUsername.Text = "Username: " + Session.Username;
            lblContact.Text = "Contact: " + CurrentContact();

            lblAppVersion.Text = "Version " + AppVersionText();

            // The database name is read from the connection string so the About card can never
            // show a name that does not match the database the app is really using.
            lblDatabase.Text = "Database: " + DatabaseName();

            BuildRecoverySection();
        }

        private Label _lblRecoveryStatus;
        private Button _btnRecoveryKey;

        /// <summary>
        /// Administrator only: shows whether a recovery key exists and lets the Administrator create or
        /// replace it. Added in code on the right side of the profile card.
        /// </summary>
        private void BuildRecoverySection()
        {
            if (!Session.IsAdmin) return;

            int left = pnlProfile.ClientSize.Width - 20 - 200;

            _lblRecoveryStatus = new Label();
            _lblRecoveryStatus.AutoSize = false;
            _lblRecoveryStatus.Size = new Size(200, 34);
            _lblRecoveryStatus.Location = new Point(left, 54);
            _lblRecoveryStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblRecoveryStatus.Font = new Font("Segoe UI", 8.5F);
            _lblRecoveryStatus.TextAlign = ContentAlignment.BottomRight;
            _lblRecoveryStatus.BackColor = Color.Transparent;
            pnlProfile.Controls.Add(_lblRecoveryStatus);

            _btnRecoveryKey = new Button();
            _btnRecoveryKey.Size = new Size(200, 32);
            _btnRecoveryKey.Location = new Point(left, 92);
            _btnRecoveryKey.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Theme.StyleSecondaryButton(_btnRecoveryKey);
            _btnRecoveryKey.Click += btnRecoveryKey_Click;
            pnlProfile.Controls.Add(_btnRecoveryKey);

            _lblRecoveryStatus.BringToFront();
            _btnRecoveryKey.BringToFront();

            RefreshRecoveryStatus();
        }

        private void RefreshRecoveryStatus()
        {
            if (_lblRecoveryStatus == null) return;

            try
            {
                DateTime? created = RecoveryRepository.KeyCreatedAt(Session.UserId);
                if (created.HasValue)
                {
                    _lblRecoveryStatus.Text = "Recovery key created " + created.Value.ToString("MMM dd, yyyy");
                    _lblRecoveryStatus.ForeColor = Theme.Success;
                    _btnRecoveryKey.Text = "Replace Recovery Key";
                }
                else
                {
                    _lblRecoveryStatus.Text = "No recovery key yet";
                    _lblRecoveryStatus.ForeColor = Theme.Warning;
                    _btnRecoveryKey.Text = "Create Recovery Key";
                }
            }
            catch
            {
                _lblRecoveryStatus.Text = "Recovery key unavailable";
                _lblRecoveryStatus.ForeColor = Theme.TextMuted;
                _btnRecoveryKey.Text = "Create Recovery Key";
            }
        }

        private void btnRecoveryKey_Click(object sender, EventArgs e)
        {
            using (LittleEreseSystemV3.Forms.RecoveryKeyForm form =
                LittleEreseSystemV3.Forms.RecoveryKeyForm.ForGenerate(Session.UserId, Session.Username))
            {
                form.ShowDialog(this);
            }

            RefreshRecoveryStatus();
        }

        /// <summary>Reads the signed-in user's contact number. Returns "-" when there is none.</summary>
        private string CurrentContact()
        {
            try
            {
                DataRow row = UserRepository.GetById(Session.UserId);
                if (row == null) return "-";

                string contact = Db.Get<string>(row["contact_number"]);
                // POLISH: change the "-" placeholder if you prefer an empty line.
                return Validators.IsRequired(contact) ? contact : "-";
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return "-";
            }
        }

        /// <summary>The version of the running program, straight from the assembly.</summary>
        private static string AppVersionText()
        {
            try
            {
                Version version = Assembly.GetExecutingAssembly().GetName().Version;
                // POLISH: use ToString() instead of ToString(3) to also show the build number.
                return version == null ? "1.0.0" : version.ToString(3);
            }
            catch
            {
                return "1.0.0";
            }
        }

        /// <summary>The database name taken out of the connection string in App.config.</summary>
        private static string DatabaseName()
        {
            try
            {
                SqlConnectionStringBuilder builder = new SqlConnectionStringBuilder(Db.ConnectionString);
                return string.IsNullOrEmpty(builder.InitialCatalog) ? "(unknown)" : builder.InitialCatalog;
            }
            catch
            {
                // A malformed connection string must not break the Settings page.
                return "(unknown)";
            }
        }

        private void btnChangePassword_Click(object sender, EventArgs e)
        {
            errorProvider1.Clear();
            if (!ValidatePasswords()) return;

            bool changed;
            try
            {
                changed = UserRepository.ChangeOwnPassword(
                    Session.UserId, txtCurrentPassword.Text, txtNewPassword.Text);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (!changed)
            {
                Validators.SetError(errorProvider1, txtCurrentPassword, "Current password is incorrect.");
                Messages.Warn("Current password is incorrect.");
                txtCurrentPassword.Focus();
                txtCurrentPassword.SelectAll();
                return;
            }

            ActivityRepository.Log(Session.UserId, "Change Password", "Settings", "Own password changed");

            ClearBoxes();
            Messages.Info("Your password has been changed. Use the new one the next time you sign in.");
        }

        /// <summary>Shows the red error icons and returns false when something is still wrong.</summary>
        private bool ValidatePasswords()
        {
            bool ok = true;

            // 1. All three boxes must be filled in.
            if (!Validators.Require(errorProvider1, txtCurrentPassword, "Enter your current password."))
            {
                ok = false;
            }

            if (!Validators.Require(errorProvider1, txtNewPassword, "Enter a new password."))
            {
                ok = false;
            }

            if (!Validators.Require(errorProvider1, txtConfirmNewPassword, "Repeat the new password."))
            {
                ok = false;
            }

            // Everything below would be confusing while the boxes are still empty.
            if (!ok) return false;

            // 2. The new password must follow the agreed rule.
            if (!Validators.IsValidPassword(txtNewPassword.Text))
            {
                Validators.SetError(errorProvider1, txtNewPassword,
                    "At least 8 characters with a letter and a number.");
                ok = false;
            }

            // 3. The two new boxes must match.
            if (!string.Equals(txtNewPassword.Text, txtConfirmNewPassword.Text, StringComparison.Ordinal))
            {
                Validators.SetError(errorProvider1, txtConfirmNewPassword,
                    "The two new passwords do not match.");
                ok = false;
            }

            // 4. The new password must differ from the current one.
            if (string.Equals(txtNewPassword.Text, txtCurrentPassword.Text, StringComparison.Ordinal))
            {
                Validators.SetError(errorProvider1, txtNewPassword,
                    "The new password must be different from the current one.");
                ok = false;
            }

            return ok;
        }

        private void ClearBoxes()
        {
            txtCurrentPassword.Clear();
            txtNewPassword.Clear();
            txtConfirmNewPassword.Clear();
            errorProvider1.Clear();
        }
    }
}
