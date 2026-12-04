using System;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>Warm, accessible recovery screens. Plaintext is shown only at issuance.</summary>
    internal static class RecoveryStyle
    {
        internal static readonly Color Coffee = Color.FromArgb(75, 49, 35);
        internal static readonly Color Gold = Color.FromArgb(159, 112, 43);
        internal static readonly Color Cream = Color.FromArgb(250, 246, 239);
        internal static readonly Color Paper = Color.FromArgb(255, 253, 249);
        internal static readonly Color Muted = Color.FromArgb(129, 105, 85);
        internal static readonly Color Border = Color.FromArgb(216, 199, 174);

        internal static Button Button(string caption, bool primary, int width)
        {
            Button button = new Button { Text = caption, Width = width, Height = 41,
                FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 9.5F),
                Cursor = Cursors.Hand, Margin = new Padding(5, 0, 0, 0),
                BackColor = primary ? Gold : Paper, ForeColor = primary ? Color.White : Coffee };
            button.FlatAppearance.BorderColor = primary ? Gold : Border;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(143, 93, 31) : Color.FromArgb(246, 235, 217);
            return button;
        }

        internal static Label Text(string value, float size, bool strong, Color color)
        {
            return new Label { Text = value, Dock = DockStyle.Fill, AutoEllipsis = true,
                Font = new Font(strong ? "Segoe UI Semibold" : "Segoe UI", size),
                ForeColor = color, TextAlign = ContentAlignment.MiddleLeft };
        }
    }

    internal sealed class RecoveryCodeForm : Form
    {
        private readonly string code;
        public RecoveryCodeForm(string code, string fullName)
        {
            this.code = code;
            Text = "Account recovery key";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ClientSize = new Size(628, 408);
            BackColor = RecoveryStyle.Cream;
            Font = new Font("Segoe UI", 10F);

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1,
                RowCount = 4, Margin = Padding.Empty, Padding = new Padding(22, 20, 22, 20) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 122F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
            Controls.Add(root);

            Panel heading = new Panel { Dock = DockStyle.Fill };
            Label eyebrow = RecoveryStyle.Text("LITTLE ERESE'S  /  PRIVATE ACCOUNT ACCESS", 8.4F, true, RecoveryStyle.Gold);
            eyebrow.Dock = DockStyle.Top; eyebrow.Height = 23;
            heading.Controls.Add(eyebrow);
            Label title = RecoveryStyle.Text("Your recovery key", 21F, true, RecoveryStyle.Coffee);
            title.Dock = DockStyle.Top; title.Height = 42;
            heading.Controls.Add(title); title.BringToFront(); eyebrow.BringToFront();
            root.Controls.Add(heading, 0, 0);

            // A read-only Label, not a Dock.Fill single-line TextBox: the textbox's
            // native Windows height clipped the upper half of the recovery code.
            TableLayoutPanel codeCard = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, BackColor = RecoveryStyle.Paper,
                CellBorderStyle = TableLayoutPanelCellBorderStyle.None,
                Padding = new Padding(14, 5, 14, 5), Margin = new Padding(0, 0, 0, 11) };
            codeCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            codeCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Label account = RecoveryStyle.Text(fullName, 9.5F, false, RecoveryStyle.Muted);
            account.Padding = new Padding(9, 0, 0, 0);
            codeCard.Controls.Add(account, 0, 0);
            Label key = new Label { Dock = DockStyle.Fill, Text = code, TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Consolas", 24F, FontStyle.Bold), ForeColor = RecoveryStyle.Coffee,
                BackColor = Color.FromArgb(251, 244, 231), Margin = new Padding(2, 0, 2, 2),
                AutoSize = false, AutoEllipsis = false };
            codeCard.Controls.Add(key, 0, 1);
            root.Controls.Add(codeCard, 0, 1);

            Label guidance = RecoveryStyle.Text("Save this key somewhere private. It works once, and a newly issued key replaces the previous one. Never share it in a chat or with another staff member.",
                10F, false, RecoveryStyle.Muted);
            guidance.AutoEllipsis = false;
            root.Controls.Add(guidance, 0, 2);

            TableLayoutPanel actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1,
                Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
            Button copy = RecoveryStyle.Button("Copy", false, 0);
            Button save = RecoveryStyle.Button("Save TXT", false, 0);
            Button print = RecoveryStyle.Button("Print", false, 0);
            Button close = RecoveryStyle.Button("I've saved my key", true, 0);
            foreach (Button action in new[] { copy, save, print, close }) { action.Dock = DockStyle.Fill; action.Width = 0; }
            actions.Controls.Add(copy, 0, 0); actions.Controls.Add(save, 1, 0);
            actions.Controls.Add(print, 2, 0); actions.Controls.Add(close, 3, 0);
            root.Controls.Add(actions, 0, 3);
            AcceptButton = close;
            close.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            copy.Click += delegate { try { Clipboard.SetText(code); Messages.Info("Key copied. Store it securely."); }
                catch (Exception ex) { Messages.Error("Could not copy the key: " + ex.Message); } };
            save.Click += delegate
            {
                using (SaveFileDialog file = new SaveFileDialog { Filter = "Text file (*.txt)|*.txt",
                    FileName = "LittleErese_RecoveryKey.txt", OverwritePrompt = true })
                {
                    if (file.ShowDialog(this) != DialogResult.OK) return;
                    try { File.WriteAllText(file.FileName, "Little Erese's | Private recovery key" + Environment.NewLine +
                        fullName + Environment.NewLine + code + Environment.NewLine + "One-time use. Keep private."); }
                    catch (Exception ex) { Messages.Error("Unable to save the key: " + ex.Message); }
                }
            };
            print.Click += delegate
            {
                try
                {
                    using (PrintDocument document = new PrintDocument())
                    {
                        document.DocumentName = "Private Account Recovery Key";
                        document.PrintPage += delegate(object sender, PrintPageEventArgs e)
                        {
                            Rectangle area = e.MarginBounds;
                            using (Brush coffee = new SolidBrush(RecoveryStyle.Coffee))
                            using (Brush gold = new SolidBrush(RecoveryStyle.Gold))
                            using (Font headingFont = new Font("Segoe UI Semibold", 18F))
                            using (Font captionFont = new Font("Segoe UI", 10F))
                            using (Font keyFont = new Font("Consolas", 22F, FontStyle.Bold))
                            {
                                using (Brush background = new SolidBrush(Color.FromArgb(248, 239, 224)))
                                e.Graphics.FillRectangle(background, area.Left, area.Top, area.Width, 100);
                                e.Graphics.DrawString("LITTLE ERESE'S", headingFont, coffee, area.Left + 20, area.Top + 18);
                                e.Graphics.DrawString("PRIVATE  •  ONE-TIME RECOVERY KEY", captionFont, gold, area.Left + 20, area.Top + 64);
                                e.Graphics.DrawString(fullName, captionFont, coffee, area.Left + 20, area.Top + 133);
                                e.Graphics.DrawString(code, keyFont, coffee, area.Left + 20, area.Top + 175);
                                e.Graphics.DrawString("Store securely. A new key invalidates this one.", captionFont, coffee, area.Left + 20, area.Top + 249);
                            }
                            e.HasMorePages = false;
                        };
                        using (PrintPreviewDialog dialog = new PrintPreviewDialog { Document = document, Width = 850, Height = 650 })
                            dialog.ShowDialog(this);
                    }
                }
                catch (Exception ex) { Messages.Error("Unable to print recovery key: " + ex.Message); }
            };
        }
    }

    internal sealed class ForgotPasswordForm : Form
    {
        private readonly TextBox user = new TextBox(), code = new TextBox();
        private readonly TextBox password = new TextBox(), confirm = new TextBox();
        private int failures;
        public ForgotPasswordForm(string suggestedUser)
        {
            Text = "Account Recovery | Little Erese's";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ClientSize = new Size(540, 520);
            MaximizeBox = false; MinimizeBox = false; ShowIcon = false;
            Font = new Font("Segoe UI", 10F); BackColor = RecoveryStyle.Cream;

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                Padding = new Padding(28, 18, 28, 22) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 90F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70F));
            Controls.Add(root);
            TableLayoutPanel head = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            head.RowStyles.Add(new RowStyle(SizeType.Absolute, 45F));
            head.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            head.Controls.Add(RecoveryStyle.Text("Recover your account", 20F, true, RecoveryStyle.Coffee), 0, 0);
            head.Controls.Add(RecoveryStyle.Text("Enter your one-time key and choose a new password.", 9.5F, false, RecoveryStyle.Muted), 0, 1);
            root.Controls.Add(head, 0, 0);

            Panel card = new Panel { Dock = DockStyle.Fill, BackColor = RecoveryStyle.Paper,
                BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(18, 12, 18, 12) };
            root.Controls.Add(card, 0, 1);
            TableLayoutPanel inputs = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1,
                RowCount = 4, Margin = Padding.Empty };
            for (int i = 0; i < 4; i++) inputs.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));
            card.Controls.Add(inputs);
            AddField(inputs, 0, "Username", user);
            AddField(inputs, 1, "Recovery key", code);
            AddField(inputs, 2, "New password", password);
            AddField(inputs, 3, "Confirm password", confirm);
            user.Text = suggestedUser;
            code.CharacterCasing = CharacterCasing.Upper;
            code.MaxLength = 24; // Accept earlier long keys for one-time migration compatibility.
            password.UseSystemPasswordChar = true;
            confirm.UseSystemPasswordChar = true;
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 13, 0, 0) };
            root.Controls.Add(actions, 0, 2);
            Button reset = RecoveryStyle.Button("Reset Password", true, 170);
            Button cancel = RecoveryStyle.Button("Cancel", false, 105);
            actions.Controls.Add(reset); actions.Controls.Add(cancel);
            CancelButton = cancel; AcceptButton = reset;
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            reset.Click += delegate
            {
                if (failures >= 5) { Messages.Warn("Too many attempts. Try again after the recovery lockout."); return; }
                if (string.IsNullOrWhiteSpace(user.Text) || string.IsNullOrWhiteSpace(code.Text) ||
                    string.IsNullOrEmpty(password.Text) || password.Text != confirm.Text)
                { Messages.Warn("Complete all fields and confirm your new password."); return; }
                try
                {
                    bool success = RecoveryRepository.ResetWithCode(user.Text, code.Text, password.Text);
                    if (success) { Messages.Info("Password updated. Sign in again to receive a new recovery key."); DialogResult = DialogResult.OK; Close(); }
                    else { failures++; Messages.Warn("Recovery details were not accepted. Check your key or try after the lockout."); }
                }
                catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
                catch (Exception ex) { Messages.DbError(ex); }
            };
        }

        private static void AddField(TableLayoutPanel host, int row, string title, TextBox input)
        {
            TableLayoutPanel field = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1,
                Margin = new Padding(1, 1, 1, 6) };
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 25F));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            FlowLayoutPanel caption = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false,
                Margin = Padding.Empty, Padding = Padding.Empty };
            caption.Controls.Add(new Label { Text = title, AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9.3F), ForeColor = RecoveryStyle.Coffee });
            caption.Controls.Add(new Label { Text = "*", AutoSize = true, ForeColor = Color.Firebrick,
                Font = new Font("Segoe UI Semibold", 9F), Margin = new Padding(3, 2, 0, 0) });
            field.Controls.Add(caption, 0, 0);
            input.Dock = DockStyle.Fill;
            input.Margin = Padding.Empty;
            input.Font = new Font("Segoe UI", 11F);
            input.BorderStyle = BorderStyle.FixedSingle;
            input.BackColor = RecoveryStyle.Cream;
            field.Controls.Add(input, 0, 1);
            host.Controls.Add(field, 0, row);
        }
    }
}
