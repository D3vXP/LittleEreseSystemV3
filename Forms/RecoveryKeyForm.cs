using System;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>
    /// Creates and shows the Administrator recovery key. Built in code (no Designer file).
    ///   ForGenerate - asks for the current password, creates a new key and shows it once.
    ///   ForShow     - shows a key that was just created (after a password reset).
    /// The key cannot be shown again, so the window cannot be closed until the Administrator
    /// ticks "I have saved this key". Copy, Save as file and Print help keep it away from this PC.
    /// </summary>
    public class RecoveryKeyForm : Form
    {
        private readonly int _userId;
        private readonly string _username;
        private readonly bool _afterReset;

        private string _formattedKey;
        private bool _keyOnScreen;

        private Label lblTitle;
        private Label lblIntro;
        private Panel pnlGenerate;
        private Label lblPasswordPrompt;
        private TextBox txtPassword;
        private Label lblError;
        private Panel pnlShow;
        private Label lblKeyCaption;
        private TextBox txtKey;
        private Button btnCopy;
        private Button btnSave;
        private Button btnPrint;
        private Label lblWarning;
        private CheckBox chkSaved;
        private Button btnGenerate;
        private Button btnCancel;
        private Button btnDone;

        /// <summary>Creates a NEW key for the signed-in Administrator (asks for the password first).</summary>
        public static RecoveryKeyForm ForGenerate(int userId, string username)
        {
            return new RecoveryKeyForm(userId, username, null, false);
        }

        /// <summary>Shows a key that already exists in memory (formatted XXXX-XXXX-XXXX-XXXX-XXXX).</summary>
        public static RecoveryKeyForm ForShow(string username, string formattedKey, bool afterReset)
        {
            return new RecoveryKeyForm(0, username, formattedKey, afterReset);
        }

        private RecoveryKeyForm(int userId, string username, string formattedKey, bool afterReset)
        {
            _userId = userId;
            _username = username ?? string.Empty;
            _afterReset = afterReset;

            BuildUi();

            if (!string.IsNullOrEmpty(formattedKey)) ShowKey(formattedKey);
        }

        private void BuildUi()
        {
            Text = "Recovery Key";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(520, 490);

            lblTitle = new Label();
            lblTitle.Location = new Point(28, 20);
            lblTitle.Size = new Size(464, 32);
            lblTitle.Font = new Font("Segoe UI Semibold", 15F);
            lblTitle.ForeColor = Theme.TextDark;
            lblTitle.Text = "Administrator Recovery Key";
            Controls.Add(lblTitle);

            lblIntro = new Label();
            lblIntro.Location = new Point(28, 58);
            lblIntro.Size = new Size(464, 74);
            lblIntro.Font = new Font("Segoe UI", 9.5F);
            lblIntro.ForeColor = Theme.TextMuted;
            lblIntro.Text = "The recovery key lets the Administrator set a new password from the login screen " +
                "(Forgot password?) if the password is ever forgotten. Creating a new key makes any older key stop working.";
            Controls.Add(lblIntro);

            // ---- step 1: confirm the password ----
            pnlGenerate = new Panel();
            pnlGenerate.Location = new Point(28, 140);
            pnlGenerate.Size = new Size(464, 260);
            Controls.Add(pnlGenerate);

            lblPasswordPrompt = new Label();
            lblPasswordPrompt.Location = new Point(0, 0);
            lblPasswordPrompt.Size = new Size(464, 22);
            lblPasswordPrompt.Font = new Font("Segoe UI Semibold", 10F);
            lblPasswordPrompt.ForeColor = Theme.TextDark;
            lblPasswordPrompt.Text = "Enter your current password to continue";
            pnlGenerate.Controls.Add(lblPasswordPrompt);

            txtPassword = new TextBox();
            txtPassword.Location = new Point(0, 28);
            txtPassword.Size = new Size(320, 27);
            txtPassword.Font = new Font("Segoe UI", 10.5F);
            txtPassword.UseSystemPasswordChar = true;
            pnlGenerate.Controls.Add(txtPassword);

            lblError = new Label();
            lblError.Location = new Point(0, 62);
            lblError.Size = new Size(464, 22);
            lblError.Font = new Font("Segoe UI", 9F);
            lblError.ForeColor = Theme.Danger;
            lblError.Text = string.Empty;
            pnlGenerate.Controls.Add(lblError);

            // ---- step 2: the key (shown once) ----
            pnlShow = new Panel();
            pnlShow.Location = new Point(28, 140);
            pnlShow.Size = new Size(464, 260);
            pnlShow.Visible = false;
            Controls.Add(pnlShow);

            lblKeyCaption = new Label();
            lblKeyCaption.Location = new Point(0, 0);
            lblKeyCaption.Size = new Size(464, 22);
            lblKeyCaption.Font = new Font("Segoe UI Semibold", 10F);
            lblKeyCaption.ForeColor = Theme.TextDark;
            lblKeyCaption.Text = "Your recovery key (shown only once)";
            pnlShow.Controls.Add(lblKeyCaption);

            txtKey = new TextBox();
            txtKey.Location = new Point(0, 26);
            txtKey.Size = new Size(464, 40);
            txtKey.Font = new Font("Consolas", 18F, FontStyle.Bold);
            txtKey.TextAlign = HorizontalAlignment.Center;
            txtKey.ReadOnly = true;
            pnlShow.Controls.Add(txtKey);

            btnCopy = new Button();
            btnCopy.Location = new Point(0, 78);
            btnCopy.Size = new Size(140, 34);
            btnCopy.Text = "Copy";
            btnCopy.Click += btnCopy_Click;
            pnlShow.Controls.Add(btnCopy);

            btnSave = new Button();
            btnSave.Location = new Point(162, 78);
            btnSave.Size = new Size(140, 34);
            btnSave.Text = "Save as File...";
            btnSave.Click += btnSave_Click;
            pnlShow.Controls.Add(btnSave);

            btnPrint = new Button();
            btnPrint.Location = new Point(324, 78);
            btnPrint.Size = new Size(140, 34);
            btnPrint.Text = "Print...";
            btnPrint.Click += btnPrint_Click;
            pnlShow.Controls.Add(btnPrint);

            lblWarning = new Label();
            lblWarning.Location = new Point(0, 126);
            lblWarning.Size = new Size(464, 78);
            lblWarning.Font = new Font("Segoe UI", 9.5F);
            lblWarning.ForeColor = Theme.Danger;
            lblWarning.Text = "Keep this key somewhere safe and away from this computer, for example a printed copy " +
                "in the owner's locked drawer. Anyone who has it can reset the Administrator password. " +
                "It cannot be shown again.";
            pnlShow.Controls.Add(lblWarning);

            chkSaved = new CheckBox();
            chkSaved.Location = new Point(0, 214);
            chkSaved.Size = new Size(464, 28);
            chkSaved.Font = new Font("Segoe UI Semibold", 10F);
            chkSaved.ForeColor = Theme.TextDark;
            chkSaved.Text = "I have saved this key in a safe place.";
            chkSaved.CheckedChanged += delegate { btnDone.Enabled = chkSaved.Checked; };
            pnlShow.Controls.Add(chkSaved);

            // ---- bottom buttons ----
            btnCancel = new Button();
            btnCancel.Location = new Point(222, 430);
            btnCancel.Size = new Size(130, 40);
            btnCancel.Text = "Cancel";
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            btnGenerate = new Button();
            btnGenerate.Location = new Point(362, 430);
            btnGenerate.Size = new Size(130, 40);
            btnGenerate.Text = "Create Key";
            btnGenerate.Click += btnGenerate_Click;
            Controls.Add(btnGenerate);

            btnDone = new Button();
            btnDone.Location = new Point(362, 430);
            btnDone.Size = new Size(130, 40);
            btnDone.Text = "Done";
            btnDone.Enabled = false;
            btnDone.Visible = false;
            btnDone.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(btnDone);

            AcceptButton = btnGenerate;
            CancelButton = btnCancel;

            Theme.ApplyFormDefaults(this);
            Theme.StyleInputs(pnlGenerate);
            Theme.StyleInputs(pnlShow);
            Theme.StyleSecondaryButton(btnCopy);
            Theme.StyleSecondaryButton(btnSave);
            Theme.StyleSecondaryButton(btnPrint);
            Theme.StyleSecondaryButton(btnCancel);
            Theme.StylePrimaryButton(btnGenerate);
            Theme.StylePrimaryButton(btnDone);

            FormClosing += RecoveryKeyForm_FormClosing;
            Shown += delegate { if (!_keyOnScreen) txtPassword.Focus(); };
        }

        /// <summary>Switches the window from "enter password" to "here is your key".</summary>
        private void ShowKey(string formattedKey)
        {
            _formattedKey = formattedKey;
            _keyOnScreen = true;

            txtKey.Text = formattedKey;
            lblTitle.Text = _afterReset ? "New Recovery Key" : "Your Recovery Key";
            lblIntro.Text = _afterReset
                ? "Your password was reset. A NEW recovery key was created: the old key no longer works. " +
                  "Save the new key now."
                : "The key below is the only copy. Save it now, then tick the box to finish.";

            pnlGenerate.Visible = false;
            pnlShow.Visible = true;
            btnGenerate.Visible = false;
            btnCancel.Visible = false;
            btnDone.Visible = true;
            btnDone.Enabled = false;
            chkSaved.Checked = false;

            // Enter must not close the window by accident before the key is saved.
            AcceptButton = null;
            CancelButton = null;
        }

        private void btnGenerate_Click(object sender, EventArgs e)
        {
            lblError.Text = string.Empty;

            if (txtPassword.Text.Length == 0)
            {
                lblError.Text = "Enter your current password.";
                txtPassword.Focus();
                return;
            }

            string key;
            try
            {
                key = RecoveryRepository.GenerateKey(_userId, txtPassword.Text);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (key == null)
            {
                lblError.Text = "That password is not correct.";
                txtPassword.SelectAll();
                txtPassword.Focus();
                return;
            }

            txtPassword.Clear();
            ShowKey(key);
        }

        private void RecoveryKeyForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_keyOnScreen && !chkSaved.Checked)
            {
                e.Cancel = true;
                Messages.Warn("Please save the recovery key first, then tick the box. It cannot be shown again.");
            }
        }

        private void btnCopy_Click(object sender, EventArgs e)
        {
            try
            {
                Clipboard.SetText(_formattedKey);
                Messages.Info("The key was copied. Paste it somewhere safe, then clear the clipboard by copying something else.");
            }
            catch (ExternalException)
            {
                Messages.Warn("The key could not be copied. Write it down or use Save as File instead.");
            }
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "Save recovery key";
                dialog.Filter = "Text file (*.txt)|*.txt";
                dialog.FileName = "LittleErese-AdminRecoveryKey.txt";

                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    File.WriteAllText(dialog.FileName, KeyDocumentText(), Encoding.UTF8);
                    Messages.Info("Saved. Keep this file on a USB drive or another device, not only on this computer.");
                }
                catch (IOException)
                {
                    Messages.Warn("The file could not be saved there. Choose another folder or drive.");
                }
                catch (UnauthorizedAccessException)
                {
                    Messages.Warn("The file could not be saved there. Choose another folder or drive.");
                }
            }
        }

        private void btnPrint_Click(object sender, EventArgs e)
        {
            try
            {
                using (PrintDocument document = new PrintDocument())
                {
                    document.DocumentName = "Recovery key";
                    document.PrintPage += delegate (object s, PrintPageEventArgs args)
                    {
                        using (Font title = new Font("Segoe UI Semibold", 16F))
                        using (Font keyFont = new Font("Consolas", 22F, FontStyle.Bold))
                        using (Font body = new Font("Segoe UI", 11F))
                        {
                            float x = args.MarginBounds.Left;
                            float y = args.MarginBounds.Top;

                            args.Graphics.DrawString("Little Erese's Aesthetics and Spa", title, Brushes.Black, x, y);
                            y += 40;
                            args.Graphics.DrawString("Administrator recovery key", body, Brushes.Black, x, y);
                            y += 28;
                            args.Graphics.DrawString("Account: " + _username + "     Created: " +
                                DateTime.Now.ToString("MMM dd, yyyy h:mm tt"), body, Brushes.Black, x, y);
                            y += 50;
                            args.Graphics.DrawString(_formattedKey, keyFont, Brushes.Black, x, y);
                            y += 70;
                            args.Graphics.DrawString(HowToUseText(), body, Brushes.Black,
                                new RectangleF(x, y, args.MarginBounds.Width, 260));
                        }
                        args.HasMorePages = false;
                    };

                    using (PrintDialog dialog = new PrintDialog())
                    {
                        dialog.Document = document;
                        if (dialog.ShowDialog(this) == DialogResult.OK) document.Print();
                    }
                }
            }
            catch (InvalidPrinterException)
            {
                Messages.Warn("No printer was found. Use Save as File instead, or write the key down.");
            }
            catch (Exception)
            {
                Messages.Warn("The key could not be printed. Check the printer, or use Save as File instead.");
            }
        }

        private static string HowToUseText()
        {
            return "How to use it: on the login screen click \"Forgot password?\", enter the Administrator " +
                "username and this key, then choose a new password. After the key is used a NEW key is created " +
                "and this one stops working." + Environment.NewLine + Environment.NewLine +
                "Keep this page away from the spa computer and do not share it.";
        }

        private string KeyDocumentText()
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("LITTLE ERESE'S AESTHETICS AND SPA - ADMINISTRATOR RECOVERY KEY");
            text.AppendLine();
            text.AppendLine("Account: " + _username);
            text.AppendLine("Created: " + DateTime.Now.ToString("MMM dd, yyyy h:mm tt"));
            text.AppendLine();
            text.AppendLine("RECOVERY KEY: " + _formattedKey);
            text.AppendLine();
            text.AppendLine(HowToUseText());
            return text.ToString();
        }
    }
}
