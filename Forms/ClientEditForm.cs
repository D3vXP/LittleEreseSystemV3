using System;
using System.Data;
using System.Collections.Generic;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    public partial class ClientEditForm : Form
    {
        // The oldest a client may be. Anything above this is a typo in the birth date.
        private const int MaximumAge = 120;
        private const int MinimumAge = 15;

        /// <summary>0 = adding a new client. The caller sets this before ShowDialog().</summary>
        public int EditId { get; set; }

        /// <summary>The client that was saved (the new id after an Add), so the grid can select it.</summary>
        public int SavedClientId { get; private set; }

        /// <summary>
        /// True when "Use existing client" was chosen for a duplicate name: nothing was inserted,
        /// and SavedClientId holds the client already on file. The callers treat that id the same way.
        /// </summary>
        public bool UsedExisting { get; private set; }

        // The name and birth date as loaded, so an edit only runs the duplicate check when one of them changed.
        private string _loadedFirstName = string.Empty;
        private string _loadedLastName = string.Empty;
        private DateTime? _loadedBirthDate;

        public ClientEditForm()
        {
            InitializeComponent();
        }

        private void ClientEditForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.ApplyFormDefaults(this);

            Theme.StylePrimaryButton(btnSave);
            Theme.StyleSecondaryButton(btnCancel);
            if (EditId <= 0)
            {
                Text = "New Client";
                lblTitle.Text = "New Client";
            }
            ApplyClientRedesign();

            txtContact.MaxLength = 11;
            txtContact.KeyPress -= txtContact_KeyPress;
            txtContact.KeyPress += txtContact_KeyPress;

            // Gender has no sensible default, so nothing is picked until the user picks it.
            cboGender.SelectedIndex = -1;

            // A new client starts with an empty (unchecked) birth date, which means "not known".
            // The value is set BEFORE the tick is cleared, because assigning Value on a control
            // that is not checked would otherwise leave the box looking filled in.
            dtpBirthDate.Value = DateTime.Today;
            dtpBirthDate.Checked = false;

            if (EditId > 0) LoadClient(EditId);

            UpdateAge();
        }

        private void ApplyClientRedesign()
        {
            ClientSize = new System.Drawing.Size(760, 740);
            MinimumSize = new System.Drawing.Size(720, 700);
            FormBorderStyle = FormBorderStyle.Sizable;
            BackColor = Theme.AppBack;

            pnlHeader.Height = 72;
            pnlHeader.BackColor = Theme.Surface;
            lblTitle.Location = new System.Drawing.Point(22, 14);
            lblTitle.Size = new System.Drawing.Size(500, 44);
            lblTitle.Font = new System.Drawing.Font("Segoe UI Semibold", 20F);
            lblTitle.ForeColor = Theme.TextDark;

            pnlFooter.Height = 70;
            pnlFooter.BackColor = Theme.Surface;
            btnSave.Size = new System.Drawing.Size(112, 38);
            btnCancel.Size = new System.Drawing.Size(112, 38);
            btnSave.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            btnCancel.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            pnlFooter.Resize += delegate
            {
                btnSave.Left = pnlFooter.ClientSize.Width - btnSave.Width - 18;
                btnCancel.Left = btnSave.Left - btnCancel.Width - 10;
                btnSave.Top = btnCancel.Top = 16;
            };
            btnSave.Left = pnlFooter.ClientSize.Width - btnSave.Width - 18;
            btnCancel.Left = btnSave.Left - btnCancel.Width - 10;
            btnSave.Top = btnCancel.Top = 16;

            pnlContent.Controls.Clear();
            pnlContent.AutoScroll = true;
            pnlContent.Padding = new Padding(22, 18, 22, 18);
            pnlContent.BackColor = Theme.AppBack;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Top;
            root.AutoSize = true;
            root.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 5;
            pnlContent.Controls.Add(root);

            Panel personalCard = ClientCard();
            personalCard.AutoSize = false;
            personalCard.Height = 286;
            personalCard.Padding = new Padding(14, 12, 14, 12);
            root.Controls.Add(personalCard, 0, 0);
            TableLayoutPanel personal = new TableLayoutPanel();
            personal.Dock = DockStyle.Top;
            personal.AutoSize = true;
            personal.ColumnCount = 2;
            personal.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            personal.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            personal.RowCount = 4;
            personalCard.Controls.Add(personal);

            personal.Controls.Add(ClientField(lblFirstName, txtFirstName), 0, 0);
            personal.Controls.Add(ClientField(lblLastName, txtLastName), 1, 0);

            TableLayoutPanel birthWrap = new TableLayoutPanel();
            birthWrap.Dock = DockStyle.Fill;
            birthWrap.ColumnCount = 2;
            birthWrap.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72F));
            birthWrap.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
            dtpBirthDate.Dock = DockStyle.Top;
            dtpBirthDate.Margin = new Padding(0, 3, 8, 0);
            lblAge.Dock = DockStyle.Fill;
            lblAge.TextAlign = System.Drawing.ContentAlignment.BottomLeft;
            lblAge.ForeColor = Theme.TextMuted;
            birthWrap.Controls.Add(dtpBirthDate, 0, 0);
            birthWrap.Controls.Add(lblAge, 1, 0);
            personal.Controls.Add(ClientField(lblBirthDate, birthWrap), 0, 1);
            personal.Controls.Add(ClientField(lblContact, txtContact), 1, 1);

            // Gender is a real client field used by the repository; keep it visible in the redesign.
            lblGender.Visible = true;
            cboGender.Visible = true;
            cboGender.Dock = DockStyle.Top;
            personal.Controls.Add(ClientField(lblGender, cboGender), 0, 2);

            txtAddress.Dock = DockStyle.Top;
            personal.Controls.Add(ClientField(lblAddress, txtAddress), 0, 3);
            personal.SetColumnSpan(personal.GetControlFromPosition(0, 3), 2);

            TableLayoutPanel history = new TableLayoutPanel();
            history.Dock = DockStyle.Top;
            history.AutoSize = false;
            history.Height = 238;
            history.ColumnCount = 2;
            history.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            history.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            history.Margin = new Padding(0, 12, 0, 0);
            root.Controls.Add(history, 0, 1);

            Panel healthCard = ClientCard();
            healthCard.AutoSize = false;
            healthCard.Padding = new Padding(10);
            healthCard.Margin = new Padding(0, 0, 6, 0);
            TableLayoutPanel healthLayout = new TableLayoutPanel();
            healthLayout.Dock = DockStyle.Fill;
            healthLayout.ColumnCount = 1;
            healthLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            healthLayout.RowCount = 2;
            healthLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            healthLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            healthCard.Controls.Add(healthLayout);
            Label healthTitle = ClientSectionTitle("Health information — check all that apply");
            healthTitle.Dock = DockStyle.Fill;
            healthTitle.Height = 30;
            healthLayout.Controls.Add(healthTitle, 0, 0);
            clbHealthInformation.Parent = healthLayout;
            clbHealthInformation.Dock = DockStyle.Fill;
            clbHealthInformation.Margin = new Padding(0, 4, 0, 0);
            clbHealthInformation.IntegralHeight = false;
            clbHealthInformation.BorderStyle = BorderStyle.FixedSingle;
            healthLayout.Controls.Add(clbHealthInformation, 0, 1);
            history.Controls.Add(healthCard, 0, 0);

            Panel treatmentCard = ClientCard();
            treatmentCard.AutoSize = false;
            treatmentCard.Padding = new Padding(10);
            treatmentCard.Margin = new Padding(6, 0, 0, 0);
            TableLayoutPanel treatmentLayout = new TableLayoutPanel();
            treatmentLayout.Dock = DockStyle.Fill;
            treatmentLayout.ColumnCount = 1;
            treatmentLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            treatmentLayout.RowCount = 2;
            treatmentLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            treatmentLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            treatmentCard.Controls.Add(treatmentLayout);
            Label treatmentTitle = ClientSectionTitle("Treatment history — past 6 months");
            treatmentTitle.Dock = DockStyle.Fill;
            treatmentTitle.Height = 30;
            treatmentLayout.Controls.Add(treatmentTitle, 0, 0);
            clbTreatmentHistory.Parent = treatmentLayout;
            clbTreatmentHistory.Dock = DockStyle.Fill;
            clbTreatmentHistory.Margin = new Padding(0, 4, 0, 0);
            clbTreatmentHistory.IntegralHeight = false;
            clbTreatmentHistory.BorderStyle = BorderStyle.FixedSingle;
            treatmentLayout.Controls.Add(clbTreatmentHistory, 0, 1);
            history.Controls.Add(treatmentCard, 1, 0);

            Panel allergiesCard = ClientCard();
            allergiesCard.AutoSize = false;
            allergiesCard.Height = 118;
            allergiesCard.Padding = new Padding(12);
            allergiesCard.Margin = new Padding(0, 12, 0, 0);
            txtAllergies.Multiline = true;
            txtAllergies.Height = 68;
            txtAllergies.Dock = DockStyle.Top;
            allergiesCard.Controls.Add(txtAllergies);
            allergiesCard.Controls.Add(ClientSectionTitle("Skin sensitivities / allergy details (if any)"));
            root.Controls.Add(allergiesCard, 0, 2);

            Panel consentCard = ClientCard();
            consentCard.AutoSize = false;
            consentCard.Height = 54;
            consentCard.Padding = new Padding(12, 8, 12, 8);
            consentCard.Margin = new Padding(0, 12, 0, 0);
            chkConsentSigned.Dock = DockStyle.Fill;
            chkConsentSigned.Font = new System.Drawing.Font("Segoe UI Semibold", 9.5F);
            chkConsentSigned.ForeColor = Theme.TextDark;
            consentCard.Controls.Add(chkConsentSigned);
            root.Controls.Add(consentCard, 0, 3);

            // Legacy text mirrors stay hidden; Gender remains a visible editable client field.
            txtMedicalHistory.Visible = false;
            txtTreatmentHistory.Visible = false;
            chkHealthInfoOnForm.Visible = false;
        }

        private static Panel ClientCard()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.AutoSize = true;
            panel.BackColor = Theme.Surface;
            panel.BorderStyle = BorderStyle.FixedSingle;
            return panel;
        }

        private static Label ClientSectionTitle(string text)
        {
            Label label = new Label();
            label.Dock = DockStyle.Top;
            label.Height = 28;
            label.Text = text;
            label.Font = new System.Drawing.Font("Segoe UI Semibold", 9.5F);
            label.ForeColor = Theme.TextDark;
            label.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            return label;
        }

        private static Panel ClientField(Label label, Control control)
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.Height = 66;
            panel.Margin = new Padding(0, 0, 12, 8);
            label.Dock = DockStyle.Top;
            label.Height = 22;
            label.Font = new System.Drawing.Font("Segoe UI", 9F);
            label.ForeColor = Theme.TextMuted;
            control.Dock = DockStyle.Top;
            control.Height = 28;
            control.Margin = new Padding(0, 3, 0, 0);
            panel.Controls.Add(control);
            panel.Controls.Add(label);
            control.BringToFront();
            return panel;
        }

        private void txtContact_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (char.IsControl(e.KeyChar)) return;
            if (!char.IsDigit(e.KeyChar)) e.Handled = true;
        }

        private static bool IsValidClientMobile(string value)
        {
            string phone = value == null ? string.Empty : value.Trim();
            if (phone.Length != 11 || !phone.StartsWith("09", StringComparison.Ordinal)) return false;
            for (int i = 0; i < phone.Length; i++) if (!char.IsDigit(phone[i])) return false;
            return true;
        }

        /// <summary>Puts an existing client into the fields, for editing.</summary>
        private void LoadClient(int clientId)
        {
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
                Messages.Warn("This client no longer exists.");
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            Text = "Edit Client";
            lblTitle.Text = "Edit Client";

            txtFirstName.Text = Db.Get<string>(row["first_name"]);
            txtLastName.Text = Db.Get<string>(row["last_name"]);

            DateTime? birth = Db.Get<DateTime?>(row["birth_date"]);
            if (birth.HasValue)
            {
                dtpBirthDate.Value = birth.Value;
                dtpBirthDate.Checked = true;
            }
            else
            {
                dtpBirthDate.Checked = false;
            }

            string gender = Db.Get<string>(row["gender"]);
            cboGender.SelectedItem = gender;
            if (cboGender.SelectedIndex < 0 && !string.IsNullOrEmpty(gender))
            {
                // An old row may hold a word the list no longer has; showing it is better than losing it.
                cboGender.Items.Add(gender);
                cboGender.SelectedItem = gender;
            }

            txtContact.Text = Db.Get<string>(row["contact_number"]);
            txtAddress.Text = Db.Get<string>(row["address"]);
            txtAllergies.Text = Db.Get<string>(row["allergies"]);
            LoadChecklist(clbHealthInformation, Db.Get<string>(row["medical_history"]));
            LoadChecklist(clbTreatmentHistory, Db.Get<string>(row["treatment_history"]));

            // The paper form is the signed waiver/intake document. One checkbox in the app is
            // enough to tell the front desk that the physical copy exists and was signed.
            chkConsentSigned.Checked = Db.Get<bool>(row["consent_status"]) || Db.Get<bool>(row["health_info_on_form"]);

            _loadedFirstName = txtFirstName.Text.Trim();
            _loadedLastName = txtLastName.Text.Trim();
            _loadedBirthDate = dtpBirthDate.Checked ? (DateTime?)dtpBirthDate.Value.Date : null;
        }

        /// <summary>
        /// Keeps the "Age: ..." line beside the birth date in step with the picker.
        /// An unchecked picker means the birth date is unknown.
        /// </summary>
        private void dtpBirthDate_ValueChanged(object sender, EventArgs e)
        {
            UpdateAge();
        }

        private void UpdateAge()
        {
            if (!dtpBirthDate.Checked)
            {
                lblAge.Text = "Age: -";
                return;
            }

            DateTime today = DateTime.Today;
            DateTime birth = dtpBirthDate.Value.Date;

            if (birth > today)
            {
                lblAge.Text = "Age: -";
                return;
            }

            int years = today.Year - birth.Year;
            // The birthday of this year has not happened yet, so one year must come off.
            if (birth > today.AddYears(-years)) years--;

            lblAge.Text = "Age: " + years;
        }

        /// <summary>Returns the checked paper-form choices as a readable, database-safe line.</summary>
        private static string ChecklistValue(CheckedListBox list)
        {
            List<string> values = new List<string>();
            foreach (object item in list.CheckedItems) values.Add(item.ToString());
            return string.Join("; ", values.ToArray());
        }

        /// <summary>Checks the items saved in the semicolon-separated medical/treatment history fields.</summary>
        private static void LoadChecklist(CheckedListBox list, string saved)
        {
            if (list == null || string.IsNullOrWhiteSpace(saved)) return;
            string[] values = saved.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < list.Items.Count; i++)
            {
                string item = list.Items[i].ToString().Trim();
                foreach (string value in values)
                {
                    if (string.Equals(item, value.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        list.SetItemChecked(i, true);
                        break;
                    }
                }
            }
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            errorProvider1.Clear();
            if (!ValidateFields()) return;

            string firstName = txtFirstName.Text.Trim();
            string lastName = txtLastName.Text.Trim();
            string contact = txtContact.Text.Trim();
            string gender = cboGender.SelectedItem == null ? string.Empty : cboGender.SelectedItem.ToString();

            DateTime? birthDate = dtpBirthDate.Checked ? (DateTime?)dtpBirthDate.Value.Date : null;

            // Same first name + last name is checked BEFORE the contact number, so a returning guest
            // who is typed in again is shown the record already on file instead of a bare error.
            //   New client : same name  -> side-by-side window (Add anyway / Use existing / Go back).
            //                same name AND same birth date -> it is the same person, "Add anyway" is off.
            //   Edit       : only when the name or birth date was changed, and only a full match
            //                (same name AND same birth date) is refused.
            if (EditId > 0)
            {
                if (!ConfirmNoSameNameAndBirth(firstName, lastName, birthDate)) return;
            }
            else
            {
                if (!ConfirmSameName(firstName, lastName, birthDate, gender, contact)) return;

                // "Use existing client" means the record already on file is the one wanted.
                if (UsedExisting)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }
            }

            // Contact numbers are unique client identifiers in this system. A duplicate is a
            // validation error, not a question, because allowing it creates ambiguous client
            // histories, appointments and billing records. Editing the same client is excluded.
            try
            {
                if (ClientRepository.ContactExists(contact, EditId > 0 ? EditId : 0))
                {
                    Messages.Error("A client with this contact number already exists.");
                    txtContact.Focus();
                    return;
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            try
            {
                if (EditId > 0)
                {
                    ClientRepository.Update(EditId, firstName, lastName, birthDate, gender, contact,
                        txtAddress.Text, txtAllergies.Text, ChecklistValue(clbHealthInformation),
                        ChecklistValue(clbTreatmentHistory), chkConsentSigned.Checked, chkConsentSigned.Checked);
                    SavedClientId = EditId;

                    ActivityRepository.Log(Session.UserId, "Edit", "Clients",
                        lastName + ", " + firstName);
                }
                else
                {
                    SavedClientId = ClientRepository.Add(firstName, lastName, birthDate, gender, contact,
                        txtAddress.Text, txtAllergies.Text, ChecklistValue(clbHealthInformation),
                        ChecklistValue(clbTreatmentHistory), chkConsentSigned.Checked, chkConsentSigned.Checked);

                    ActivityRepository.Log(Session.UserId, "Add", "Clients",
                        lastName + ", " + firstName);
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>
        /// Edit mode. When the first name, last name or birth date was changed, another client with the
        /// same name AND the same birth date is refused: the same person cannot be on file twice.
        /// A failed look-up never blocks the save.
        /// </summary>
        private bool ConfirmNoSameNameAndBirth(string firstName, string lastName, DateTime? birthDate)
        {
            bool unchanged =
                string.Equals(firstName, _loadedFirstName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(lastName, _loadedLastName, StringComparison.OrdinalIgnoreCase) &&
                birthDate == _loadedBirthDate;
            if (unchanged) return true;

            DataTable matches;
            try
            {
                matches = ClientRepository.FindSameName(firstName, lastName, birthDate, EditId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return true;
            }

            if (matches == null) return true;

            foreach (DataRow match in matches.Rows)
            {
                if (!Db.Get<bool>(match["same_birth_date"])) continue;

                Validators.SetError(errorProvider1, txtLastName, "Another client already has this name and birth date.");
                Messages.Error("Another client (" + Db.Get<string>(match["full_name"]) + ") already has the same first name, " +
                    "last name and birth date. The same person cannot be saved twice.");
                txtLastName.Focus();
                return false;
            }

            return true;
        }

        /// <summary>
        /// New client. Looks for clients who already carry the typed first and last name and, when there
        /// are any, shows them beside the new client. Returns false when the user chose "Go back" (or an
        /// archived record can not be used), so the form stays open with the typed data.
        /// On "Add anyway" it returns true and the caller inserts as usual; on "Use existing client" it
        /// sets UsedExisting and SavedClientId and the caller stops. When the birth date is ALSO the
        /// same, "Add anyway" is switched off because that is the same person.
        /// </summary>
        private bool ConfirmSameName(string firstName, string lastName, DateTime? birthDate, string gender, string contact)
        {
            DataTable matches;
            try
            {
                matches = ClientRepository.FindSameName(firstName, lastName, birthDate, EditId);
            }
            catch (Exception ex)
            {
                // The look-up is a help, so a failed look-up must never block a save.
                Messages.DbError(ex);
                return true;
            }

            if (matches == null || matches.Rows.Count == 0) return true;

            bool sameBirthDate = false;
            foreach (DataRow match in matches.Rows)
            {
                if (Db.Get<bool>(match["same_birth_date"])) { sameBirthDate = true; break; }
            }

            using (DuplicateClientForm form = new DuplicateClientForm())
            {
                form.NewClient = NewClientRow(firstName, lastName, birthDate, gender, contact);
                form.Candidates = matches;
                form.AllowAddAnyway = !sameBirthDate;

                form.ShowDialog(this);

                // Closed without a decision (the X) means "do not save".
                if (form.DialogResult != DialogResult.OK) return false;

                if (form.ChosenAction == DuplicateClientForm.DuplicateAction.AddAnyway) return true;

                if (form.ChosenAction == DuplicateClientForm.DuplicateAction.UseExisting)
                {
                    // An archived client is not in the booking list or the active grid, so it must be
                    // reactivated first; otherwise "use existing" would select nothing.
                    foreach (DataRow match in matches.Rows)
                    {
                        if (Db.Get<int>(match["client_id"]) != form.ExistingClientId) continue;

                        if (string.Equals(Db.Get<string>(match["status"]), "Archived", StringComparison.OrdinalIgnoreCase))
                        {
                            Messages.Info("This client is archived. Open Clients, choose the Archived view and " +
                                "reactivate the record first, then use it.");
                            return false;
                        }
                    }

                    UsedExisting = true;
                    SavedClientId = form.ExistingClientId;

                    ActivityRepository.Log(Session.UserId, "Use existing", "Clients",
                        lastName + ", " + firstName + " matched client_id " + form.ExistingClientId);

                    return true;
                }
            }

            // Go back: the user keeps working in the edit form.
            return false;
        }

        /// <summary>
        /// The typed data in the shape ClientRepository.FindSameName returns, so both cards of the
        /// duplicate window are filled by the same code.
        /// </summary>
        private DataRow NewClientRow(string firstName, string lastName, DateTime? birthDate, string gender, string contact)
        {
            DataTable table = new DataTable();
            table.Columns.Add("client_id", typeof(int));
            table.Columns.Add("full_name", typeof(string));
            table.Columns.Add("birth_date", typeof(DateTime));
            table.Columns.Add("gender", typeof(string));
            table.Columns.Add("contact_number", typeof(string));
            table.Columns.Add("address", typeof(string));

            DataRow row = table.NewRow();
            row["client_id"] = 0;
            row["full_name"] = lastName + ", " + firstName;
            row["birth_date"] = birthDate.HasValue ? (object)birthDate.Value.Date : DBNull.Value;
            row["gender"] = gender;
            row["contact_number"] = contact;
            row["address"] = txtAddress.Text;
            table.Rows.Add(row);

            return row;
        }

        /// <summary>Shows the red error icons and returns false when something is still wrong.</summary>
        private bool ValidateFields()
        {
            bool ok = true;

            // 1. First and last name must be real names (letters, spaces, dots, apostrophes, hyphens).
            if (!Validators.IsValidName(txtFirstName.Text))
            {
                Validators.SetError(errorProvider1, txtFirstName, "Enter the client's first name.");
                ok = false;
            }

            if (!Validators.IsValidName(txtLastName.Text))
            {
                Validators.SetError(errorProvider1, txtLastName, "Enter the client's last name.");
                ok = false;
            }

            // 2. The contact number is the shop's only way to reach a guest, so it is required.
            if (!IsValidClientMobile(txtContact.Text))
            {
                Validators.SetError(errorProvider1, txtContact, "Enter exactly 11 digits starting with 09 (example: 09171234567).");
                ok = false;
            }

            // 3. Birth date is required because the clinic accepts clients age 15 and above only.
            if (!dtpBirthDate.Checked)
            {
                Validators.SetError(errorProvider1, dtpBirthDate, "Enter the client's birth date to verify the 15+ safety requirement.");
                ok = false;
            }
            else
            {
                DateTime birth = dtpBirthDate.Value.Date;
                if (birth > DateTime.Today)
                {
                    Validators.SetError(errorProvider1, dtpBirthDate, "The birth date cannot be in the future.");
                    ok = false;
                }
                else if (birth < DateTime.Today.AddYears(-MaximumAge))
                {
                    Validators.SetError(errorProvider1, dtpBirthDate,
                        "Please check the birth date: nobody is older than " + MaximumAge + ".");
                    ok = false;
                }
                else if (birth > DateTime.Today.AddYears(-MinimumAge))
                {
                    Validators.SetError(errorProvider1, dtpBirthDate,
                        "Little Erese accepts clients age " + MinimumAge + " and above only for safety reasons.");
                    ok = false;
                }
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
