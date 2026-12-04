using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using LittleEreseSystemV3.Controls;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    public partial class MainForm : Form
    {
        // Sidebar widths: the full menu, and the collapsed strip that keeps only the icons.
        private const int SidebarExpandedWidth = 240;
        private const int SidebarCollapsedWidth = 68;

        // 16 px keeps the icon and the caption together. A wider indent pushed the caption to the
        // middle of the button, because a WinForms button centers text and image as one group.
        private const int ButtonTextPadding = 16;
        private const int ButtonIconPadding = 16;

        // The sidebar icons, and the empty pixels added after each one so the caption is not
        // glued to the icon (WinForms does not put any space between image and text itself).
        private const int NavIconSize = 22;
        private const int NavIconGap = 10;

        // The page keys used by Navigate. Kept as constants so a typo is a build error.
        private const string PageDashboard = "Dashboard";
        private const string PageAppointments = "Appointments";
        private const string PageClients = "Clients";
        private const string PageServices = "Services";
        private const string PagePromotions = "Promotions";
        private const string PageBilling = "Billing";
        private const string PageCommissions = "Commissions";
        private const string PageReports = "Reports";
        private const string PageStaffManagement = "StaffManagement";
        private const string PageFileMaintenance = "FileMaintenance";
        private const string PageBackupRestore = "BackupRestore";
        private const string PageActivityLog = "ActivityLog";
        private const string PageSettings = "Settings";

        // Remembers the caption of every navigation button, so collapsing the sidebar can clear
        // the texts and expanding it can put them back.
        private readonly Dictionary<Button, string> _navButtonTexts = new Dictionary<Button, string>();
        private readonly List<Label> _navCategoryLabels = new List<Label>();
        private Button _btnNavStaffManagement;
        private Button _btnNavBackupRestore;

        private readonly Timer _clockTimer = new Timer();
        private Panel _clockPanel;
        private Label _clockDate;
        private Label _clockTime;
        private bool _sidebarCollapsed;

        // The page on screen right now, so it can be disposed when another one is opened.
        private UserControl _currentPage;

        public bool LoggedOut { get; private set; }

        public MainForm()
        {
            InitializeComponent();
            BuildStaffManagementNavButton();
            BuildBackupRestoreNavButton();
            BuildSidebarClock();
        }

        private void BuildSidebarClock()
        {
            _clockPanel = new Panel { Dock = DockStyle.Top, Height = 74,
                BackColor = Theme.SidebarBack, Padding = new Padding(13, 5, 9, 4) };
            Panel accent = new Panel { Dock = DockStyle.Bottom, Height = 2,
                BackColor = Color.FromArgb(196, 145, 71) };
            _clockDate = new Label { Dock = DockStyle.Top, Height = 25,
                Font = new Font("Segoe UI Semibold", 8.5F),
                ForeColor = Color.FromArgb(234, 208, 165), TextAlign = ContentAlignment.MiddleLeft };
            _clockTime = new Label { Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 16.5F),
                ForeColor = Color.FromArgb(255, 245, 220), TextAlign = ContentAlignment.MiddleLeft };
            _clockPanel.Controls.Add(_clockTime);
            _clockPanel.Controls.Add(_clockDate);
            _clockPanel.Controls.Add(accent);
            pnlSidebar.Controls.Add(_clockPanel);
            // Sits between the logo and the Dashboard button: docked right after pnlBrand
            // (taking pnlBrand's index makes WinForms dock it after the logo, before pnlNav).
            pnlSidebar.Controls.SetChildIndex(_clockPanel,
                pnlSidebar.Controls.GetChildIndex(pnlBrand));
            _clockTimer.Interval = 1000;
            _clockTimer.Tick += delegate { UpdateSidebarClock(); };
            UpdateSidebarClock();
            _clockTimer.Start();
            FormClosed += delegate { _clockTimer.Stop(); _clockTimer.Dispose(); };
        }

        private void UpdateSidebarClock()
        {
            if (_clockPanel == null) return;
            DateTime now = DateTime.Now;
            _clockDate.Text = _sidebarCollapsed ? "LIVE" : now.ToString("dddd, MMM dd yyyy");
            _clockTime.Text = _sidebarCollapsed ? now.ToString("h:mm") : now.ToString("h:mm:ss tt");
            // Do not create a new GDI Font on every one-second timer tick.
            float wanted = _sidebarCollapsed ? 12F : 16.5F;
            if (Math.Abs(_clockTime.Font.Size - wanted) > 0.1F)
            {
                Font old = _clockTime.Font;
                _clockTime.Font = new Font("Segoe UI Semibold", wanted);
                old.Dispose();
            }
            _clockPanel.Padding = _sidebarCollapsed ? new Padding(8, 5, 4, 4) : new Padding(13, 5, 9, 4);
        }

        private void BuildStaffManagementNavButton()
        {
            _btnNavStaffManagement = new Button();
            _btnNavStaffManagement.Name = "btnNavStaffManagement";
            _btnNavStaffManagement.Text = "Staff Management";
            _btnNavStaffManagement.Height = 48;
            _btnNavStaffManagement.Width = SidebarExpandedWidth;
            _btnNavStaffManagement.FlatStyle = FlatStyle.Flat;
            _btnNavStaffManagement.FlatAppearance.BorderSize = 0;
            _btnNavStaffManagement.TextAlign = ContentAlignment.MiddleLeft;
            _btnNavStaffManagement.Padding = new Padding(ButtonTextPadding, 0, 0, 0);
            _btnNavStaffManagement.Cursor = Cursors.Hand;
            _btnNavStaffManagement.Click += delegate { Navigate(PageStaffManagement); };
            pnlNav.Controls.Add(_btnNavStaffManagement);
        }

        private void BuildBackupRestoreNavButton()
        {
            _btnNavBackupRestore = new Button();
            _btnNavBackupRestore.Name = "btnNavBackupRestore";
            _btnNavBackupRestore.Text = "Backup / Restore";
            _btnNavBackupRestore.Height = 48;
            _btnNavBackupRestore.Width = SidebarExpandedWidth;
            _btnNavBackupRestore.FlatStyle = FlatStyle.Flat;
            _btnNavBackupRestore.FlatAppearance.BorderSize = 0;
            _btnNavBackupRestore.TextAlign = ContentAlignment.MiddleLeft;
            _btnNavBackupRestore.Padding = new Padding(ButtonTextPadding, 0, 0, 0);
            _btnNavBackupRestore.Cursor = Cursors.Hand;
            _btnNavBackupRestore.Click += delegate { Navigate(PageBackupRestore); };
            pnlNav.Controls.Add(_btnNavBackupRestore);
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.ApplyFormDefaults(this);

            WindowState = FormWindowState.Maximized;

            LoadImages();
            ApplyShellRedesign();
            ApplyRoleVisibility();
            ArrangeNavigation();

            lblUserName.Text = Session.FullName;
            lblUserRole.Text = Session.Role;

            Navigate(PageDashboard);
        }

        private void ApplyShellRedesign()
        {
            BackColor = Theme.AppBack;
            pnlSidebar.BackColor = Theme.SidebarBack;
            pnlNav.BackColor = pnlSidebar.BackColor;
            pnlBrand.BackColor = pnlSidebar.BackColor;
            lblVersion.BackColor = pnlSidebar.BackColor;
            pnlHeader.BackColor = Theme.Surface;
            pnlContent.BackColor = Theme.AppBack;
            pnlHeaderLine.BackColor = Theme.Border;

            lblVersion.ForeColor = Color.FromArgb(186, 164, 141);
            lblPageTitle.ForeColor = Theme.TextDark;
            lblUserName.ForeColor = Theme.TextDark;
            lblUserRole.ForeColor = Theme.TextMuted;

            btnMenuToggle.BackColor = Color.White;
            btnMenuToggle.FlatAppearance.BorderSize = 0;
            btnSettings.BackColor = Color.White;
            btnSettings.FlatAppearance.BorderSize = 0;
            btnLogout.BackColor = Color.White;
            btnLogout.FlatAppearance.BorderSize = 0;

            foreach (Button button in NavButtons())
            {
                button.BackColor = pnlSidebar.BackColor;
                button.ForeColor = Theme.SidebarText;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = Theme.SidebarHover;
                button.FlatAppearance.MouseDownBackColor = Theme.PrimaryDark;
                button.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
            }
        }

        /// <summary>
        /// Opens a page inside pnlContent. Every accepted key builds a NEW instance of its
        /// UserControl, so a page always starts with fresh data.
        /// The previous page is disposed so a long session cannot fill the memory with old screens.
        /// The optional argument is handed to the page that knows how to use it (for example the
        /// day the Appointments page must open on).
        /// </summary>
        public void Navigate(string pageKey, object argument = null)
        {
            if (string.IsNullOrEmpty(pageKey)) return;
            // On the owner side these editors live in File Maintenance.
            if (Session.IsAdmin && (pageKey == PageServices || pageKey == PagePromotions || pageKey == PageStaffManagement))
            {
                argument = pageKey;
                pageKey = PageFileMaintenance;
            }

            // Admin only pages stay hidden for Staff, and this is the second guard in code
            // (the first one is ApplyRoleVisibility).
            if (!Session.IsAdmin && IsAdminPage(pageKey)) return;

            UserControl page;
            try
            {
                page = CreatePage(pageKey);
                ApplyArgument(page, argument);
            }
            catch (Exception ex)
            {
                // One broken page must never close the whole app.
                Messages.Error(ex.Message);
                return;
            }

            if (page == null) return;

            UserControl previous = _currentPage;

            pnlContent.SuspendLayout();

            // Detach and dispose before the new page is added, so for a moment there is
            // exactly one page inside pnlContent.
            if (previous != null)
            {
                pnlContent.Controls.Remove(previous);
                previous.Dispose();
            }

            page.Dock = DockStyle.Fill;
            pnlContent.Controls.Add(page);
            _currentPage = page;
            Theme.StyleInputs(page);

            pnlContent.ResumeLayout();

            lblPageTitle.Text = PageTitle(pageKey);
            HighlightNavButton(pageKey);
        }

        /// <summary>
        /// Shows the Appointments page on a particular day. The date is set on the new page
        /// BEFORE it is loaded, because ucAppointments reads StartDate in its Load event.
        /// </summary>
        public void OpenAppointments(DateTime date)
        {
            Navigate(PageAppointments, date);
        }

        /// <summary>Opens Billing and focuses one appointment, used after a new booking.</summary>
        public void OpenBilling(int appointmentId)
        {
            Navigate(PageBilling, appointmentId);
        }

        public void OpenBillingForCompletion(int appointmentId, int appointmentServiceId)
        {
            Navigate(PageBilling, appointmentId);
            ucBilling bill = _currentPage as ucBilling;
            if (bill != null)
            {
                bill.CheckoutServiceLineId = appointmentServiceId;
                bill.CompleteIfAlreadyPaid();
            }
        }

        /// <summary>
        /// Lets an embedded workflow temporarily replace the normal page caption without
        /// navigating away from the current module. Passing null/blank restores Appointments
        /// when the current page is the appointments module.
        /// </summary>
        public void SetAppointmentsHeader(string caption)
        {
            if (!(_currentPage is ucAppointments)) return;
            lblPageTitle.Text = string.IsNullOrWhiteSpace(caption) ? PageTitle(PageAppointments) : caption;
        }

        /// <summary>
        /// Hands the navigation argument to the page that understands it. Today only the
        /// Appointments page takes one (a day); every other page simply ignores it, which keeps
        /// every existing Navigate call working unchanged.
        /// </summary>
        private static void ApplyArgument(UserControl page, object argument)
        {
            if (page == null || argument == null) return;

            if (argument is string)
            {
                ucMasterData maintenance = page as ucMasterData;
                if (maintenance != null) maintenance.SelectSection((string)argument);
                return;
            }

            if (argument is DateTime)
            {
                ucAppointments appointments = page as ucAppointments;
                if (appointments != null) appointments.StartDate = ((DateTime)argument).Date;
                return;
            }

            if (argument is int)
            {
                ucBilling billing = page as ucBilling;
                if (billing != null) billing.StartAppointmentId = (int)argument;
            }
        }

        private void btnMenuToggle_Click(object sender, EventArgs e)
        {
            SetSidebarCollapsed(!_sidebarCollapsed);
        }

        private void btnSettings_Click(object sender, EventArgs e)
        {
            // Password/settings are owner-admin functions for now. Front Desk does not need
            // a separate Settings page in the operational workflow.
            if (!Session.IsAdmin) return;
            Navigate(PageSettings);
        }

        /// <summary>
        /// Clicking the window's X while signed in asks the user to log out first.
        /// Yes logs out (back to the login screen); No keeps the system open.
        /// Windows shutdown and Application.Exit are not blocked.
        /// </summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!LoggedOut && e.CloseReason == CloseReason.UserClosing)
            {
                DialogResult answer = MessageBox.Show(
                    "You are still logged in" +
                    (string.IsNullOrEmpty(Session.FullName) ? "" : " as " + Session.FullName) + "." +
                    Environment.NewLine + Environment.NewLine +
                    "Please log out before closing the system. Do you want to log out now?",
                    "Log out first",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);

                if (answer != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                try { ActivityRepository.Log(Session.UserId, "Logout", "Authentication", "User logged out"); }
                catch (Exception ex) { Messages.DbError(ex); }
                LoggedOut = true;
            }

            base.OnFormClosing(e);
        }

        private void btnLogout_Click(object sender, EventArgs e)
        {
            if (!Messages.Confirm("Log out now?")) return;

            ActivityRepository.Log(Session.UserId, "Logout", "Authentication", "User logged out");

            LoggedOut = true;
            Close();
        }

        private void btnNavDashboard_Click(object sender, EventArgs e)
        {
            Navigate(PageDashboard);
        }

        private void btnNavAppointments_Click(object sender, EventArgs e)
        {
            Navigate(PageAppointments);
        }

        private void btnNavClients_Click(object sender, EventArgs e)
        {
            Navigate(PageClients);
        }

        private void btnNavServices_Click(object sender, EventArgs e)
        {
            Navigate(PageServices);
        }

        private void btnNavPromotions_Click(object sender, EventArgs e)
        {
            Navigate(PagePromotions);
        }

        private void btnNavBilling_Click(object sender, EventArgs e)
        {
            Navigate(PageBilling);
        }

        private void btnNavCommissions_Click(object sender, EventArgs e)
        {
            Navigate(PageCommissions);
        }

        private void btnNavReports_Click(object sender, EventArgs e)
        {
            Navigate(PageReports);
        }


        private void btnNavFileMaintenance_Click(object sender, EventArgs e)
        {
            Navigate(PageFileMaintenance);
        }

        private void btnNavActivityLog_Click(object sender, EventArgs e)
        {
            Navigate(PageActivityLog);
        }

        // ------------------------------------------------------------------
        // Private helpers
        // ------------------------------------------------------------------

        /// <summary>One class per page key. Returns null for an unknown key.</summary>
        private static UserControl CreatePage(string pageKey)
        {
            switch (pageKey)
            {
                case PageDashboard:
                    return new ucDashboard();
                case PageAppointments:
                    return new ucAppointments();
                case PageClients:
                    return new ucClients();
                case PageServices:
                    return new ucServices();
                case PagePromotions:
                    return new ucPromotions();
                case PageBilling:
                    return new ucBilling();
                case PageCommissions:
                    return new ucCommissions();
                case PageReports:
                    return new ucReports();
                case PageStaffManagement:
                    return new ucStaffManagement();
                case PageFileMaintenance:
                    return new ucMasterData();
                case PageBackupRestore:
                    return new ucFileMaintenance();
                case PageActivityLog:
                    return new ucActivityLog();
                case PageSettings:
                    return new ucSettings();
                default:
                    return null;
            }
        }

        /// <summary>The words shown in the header for each page key.</summary>
        private static string PageTitle(string pageKey)
        {
            switch (pageKey)
            {
                case PageAppointments:
                    return "Scheduling";
                case PageStaffManagement:
                    return "Staff Management";
                case PageFileMaintenance:
                    return "File Maintenance";
                case PageBackupRestore:
                    return "Backup and Restore";
                case PageActivityLog:
                    return "Activity Log";
                default:
                    return pageKey;
            }
        }

        /// <summary>Pages only the owner may open.</summary>
        private static bool IsAdminPage(string pageKey)
        {
            return pageKey == PageCommissions
                || pageKey == PageReports
                || pageKey == PageStaffManagement
                || pageKey == PageFileMaintenance
                || pageKey == PageBackupRestore
                || pageKey == PageActivityLog
                || pageKey == PageSettings;
        }

        /// <summary>Paints the current page gold and keeps the rest on the light spa sidebar.</summary>
        private void HighlightNavButton(string pageKey)
        {
            Button active = NavButtonFor(pageKey);

            foreach (Button button in NavButtons())
            {
                bool selected = button == active;
                button.BackColor = selected ? Theme.Primary : Theme.SidebarBack;
                button.ForeColor = selected ? Color.White : Theme.SidebarText;
                button.FlatAppearance.MouseOverBackColor = selected ? Theme.PrimaryLight : Theme.SidebarHover;
                button.FlatAppearance.MouseDownBackColor = selected ? Theme.PrimaryDark : Color.FromArgb(0x4B, 0x3A, 0x2F);

                string iconName = button.Tag as string;
                if (!string.IsNullOrEmpty(iconName))
                {
                    button.Image = WithIconGap(IconHelper.Tinted(iconName, selected ? Color.White : Theme.SidebarText, NavIconSize));
                }
            }
        }

        /// <summary>The navigation button that belongs to a page key (null for Settings).</summary>
        private Button NavButtonFor(string pageKey)
        {
            switch (pageKey)
            {
                case PageDashboard:
                    return btnNavDashboard;
                case PageAppointments:
                    return btnNavAppointments;
                case PageClients:
                    return btnNavClients;
                case PageServices:
                    return btnNavServices;
                case PagePromotions:
                    return btnNavPromotions;
                case PageBilling:
                    return btnNavBilling;
                case PageCommissions:
                    return btnNavCommissions;
                case PageReports:
                    return btnNavReports;
                case PageStaffManagement:
                    return _btnNavStaffManagement;
                case PageFileMaintenance:
                    return btnNavFileMaintenance;
                case PageBackupRestore:
                    return _btnNavBackupRestore;
                case PageActivityLog:
                    return btnNavActivityLog;
                default:
                    return null;
            }
        }

        private IEnumerable<Button> NavButtons()
        {
            yield return btnNavDashboard;
            yield return btnNavAppointments;
            yield return btnNavClients;
            yield return btnNavServices;
            yield return btnNavPromotions;
            yield return btnNavBilling;
            yield return btnNavCommissions;
            yield return btnNavReports;
            if (_btnNavStaffManagement != null) yield return _btnNavStaffManagement;
            yield return btnNavFileMaintenance;
            if (_btnNavBackupRestore != null) yield return _btnNavBackupRestore;
            yield return btnNavActivityLog;
        }

        /// <summary>Staff does not see the owner only modules at all.</summary>
        private void ApplyRoleVisibility()
        {
            // Keep the gear/settings page for the System Administrator only. Front Desk staff
            // should stay focused on the operational modules and cannot change account settings.
            btnSettings.Visible = Session.IsAdmin;

            if (Session.IsAdmin)
            {
                // All administrator editors are grouped under File Maintenance.
                if (_btnNavStaffManagement != null) _btnNavStaffManagement.Visible = false;
                btnNavServices.Visible = false;
                btnNavPromotions.Visible = false;
                return;
            }

            if (_btnNavStaffManagement != null) _btnNavStaffManagement.Visible = false;
            btnNavCommissions.Visible = false;
            btnNavReports.Visible = false;
            if (_btnNavBackupRestore != null) _btnNavBackupRestore.Visible = false;
            btnNavFileMaintenance.Visible = false;
            btnNavActivityLog.Visible = false;
        }

        private void ArrangeNavigation()
        {
            // The original Designer used Dock=Top, which makes visual order depend on z-order.
            // Explicit positions are easier to follow and let Admin see the requested categories.
            foreach (Label label in _navCategoryLabels)
            {
                pnlNav.Controls.Remove(label);
                label.Dispose();
            }
            _navCategoryLabels.Clear();

            foreach (Button button in NavButtons())
            {
                button.Dock = DockStyle.None;
                button.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                button.Width = pnlNav.ClientSize.Width;
                button.Height = 48;
            }

            int y = 0;
            if (Session.IsAdmin && !_sidebarCollapsed)
            {
                PlaceNavButton(btnNavDashboard, ref y);
                AddNavCategory("OPERATIONS", ref y);
                PlaceNavButton(btnNavAppointments, ref y);
                PlaceNavButton(btnNavBilling, ref y);
                PlaceNavButton(btnNavClients, ref y);
                PlaceNavButton(btnNavCommissions, ref y);
                PlaceNavButton(btnNavReports, ref y);

                AddNavCategory("ADMINISTRATION", ref y);
                PlaceNavButton(btnNavFileMaintenance, ref y);
                PlaceNavButton(_btnNavBackupRestore, ref y);
                PlaceNavButton(btnNavActivityLog, ref y);
            }
            else
            {
                Button[] order = Session.IsAdmin
                    ? new[] { btnNavDashboard, _btnNavStaffManagement, btnNavCommissions, btnNavAppointments,
                        btnNavBilling, btnNavClients, btnNavServices, btnNavPromotions, btnNavReports,
                        btnNavFileMaintenance, _btnNavBackupRestore, btnNavActivityLog }
                    : new[] { btnNavDashboard, btnNavAppointments, btnNavBilling, btnNavClients,
                        btnNavServices, btnNavPromotions };

                foreach (Button button in order) PlaceNavButton(button, ref y);
            }
        }

        private void PlaceNavButton(Button button, ref int y)
        {
            if (!button.Visible) return;
            button.Location = new Point(0, y);
            button.Width = pnlNav.ClientSize.Width;
            y += 48;
        }

        private void AddNavCategory(string text, ref int y)
        {
            Label label = new Label();
            label.AutoSize = false;
            label.Text = text;
            label.ForeColor = Color.FromArgb(190, 170, 148);
            label.Font = new Font("Segoe UI Semibold", 8F, FontStyle.Regular);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Padding = new Padding(16, 0, 0, 0);
            label.Location = new Point(0, y);
            label.Size = new Size(pnlNav.ClientSize.Width, 24);
            label.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            pnlNav.Controls.Add(label);
            label.BringToFront();
            _navCategoryLabels.Add(label);
            y += 24;
        }

        /// <summary>
        /// Collapses the sidebar to a strip of icons and expands it again.
        /// The button texts are kept in a dictionary, so nothing has to be retyped.
        /// </summary>
        private void SetSidebarCollapsed(bool collapsed)
        {
            foreach (Button button in NavButtons())
            {
                string text;
                if (!_navButtonTexts.TryGetValue(button, out text)) text = button.Text;

                if (collapsed)
                {
                    // Store the caption once so expanding does not lose it.
                    if (!_navButtonTexts.ContainsKey(button)) _navButtonTexts[button] = text;

                    button.Text = string.Empty;
                    button.Padding = new Padding(ButtonIconPadding, 0, 0, 0);
                }
                else
                {
                    button.Text = text;
                    button.Padding = new Padding(ButtonTextPadding, 0, 0, 0);
                }
            }

            pnlBrand.Visible = !collapsed;
            lblVersion.Visible = !collapsed;

            pnlSidebar.Width = collapsed ? SidebarCollapsedWidth : SidebarExpandedWidth;

            _sidebarCollapsed = collapsed;
            UpdateSidebarClock();
            ArrangeNavigation();
        }

        /// <summary>
        /// Loads every picture this shell needs. IconHelper returns null for a missing file,
        /// so an incomplete Assets folder only leaves a blank spot instead of crashing the app.
        /// </summary>
        private void LoadImages()
        {
            // Give the existing spa logo a dedicated, balanced brand header instead of
            // showing it against the same dark surface as every navigation button.
            pnlBrand.Height = 103;
            pnlBrand.BackColor = Theme.SidebarBack;
            pnlBrand.Padding = new Padding(15, 11, 15, 14);
            picBrand.BackColor = pnlBrand.BackColor;
            picBrand.SizeMode = PictureBoxSizeMode.Zoom;
            picBrand.Image = IconHelper.Photo("BusinessIcon");
            // A restrained gold divider visually separates the logo from the sidebar menu.
            if (pnlBrand.Controls["brandGoldDivider"] == null)
            {
                Panel divider = new Panel { Name = "brandGoldDivider", Dock = DockStyle.Bottom,
                    Height = 2, BackColor = Color.FromArgb(185, 132, 57) };
                pnlBrand.Controls.Add(divider);
                divider.BringToFront();
            }

            SetNavIcon(btnNavDashboard, "DashboardHouseIcon");
            SetNavIcon(btnNavAppointments, "CalendarDarkIcon");
            SetNavIcon(btnNavClients, "PeopleIcon");
            SetNavIcon(btnNavServices, "ServicesIcon");
            SetNavIcon(btnNavPromotions, "DiscountIcon");
            SetNavIcon(btnNavBilling, "BillingIcon");
            SetNavIcon(btnNavCommissions, "CrownIcon");
            SetNavIcon(btnNavReports, "ReportIcon");
            if (_btnNavStaffManagement != null) SetNavIcon(_btnNavStaffManagement, "StaffRoleIcon");
            SetNavIcon(btnNavFileMaintenance, "FileMaintenanceIcon");
            if (_btnNavBackupRestore != null) SetNavIcon(_btnNavBackupRestore, "BusinessIcon");
            SetNavIcon(btnNavActivityLog, "InformationIcon");

            btnMenuToggle.Image = IconHelper.Load("MenuDarkIcon", 24);
            btnSettings.Image = IconHelper.Load("SettingsIcon", 22);
            btnLogout.Image = IconHelper.Load("LogoutIcon", 22);
            picUser.Image = IconHelper.Load("UserIconYellowishColorTransparent", 36);
        }

        /// <summary>
        /// One sidebar icon, repainted in the sidebar text color.
        /// ImageBeforeText is set here (and not in the Designer) with the other runtime styling.
        /// </summary>
        private static void SetNavIcon(Button button, string iconName)
        {
            button.Tag = iconName;
            button.Image = WithIconGap(IconHelper.Tinted(iconName, Theme.SidebarText, NavIconSize));
            button.ImageAlign = ContentAlignment.MiddleLeft;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
        }

        /// <summary>
        /// Puts the icon on a bitmap that is NavIconGap pixels wider than the icon itself, so the
        /// caption starts after a visible gap. WinForms draws image and text next to each other
        /// with no space of its own, and a wider button padding would move both of them.
        /// A null icon (a missing file) simply stays null.
        /// </summary>
        private static Image WithIconGap(Image icon)
        {
            if (icon == null) return null;

            // Empty pixels on the right of the icon are transparent, so the sidebar shows through.
            Bitmap spaced = new Bitmap(icon.Width + NavIconGap, icon.Height, PixelFormat.Format32bppArgb);

            using (Graphics canvas = Graphics.FromImage(spaced))
            {
                canvas.DrawImage(icon, 0, 0, icon.Width, icon.Height);
            }

            return spaced;
        }
    }
}
