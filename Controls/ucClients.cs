using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    public partial class ucClients : UserControl
    {
        // True while the screen fills its own controls, so the selection and filter events
        // do not reload the grid or the details card twice.
        private bool _loading;
        private Label _lblDetailGender;
        private Label _lblHealthValue;
        private Label _lblTreatmentValue;
        private Label _lblAllergiesValue;
        private Label _lblCategory;
        private ComboBox _cboCategory;
        private Button _btnArchive;
        private DataGridViewTextBoxColumn _colCategory;

        public ucClients()
        {
            InitializeComponent();
            dgvClients.CellClick += dgvClients_CellClick;
            dgvClients.CellEnter += dgvClients_CellEnter;
        }

        private void ucClients_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            // Multi-session plans are now created from Appointment booking, where the client
            // chooses the session count and the payment schedule is generated.
            btnAddPackage.Visible = false;

            BuildClientDetailsLayout();
            BuildClientToolbar();
            EnsureClientCategoryColumn();
            Theme.StyleGrid(dgvClients);
            Theme.StyleGrid(dgvPackages);
            Theme.StylePrimaryButton(btnAdd);
            Theme.StyleSecondaryButton(btnEdit);
            Theme.StyleSecondaryButton(btnAddPackage);
            Theme.StyleInputs(this);
            btnAddPackage.Visible = false;

            // Both roles may add and edit clients (the counter staff do this every day),
            // so no button is hidden here. There is no delete: client records are kept forever.

            _loading = true;
            try
            {
                cboConsent.SelectedIndex = 0; // "All"
                if (_cboCategory != null) _cboCategory.SelectedIndex = 0; // All Active
            }
            finally
            {
                _loading = false;
            }

            try { ClientRepository.DeactivateDormantClients(); }
            catch (Exception ex) { Messages.DbError(ex); }
            // A package that ran out of time must never look usable, so this runs on every visit.
            ExpirePackages();

            LoadClients(0);
        }

        private void BuildClientToolbar()
        {
            pnlToolbar.SuspendLayout();
            pnlToolbar.Controls.Clear();
            // Two rows: filters on top, record count and action buttons underneath.
            // A single row did not fit the client list's width on smaller screens or at
            // higher Windows display scaling, so the Category box ran into New Client.
            pnlToolbar.Height = 98;
            pnlToolbar.BackColor = Theme.AppBack;

            TableLayoutPanel toolbarRows = new TableLayoutPanel();
            toolbarRows.Dock = DockStyle.Fill;
            toolbarRows.Margin = Padding.Empty;
            toolbarRows.Padding = new Padding(12, 0, 12, 4);
            toolbarRows.BackColor = Theme.AppBack;
            toolbarRows.ColumnCount = 1;
            toolbarRows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolbarRows.RowCount = 2;
            toolbarRows.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
            toolbarRows.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            pnlToolbar.Controls.Add(toolbarRows);

            // Row 1: Search, Consent and Category filters.
            TableLayoutPanel toolbar = new TableLayoutPanel();
            toolbar.Dock = DockStyle.Fill;
            toolbar.Margin = Padding.Empty;
            toolbar.Padding = Padding.Empty;
            toolbar.BackColor = Theme.AppBack;
            toolbar.ColumnCount = 7;
            toolbar.RowCount = 1;
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 68F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolbarRows.Controls.Add(toolbar, 0, 0);

            // Row 2: record count on the left, New Client / Edit / Deactivate on the right.
            TableLayoutPanel actionBar = new TableLayoutPanel();
            actionBar.Dock = DockStyle.Fill;
            actionBar.Margin = Padding.Empty;
            actionBar.Padding = Padding.Empty;
            actionBar.BackColor = Theme.AppBack;
            actionBar.ColumnCount = 4;
            actionBar.RowCount = 1;
            actionBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112F));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80F));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104F));
            toolbarRows.Controls.Add(actionBar, 0, 1);

            PrepareToolbarLabel(lblSearch, "Search");
            toolbar.Controls.Add(lblSearch, 0, 0);
            txtSearch.Dock = DockStyle.Fill;
            txtSearch.AutoSize = false;
            txtSearch.Height = 26;
            txtSearch.Margin = new Padding(0, 14, 10, 14);
            txtSearch.Font = new Font("Segoe UI", 9.5F);
            toolbar.Controls.Add(txtSearch, 1, 0);

            PrepareToolbarLabel(lblConsent, "Consent");
            toolbar.Controls.Add(lblConsent, 2, 0);
            cboConsent.Dock = DockStyle.Fill;
            cboConsent.Margin = new Padding(0, 14, 10, 14);
            cboConsent.Font = new Font("Segoe UI", 9.5F);
            toolbar.Controls.Add(cboConsent, 3, 0);

            _lblCategory = new Label();
            PrepareToolbarLabel(_lblCategory, "Category");
            toolbar.Controls.Add(_lblCategory, 4, 0);

            _cboCategory = new ComboBox();
            _cboCategory.Dock = DockStyle.Fill;
            _cboCategory.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboCategory.Margin = new Padding(0, 14, 10, 14);
            _cboCategory.Font = new Font("Segoe UI", 9.5F);
            _cboCategory.Items.AddRange(new object[] { "All Active", "New", "Returning", "Archived" });
            _cboCategory.SelectedIndexChanged += delegate { if (!_loading) LoadClients(0); };
            toolbar.Controls.Add(_cboCategory, 5, 0);

            lblCount.Dock = DockStyle.Fill;
            lblCount.AutoSize = false;
            lblCount.Margin = new Padding(0, 0, 8, 0);
            lblCount.TextAlign = ContentAlignment.MiddleLeft;
            lblCount.Font = new Font("Segoe UI", 9F);
            lblCount.ForeColor = Theme.TextMuted;
            actionBar.Controls.Add(lblCount, 0, 0);

            btnAdd.Dock = DockStyle.Fill;
            btnAdd.Margin = new Padding(4, 4, 4, 4);
            actionBar.Controls.Add(btnAdd, 1, 0);
            btnEdit.Dock = DockStyle.Fill;
            btnEdit.Margin = new Padding(4, 4, 4, 4);
            actionBar.Controls.Add(btnEdit, 2, 0);

            _btnArchive = new Button();
            _btnArchive.Text = "Deactivate";
            _btnArchive.Dock = DockStyle.Fill;
            _btnArchive.Margin = new Padding(4, 4, 0, 4);
            _btnArchive.Click += btnArchive_Click;
            Theme.StyleDangerButton(_btnArchive);
            _btnArchive.Enabled = false;
            actionBar.Controls.Add(_btnArchive, 3, 0);

            btnRefresh.Visible = false;
            Theme.StyleInputs(toolbarRows);
            pnlToolbar.ResumeLayout(true);
        }

        private static void PrepareToolbarLabel(Label label, string text)
        {
            label.Text = text;
            label.Dock = DockStyle.Fill;
            label.AutoSize = false;
            label.Margin = Padding.Empty;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Font = new Font("Segoe UI Semibold", 9.5F);
            label.ForeColor = Theme.TextDark;
        }

        private void EnsureClientCategoryColumn()
        {
            if (dgvClients.Columns["colCategory"] != null) return;
            _colCategory = new DataGridViewTextBoxColumn();
            _colCategory.Name = "colCategory";
            _colCategory.DataPropertyName = "category_text";
            _colCategory.HeaderText = "Category";
            _colCategory.ReadOnly = true;
            _colCategory.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _colCategory.FillWeight = 12F;
            int index = dgvClients.Columns["colConsent"] == null ? dgvClients.Columns.Count : dgvClients.Columns["colConsent"].Index + 1;
            dgvClients.Columns.Insert(index, _colCategory);

            if (dgvClients.Columns["colName"] != null) dgvClients.Columns["colName"].FillWeight = 24F;
            if (dgvClients.Columns["colContact"] != null) dgvClients.Columns["colContact"].FillWeight = 16F;
            if (dgvClients.Columns["colBirth"] != null) dgvClients.Columns["colBirth"].FillWeight = 13F;
            if (dgvClients.Columns["colGender"] != null) dgvClients.Columns["colGender"].FillWeight = 10F;
            if (dgvClients.Columns["colConsent"] != null) dgvClients.Columns["colConsent"].FillWeight = 11F;
            if (dgvClients.Columns["colLastVisit"] != null) dgvClients.Columns["colLastVisit"].FillWeight = 14F;
        }

        private void BuildClientDetailsLayout()
        {
            pnlDetails.SuspendLayout();
            pnlDetails.Controls.Clear();
            pnlDetails.AutoScroll = false;
            pnlDetails.Padding = new Padding(12);
            pnlDetails.BackColor = Theme.AppBack;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 5;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 142F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            pnlDetails.Controls.Add(root);

            Panel personal = DetailCard();
            personal.Margin = new Padding(0, 0, 0, 8);
            personal.Padding = new Padding(12, 8, 12, 8);
            root.Controls.Add(personal, 0, 0);

            TableLayoutPanel personalRows = new TableLayoutPanel();
            personalRows.Dock = DockStyle.Fill;
            personalRows.ColumnCount = 1;
            personalRows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            personalRows.RowCount = 5;
            personalRows.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            for (int i = 1; i < 5; i++) personalRows.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));
            personal.Controls.Add(personalRows);

            lblDetailName.Parent = personalRows;
            lblDetailName.Dock = DockStyle.Fill;
            lblDetailName.Margin = new Padding(0);
            lblDetailName.Font = new Font("Segoe UI Semibold", 14F);
            lblDetailName.TextAlign = ContentAlignment.MiddleLeft;
            personalRows.Controls.Add(lblDetailName, 0, 0);

            PrepareDetailLine(lblDetailBirth);
            PrepareDetailLine(lblDetailContact);
            PrepareDetailLine(lblDetailAddress);
            personalRows.Controls.Add(lblDetailBirth, 0, 1);
            personalRows.Controls.Add(lblDetailContact, 0, 2);
            _lblDetailGender = NewDetailLine("Gender: -");
            personalRows.Controls.Add(_lblDetailGender, 0, 3);
            personalRows.Controls.Add(lblDetailAddress, 0, 4);

            // Health-condition assessment is handled by the licensed nurse in person.
            root.Controls.Add(InfoCard("Treatment History — Past 6 Months", out _lblTreatmentValue), 0, 1);

            Panel consentCard = DetailCard();
            consentCard.Margin = new Padding(0, 0, 0, 8);
            consentCard.Padding = new Padding(10, 5, 10, 5);
            lblDetailConsent.Parent = consentCard;
            lblDetailConsent.Dock = DockStyle.Fill;
            lblDetailConsent.AutoSize = false;
            lblDetailConsent.Margin = new Padding(0);
            lblDetailConsent.Padding = new Padding(8, 2, 8, 2);
            lblDetailConsent.TextAlign = ContentAlignment.MiddleLeft;
            consentCard.Controls.Add(lblDetailConsent);
            root.Controls.Add(consentCard, 0, 2);

            lblPackagesTitle.Parent = root;
            lblPackagesTitle.Dock = DockStyle.Fill;
            lblPackagesTitle.AutoSize = false;
            lblPackagesTitle.Margin = new Padding(2, 0, 0, 2);
            lblPackagesTitle.Font = new Font("Segoe UI Semibold", 10F);
            lblPackagesTitle.ForeColor = Theme.PrimaryDark;
            lblPackagesTitle.Text = "Little Erese Treatment History";
            lblPackagesTitle.TextAlign = ContentAlignment.BottomLeft;
            root.Controls.Add(lblPackagesTitle, 0, 3);

            dgvPackages.Parent = root;
            dgvPackages.Dock = DockStyle.Fill;
            dgvPackages.Margin = new Padding(0);
            dgvPackages.RowTemplate.Height = 28;
            root.Controls.Add(dgvPackages, 0, 4);

            if (dgvPackages.Columns["colPackageService"] != null) dgvPackages.Columns["colPackageService"].FillWeight = 38F;
            if (dgvPackages.Columns["colPackageSessions"] != null) dgvPackages.Columns["colPackageSessions"].FillWeight = 20F;
            if (dgvPackages.Columns["colPackageExpiry"] != null) dgvPackages.Columns["colPackageExpiry"].FillWeight = 24F;
            if (dgvPackages.Columns["colPackageStatus"] != null) dgvPackages.Columns["colPackageStatus"].FillWeight = 18F;

            txtDetailAllergies.Visible = false;
            txtDetailMedical.Visible = false;
            txtDetailTreatment.Visible = false;
            lblAllergiesTitle.Visible = false;
            lblMedicalTitle.Visible = false;
            lblTreatmentTitle.Visible = false;

            pnlDetails.ResumeLayout(true);
        }

        private static Panel DetailCard()
        {
            return new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 0, 0, 8)
            };
        }

        private static Label NewDetailLine(string text)
        {
            return new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                Text = text,
                Font = new Font("Segoe UI", 9F),
                ForeColor = Theme.TextDark,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };
        }

        private static void PrepareDetailLine(Label label)
        {
            label.Dock = DockStyle.Fill;
            label.AutoSize = false;
            label.Margin = new Padding(0);
            label.Font = new Font("Segoe UI", 9F);
            label.ForeColor = Theme.TextDark;
            label.TextAlign = ContentAlignment.MiddleLeft;
        }

        private static Panel InfoCard(string title, out Label valueLabel)
        {
            Panel card = DetailCard();
            card.Padding = new Padding(0);
            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 2;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            card.Controls.Add(layout);

            Label caption = new Label();
            caption.Dock = DockStyle.Fill;
            caption.Text = title;
            caption.Font = new Font("Segoe UI Semibold", 9F);
            caption.ForeColor = Color.White;
            caption.BackColor = Theme.PrimaryDark;
            caption.Padding = new Padding(10, 0, 0, 0);
            caption.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(caption, 0, 0);

            valueLabel = NewDetailLine("-");
            valueLabel.BackColor = Theme.InputBack;
            valueLabel.ForeColor = Theme.TextDark;
            valueLabel.Padding = new Padding(10, 4, 10, 4);
            valueLabel.AutoEllipsis = true;
            layout.Controls.Add(valueLabel, 0, 1);
            return card;
        }

        private static string ChecklistDisplay(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "None recorded";
            string[] parts = value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
            return string.Join("  •  ", parts);
        }

        /// <summary>
        /// Marks the packages whose expiry date has passed as 'Expired'.
        /// WHY before loading: the grid and the details card then show the true status right away.
        /// </summary>
        private void ExpirePackages()
        {
            try
            {
                ClientRepository.ExpireOldPackages();
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
        }

        /// <summary>
        /// Reloads the client grid. keepClientId is selected again afterwards (0 = nothing),
        /// so the row the user just added or edited stays highlighted.
        /// </summary>
        private void LoadClients(int keepClientId)
        {
            string consent = cboConsent.SelectedItem == null ? "All" : cboConsent.SelectedItem.ToString();
            string category = _cboCategory == null || _cboCategory.SelectedItem == null ? "All Active" : _cboCategory.SelectedItem.ToString();

            // _loading stops SelectionChanged from filling the card twice while the grid rebinds.
            _loading = true;
            try
            {
                try
                {
                    dgvClients.DataSource = ClientRepository.Search(txtSearch.Text, consent, category);
                    GridHelper.StampRowIds(dgvClients, "colClientId");
                }
                catch (Exception ex)
                {
                    Messages.DbError(ex);
                    return;
                }

                // The helper puts the current cell on a VISIBLE column (never the hidden id column).
                dgvClients.ClearSelection();
                bool restored = GridHelper.SelectRowById(dgvClients, "colClientId", keepClientId);
                if (!restored && keepClientId <= 0 && dgvClients.Rows.Count > 0)
                    GridHelper.SelectFirstRow(dgvClients, "colClientId");
            }
            finally
            {
                _loading = false;
            }

            UpdateCount();

            // No selection (or a filtered-out row) means the card must not show a stale client.
            int clientId = CurrentClientId();
            if (clientId > 0) ShowDetails(clientId);
            else ClearDetails();
        }

        private void UpdateCount()
        {
            int count = dgvClients.Rows.Count;
            lblCount.Text = count + (count == 1 ? " client" : " clients");
        }

        private int CurrentClientId()
        {
            return GridHelper.GetCurrentId(dgvClients, "colClientId");
        }

        // ---------------------------------------------------------------- details card

        /// <summary>Fills the right-hand card with the selected client. Id 0 clears it.</summary>
        private void ShowDetails(int clientId)
        {
            if (clientId <= 0)
            {
                ClearDetails();
                return;
            }

            DataRow row;
            try
            {
                row = ClientRepository.GetById(clientId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (row == null)
            {
                // The row is gone (filtered out or removed elsewhere), so nothing is shown for it.
                ClearDetails();
                return;
            }

            lblDetailName.Text = Db.Get<string>(row["last_name"]) + ", " + Db.Get<string>(row["first_name"]);

            lblDetailContact.Text = "Contact number: " + ValueOrDash(Db.Get<string>(row["contact_number"]));

            DateTime? birth = Db.Get<DateTime?>(row["birth_date"]);
            lblDetailBirth.Text = birth.HasValue
                ? "Birth date: " + birth.Value.ToString("MMM dd, yyyy") + "   -   Age: " + AgeText(birth.Value)
                : "Birth date: -";

            string gender = Db.Get<string>(row["gender"]);
            string address = ValueOrDash(Db.Get<string>(row["address"]));
            _lblDetailGender.Text = "Gender: " + ValueOrDash(gender);
            lblDetailAddress.Text = "Address: " + address;

            bool signed = Db.Get<bool>(row["consent_status"]);
            lblDetailConsent.Text = signed ? "Consent: Signed" : "Consent: Pending";
            lblDetailConsent.BackColor = signed ? Color.FromArgb(240, 247, 242) : Theme.Warning;
            lblDetailConsent.ForeColor = signed ? Theme.Success : Color.White;

            string allergies = Db.Get<string>(row["allergies"]);
            // Keep legacy health fields in the database but do not present them
            // as system-derived eligibility guidance in the front-desk overview.
            _lblTreatmentValue.Text = ChecklistDisplay(Db.Get<string>(row["treatment_history"]));

            LoadPackages(clientId);

            string clientStatus = row.Table.Columns.Contains("status") ? Db.Get<string>(row["status"], "Active") : "Active";
            if (_btnArchive != null)
            {
                bool archived = string.Equals(clientStatus, "Archived", StringComparison.OrdinalIgnoreCase);
                _btnArchive.Text = archived ? "Reactivate" : "Deactivate";
                _btnArchive.Enabled = true;
                if (archived) Theme.StyleSuccessButton(_btnArchive); else Theme.StyleDangerButton(_btnArchive);
            }

            btnEdit.Enabled = true;
            btnAddPackage.Enabled = true;
        }

        /// <summary>Empties the card and switches off the actions that need a client.</summary>
        private void ClearDetails()
        {
            lblDetailName.Text = "Select a client";
            lblDetailContact.Text = "Contact number: -";
            lblDetailBirth.Text = "Birth date: -";
            lblDetailAddress.Text = "Address: -";
            if (_lblDetailGender != null) _lblDetailGender.Text = "Gender: -";

            lblDetailConsent.Text = "Consent: -";
            lblDetailConsent.BackColor = Theme.Surface;
            lblDetailConsent.ForeColor = Theme.TextMuted;

            if (_lblAllergiesValue != null) _lblAllergiesValue.Text = "-";
            if (_lblHealthValue != null) _lblHealthValue.Text = "-";
            if (_lblTreatmentValue != null) _lblTreatmentValue.Text = "-";

            dgvPackages.DataSource = null;

            btnEdit.Enabled = false;
            btnAddPackage.Enabled = false;
            if (_btnArchive != null)
            {
                _btnArchive.Text = "Deactivate";
                _btnArchive.Enabled = false;
                Theme.StyleDangerButton(_btnArchive);
            }
        }

        private void LoadPackages(int clientId)
        {
            try
            {
                dgvPackages.DataSource = ClientRepository.GetLittleEreseTreatmentHistory(clientId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
        }

        /// <summary>Age in whole years ("34 years old"), or "less than a year" for a baby.</summary>
        private static string AgeText(DateTime birthDate)
        {
            DateTime today = DateTime.Today;

            int years = today.Year - birthDate.Year;
            // The birthday of this year has not happened yet, so one year must come off.
            if (birthDate.Date > today.AddYears(-years)) years--;

            if (years <= 0) return "less than a year";
            return years + (years == 1 ? " year old" : " years old");
        }

        private static string ValueOrDash(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "-" : value;
        }

        /// <summary>A read-only notes box shows a dash instead of an empty box, which looks broken.</summary>
        private static string Notes(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "-" : value;
        }

        // ---------------------------------------------------------------- toolbar actions

        private void btnAdd_Click(object sender, EventArgs e)
        {
            using (ClientEditForm form = new ClientEditForm())
            {
                form.EditId = 0;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                // The new client is the one the user wants to see, so the grid selects it.
                LoadClients(form.SavedClientId);
            }
        }

        private void btnEdit_Click(object sender, EventArgs e)
        {
            int clientId = CurrentClientId();
            if (clientId <= 0) return;

            using (ClientEditForm form = new ClientEditForm())
            {
                form.EditId = clientId;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                // Editing may change the name or the consent tick, so the row is re-selected.
                LoadClients(form.SavedClientId);
            }
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            ExpirePackages();
            LoadClients(CurrentClientId());
        }

        private void btnArchive_Click(object sender, EventArgs e)
        {
            int clientId = CurrentClientId();
            if (clientId <= 0) return;

            DataGridViewRow row = GridHelper.GetSelectedRow(dgvClients);
            string category = row == null || row.Cells["colCategory"] == null
                ? string.Empty
                : Convert.ToString(row.Cells["colCategory"].Value);
            bool archived = string.Equals(category, "Archived", StringComparison.OrdinalIgnoreCase);
            string next = archived ? "Active" : "Archived";
            string action = archived ? "reactivate" : "deactivate";
            string name = row == null ? "this client" : Convert.ToString(row.Cells["colName"].Value);

            if (!Messages.Confirm("Are you sure you want to " + action + " " + name + "?")) return;

            try
            {
                ClientRepository.SetStatus(clientId, next);
                ActivityRepository.Log(Session.UserId, archived ? "Reactivate Client" : "Archive Client", "Clients", name);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            LoadClients(0);
        }

        private void btnAddPackage_Click(object sender, EventArgs e)
        {
            int clientId = CurrentClientId();
            if (clientId <= 0) return;

            using (PackageForm form = new PackageForm())
            {
                form.ClientId = clientId;
                if (form.ShowDialog(this) != DialogResult.OK) return;
            }

            // The new package must appear in the card, so the details are read again.
            ShowDetails(clientId);
        }

        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            LoadClients(0);
        }

        private void cboConsent_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            LoadClients(0);
        }

        private void dgvClients_SelectionChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            DataGridViewRow row = GridHelper.GetSelectedRow(dgvClients);
            int clientId = GridHelper.GetRowId(dgvClients, row, "colClientId");
            if (clientId > 0) ShowDetails(clientId);
        }

        private void dgvClients_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading) return;
            DataGridViewRow row = GridHelper.SelectClickedRow(dgvClients, e.RowIndex, e.ColumnIndex);
            if (row == null) return;
            int clientId = GridHelper.GetRowId(dgvClients, row, "colClientId");
            if (clientId > 0) ShowDetails(clientId);
        }

        private void dgvClients_CellEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.RowIndex >= dgvClients.Rows.Count) return;
            DataGridViewRow row = dgvClients.Rows[e.RowIndex];
            int clientId = GridHelper.GetRowId(dgvClients, row, "colClientId");
            if (clientId > 0) ShowDetails(clientId);
        }

        private void dgvClients_CellMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.Button != MouseButtons.Left) return;

            DataGridViewRow row = GridHelper.SelectClickedRow(dgvClients, e.RowIndex, e.ColumnIndex);
            int clientId = GridHelper.GetRowId(dgvClients, row, "colClientId");
            if (clientId <= 0) return;

            BeginInvoke((MethodInvoker)delegate
            {
                if (!IsDisposed && clientId > 0) ShowDetails(clientId);
            });
        }


        private void dgvClients_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.Button != MouseButtons.Left) return;
            DataGridViewRow row = dgvClients.Rows[e.RowIndex];
            int clientId = GridHelper.GetRowId(dgvClients, row, "colClientId");
            if (clientId > 0) ShowDetails(clientId);
        }

        private void dgvClients_RowEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.RowIndex >= dgvClients.Rows.Count) return;
            DataGridViewRow row = dgvClients.Rows[e.RowIndex];
            int clientId = GridHelper.GetRowId(dgvClients, row, "colClientId");
            if (clientId <= 0) return;

            BeginInvoke((MethodInvoker)delegate
            {
                if (!IsDisposed && !_loading) ShowDetails(clientId);
            });
        }

        private void dgvClients_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            // A double click on the header or on the empty area under the rows changes nothing.
            if (e.RowIndex < 0) return;
            btnEdit_Click(sender, EventArgs.Empty);
        }

        // ---------------------------------------------------------------- grid colors

        private void dgvClients_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            string column = dgvClients.Columns[e.ColumnIndex].Name;
            if (column == "colConsent")
            {
                bool signed = string.Equals(e.Value.ToString(), "Signed", StringComparison.OrdinalIgnoreCase);
                e.CellStyle.ForeColor = signed ? Theme.Success : Theme.Warning;
                e.CellStyle.SelectionForeColor = Theme.TextDark;
                return;
            }

            if (column == "colCategory")
            {
                string value = e.Value.ToString();
                e.CellStyle.ForeColor = string.Equals(value, "Archived", StringComparison.OrdinalIgnoreCase)
                    ? Theme.Danger
                    : string.Equals(value, "Returning", StringComparison.OrdinalIgnoreCase) ? Theme.Success : Theme.Primary;
                e.CellStyle.SelectionForeColor = Theme.TextDark;
            }
        }

        private void dgvPackages_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;

            if (dgvPackages.Columns[e.ColumnIndex].Name != "colPackageStatus") return;

            // Status colors come from Theme, so every screen uses the same green / red / gray.
            e.CellStyle.ForeColor = Theme.StatusColor(e.Value.ToString());
            e.CellStyle.SelectionForeColor = Theme.TextDark;
        }
    }
}
