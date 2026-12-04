using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LittleEreseSystemV3.Helpers
{
    /// <summary>
    /// The single place that holds the spa's colors, fonts and the shared control styles.
    /// It touches no files and no database, so it is safe to call from anywhere.
    ///
    /// Note: .Designer.cs files must NOT call these methods (the Designer cannot run them),
    /// they copy the same Color.FromArgb literals instead. These methods are for the
    /// Load events (runtime styling).
    /// </summary>
    internal static class Theme
    {
        // ---- Brand palette ----
        public static readonly Color Primary = Color.FromArgb(0x9A, 0x73, 0x2F);
        public static readonly Color PrimaryLight = Color.FromArgb(0xC1, 0x9A, 0x4A);
        public static readonly Color PrimaryDark = Color.FromArgb(0x5B, 0x43, 0x29);
        // Native window/title-bar brown. Kept slightly deeper than PrimaryDark so the
        // application chrome feels richer without making grids and buttons too heavy.
        public static readonly Color CaptionDark = Color.FromArgb(0x4A, 0x2F, 0x1D);
        public static readonly Color Accent = Color.FromArgb(0xC3, 0x86, 0x20);
        public static readonly Color SidebarBack = Color.FromArgb(0x3E, 0x31, 0x28);
        public static readonly Color SidebarText = Color.FromArgb(0xF6, 0xEE, 0xE3);
        public static readonly Color SidebarHover = Color.FromArgb(0x58, 0x45, 0x37);
        public static readonly Color AppBack = Color.FromArgb(0xF6, 0xF0, 0xE7);
        public static readonly Color Surface = Color.FromArgb(0xFF, 0xFC, 0xF7);
        public static readonly Color Border = Color.FromArgb(0xD4, 0xC1, 0xA2);
        public static readonly Color InputBack = Color.FromArgb(0xF3, 0xEB, 0xDD);
        public static readonly Color InputBorder = Color.FromArgb(0xB8, 0x9B, 0x72);
        public static readonly Color TextDark = Color.FromArgb(0x2D, 0x24, 0x1E);
        public static readonly Color TextMuted = Color.FromArgb(0x75, 0x68, 0x59);
        public static readonly Color Success = Color.FromArgb(0x3F, 0x74, 0x54);
        public static readonly Color Warning = Color.FromArgb(0xB1, 0x78, 0x2F);
        public static readonly Color Danger = Color.FromArgb(0xA3, 0x4D, 0x42);
        public static readonly Color Info = Color.FromArgb(0x4C, 0x71, 0x88);

        // The zebra stripe used by every grid (kept here so the Designer can copy it).
        public static readonly Color AlternateRow = Color.FromArgb(0xFB, 0xF7, 0xF0);

        // ---- Status colors (appointment status, payment status, promotion status) ----
        public static readonly Color StatusUpcoming = PrimaryLight;
        public static readonly Color StatusOngoing = Info;
        public static readonly Color StatusCompleted = Success;
        public static readonly Color StatusCancelled = Danger;
        public static readonly Color StatusRescheduled = Warning;

        // ---- Fonts ----
        public static readonly Font BodyFont = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font BoldFont = new Font("Segoe UI Semibold", 10F, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font HeadingFont = new Font("Segoe UI Semibold", 16F, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font TitleFont = new Font("Segoe UI Semibold", 22F, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font SmallFont = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font IconFont = new Font("Segoe MDL2 Assets", 12F, FontStyle.Regular, GraphicsUnit.Point);

        /// <summary>
        /// Shared runtime defaults. Do not change the Form.Font here: WinForms uses the Designer
        /// font as part of its AutoScale baseline, and replacing it after InitializeComponent can
        /// resize inherited controls and cause clipping/alignment changes across forms.
        /// Runtime-created controls set their fonts explicitly where needed.
        /// </summary>
        public static void ApplyFormDefaults(Form form)
        {
            if (form == null) return;
            form.AutoScaleMode = AutoScaleMode.Font;
            form.BackColor = AppBack;
            StyleInputs(form);
            TryApplyDarkCaption(form);
        }


        /// <summary>
        /// Gives text-entry and picker controls a warmer, slightly darker field background so
        /// they remain visually distinct from the cream page surface. Safe to call repeatedly.
        /// </summary>
        public static void StyleInputs(Control root)
        {
            if (root == null) return;

            foreach (Control control in root.Controls)
            {
                TextBox textBox = control as TextBox;
                if (textBox != null)
                {
                    textBox.BackColor = textBox.ReadOnly ? Color.FromArgb(0xF1, 0xEC, 0xE5) : InputBack;
                    textBox.ForeColor = TextDark;
                    if (textBox.BorderStyle != BorderStyle.None) textBox.BorderStyle = BorderStyle.FixedSingle;
                }
                else
                {
                    MaskedTextBox masked = control as MaskedTextBox;
                    if (masked != null)
                    {
                        masked.BackColor = InputBack;
                        masked.ForeColor = TextDark;
                        masked.BorderStyle = BorderStyle.FixedSingle;
                    }
                    else
                    {
                        ComboBox combo = control as ComboBox;
                        if (combo != null)
                        {
                            combo.BackColor = InputBack;
                            combo.ForeColor = TextDark;
                            combo.FlatStyle = FlatStyle.Standard;
                        }
                        else
                        {
                            DateTimePicker date = control as DateTimePicker;
                            if (date != null)
                            {
                                date.BackColor = InputBack;
                                date.ForeColor = TextDark;
                                date.CalendarMonthBackground = InputBack;
                                date.CalendarForeColor = TextDark;
                            }
                            else
                            {
                                NumericUpDown numeric = control as NumericUpDown;
                                if (numeric != null)
                                {
                                    numeric.BackColor = InputBack;
                                    numeric.ForeColor = TextDark;
                                    numeric.BorderStyle = BorderStyle.FixedSingle;
                                }
                                else
                                {
                                    CheckedListBox checkedList = control as CheckedListBox;
                                    if (checkedList != null)
                                    {
                                        checkedList.BackColor = InputBack;
                                        checkedList.ForeColor = TextDark;
                                        checkedList.BorderStyle = BorderStyle.FixedSingle;
                                    }
                                    else
                                    {
                                        RichTextBox rich = control as RichTextBox;
                                        if (rich != null)
                                        {
                                            rich.BackColor = InputBack;
                                            rich.ForeColor = TextDark;
                                            rich.BorderStyle = BorderStyle.FixedSingle;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                if (control.HasChildren) StyleInputs(control);
            }
        }

        // Windows 11/modern Windows: harmonize the native title bar with the Little Erese palette.
        // Unsupported Windows versions simply ignore this and keep the system title bar.
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private static void TryApplyDarkCaption(Form form)
        {
            if (form == null) return;
            try
            {
                IntPtr handle = form.Handle;
                int caption = ToColorRef(CaptionDark);
                int border = ToColorRef(CaptionDark);
                int text = ToColorRef(Color.White);
                DwmSetWindowAttribute(handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
                DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));
                DwmSetWindowAttribute(handle, DWMWA_TEXT_COLOR, ref text, sizeof(int));
            }
            catch
            {
                // Cosmetic only; never block a form from opening because the OS does not support it.
            }
        }

        private static int ToColorRef(Color color)
        {
            return color.R | (color.G << 8) | (color.B << 16);
        }

        /// <summary>Gold button with white text - used for the main action on a screen.</summary>
        public static void StylePrimaryButton(Button button)
        {
            if (button == null) return;
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.Font = BodyFont;
            button.BackColor = Primary;
            button.ForeColor = Color.White;
            button.FlatAppearance.BorderColor = PrimaryDark;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = PrimaryLight;
            button.FlatAppearance.MouseDownBackColor = PrimaryDark;
        }

        /// <summary>White button with a gold border - used for Cancel, Close and other light actions.</summary>
        public static void StyleSecondaryButton(Button button)
        {
            if (button == null) return;
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.Font = BodyFont;
            button.BackColor = Color.White;
            button.ForeColor = Primary;
            button.FlatAppearance.BorderColor = Primary;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = AppBack;
            button.FlatAppearance.MouseDownBackColor = Border;
        }

        /// <summary>Red button - used for Delete and other actions that cannot be undone.</summary>
        public static void StyleDangerButton(Button button)
        {
            if (button == null) return;
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.Font = BodyFont;
            button.BackColor = Danger;
            button.ForeColor = Color.White;
            button.FlatAppearance.BorderColor = Danger;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xB8, 0x6E, 0x63);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(0x7F, 0x43, 0x3C);
        }

        /// <summary>Green recovery action: restoring archived services or reactivating accounts.</summary>
        public static void StyleSuccessButton(Button button)
        {
            if (button == null) return;
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.Font = BodyFont;
            button.BackColor = Success;
            button.ForeColor = Color.White;
            button.FlatAppearance.BorderColor = Color.FromArgb(0x2B, 0x59, 0x40);
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(0x4C, 0x86, 0x60);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(0x2F, 0x62, 0x47);
        }

        /// <summary>Gives every DataGridView in the app the same clean, readable look.</summary>
        public static void StyleGrid(DataGridView grid)
        {
            if (grid == null) return;

            grid.ReadOnly = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.BackgroundColor = Surface;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.GridColor = Border;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.RowTemplate.Height = 30;
            grid.ColumnHeadersHeight = 34;
            grid.Font = BodyFont;

            grid.ColumnHeadersDefaultCellStyle.BackColor = PrimaryDark;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            grid.ColumnHeadersDefaultCellStyle.Font = BoldFont;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = PrimaryDark;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.White;
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 4, 0);

            grid.DefaultCellStyle.BackColor = Surface;
            grid.DefaultCellStyle.ForeColor = TextDark;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(0xEA, 0xDE, 0xC8);
            grid.DefaultCellStyle.SelectionForeColor = TextDark;
            grid.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
            grid.AlternatingRowsDefaultCellStyle.BackColor = AlternateRow;
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = Color.FromArgb(0xEA, 0xDE, 0xC8);
            grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = TextDark;
        }

        /// <summary>
        /// Maps a status word (from the database) to the color used in grids and labels.
        /// Anything unknown becomes the muted gray so a new status never crashes the screen.
        /// </summary>
        public static Color StatusColor(string status)
        {
            if (string.IsNullOrEmpty(status)) return TextMuted;

            string value = status.Trim().ToLowerInvariant();
            switch (value)
            {
                case "upcoming":
                    return StatusUpcoming;
                case "ongoing":
                case "in progress":
                    return StatusOngoing;
                case "awaiting outcome":
                    return Warning;
                case "completed":
                    return StatusCompleted;
                case "cancelled":
                case "canceled":
                case "no show":
                    return StatusCancelled;
                case "rescheduled":
                    return StatusRescheduled;

                // Payment / promotion / account words that mean "good".
                case "paid":
                case "verified":
                case "active":
                case "applied":
                    return Success;

                // Words that mean "something is wrong or finished".
                case "unpaid":
                case "rejected":
                case "inactive":
                case "forfeited":
                case "expired":
                    return Danger;

                // Words that need someone to look at them.
                case "partial":
                case "pending":
                case "held":
                    return Warning;

                default:
                    return TextMuted;
            }
        }
    }
}
