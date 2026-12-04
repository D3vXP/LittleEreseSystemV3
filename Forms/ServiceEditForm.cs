using System;
using System.Data;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    public partial class ServiceEditForm : Form
    {
        private sealed class CategoryItem
        {
            public int Id;
            public string Name;

            public CategoryItem(int id, string name)
            {
                Id = id;
                Name = name;
            }

            public override string ToString() { return Name; }
        }

        public int EditId { get; set; }
        public bool ViewOnly { get; set; }
        public int SavedServiceId { get; private set; }

        private bool _loadingSchedule;

        public ServiceEditForm()
        {
            InitializeComponent();
        }

        private void ServiceEditForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.ApplyFormDefaults(this);
            Theme.StylePrimaryButton(btnSave);
            Theme.StyleSecondaryButton(btnCancel);

            FillCategories();
            cboStatus.SelectedIndex = 0;
            cboPricingMode.SelectedIndex = 0;
            cboScheduleType.SelectedIndex = 0;
            cboIntervalUnit.SelectedItem = ServiceRepository.UnitWeek;

            // Session count and interval are selected by the client during appointment booking.
            // Service Maintenance now stores only the one-session price and duration.
            HideLegacySessionConfiguration();

            if (EditId > 0) LoadService(EditId);
            else ApplyScheduleControls();

            if (ViewOnly) ApplyViewOnlyMode();
        }


        private void HideLegacySessionConfiguration()
        {
            lblPricingMode.Visible = false;
            cboPricingMode.Visible = false;
            lblSessions.Visible = false;
            nudSessions.Visible = false;
            lblScheduleType.Visible = false;
            cboScheduleType.Visible = false;
            lblInterval.Visible = false;
            nudInterval.Visible = false;
            cboIntervalUnit.Visible = false;
            lblMinInterval.Visible = false;
            nudMinInterval.Visible = false;
            lblMaxInterval.Visible = false;
            nudMaxInterval.Visible = false;

            nudSessions.Value = 1;
            cboPricingMode.SelectedItem = ServiceRepository.PricingPerSession;
            cboScheduleType.SelectedIndex = 0;

            lblHint.Text = "Price is for ONE session/visit.";
            lblScheduleHint.Visible = true;
            lblScheduleHint.Left = 16;
            lblScheduleHint.Top = 302;
            lblScheduleHint.Width = 428;
            lblScheduleHint.Height = 58;
            lblScheduleHint.Text = "If a client wants multiple sessions, choose the number of sessions while creating the appointment. Follow-up visits are scheduled weekly at the same time.";

            // Duration of one session, editable for every service. It used to sit under
            // the hint text above and could not be seen, so place it below the hint.
            lblDuration.Text = "Duration (minutes)";
            lblDuration.Visible = true;
            lblDuration.Left = 16;
            lblDuration.Top = 372;
            lblDuration.Width = 160;
            nudDuration.Visible = true;
            nudDuration.Left = 16;
            nudDuration.Top = 392;
            nudDuration.Width = 110;
            lblDuration.BringToFront();
            nudDuration.BringToFront();
        }

        private void ApplyViewOnlyMode()
        {
            Text = "Service Details";
            lblTitle.Text = "Service Details";
            cboCategory.Enabled = false;
            txtName.ReadOnly = true;
            txtDescription.ReadOnly = true;
            txtPrice.ReadOnly = true;
            cboPricingMode.Enabled = false;
            nudDuration.Enabled = false;
            nudSessions.Enabled = false;
            cboScheduleType.Enabled = false;
            nudInterval.Enabled = false;
            cboIntervalUnit.Enabled = false;
            nudMinInterval.Enabled = false;
            nudMaxInterval.Enabled = false;
            cboStatus.Enabled = false;
            btnSave.Visible = false;
            btnCancel.Text = "Close";
            btnCancel.Width = 110;
            AcceptButton = null;
        }

        private void FillCategories()
        {
            cboCategory.Items.Clear();

            try
            {
                DataTable table = ServiceRepository.GetCategories();
                foreach (DataRow row in table.Rows)
                {
                    cboCategory.Items.Add(new CategoryItem(
                        Db.Get<int>(row["category_id"]),
                        Db.Get<string>(row["category_name"])));
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            if (cboCategory.Items.Count > 0) cboCategory.SelectedIndex = 0;
        }

        private void LoadService(int serviceId)
        {
            DataRow row;
            try
            {
                row = ServiceRepository.GetById(serviceId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (row == null)
            {
                Messages.Warn("This service no longer exists.");
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            Text = "Edit Service";
            lblTitle.Text = "Edit Service";

            _loadingSchedule = true;
            try
            {
                SelectCategory(Db.Get<int>(row["category_id"]));
                txtName.Text = Db.Get<string>(row["service_name"]);
                txtDescription.Text = Db.Get<string>(row["description"]);
                txtPrice.Text = Db.Get<decimal>(row["price"]).ToString("0.00");
                cboPricingMode.SelectedItem = ServiceRepository.PricingPerSession;
                nudDuration.Value = ClampNumeric(nudDuration, Db.Get<int>(row["duration_minutes"]));
                nudSessions.Value = 1;

                string scheduleType = Db.Get<string>(row["schedule_type"], ServiceRepository.ScheduleSingle);
                cboScheduleType.SelectedIndex = scheduleType == ServiceRepository.ScheduleFlexible ? 2 :
                    (scheduleType == ServiceRepository.ScheduleFixed ? 1 : 0);

                nudInterval.Value = ClampNumeric(nudInterval, Db.Get<int>(row["interval_value"], 1));
                string unit = Db.Get<string>(row["interval_unit"], ServiceRepository.UnitWeek);
                cboIntervalUnit.SelectedItem = unit;
                if (cboIntervalUnit.SelectedIndex < 0) cboIntervalUnit.SelectedItem = ServiceRepository.UnitWeek;
                nudMinInterval.Value = ClampNumeric(nudMinInterval, Db.Get<int>(row["min_interval_value"], Db.Get<int>(row["interval_value"], 1)));
                nudMaxInterval.Value = ClampNumeric(nudMaxInterval, Db.Get<int>(row["max_interval_value"], Db.Get<int>(row["interval_value"], 1)));

                string status = Db.Get<string>(row["status"], "Active");
                cboStatus.SelectedItem = status;
                if (cboStatus.SelectedIndex < 0) cboStatus.SelectedIndex = 0;
            }
            finally
            {
                _loadingSchedule = false;
            }

            ApplyScheduleControls();
        }

        private void SelectCategory(int categoryId)
        {
            for (int i = 0; i < cboCategory.Items.Count; i++)
            {
                CategoryItem item = cboCategory.Items[i] as CategoryItem;
                if (item != null && item.Id == categoryId)
                {
                    cboCategory.SelectedIndex = i;
                    return;
                }
            }
        }

        private static decimal ClampNumeric(NumericUpDown box, int value)
        {
            decimal number = value;
            if (number < box.Minimum) number = box.Minimum;
            if (number > box.Maximum) number = box.Maximum;
            return number;
        }

        private string SelectedScheduleType()
        {
            if (Convert.ToInt32(nudSessions.Value) <= 1) return ServiceRepository.ScheduleSingle;
            if (cboScheduleType.SelectedIndex == 2) return ServiceRepository.ScheduleFlexible;
            return ServiceRepository.ScheduleFixed;
        }

        private void ApplyScheduleControls()
        {
            if (_loadingSchedule) return;
            nudSessions.Value = 1;
            cboPricingMode.SelectedItem = ServiceRepository.PricingPerSession;
            cboScheduleType.SelectedIndex = 0;
            HideLegacySessionConfiguration();
        }

        private void nudSessions_ValueChanged(object sender, EventArgs e)
        {
            ApplyScheduleControls();
        }

        private void cboScheduleType_SelectedIndexChanged(object sender, EventArgs e)
        {
            ApplyScheduleControls();
        }

        private void cboPricingMode_SelectedIndexChanged(object sender, EventArgs e)
        {
            ApplyScheduleControls();
        }

        private void nudInterval_ValueChanged(object sender, EventArgs e)
        {
            if (_loadingSchedule || cboScheduleType.SelectedIndex == 2) return;
            nudMinInterval.Value = nudInterval.Value;
            nudMaxInterval.Value = nudInterval.Value;
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            errorProvider1.Clear();
            if (!ValidateFields()) return;

            try
            {
                CategoryItem category = cboCategory.SelectedItem as CategoryItem;
                string name = txtName.Text.Trim();
                string description = txtDescription.Text.Trim();

                decimal price;
                Validators.TryMoney(txtPrice.Text, out price);

                int duration = Convert.ToInt32(nudDuration.Value);
                int sessions = 1;
                string pricingMode = ServiceRepository.PricingPerSession;
                string scheduleType = ServiceRepository.ScheduleSingle;
                int interval = 0;
                string intervalUnit = null;
                int minInterval = 0;
                int maxInterval = 0;
                string status = cboStatus.SelectedItem.ToString();

                if (EditId > 0)
                {
                    ServiceRepository.Update(EditId, category.Id, name, description, price,
                        duration, sessions, pricingMode, scheduleType, interval, intervalUnit, minInterval, maxInterval, status);
                    SavedServiceId = EditId;
                    ActivityRepository.Log(Session.UserId, "Edit", "Services", name);
                }
                else
                {
                    SavedServiceId = ServiceRepository.Add(category.Id, name, description, price,
                        duration, sessions, pricingMode, scheduleType, interval, intervalUnit, minInterval, maxInterval, status);
                    ActivityRepository.Log(Session.UserId, "Add", "Services", name);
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

        private bool ValidateFields()
        {
            bool ok = true;

            if (cboCategory.SelectedIndex < 0)
            {
                Validators.SetError(errorProvider1, cboCategory, "Choose a category.");
                ok = false;
            }

            string name = txtName.Text.Trim();
            if (!Validators.IsLengthBetween(name, 2, 100))
            {
                Validators.SetError(errorProvider1, txtName, "Enter a service name of 2 to 100 characters.");
                ok = false;
            }
            else
            {
                CategoryItem category = cboCategory.SelectedItem as CategoryItem;
                if (category != null)
                {
                    try
                    {
                        if (ServiceRepository.ServiceNameExists(name, category.Id, EditId > 0 ? EditId : 0))
                        {
                            Validators.SetError(errorProvider1, txtName,
                                "A service with this name already exists in this category.");
                            ok = false;
                        }
                    }
                    catch (Exception ex)
                    {
                        Messages.DbError(ex);
                        return false;
                    }
                }
            }

            if (!Validators.IsPositiveMoney(txtPrice.Text))
            {
                Validators.SetError(errorProvider1, txtPrice, "Enter a price greater than 0 (for example 1500.00).");
                ok = false;
            }

            if (Convert.ToInt32(nudDuration.Value) % 15 != 0)
            {
                Validators.SetError(errorProvider1, nudDuration, "Use a duration in 15-minute blocks (15, 30, 45, 60, etc.).");
                ok = false;
            }

            int sessions = Convert.ToInt32(nudSessions.Value);
            if (sessions > 1 && cboPricingMode.SelectedIndex < 0)
            {
                Validators.SetError(errorProvider1, cboPricingMode, "Choose Per Session or Whole Package pricing.");
                ok = false;
            }
            if (sessions > 1)
            {
                if (cboScheduleType.SelectedIndex <= 0)
                {
                    Validators.SetError(errorProvider1, cboScheduleType, "Choose Fixed Interval or Flexible Interval for a multi-session service.");
                    ok = false;
                }

                if (cboIntervalUnit.SelectedIndex < 0)
                {
                    Validators.SetError(errorProvider1, cboIntervalUnit, "Choose Days, Weeks, or Months.");
                    ok = false;
                }

                if (cboScheduleType.SelectedIndex == 2)
                {
                    int minimum = Convert.ToInt32(nudMinInterval.Value);
                    int recommended = Convert.ToInt32(nudInterval.Value);
                    int maximum = Convert.ToInt32(nudMaxInterval.Value);
                    if (minimum > recommended || recommended > maximum)
                    {
                        Validators.SetError(errorProvider1, nudInterval,
                            "For a flexible schedule, use Minimum ≤ Recommended ≤ Maximum.");
                        ok = false;
                    }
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
