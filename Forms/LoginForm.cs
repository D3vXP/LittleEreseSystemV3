using System;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    public partial class LoginForm : Form
    {
        // POLISH: the owner may want a different number of tries or a different waiting time.
        private const int MaxFailedAttempts = 5;
        private const int LockoutSeconds = 30;

        // How many wrong passwords in a row, and until when the login is blocked.
        // Kept in memory on purpose: closing the app also clears the block.
        private int _failedAttempts;
        private DateTime _lockedUntil = DateTime.MinValue;

        public LoginForm()
        {
            InitializeComponent();
        }

        private void LoginForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.ApplyFormDefaults(this);

            // Images are loaded here and not in the Designer, because the Designer cannot read
            // the Assets folder.
            picLogo.Image = IconHelper.Photo("BusinessIcon") ?? IconHelper.Photo("BusinessLogoIcon");
            ApplyRedesign();

            StyleLoginButton();

            btnShowPassword.Font = Theme.IconFont;
            btnShowPassword.Text = IconHelper.Glyph.View;

            lblError.Text = string.Empty;
            txtUsername.Focus();
        }


        private void ApplyRedesign()
        {
            SuspendLayout();

            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1180, 690);
            MinimumSize = new Size(1120, 650);
            FormBorderStyle = FormBorderStyle.Sizable;
            BackColor = Color.FromArgb(0xED, 0xDE, 0xCB);
            Controls.Clear();

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Margin = Padding.Empty;
            root.Padding = Padding.Empty;
            root.ColumnCount = 2;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));
            root.RowCount = 1;
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(root);

            // Left hero: use the approved warm spa artwork as the visual anchor.
            Panel heroHost = new Panel();
            heroHost.Dock = DockStyle.Fill;
            heroHost.Margin = Padding.Empty;
            heroHost.Padding = new Padding(12, 16, 12, 16);
            heroHost.BackColor = Color.FromArgb(0x5A, 0x3B, 0x28);
            root.Controls.Add(heroHost, 0, 0);

            Panel heroFrame = CreateRoundedPanel(
                Color.FromArgb(0x52, 0x35, 0x25),
                Color.FromArgb(0x7D, 0x58, 0x3A), 8);
            heroFrame.Dock = DockStyle.Fill;
            heroFrame.Margin = Padding.Empty;
            heroFrame.Padding = new Padding(2);
            heroHost.Controls.Add(heroFrame);

            picSide.Parent = heroFrame;
            picSide.Dock = DockStyle.Fill;
            picSide.Margin = Padding.Empty;
            // The artwork has no embedded window chrome, borders or duplicate captions.
            // Its crop was matched to this panel's aspect ratio to prevent distortion.
            picSide.SizeMode = PictureBoxSizeMode.StretchImage;
            picSide.Image = IconHelper.Photo("LoginLuxuryHero") ?? IconHelper.Photo("FullSpaImage");
            picSide.BackColor = Color.FromArgb(0x52, 0x35, 0x25);
            heroFrame.Controls.Add(picSide);
            ApplyRoundedRegion(picSide, 8);
            picSide.Resize += delegate { ApplyRoundedRegion(picSide, 8); };

            // Right side: a calm latte-toned canvas with one focused access card.
            Panel right = new Panel();
            right.Dock = DockStyle.Fill;
            right.Margin = Padding.Empty;
            right.Padding = new Padding(22, 26, 28, 26);
            right.BackColor = Color.FromArgb(0xEE, 0xDE, 0xC9);
            root.Controls.Add(right, 1, 0);

            TableLayoutPanel center = new TableLayoutPanel();
            center.Dock = DockStyle.Fill;
            center.Margin = Padding.Empty;
            center.ColumnCount = 3;
            center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            center.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 430F));
            center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            center.RowCount = 3;
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            center.RowStyles.Add(new RowStyle(SizeType.Absolute, 588F));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            right.Controls.Add(center);

            Panel cardShadow = CreateRoundedPanel(
                Color.FromArgb(0xD8, 0xBD, 0x9F),
                Color.FromArgb(0xD8, 0xBD, 0x9F), 8);
            cardShadow.Dock = DockStyle.Fill;
            cardShadow.Margin = new Padding(3, 4, 3, 4);
            center.Controls.Add(cardShadow, 1, 1);

            Panel card = CreateRoundedPanel(
                Color.FromArgb(0xFB, 0xF4, 0xE9),
                Color.FromArgb(0xD8, 0xBD, 0x9F), 8);
            card.Dock = DockStyle.Fill;
            card.Margin = Padding.Empty;
            card.Padding = new Padding(36, 24, 36, 26);
            cardShadow.Controls.Add(card);

            TableLayoutPanel form = new TableLayoutPanel();
            form.Dock = DockStyle.Fill;
            form.BackColor = Color.FromArgb(0xFB, 0xF4, 0xE9);
            form.Margin = Padding.Empty;
            form.Padding = Padding.Empty;
            form.ColumnCount = 1;
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            form.RowCount = 12;
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 66F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 18F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));
            form.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            card.Controls.Add(form);

            picLogo.Parent = form;
            picLogo.Dock = DockStyle.Fill;
            picLogo.Margin = new Padding(82, 5, 82, 5);
            picLogo.SizeMode = PictureBoxSizeMode.Zoom;
            picLogo.Image = IconHelper.Photo("BusinessIcon") ?? IconHelper.Photo("BusinessLogoIcon");
            picLogo.BackColor = Color.Transparent;
            form.Controls.Add(picLogo, 0, 0);

            lblTitle.Parent = form;
            lblTitle.Dock = DockStyle.Fill;
            lblTitle.Margin = Padding.Empty;
            lblTitle.AutoSize = false;
            lblTitle.Text = "Welcome back";
            lblTitle.Font = new Font("Georgia", 26F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(0x3B, 0x27, 0x1E);
            lblTitle.BackColor = Color.Transparent;
            lblTitle.TextAlign = ContentAlignment.MiddleCenter;
            form.Controls.Add(lblTitle, 0, 1);

            lblTagline.Parent = form;
            lblTagline.Dock = DockStyle.Fill;
            lblTagline.Margin = new Padding(16, 0, 16, 0);
            lblTagline.AutoSize = false;
            lblTagline.Text = "A calm, organized workspace for\r\nthe Little Erese's team.";
            lblTagline.Font = new Font("Segoe UI", 10F);
            lblTagline.ForeColor = Color.FromArgb(0x8A, 0x6C, 0x58);
            lblTagline.BackColor = Color.Transparent;
            lblTagline.TextAlign = ContentAlignment.TopCenter;
            form.Controls.Add(lblTagline, 0, 2);
            lblSubtitle.Visible = false;

            TableLayoutPanel ornament = new TableLayoutPanel();
            ornament.Dock = DockStyle.Fill;
            ornament.Margin = new Padding(54, 0, 54, 0);
            ornament.ColumnCount = 3;
            ornament.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            ornament.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30F));
            ornament.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            ornament.RowCount = 1;
            ornament.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            form.Controls.Add(ornament, 0, 3);

            Panel leftLine = new Panel();
            leftLine.Height = 1;
            leftLine.Dock = DockStyle.Bottom;
            leftLine.Margin = new Padding(0, 0, 8, 13);
            leftLine.BackColor = Color.FromArgb(0xB9, 0x8B, 0x63);
            ornament.Controls.Add(leftLine, 0, 0);

            Label leaf = new Label();
            leaf.Dock = DockStyle.Fill;
            leaf.Margin = Padding.Empty;
            leaf.Text = "◆";
            leaf.Font = new Font("Segoe UI Symbol", 9F);
            leaf.ForeColor = Color.FromArgb(0xA9, 0x78, 0x4E);
            leaf.TextAlign = ContentAlignment.MiddleCenter;
            ornament.Controls.Add(leaf, 1, 0);

            Panel rightLine = new Panel();
            rightLine.Height = 1;
            rightLine.Dock = DockStyle.Bottom;
            rightLine.Margin = new Padding(8, 0, 0, 13);
            rightLine.BackColor = Color.FromArgb(0xB9, 0x8B, 0x63);
            ornament.Controls.Add(rightLine, 2, 0);

            lblUsername.Parent = form;
            lblUsername.Dock = DockStyle.Fill;
            lblUsername.Margin = Padding.Empty;
            lblUsername.Text = "Username";
            lblUsername.Font = new Font("Segoe UI Semibold", 10F);
            lblUsername.ForeColor = Color.FromArgb(0x3B, 0x2A, 0x22);
            lblUsername.BackColor = Color.Transparent;
            lblUsername.TextAlign = ContentAlignment.BottomLeft;
            form.Controls.Add(lblUsername, 0, 4);

            Panel usernameBox = CreateLoginInputBox();
            usernameBox.Margin = new Padding(0, 5, 0, 0);
            usernameBox.Padding = new Padding(1);
            form.Controls.Add(usernameBox, 0, 5);
            txtUsername.Parent = usernameBox;
            txtUsername.Dock = DockStyle.None;
            txtUsername.Margin = Padding.Empty;
            txtUsername.BorderStyle = BorderStyle.None;
            txtUsername.Font = new Font("Segoe UI", 10.5F);
            txtUsername.BackColor = Color.FromArgb(0xF1, 0xE4, 0xD4);
            txtUsername.ForeColor = Color.FromArgb(0x3B, 0x2A, 0x22);
            usernameBox.Controls.Add(txtUsername);
            Action alignUsername = delegate
            {
                txtUsername.SetBounds(14,
                    Math.Max(1, (usernameBox.ClientSize.Height - txtUsername.PreferredHeight) / 2),
                    Math.Max(1, usernameBox.ClientSize.Width - 28),
                    txtUsername.PreferredHeight);
            };
            usernameBox.Resize += delegate { alignUsername(); };
            txtUsername.FontChanged += delegate { alignUsername(); };
            alignUsername();

            lblPassword.Parent = form;
            lblPassword.Dock = DockStyle.Fill;
            lblPassword.Margin = Padding.Empty;
            lblPassword.Text = "Password";
            lblPassword.Font = new Font("Segoe UI Semibold", 10F);
            lblPassword.ForeColor = Color.FromArgb(0x3B, 0x2A, 0x22);
            lblPassword.BackColor = Color.Transparent;
            lblPassword.TextAlign = ContentAlignment.BottomLeft;
            form.Controls.Add(lblPassword, 0, 7);

            Panel passwordBox = CreateLoginInputBox();
            passwordBox.Margin = new Padding(0, 5, 0, 0);
            // Inset the child layout by one pixel so it cannot paint over the
            // exact same rounded outline used by the username field.
            passwordBox.Padding = new Padding(1);
            form.Controls.Add(passwordBox, 0, 8);

            TableLayoutPanel passwordLayout = new TableLayoutPanel();
            passwordLayout.Dock = DockStyle.Fill;
            passwordLayout.Margin = Padding.Empty;
            passwordLayout.Padding = Padding.Empty;
            passwordLayout.ColumnCount = 2;
            passwordLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            passwordLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46F));
            passwordLayout.RowCount = 1;
            passwordLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            passwordBox.Controls.Add(passwordLayout);

            // A TableLayoutPanel positions its direct children on every layout pass.
            // Use a normal host panel for the single-line password textbox so the
            // manually centered bounds cannot be overwritten by table layout.
            Panel passwordTextHost = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = Color.FromArgb(0xF1, 0xE4, 0xD4)
            };
            passwordLayout.Controls.Add(passwordTextHost, 0, 0);
            txtPassword.Parent = passwordTextHost;
            txtPassword.Dock = DockStyle.None;
            txtPassword.AutoSize = true;
            txtPassword.Margin = Padding.Empty;
            txtPassword.BorderStyle = BorderStyle.None;
            txtPassword.Font = new Font("Segoe UI", 10.5F);
            txtPassword.BackColor = Color.FromArgb(0xF1, 0xE4, 0xD4);
            txtPassword.ForeColor = Color.FromArgb(0x3B, 0x2A, 0x22);
            passwordTextHost.Controls.Add(txtPassword);
            Action alignPassword = delegate
            {
                int textHeight = Math.Max(1, txtPassword.PreferredHeight);
                txtPassword.SetBounds(14,
                    Math.Max(0, (passwordTextHost.ClientSize.Height - textHeight) / 2),
                    Math.Max(1, passwordTextHost.ClientSize.Width - 28),
                    textHeight);
            };
            passwordTextHost.Resize += delegate { alignPassword(); };
            txtPassword.FontChanged += delegate { alignPassword(); };
            alignPassword();

            btnShowPassword.Parent = passwordLayout;
            btnShowPassword.Dock = DockStyle.Fill;
            btnShowPassword.Margin = Padding.Empty;
            btnShowPassword.FlatStyle = FlatStyle.Flat;
            btnShowPassword.FlatAppearance.BorderSize = 0;
            btnShowPassword.BackColor = Color.FromArgb(0xF1, 0xE4, 0xD4);
            btnShowPassword.ForeColor = Color.FromArgb(0x9B, 0x77, 0x5D);
            btnShowPassword.Cursor = Cursors.Hand;
            passwordLayout.Controls.Add(btnShowPassword, 1, 0);

            // Keep recovery beside the password field, not below the Sign In button.
            TableLayoutPanel statusLine = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            statusLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 63F));
            statusLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37F));
            form.Controls.Add(statusLine, 0, 9);
            lblError.Parent = statusLine;
            lblError.Dock = DockStyle.Fill;
            lblError.Margin = new Padding(0, 2, 0, 0);
            lblError.AutoSize = false;
            lblError.Font = new Font("Segoe UI", 8.6F);
            lblError.ForeColor = Theme.Danger;
            lblError.BackColor = Color.Transparent;
            lblError.TextAlign = ContentAlignment.MiddleLeft;
            statusLine.Controls.Add(lblError, 0, 0);

            LinkLabel forgot = new LinkLabel { Text = "Forgot Password?", Dock = DockStyle.Fill,
                Margin = Padding.Empty, LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Color.FromArgb(126, 80, 43), ActiveLinkColor = Color.FromArgb(91, 53, 28),
                VisitedLinkColor = Color.FromArgb(126, 80, 43),
                Font = new Font("Segoe UI Semibold", 9F),
                TextAlign = ContentAlignment.MiddleRight, TabStop = true };
            statusLine.Controls.Add(forgot, 1, 0);
            forgot.LinkClicked += delegate
            {
                using (ForgotPasswordForm recovery = new ForgotPasswordForm(txtUsername.Text))
                    recovery.ShowDialog(this);
            };

            btnLogin.Parent = form;
            btnLogin.Dock = DockStyle.None;
            btnLogin.Anchor = AnchorStyles.None;
            btnLogin.Size = new Size(258, 42);
            btnLogin.Margin = new Padding(0, 2, 0, 0);
            btnLogin.Text = "Sign In   →";
            btnLogin.Font = new Font("Georgia", 11.5F, FontStyle.Bold);
            if (btnLogin is SmoothLoginButton)
                ((SmoothLoginButton)btnLogin).CornerRadius = 7;
            form.Controls.Add(btnLogin, 0, 10);
            AcceptButton = btnLogin;
            txtUsername.BackColor = Color.FromArgb(0xF1, 0xE4, 0xD4);
            txtPassword.BackColor = Color.FromArgb(0xF1, 0xE4, 0xD4);
            btnShowPassword.BackColor = Color.FromArgb(0xF1, 0xE4, 0xD4);

            ResumeLayout(true);
        }

        private void StyleLoginButton()
        {
            btnLogin.FlatStyle = FlatStyle.Flat;
            btnLogin.Cursor = Cursors.Hand;
            btnLogin.BackColor = Color.FromArgb(0x7A, 0x49, 0x27);
            btnLogin.ForeColor = Color.White;
            btnLogin.FlatAppearance.BorderColor = Color.FromArgb(0x6B, 0x3E, 0x22);
            btnLogin.FlatAppearance.BorderSize = 1;
            btnLogin.FlatAppearance.MouseOverBackColor = Color.FromArgb(0x8A, 0x57, 0x32);
            btnLogin.FlatAppearance.MouseDownBackColor = Color.FromArgb(0x5F, 0x36, 0x20);
            btnLogin.Font = new Font("Georgia", 11.5F, FontStyle.Bold);
            btnLogin.FlatAppearance.BorderSize = 0;
            btnLogin.UseVisualStyleBackColor = false;
            if (btnLogin is SmoothLoginButton)
                ((SmoothLoginButton)btnLogin).CornerRadius = 7;
        }

        private static Panel CreateRoundedPanel(Color backColor, Color borderColor, int radius)
        {
            Panel panel = new Panel();
            panel.BackColor = backColor;
            panel.Paint += delegate(object sender, PaintEventArgs e)
            {
                Panel target = sender as Panel;
                if (target == null || target.Width <= 1 || target.Height <= 1) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = CreateRoundedPath(new Rectangle(0, 0, target.Width - 1, target.Height - 1), radius))
                using (Pen pen = new Pen(borderColor, 1F))
                {
                    e.Graphics.DrawPath(pen, path);
                }
            };
            panel.Resize += delegate { ApplyRoundedRegion(panel, radius); };
            ApplyRoundedRegion(panel, radius);
            return panel;
        }

        private static Panel CreateLoginInputBox()
        {
            Panel box = CreateRoundedPanel(
                Color.FromArgb(0xF1, 0xE4, 0xD4),
                Color.FromArgb(0xBC, 0x99, 0x79), 6);
            box.Dock = DockStyle.Fill;
            box.Padding = Padding.Empty;
            return box;
        }

        private static void ApplyRoundedRegion(Control control, int radius)
        {
            if (control == null || control.Width <= 1 || control.Height <= 1) return;
            using (GraphicsPath path = CreateRoundedPath(new Rectangle(0, 0, control.Width - 1, control.Height - 1), radius))
            {
                Region old = control.Region;
                control.Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        private static GraphicsPath CreateRoundedPath(Rectangle rectangle, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (rectangle.Width <= 0 || rectangle.Height <= 0) return path;
            int diameter = Math.Max(2, Math.Min(radius * 2,
                Math.Min(rectangle.Width, rectangle.Height)));
            Rectangle arc = new Rectangle(rectangle.X, rectangle.Y, diameter, diameter);
            path.AddArc(arc, 180, 90);
            arc.X = rectangle.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = rectangle.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = rectangle.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void btnLogin_Click(object sender, EventArgs e)
        {
            string username = (txtUsername.Text ?? string.Empty).Trim();
            string password = txtPassword.Text ?? string.Empty;

            lblError.Text = string.Empty;

            // Too many wrong tries: refuse to even ask the database until the waiting time is over.
            int secondsLeft = LockoutSecondsLeft();
            if (secondsLeft > 0)
            {
                lblError.Text = "Too many failed attempts. Try again in " + secondsLeft + " seconds.";
                return;
            }

            if (username.Length == 0 || password.Length == 0)
            {
                lblError.Text = "Enter your username and password.";
                txtUsername.Focus();
                return;
            }

            DataRow user;
            try
            {
                user = UserRepository.Authenticate(username, password);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (user == null)
            {
                RegisterFailedAttempt();
                txtPassword.Clear();
                txtPassword.Focus();
                return;
            }

            // Correct password: clear the counter and remember who signed in.
            _failedAttempts = 0;
            _lockedUntil = DateTime.MinValue;

            int userId = Db.Get<int>(user["user_id"]);
            string fullName = Db.Get<string>(user["full_name"]);
            string role = Db.Get<string>(user["role"]);

            Session.Start(userId, fullName, username, role);
            ActivityRepository.Log(userId, "Login", "Authentication", "User logged in");
            // Only generate a key when none exists (first setup, consumed code,
            // or a password change). Do not rotate or show it at every login.
            try
            {
                string recoveryKey = RecoveryRepository.IssueForLogin(userId, false);
                if (!string.IsNullOrEmpty(recoveryKey))
                    using (RecoveryCodeForm recovery = new RecoveryCodeForm(recoveryKey, fullName))
                        recovery.ShowDialog(this);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                Session.End();
                return;
            }
            OpenMainForm();
        }

        private void btnShowPassword_Click(object sender, EventArgs e)
        {
            // One click switches between the dots and the readable password.
            bool wasHidden = txtPassword.UseSystemPasswordChar;

            txtPassword.UseSystemPasswordChar = !wasHidden;
            btnShowPassword.Text = wasHidden ? IconHelper.Glyph.Hide : IconHelper.Glyph.View;

            // Keep the caret where the user was typing.
            txtPassword.Focus();
            txtPassword.SelectionStart = txtPassword.TextLength;
        }

        /// <summary>Shows the main screen and hides the login screen.</summary>
        private void OpenMainForm()
        {
            MainForm main = new MainForm();
            main.FormClosed += new FormClosedEventHandler(MainForm_FormClosed);

            Hide();
            main.Show();
        }

        /// <summary>
        /// After the main screen closes: a log out comes back here, closing the window exits the app.
        /// </summary>
        private void MainForm_FormClosed(object sender, FormClosedEventArgs e)
        {
            MainForm main = sender as MainForm;

            if (main != null && main.LoggedOut)
            {
                Session.End();

                txtUsername.Clear();
                txtPassword.Clear();
                lblError.Text = string.Empty;

                Show();
                txtUsername.Focus();
            }
            else
            {
                Application.Exit();
            }
        }

        /// <summary>Counts one wrong password and starts the waiting time after too many.</summary>
        private void RegisterFailedAttempt()
        {
            _failedAttempts++;

            if (_failedAttempts >= MaxFailedAttempts)
            {
                _lockedUntil = DateTime.Now.AddSeconds(LockoutSeconds);
                _failedAttempts = 0;

                lblError.Text = "Too many failed attempts. Try again in " + LockoutSeconds + " seconds.";
            }
            else
            {
                lblError.Text = "Invalid username or password.";
            }
        }

        /// <summary>Seconds the user still has to wait, or 0 when the login is open.</summary>
        private int LockoutSecondsLeft()
        {
            if (_lockedUntil <= DateTime.Now) return 0;

            return (int)Math.Ceiling((_lockedUntil - DateTime.Now).TotalSeconds);
        }
    }

    /// <summary>
    /// Flat login button painted with an antialiased GDI+ path instead of a clipped
    /// rectangular native button region, keeping its corners smooth at every size.
    /// </summary>
    internal sealed class SmoothLoginButton : Button
    {
        private bool _hovered;
        private bool _pressed;

        public int CornerRadius { get; set; }

        public SmoothLoginButton()
        {
            CornerRadius = 13;
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) _pressed = true;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Color parentColor = Parent == null ? SystemColors.Control : Parent.BackColor;
            g.Clear(parentColor);

            Rectangle bounds = ClientRectangle;
            bounds.Width = Math.Max(1, bounds.Width - 1);
            bounds.Height = Math.Max(1, bounds.Height - 1);
            int diameter = Math.Max(2, Math.Min(CornerRadius * 2,
                Math.Min(bounds.Width, bounds.Height)));
            using (GraphicsPath path = new GraphicsPath())
            {
                Rectangle arc = new Rectangle(bounds.X, bounds.Y, diameter, diameter);
                path.AddArc(arc, 180, 90);
                arc.X = bounds.Right - diameter;
                path.AddArc(arc, 270, 90);
                arc.Y = bounds.Bottom - diameter;
                path.AddArc(arc, 0, 90);
                arc.X = bounds.Left;
                path.AddArc(arc, 90, 90);
                path.CloseFigure();

                Color fill = BackColor;
                if (!Enabled) fill = ControlPaint.Light(BackColor);
                else if (_pressed && FlatAppearance.MouseDownBackColor != Color.Empty)
                    fill = FlatAppearance.MouseDownBackColor;
                else if (_hovered && FlatAppearance.MouseOverBackColor != Color.Empty)
                    fill = FlatAppearance.MouseOverBackColor;

                using (SolidBrush brush = new SolidBrush(fill))
                    g.FillPath(brush, path);
                if (FlatAppearance.BorderSize > 0)
                {
                    using (Pen border = new Pen(FlatAppearance.BorderColor, FlatAppearance.BorderSize))
                        g.DrawPath(border, path);
                }
            }

            TextRenderer.DrawText(g, Text, Font, ClientRectangle,
                Enabled ? ForeColor : SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
}
