using System;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>
    /// "Forgot password?" on the login screen. The Administrator enters the username, the saved
    /// recovery key and a new password. On success the password is replaced, the key is replaced
    /// with a new one (shown once in RecoveryKeyForm) and the event is written to the Activity Log.
    /// Only the Administrator account can be recovered this way: the Administrator resets the
    /// Staff login under Login Accounts. Built in code (no Designer file).
    /// </summary>
    public class ForgotPasswordForm : Form
    {
        // Same idea as the login screen: a few wrong keys in a row and the form waits a while.
        // Kept in memory (static, so reopening the window does not reset it).
        private const int MaxFailedAttempts = 5;
        private const int LockoutSeconds = 60;
        private static int _failedAttempts;
        private static DateTime _lockedUntil = DateTime.MinValue;

        /// <summary>True when the password was reset. The caller then prefills the login screen.</summary>
        public bool PasswordWasReset { get; private set; }

        /// <summary>The username that was reset.</summary>
        public string ResetUsername { get; private set; }

        /// <summary>Optional: the username already typed on the login screen. Set before ShowDialog().</summary>
        public string PrefillUsername { get; set; }

        private TextBox txtUsername;
        private TextBox txtKey;
        private TextBox txtNewPassword;
        private TextBox txtConfirmPassword;
        private Label lblMessage;
        private Button btnReset;
        private Button btnCancel;

        public ForgotPasswordForm()
        {
            BuildUi();
        }

        private void BuildUi()
        {
            Text = "Reset Password";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(460, 500);

            Label title = new Label();
            title.Location = new Point(28, 20);
            title.Size = new Size(404, 32);
            title.Font = new Font("Segoe UI Semibold", 15F);
            title.ForeColor = Theme.TextDark;
            title.Text = "Reset Administrator Password";
            Controls.Add(title);

            Label intro = new Label();
            intro.Location = new Point(28, 58);
            intro.Size = new Size(404, 62);
            intro.Font = new Font("Segoe UI", 9.5F);
            intro.ForeColor = Theme.TextMuted;
            intro.Text = "Enter the Administrator username and the recovery key that was saved when it was created. " +
                "Staff cannot use this: ask the Administrator to reset the Staff password. " +
                "No recovery key? Contact the system developer.";
            Controls.Add(intro);

            txtUsername = AddField("Username", 128, false);
            txtKey = AddField("Recovery key", 188, false);
            txtKey.Font = new Font("Consolas", 11F);
            txtKey.CharacterCasing = CharacterCasing.Upper;
            txtKey.MaxLength = 40;
            txtNewPassword = AddField("New password", 248, true);
            txtConfirmPassword = AddField("Confirm new password", 308, true);

            Label hint = new Label();
            hint.Location = new Point(28, 366);
            hint.Size = new Size(404, 18);
            hint.Font = new Font("Segoe UI", 8.5F);
            hint.ForeColor = Theme.TextMuted;
            hint.Text = "At least 8 characters with a letter and a number.";
            Controls.Add(hint);

            lblMessage = new Label();
            lblMessage.Location = new Point(28, 388);
            lblMessage.Size = new Size(404, 40);
            lblMessage.Font = new Font("Segoe UI", 9F);
            lblMessage.ForeColor = Theme.Danger;
            Controls.Add(lblMessage);

            btnCancel = new Button();
            btnCancel.Location = new Point(112, 442);
            btnCancel.Size = new Size(120, 40);
            btnCancel.Text = "Cancel";
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            btnReset = new Button();
            btnReset.Location = new Point(242, 442);
            btnReset.Size = new Size(190, 40);
            btnReset.Text = "Reset Password";
            btnReset.Click += btnReset_Click;
            Controls.Add(btnReset);

            AcceptButton = btnReset;
            CancelButton = btnCancel;

            Theme.ApplyFormDefaults(this);
            Theme.StyleSecondaryButton(btnCancel);
            Theme.StylePrimaryButton(btnReset);

            Shown += delegate
            {
                if (!string.IsNullOrWhiteSpace(PrefillUsername))
                {
                    txtUsername.Text = PrefillUsername.Trim();
                    txtKey.Focus();
                }
                else
                {
                    txtUsername.Focus();
                }
            };
        }

        private TextBox AddField(string caption, int top, bool password)
        {
            Label label = new Label();
            label.Location = new Point(28, top);
            label.Size = new Size(404, 20);
            label.Font = new Font("Segoe UI", 9F);
            label.ForeColor = Theme.TextMuted;
            label.Text = caption;
            Controls.Add(label);

            TextBox box = new TextBox();
            box.Location = new Point(28, top + 22);
            box.Size = new Size(404, 27);
            box.Font = new Font("Segoe UI", 10.5F);
            box.UseSystemPasswordChar = password;
            Controls.Add(box);
            return box;
        }

        private void btnReset_Click(object sender, EventArgs e)
        {
            lblMessage.Text = string.Empty;

            int secondsLeft = LockoutSecondsLeft();
            if (secondsLeft > 0)
            {
                lblMessage.Text = "Too many wrong attempts. Try again in " + secondsLeft + " seconds.";
                return;
            }

            string username = txtUsername.Text.Trim();
            if (username.Length == 0)
            {
                lblMessage.Text = "Enter the Administrator username.";
                txtUsername.Focus();
                return;
            }

            if (RecoveryRepository.Normalize(txtKey.Text).Length != RecoveryRepository.KeyLength)
            {
                lblMessage.Text = "Enter the full recovery key (20 letters and numbers, dashes are optional).";
                txtKey.Focus();
                return;
            }

            if (!Validators.IsValidPassword(txtNewPassword.Text))
            {
                lblMessage.Text = "The new password needs at least 8 characters with a letter and a number.";
                txtNewPassword.Focus();
                return;
            }

            if (!string.Equals(txtNewPassword.Text, txtConfirmPassword.Text, StringComparison.Ordinal))
            {
                lblMessage.Text = "The two new passwords do not match.";
                txtConfirmPassword.Focus();
                return;
            }

            string newKey;
            RecoveryRepository.ResetOutcome outcome;
            try
            {
                outcome = RecoveryRepository.ResetPassword(username, txtKey.Text, txtNewPassword.Text, out newKey);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (outcome != RecoveryRepository.ResetOutcome.Success)
            {
                RegisterFailedAttempt();
                txtKey.SelectAll();
                txtKey.Focus();
                return;
            }

            _failedAttempts = 0;
            _lockedUntil = DateTime.MinValue;

            PasswordWasReset = true;
            ResetUsername = username;

            Messages.Info("Your password was reset.\r\n\r\nA NEW recovery key is shown next. Save it: the old key no longer works.");

            using (RecoveryKeyForm keyForm = RecoveryKeyForm.ForShow(username, newKey, true))
            {
                keyForm.ShowDialog(this);
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        private void RegisterFailedAttempt()
        {
            _failedAttempts++;

            if (_failedAttempts >= MaxFailedAttempts)
            {
                _lockedUntil = DateTime.Now.AddSeconds(LockoutSeconds);
                _failedAttempts = 0;
                lblMessage.Text = "Too many wrong attempts. Try again in " + LockoutSeconds + " seconds.";
            }
            else
            {
                lblMessage.Text = "The username or recovery key is not correct.";
            }
        }

        private static int LockoutSecondsLeft()
        {
            if (_lockedUntil <= DateTime.Now) return 0;
            return (int)Math.Ceiling((_lockedUntil - DateTime.Now).TotalSeconds);
        }
    }
}
