using System;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>
    /// Last-resort reset of the Administrator password, opened ONLY by starting the program with
    /// "--reset-admin" (see EMERGENCY_RESET.txt). For the case where the password is forgotten AND the
    /// recovery key is lost. It sets a new Administrator password, creates a new recovery key and
    /// writes the Windows user name into the Activity Log. Built in code (no Designer file).
    /// </summary>
    public class EmergencyResetForm : Form
    {
        private TextBox txtConfirmWord;
        private TextBox txtNewPassword;
        private TextBox txtConfirmPassword;
        private Label lblMessage;
        private Button btnReset;
        private Button btnCancel;

        public EmergencyResetForm()
        {
            BuildUi();
        }

        private void BuildUi()
        {
            Text = "Emergency Administrator Reset";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(460, 490);

            Label title = new Label();
            title.Location = new Point(28, 20);
            title.Size = new Size(404, 32);
            title.Font = new Font("Segoe UI Semibold", 15F);
            title.ForeColor = Theme.TextDark;
            title.Text = "Emergency Administrator Reset";
            Controls.Add(title);

            Label intro = new Label();
            intro.Location = new Point(28, 58);
            intro.Size = new Size(404, 100);
            intro.Font = new Font("Segoe UI", 9.5F);
            intro.ForeColor = Theme.Danger;
            intro.Text = "Use this only when the Administrator password is forgotten AND the recovery key is lost. " +
                "It sets a new Administrator password and creates a new recovery key. " +
                "The reset is written to the Activity Log together with this Windows user name.";
            Controls.Add(intro);

            txtConfirmWord = AddField("Type RESET to confirm", 166, false);
            txtConfirmWord.CharacterCasing = CharacterCasing.Upper;
            txtNewPassword = AddField("New Administrator password", 226, true);
            txtConfirmPassword = AddField("Confirm new password", 286, true);

            Label hint = new Label();
            hint.Location = new Point(28, 344);
            hint.Size = new Size(404, 18);
            hint.Font = new Font("Segoe UI", 8.5F);
            hint.ForeColor = Theme.TextMuted;
            hint.Text = "At least 8 characters with a letter and a number.";
            Controls.Add(hint);

            lblMessage = new Label();
            lblMessage.Location = new Point(28, 368);
            lblMessage.Size = new Size(404, 40);
            lblMessage.Font = new Font("Segoe UI", 9F);
            lblMessage.ForeColor = Theme.Danger;
            Controls.Add(lblMessage);

            btnCancel = new Button();
            btnCancel.Location = new Point(112, 432);
            btnCancel.Size = new Size(120, 40);
            btnCancel.Text = "Cancel";
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            btnReset = new Button();
            btnReset.Location = new Point(242, 432);
            btnReset.Size = new Size(190, 40);
            btnReset.Text = "Reset Admin Password";
            btnReset.Click += btnReset_Click;
            Controls.Add(btnReset);

            AcceptButton = btnReset;
            CancelButton = btnCancel;

            Theme.ApplyFormDefaults(this);
            Theme.StyleSecondaryButton(btnCancel);
            Theme.StyleDangerButton(btnReset);

            Shown += delegate { txtConfirmWord.Focus(); };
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

            if (!string.Equals(txtConfirmWord.Text.Trim(), "RESET", StringComparison.OrdinalIgnoreCase))
            {
                lblMessage.Text = "Type the word RESET to confirm.";
                txtConfirmWord.Focus();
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

            string username;
            string newKey;
            bool done;
            try
            {
                done = RecoveryRepository.EmergencyResetAdmin(txtNewPassword.Text, out username, out newKey);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (!done)
            {
                lblMessage.Text = "No active Administrator account was found.";
                return;
            }

            Messages.Info("The password for '" + username + "' was reset.\r\n\r\n" +
                "A NEW recovery key is shown next. Save it, then open the program normally and sign in.");

            using (RecoveryKeyForm keyForm = RecoveryKeyForm.ForShow(username, newKey, true))
            {
                keyForm.ShowDialog(this);
            }

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
