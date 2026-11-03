using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    public class TechnicianEditForm : Form
    {
        public int EditId { get; set; }
        public int SavedUserId { get; private set; }
        public bool ViewOnly { get; set; }

        private TextBox txtName;
        private ComboBox cboSpecialty;
        private TextBox txtContact;
        private ComboBox cboStatus;
        private Button btnSave;
        private Button btnCancel;
        private ErrorProvider errors;

        public TechnicianEditForm()
        {
            BuildUi();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (DesignTime.IsDesignMode) return;
            Theme.ApplyFormDefaults(this);
            Theme.StylePrimaryButton(btnSave);
            Theme.StyleSecondaryButton(btnCancel);
            Text = EditId > 0 ? "Edit Staff" : "Add Staff";
            Control[] titles = Controls.Find("lblRuntimeTitle", true);
            if (titles.Length > 0) titles[0].Text = Text;
            if (EditId > 0) LoadTechnician();
            if (ViewOnly) ApplyViewOnlyMode();
        }

        private void BuildUi()
        {
            Text = "Staff";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(620, 480);
            MinimumSize = new Size(600, 460);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.AppBack;
            Font = new Font("Segoe UI", 10F);

            TableLayoutPanel shell = new TableLayoutPanel();
            shell.Dock = DockStyle.Fill;
            shell.ColumnCount = 1;
            shell.RowCount = 3;
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 72F));
            Controls.Add(shell);

            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
            Label title = new Label();
            title.Name = "lblRuntimeTitle";
            title.Dock = DockStyle.Fill;
            title.Padding = new Padding(28, 0, 0, 0);
            title.Text = "Staff Profile";
            title.Font = new Font("Segoe UI Semibold", 18F);
            title.ForeColor = Theme.TextDark;
            title.TextAlign = ContentAlignment.MiddleLeft;
            header.Controls.Add(title);
            shell.Controls.Add(header, 0, 0);

            Panel content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.AppBack, Padding = new Padding(28, 22, 28, 18) };
            shell.Controls.Add(content, 0, 1);

            GroupBox information = new GroupBox();
            information.Text = "Staff Information";
            information.Dock = DockStyle.Top;
            information.Height = 290;
            information.Padding = new Padding(16, 14, 16, 14);
            information.Font = new Font("Segoe UI Semibold", 9.5F);
            information.ForeColor = Theme.TextDark;
            content.Controls.Add(information);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Fill;
            grid.ColumnCount = 2;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
            grid.RowCount = 6;
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            information.Controls.Add(grid);

            txtName = new TextBox();
            cboSpecialty = new ComboBox();
            txtContact = new TextBox();
            cboStatus = new ComboBox();
            cboSpecialty.DropDownStyle = ComboBoxStyle.DropDownList;
            cboStatus.DropDownStyle = ComboBoxStyle.DropDownList;
            cboSpecialty.Items.AddRange(new object[] { "Aesthetician", "Massage Therapist", "Nurse" });
            cboStatus.Items.AddRange(new object[] { "Active", "Inactive" });
            cboSpecialty.SelectedIndex = 0;
            cboStatus.SelectedIndex = 0;

            Label lblName = FieldLabel("Full name *");
            Label lblSpecialty = FieldLabel("Specialty *");
            Label lblStatus = FieldLabel("Status");
            Label lblContact = FieldLabel("Contact number *");
            StyleInput(txtName);
            StyleInput(txtContact);
            StyleCombo(cboSpecialty);
            StyleCombo(cboStatus);

            grid.Controls.Add(lblName, 0, 0);
            grid.SetColumnSpan(lblName, 2);
            grid.Controls.Add(txtName, 0, 1);
            grid.SetColumnSpan(txtName, 2);
            grid.Controls.Add(lblSpecialty, 0, 2);
            grid.Controls.Add(lblStatus, 1, 2);
            grid.Controls.Add(cboSpecialty, 0, 3);
            grid.Controls.Add(cboStatus, 1, 3);
            grid.Controls.Add(lblContact, 0, 4);
            grid.SetColumnSpan(lblContact, 2);
            grid.Controls.Add(txtContact, 0, 5);
            grid.SetColumnSpan(txtContact, 2);

            Panel footer = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(0, 16, 24, 0) };
            shell.Controls.Add(footer, 0, 2);
            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Dock = DockStyle.Right;
            actions.FlowDirection = FlowDirection.LeftToRight;
            actions.WrapContents = false;
            actions.Width = 236;
            btnCancel = new Button { Text = "Cancel", Width = 108, Height = 38, DialogResult = DialogResult.Cancel, Margin = new Padding(0, 0, 10, 0) };
            btnSave = new Button { Text = "Save", Width = 108, Height = 38, Margin = new Padding(0) };
            btnSave.Click += btnSave_Click;
            actions.Controls.Add(btnCancel);
            actions.Controls.Add(btnSave);
            footer.Controls.Add(actions);

            errors = new ErrorProvider();
            errors.BlinkStyle = ErrorBlinkStyle.NeverBlink;
            errors.ContainerControl = this;
            AcceptButton = btnSave;
            CancelButton = btnCancel;
        }


        private void ApplyViewOnlyMode()
        {
            Text = "Staff Details";
            foreach (Control control in Controls.Find("lblRuntimeTitle", true))
            {
                Label title = control as Label;
                if (title != null) title.Text = "Staff Details";
            }
            txtName.ReadOnly = true;
            txtContact.ReadOnly = true;
            cboSpecialty.Enabled = false;
            cboStatus.Enabled = false;
            btnSave.Visible = false;
            btnCancel.Text = "Close";
            btnCancel.Margin = new Padding(0);
            AcceptButton = null;
        }

        private static Label FieldLabel(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Font = new Font("Segoe UI", 9F),
                ForeColor = Theme.TextMuted,
                TextAlign = ContentAlignment.BottomLeft
            };
        }

        private static void StyleInput(TextBox box)
        {
            box.Dock = DockStyle.Fill;
            box.Margin = new Padding(0, 3, 12, 7);
            box.Font = new Font("Segoe UI", 10F);
        }

        private static void StyleCombo(ComboBox box)
        {
            box.Dock = DockStyle.Fill;
            box.Margin = new Padding(0, 3, 0, 7);
            box.Font = new Font("Segoe UI", 10F);
        }

        private static Control Field(string labelText, Control input)
        {
            TableLayoutPanel field = new TableLayoutPanel();
            field.Dock = DockStyle.Fill;
            field.ColumnCount = 1;
            field.RowCount = 2;
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Label label = new Label();
            label.Text = labelText;
            label.Dock = DockStyle.Fill;
            label.ForeColor = Theme.TextMuted;
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 0, 0, 8);
            field.Controls.Add(label, 0, 0);
            field.Controls.Add(input, 0, 1);
            return field;
        }

        private void LoadTechnician()
        {
            DataRow row;
            try { row = UserRepository.GetById(EditId); }
            catch (Exception ex) { Messages.DbError(ex); return; }
            if (row == null) { Messages.Warn("This staff profile no longer exists."); Close(); return; }

            txtName.Text = Db.Get<string>(row["full_name"]);
            txtContact.Text = Db.Get<string>(row["contact_number"]);
            Select(cboSpecialty, Db.Get<string>(row["specialty"], "Aesthetician"));
            Select(cboStatus, Db.Get<string>(row["status"], "Active"));
        }

        private static void Select(ComboBox combo, string value)
        {
            int i = combo.FindStringExact(value ?? string.Empty);
            combo.SelectedIndex = i >= 0 ? i : 0;
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            errors.Clear();
            string name = txtName.Text.Trim();
            string contact = txtContact.Text.Trim();
            if (!Validators.IsValidName(name))
            {
                errors.SetError(txtName, "Enter a valid full name.");
                return;
            }
            if (!Validators.IsValidPhone(contact))
            {
                errors.SetError(txtContact, "Enter a valid Philippine contact number.");
                return;
            }

            try
            {
                string specialty = cboSpecialty.SelectedItem == null ? "Aesthetician" : cboSpecialty.SelectedItem.ToString();
                string status = cboStatus.SelectedItem == null ? "Active" : cboStatus.SelectedItem.ToString();
                if (EditId > 0)
                {
                    UserRepository.UpdateTechnician(EditId, name, specialty, contact, status);
                    SavedUserId = EditId;
                    ActivityRepository.Log(Session.UserId, "Edit", "Staff Management", name);
                }
                else
                {
                    SavedUserId = UserRepository.CreateTechnician(name, UserRepository.BuildTechnicianUsername(name), specialty, contact);
                    if (!string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase))
                        UserRepository.SetTechnicianStatus(SavedUserId, status);
                    ActivityRepository.Log(Session.UserId, "Add", "Staff Management", name);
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
    }
}
