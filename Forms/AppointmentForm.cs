using System;
using System.Collections.Generic;
using System.Linq;
using System.Data;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>
    /// Booking and rescheduling dialog for one appointment.
    /// Every rule is enforced by AppointmentRepository.ValidateBooking; this form only collects
    /// the choices, shows what the booking costs and shows the problems in a readable way.
    ///
    /// Reschedule mode (RescheduleId > 0): the appointment is loaded, only the date and the time
    /// stay usable, and saving moves the appointment (with a reason when it is inside the
    /// 3-day window).
    /// </summary>
    public partial class AppointmentForm : Form
    {
        // Money in the project format: peso sign + #,##0.00.
        private const string MoneyFormat = "\u20B1#,##0.00";

        private const string NoPromo = "No promo";

        /// <summary>The appointment being rescheduled, or 0 to book a new one.</summary>
        public int RescheduleId { get; set; }

        /// <summary>The day the dialog opens on (the day shown on the Appointments page).</summary>
        public DateTime StartDate { get; set; }

        /// <summary>The appointment that was saved, so the caller can select it again.</summary>
        public int SavedAppointmentId { get; private set; }

        /// <summary>
        /// When true the form is hosted inside the Appointments page instead of shown as a modal.
        /// </summary>
        public bool EmbeddedMode { get; set; }

        /// <summary>The day it was saved on, so the caller can switch to that day.</summary>
        public DateTime SavedAppointmentDate { get; private set; }

        // True while the dialog fills its own controls, so the change events do not recalculate
        // (or reload) five times for one edit.
        private bool _loading;

        // The promotion ids behind the items of cboPromo (0 = no promotion).
        private readonly List<int> _promoIds = new List<int>();

        // The services of the appointment being built (bound to dgvSelected).
        private DataTable _lines;

        // The Active services the desk may add, kept in a field so the category filter can reuse
        // them without asking the database again.
        private DataTable _catalog;

        // What the last recalculation worked out, so the availability check and the save agree.
        private decimal _subtotal;
        private decimal _discount;

        private TextBox _txtServiceSearch;
        private Label _lblSelectedHeading;
        private Label _lblAvailabilityGuide;
        private TableLayoutPanel _flpCategoryTabs;
        private DataGridViewComboBoxColumn _colSelSchedule;
        private DataGridViewComboBoxColumn _colSelNurseAssist;
        private TextBox _txtPayTendered;
        private Label _lblPayChange;
        private Label _lblPaymentMinimum;
        private ComboBox _cboInitialPaymentHandler;

        public AppointmentForm()
        {
            InitializeComponent();
            StartPosition = FormStartPosition.CenterParent;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            CenterOnOwner();
        }

        private void CenterOnOwner()
        {
            Form ownerForm = Owner as Form;
            if (ownerForm == null && Owner is Control) ownerForm = ((Control)Owner).FindForm();
            if (ownerForm == null) return;

            Rectangle working = Screen.FromControl(ownerForm).WorkingArea;
            int left = ownerForm.Left + (ownerForm.Width - Width) / 2;
            int top = ownerForm.Top + (ownerForm.Height - Height) / 2;
            left = Math.Max(working.Left, Math.Min(left, working.Right - Width));
            top = Math.Max(working.Top, Math.Min(top, working.Bottom - Height));
            Location = new Point(left, top);
        }

        private void AppointmentForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;

            Theme.ApplyFormDefaults(this);

            Theme.StylePrimaryButton(btnSave);
            Theme.StyleSecondaryButton(btnCancel);
            Theme.StyleSecondaryButton(btnNewClient);
            Theme.StylePrimaryButton(btnAddService);
            Theme.StyleSecondaryButton(btnRemoveService);
            ApplyBookingUiPolish();
            AddCatalogActionColumns();
            ApplyBookingGridStyle();

            // The designer only says "N2"; money shows the peso sign at runtime.
            colCatPrice.DefaultCellStyle.Format = MoneyFormat;
            colSelPrice.DefaultCellStyle.Format = MoneyFormat;

            // A letter typed into Qty would otherwise pop up the raw .NET error dialog of the grid.
            // It is wired here because it keeps a bad entry quiet instead of showing two dialogs.
            dgvSelected.DataError += dgvSelected_DataError;

            _loading = true;
            try
            {
                // The date may not be in the past. Today only works while the time is still ahead,
                // which the availability check reports line by line.
                dtpDate.MinDate = DateTime.Today;
                dtpDate.Value = DateTime.Today;

                BuildLinesTable();
                FillTimeSlots();
                FillSources();
                FillCategories();
                FillCatalog();
                FillClients();
                FillTechnicians();
                FillPromotions();
                flpPromo.Visible = false;
                FillPaymentMethods();
            }
            finally
            {
                _loading = false;
            }

            if (StartDate.Date > DateTime.MinValue.Date && StartDate.Date >= DateTime.Today)
            {
                dtpDate.Value = StartDate.Date;
            }

            if (RescheduleId > 0)
            {
                SetupRescheduleMode();
            }
            else
            {
                // Keep the booking header quiet until there is an actual client warning.
                lblClientInfo.Text = string.Empty;
            }

            Recalculate();
        }

        // ---------------------------------------------------------------- filling the screen

        private void BuildLinesTable()
        {
            _lines = new DataTable();
            _lines.Columns.Add(AppointmentRepository.ColServiceId, typeof(int));
            _lines.Columns.Add(AppointmentRepository.ColServiceName, typeof(string));
            _lines.Columns.Add(AppointmentRepository.ColQuantity, typeof(int));
            _lines.Columns.Add(AppointmentRepository.ColPrice, typeof(decimal));
            _lines.Columns.Add(AppointmentRepository.ColDuration, typeof(int));
            _lines.Columns.Add("package_label", typeof(string));

            // Extra columns the booking needs but the grid does not show directly.
            _lines.Columns.Add("default_total_sessions", typeof(int));
            _lines.Columns.Add(AppointmentRepository.ColPackageId, typeof(int));
            _lines.Columns.Add(AppointmentRepository.ColSessionNumber, typeof(int));
            _lines.Columns.Add(AppointmentRepository.ColTotalSessions, typeof(int));
            _lines.Columns.Add(AppointmentRepository.ColScheduledStart, typeof(TimeSpan));
            _lines.Columns.Add(AppointmentRepository.ColScheduledEnd, typeof(TimeSpan));
            _lines.Columns.Add("schedule_label", typeof(string));

            // Every service must have a technician before the appointment can be saved.
            // DBNull is used while the row is being built so the combo can show a true blank
            // instead of a fake "Any available" option. ApplyTechnicianChoices then assigns the
            // first compatible active technician by default and the user may change it.
            _lines.Columns.Add(AppointmentRepository.ColTechnicianId, typeof(int));
            _lines.Columns.Add(AppointmentRepository.ColAssistantNurseId, typeof(int));
            _lines.Columns.Add("nurse_assist_name", typeof(string));
            _lines.DefaultView.Sort = AppointmentRepository.ColServiceName + " ASC";
            _lines.Columns[AppointmentRepository.ColTechnicianId].DefaultValue = DBNull.Value;
            _lines.Columns[AppointmentRepository.ColAssistantNurseId].DefaultValue = 0;
            _lines.Columns["nurse_assist_name"].DefaultValue = "-";

            dgvSelected.DataSource = _lines;
        }

        private void FillTimeSlots()
        {
            RefreshServiceTimeChoices();
        }

        /// <summary>
        /// Each selected service owns its own start-time selector. This lets two aesthetic services
        /// be placed at different times instead of forcing the whole department to share one start.
        /// The repository still performs the final overlap, room, technician and closing-time checks.
        /// </summary>
        private void RefreshServiceTimeChoices()
        {
            if (_lines == null || dgvSelected.Columns["colSelSchedule"] == null) return;

            bool oldLoading = _loading;
            _loading = true;
            try
            {
                // Work in row order so newly added services are given the first non-overlapping
                // slot after the services that already have a valid time.
                foreach (DataGridViewRow gridRow in dgvSelected.Rows)
                {
                    DataRowView bound = gridRow.DataBoundItem as DataRowView;
                    if (bound == null) continue;

                    DataRow line = bound.Row;
                    DataGridViewComboBoxCell cell = gridRow.Cells["colSelSchedule"] as DataGridViewComboBoxCell;
                    if (cell == null) continue;

                    DataTable choices = BuildServiceTimeChoices(line);
                    TimeSpan current = Db.Get<TimeSpan>(line[AppointmentRepository.ColScheduledStart]);

                    // An existing reschedule may have a stored time that is no longer in the normal
                    // list (for example, because the current clock is already later today). Keep it
                    // visible only in reschedule mode. New bookings always move to a valid slot.
                    if (RescheduleId > 0 && current > TimeSpan.Zero && !TimeChoiceExists(choices, current))
                    {
                        DataRow stored = choices.NewRow();
                        stored["value"] = current;
                        stored["label"] = Clock(current);
                        choices.Rows.InsertAt(stored, 0);
                    }

                    cell.DataSource = choices;
                    cell.DisplayMember = "label";
                    cell.ValueMember = "value";

                    if (current <= TimeSpan.Zero || !TimeChoiceExists(choices, current))
                    {
                        TimeSpan suggested = FirstNonOverlappingTime(line, choices);
                        if (suggested > TimeSpan.Zero)
                        {
                            line[AppointmentRepository.ColScheduledStart] = suggested;
                            current = suggested;
                        }
                        else
                        {
                            line[AppointmentRepository.ColScheduledStart] = TimeSpan.Zero;
                            line[AppointmentRepository.ColScheduledEnd] = TimeSpan.Zero;
                            current = TimeSpan.Zero;
                        }
                    }

                    UpdateLineSchedule(line);
                    cell.Value = current > TimeSpan.Zero
                        ? (object)current
                        : (TimeChoiceExists(choices, TimeSpan.Zero) ? (object)TimeSpan.Zero : null);
                    dgvSelected.InvalidateCell(cell);
                }
            }
            finally
            {
                _loading = oldLoading;
            }

            dgvSelected.Refresh();
        }

        private DataTable BuildServiceTimeChoices(DataRow line)
        {
            DataTable choices = new DataTable();
            choices.Columns.Add("value", typeof(TimeSpan));
            choices.Columns.Add("label", typeof(string));
            if (line == null) return choices;

            int serviceId = Db.Get<int>(line[AppointmentRepository.ColServiceId]);
            int technicianId = Db.Get<int>(line[AppointmentRepository.ColTechnicianId]);
            int nurseId = _lines.Columns.Contains(AppointmentRepository.ColAssistantNurseId)
                ? Db.Get<int>(line[AppointmentRepository.ColAssistantNurseId]) : 0;
            int quantity = Db.Get<int>(line[AppointmentRepository.ColQuantity], 1);
            if (quantity < 1) quantity = 1;
            int minutes = Db.Get<int>(line[AppointmentRepository.ColDuration]) * quantity;

            List<TimeSpan> available;
            try
            {
                available = AppointmentRepository.GetSelectableTimeSlotsForService(
                    dtpDate.Value.Date, SelectedClientId(), serviceId, technicianId, nurseId,
                    minutes, RescheduleId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return choices;
            }

            foreach (TimeSpan slot in available)
            {
                TimeSpan end = slot.Add(TimeSpan.FromMinutes(minutes));
                bool overlapsAnotherSelectedService = false;

                foreach (DataRow other in _lines.Rows)
                {
                    if (ReferenceEquals(other, line)) continue;
                    TimeSpan otherStart = Db.Get<TimeSpan>(other[AppointmentRepository.ColScheduledStart]);
                    TimeSpan otherEnd = Db.Get<TimeSpan>(other[AppointmentRepository.ColScheduledEnd]);
                    if (otherStart <= TimeSpan.Zero || otherEnd <= otherStart) continue;

                    if (slot < otherEnd && end > otherStart)
                    {
                        overlapsAnotherSelectedService = true;
                        break;
                    }
                }

                if (!overlapsAnotherSelectedService)
                    choices.Rows.Add(slot, Clock(slot));
            }

            // Never leave the ComboBox visually blank. If the selected staff/client/room has no
            // valid slot, show an explicit non-bookable value; validation still blocks saving.
            if (choices.Rows.Count == 0)
                choices.Rows.Add(TimeSpan.Zero, "No available time");

            return choices;
        }

        private static bool TimeChoiceExists(DataTable choices, TimeSpan value)
        {
            if (choices == null) return false;
            foreach (DataRow row in choices.Rows)
                if (Db.Get<TimeSpan>(row["value"]) == value) return true;
            return false;
        }

        private TimeSpan FirstNonOverlappingTime(DataRow targetLine, DataTable choices)
        {
            if (choices == null || targetLine == null) return TimeSpan.Zero;

            int quantity = Db.Get<int>(targetLine[AppointmentRepository.ColQuantity], 1);
            if (quantity < 1) quantity = 1;
            int minutes = Db.Get<int>(targetLine[AppointmentRepository.ColDuration]) * quantity;

            foreach (DataRow choice in choices.Rows)
            {
                TimeSpan start = Db.Get<TimeSpan>(choice["value"]);
                TimeSpan end = start.Add(TimeSpan.FromMinutes(minutes));
                bool overlaps = false;

                foreach (DataRow other in _lines.Rows)
                {
                    if (ReferenceEquals(other, targetLine)) continue;
                    TimeSpan otherStart = Db.Get<TimeSpan>(other[AppointmentRepository.ColScheduledStart]);
                    TimeSpan otherEnd = Db.Get<TimeSpan>(other[AppointmentRepository.ColScheduledEnd]);
                    if (otherStart <= TimeSpan.Zero || otherEnd <= otherStart) continue;

                    if (start < otherEnd && end > otherStart)
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (!overlaps) return start;
            }

            return choices.Rows.Count > 0 ? Db.Get<TimeSpan>(choices.Rows[0]["value"]) : TimeSpan.Zero;
        }

        private void UpdateLineSchedule(DataRow row)
        {
            if (row == null) return;

            TimeSpan start = Db.Get<TimeSpan>(row[AppointmentRepository.ColScheduledStart]);
            if (start <= TimeSpan.Zero)
            {
                row[AppointmentRepository.ColScheduledEnd] = TimeSpan.Zero;
                row["schedule_label"] = "Choose time";
                return;
            }

            int quantity = Db.Get<int>(row[AppointmentRepository.ColQuantity], 1);
            if (quantity < 1) quantity = 1;
            int minutes = Db.Get<int>(row[AppointmentRepository.ColDuration]) * quantity;
            TimeSpan end = start.Add(TimeSpan.FromMinutes(minutes));

            row[AppointmentRepository.ColScheduledEnd] = end;
            row["schedule_label"] = Clock(start) + " - " + Clock(end);
        }

        private bool IsMassageLine(DataRow row)
        {
            int serviceId = Db.Get<int>(row[AppointmentRepository.ColServiceId]);
            if (_catalog != null)
            {
                foreach (DataRow service in _catalog.Rows)
                {
                    if (Db.Get<int>(service["service_id"]) != serviceId) continue;
                    string category = Db.Get<string>(service["category_name"]);
                    return !string.IsNullOrEmpty(category) && category.StartsWith(AppointmentRepository.MassageCategoryPrefix, StringComparison.OrdinalIgnoreCase);
                }
            }

            try
            {
                DataRow service = ServiceRepository.GetById(serviceId);
                string category = service == null ? string.Empty : Db.Get<string>(service["category_name"]);
                return !string.IsNullOrEmpty(category) && category.StartsWith(AppointmentRepository.MassageCategoryPrefix, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private void ApplyServiceSchedulesToLines()
        {
            if (_lines == null) return;

            foreach (DataRow row in _lines.Rows)
                UpdateLineSchedule(row);
        }

        private void FillSources()
        {
            if (cboSource.Items.Count > 0) cboSource.SelectedIndex = 0;   // "Walk-in"
        }

        private static readonly string[] BookingCategoryOrder = new string[]
        {
            "All categories", "Promotions", "Botox", "Face Beautification",
            "Facial", "Glutathione", "Hair Removal and Whitening", "Slimming",
            "Nails", "Massage - Feet", "Massage - Hand", "Massage - Full Body"
        };

        private void FillCategories()
        {
            cboCategoryFilter.Items.Clear();

            // Keep the booking categories in a fixed, predictable order so the UI does not
            // rearrange itself based on database sorting or window size.
            foreach (string category in BookingCategoryOrder)
                cboCategoryFilter.Items.Add(category);

            // Preserve any future category added to the database without disturbing the known layout.
            try
            {
                foreach (DataRow row in ServiceRepository.GetCategories().Rows)
                {
                    string category = Db.Get<string>(row["category_name"]);
                    bool exists = false;
                    foreach (object item in cboCategoryFilter.Items)
                    {
                        if (string.Equals(Convert.ToString(item), category, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists && !string.IsNullOrWhiteSpace(category)) cboCategoryFilter.Items.Add(category);
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            cboCategoryFilter.SelectedIndex = 0;
            BuildCategoryTabs();
        }

        /// <summary>The Active services the desk may add, kept in a field so the filter can reuse it.</summary>
        private void FillCatalog()
        {
            try
            {
                _catalog = ServiceRepository.GetActiveForBooking();
                foreach (DataRow promo in PromotionRepository.GetActiveValid().Rows)
                {
                    int promoId = Db.Get<int>(promo["promo_id"]);
                    List<int> included = PromotionRepository.GetServiceIds(promoId);
                    int duration = 0;
                    foreach (int serviceId in included)
                    {
                        DataRow svc = ServiceRepository.GetById(serviceId);
                        if (svc != null) duration += Db.Get<int>(svc["duration_minutes"]);
                    }
                    DataRow virtualRow = _catalog.NewRow();
                    virtualRow["service_id"] = -promoId;
                    virtualRow["category_name"] = "Promotions";
                    virtualRow["service_name"] = "[PROMO] " + Db.Get<string>(promo["promo_name"]);
                    virtualRow["description"] = Db.Get<string>(promo["description"]);
                    virtualRow["price"] = Db.Get<decimal>(promo["discount_value"]);
                    virtualRow["duration_minutes"] = duration;
                    virtualRow["default_total_sessions"] = 1;
                    virtualRow["status"] = "Active";
                    _catalog.Rows.Add(virtualRow);
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                _catalog = null;
                return;
            }

            FilterCatalog();
        }

        /// <summary>Rebinds the catalog with the chosen category, without asking the database again.</summary>
        private void FilterCatalog()
        {
            if (_catalog == null)
            {
                dgvCatalog.DataSource = null;
                return;
            }

            DataView view = new DataView(_catalog);
            string category = cboCategoryFilter.SelectedItem == null
                ? "All categories"
                : cboCategoryFilter.SelectedItem.ToString();

            List<string> filters = new List<string>();
            if (!string.Equals(category, "All categories", StringComparison.OrdinalIgnoreCase))
            {
                filters.Add("category_name = '" + category.Replace("'", "''") + "'");
            }

            string search = _txtServiceSearch == null ? string.Empty : (_txtServiceSearch.Text ?? string.Empty).Trim();
            if (search.Length > 0)
            {
                string safe = search.Replace("'", "''").Replace("[", "[[]");
                filters.Add("(service_name LIKE '%" + safe + "%' OR description LIKE '%" + safe + "%')");
            }

            view.RowFilter = string.Join(" AND ", filters.ToArray());
            dgvCatalog.DataSource = view;
        }

        private void FillClients()
        {
            try
            {
                DataTable clients = ClientRepository.GetForCombo();

                cboClient.DisplayMember = "display_name";
                cboClient.ValueMember = "client_id";
                cboClient.DataSource = clients;
                cboClient.SelectedIndex = -1;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
        }

        /// <summary>
        /// Base technician source used by the combo column. There is deliberately NO "Any available"
        /// item: every selected service must already have a real technician before booking.
        /// Per-row filtering is applied by ApplyTechnicianChoices.
        /// </summary>
        private void FillTechnicians()
        {
            DataTable staff = new DataTable();
            staff.Columns.Add("user_id", typeof(int));
            staff.Columns.Add("full_name", typeof(string));

            try
            {
                foreach (DataRow row in UserRepository.GetActiveStaff().Rows)
                    staff.Rows.Add(Db.Get<int>(row["user_id"]), Db.Get<string>(row["full_name"]));
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            colSelTechnician.DataSource = staff;
            colSelTechnician.DisplayMember = "full_name";
            colSelTechnician.ValueMember = "user_id";
        }

        private static bool RequiresNurseAssistant(DataRow service)
        {
            if (service == null) return false;
            string category = Db.Get<string>(service["category_name"]);
            string serviceName = Db.Get<string>(service["service_name"]);
            if (string.Equals(category, "Glutathione", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(serviceName, "Tirzepatide", StringComparison.OrdinalIgnoreCase)) return true;
            return serviceName.IndexOf("PRP", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   serviceName.IndexOf("Vampire", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string RequiredTechnicianSpecialty(DataRow service)
        {
            if (service == null) return "Aesthetician";

            string category = Db.Get<string>(service["category_name"]);
            return UserRepository.RequiredSpecialtyForCategory(category);
        }

        /// <summary>
        /// Limits each technician drop-down to qualified active staff and immediately assigns the
        /// first valid technician when a service is added. The assignment remains editable here,
        /// but it can never be left blank when the appointment is saved.
        /// </summary>
        private void ApplyTechnicianChoices(int serviceId)
        {
            DataRow service;
            try { service = ServiceRepository.GetById(serviceId); }
            catch (Exception ex) { Messages.DbError(ex); return; }
            if (service == null) return;

            string specialty = RequiredTechnicianSpecialty(service);
            bool needsNurse = RequiresNurseAssistant(service);
            DataTable choices;
            DataTable nurses = null;
            try
            {
                choices = UserRepository.GetActiveStaffBySpecialty(specialty);
                if (needsNurse) nurses = UserRepository.GetActiveStaffBySpecialty("Nurse");
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            foreach (DataGridViewRow gridRow in dgvSelected.Rows)
            {
                if (Db.Get<int>(gridRow.Cells["colSelServiceId"].Value) != serviceId) continue;

                DataGridViewComboBoxCell cell = gridRow.Cells["colSelTechnician"] as DataGridViewComboBoxCell;
                if (cell == null) return;

                DataRowView bound = gridRow.DataBoundItem as DataRowView;
                if (bound == null) return;

                int currentTechnicianId = Db.Get<int>(bound[AppointmentRepository.ColTechnicianId]);
                cell.DataSource = choices;
                cell.DisplayMember = "full_name";
                cell.ValueMember = "user_id";

                bool currentStillValid = false;
                foreach (DataRow choice in choices.Rows)
                {
                    if (Db.Get<int>(choice["user_id"]) == currentTechnicianId)
                    {
                        currentStillValid = true;
                        break;
                    }
                }

                if (!currentStillValid)
                {
                    if (choices.Rows.Count > 0)
                    {
                        int defaultTechnicianId = Db.Get<int>(choices.Rows[0]["user_id"]);
                        bound[AppointmentRepository.ColTechnicianId] = defaultTechnicianId;
                        cell.Value = defaultTechnicianId;
                    }
                    else
                    {
                        bound[AppointmentRepository.ColTechnicianId] = DBNull.Value;
                        cell.Value = DBNull.Value;
                        Messages.Warn("No active " + specialty + " is available in Staff Management. Add or activate one before booking this service.");
                    }
                }

                DataGridViewComboBoxCell nurseCell =
                    gridRow.Cells["colSelNurseAssist"] as DataGridViewComboBoxCell;

                if (needsNurse)
                {
                    int nurseId = Db.Get<int>(bound[AppointmentRepository.ColAssistantNurseId]);
                    bool nurseStillValid = false;

                    if (nurseCell != null && nurses != null)
                    {
                        nurseCell.DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox;
                        nurseCell.DataSource = nurses;
                        nurseCell.DisplayMember = "full_name";
                        nurseCell.ValueMember = "user_id";
                    }

                    if (nurses != null)
                    {
                        foreach (DataRow nurse in nurses.Rows)
                        {
                            if (Db.Get<int>(nurse["user_id"]) == nurseId)
                            {
                                nurseStillValid = true;
                                break;
                            }
                        }
                    }

                    if (!nurseStillValid)
                    {
                        if (nurses != null && nurses.Rows.Count > 0)
                        {
                            nurseId = Db.Get<int>(nurses.Rows[0]["user_id"]);
                            bound[AppointmentRepository.ColAssistantNurseId] = nurseId;
                            bound["nurse_assist_name"] = Db.Get<string>(nurses.Rows[0]["full_name"]);
                            if (nurseCell != null) nurseCell.Value = nurseId;
                        }
                        else
                        {
                            DataTable missing = new DataTable();
                            missing.Columns.Add("user_id", typeof(int));
                            missing.Columns.Add("full_name", typeof(string));
                            missing.Rows.Add(0, "Nurse required");
                            if (nurseCell != null)
                            {
                                nurseCell.DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox;
                                nurseCell.DataSource = missing;
                                nurseCell.DisplayMember = "full_name";
                                nurseCell.ValueMember = "user_id";
                                nurseCell.Value = 0;
                            }

                            bound[AppointmentRepository.ColAssistantNurseId] = 0;
                            bound["nurse_assist_name"] = "Nurse required";
                            Messages.Warn("This invasive service requires an active Nurse. Add or activate a Nurse in Staff Management before booking.");
                        }
                    }
                    else
                    {
                        bound["nurse_assist_name"] = StaffNameOrDash(nurseId);
                        if (nurseCell != null) nurseCell.Value = nurseId;
                    }
                }
                else
                {
                    DataTable none = new DataTable();
                    none.Columns.Add("user_id", typeof(int));
                    none.Columns.Add("full_name", typeof(string));
                    none.Rows.Add(0, "-");
                    if (nurseCell != null)
                    {
                        nurseCell.DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing;
                        nurseCell.DataSource = none;
                        nurseCell.DisplayMember = "full_name";
                        nurseCell.ValueMember = "user_id";
                        nurseCell.Value = 0;
                    }

                    bound[AppointmentRepository.ColAssistantNurseId] = 0;
                    bound["nurse_assist_name"] = "-";
                }

                return;
            }
        }

        private string StaffNameOrDash(int userId)
        {
            if (userId <= 0) return "-";
            try
            {
                DataRow user = UserRepository.GetById(userId);
                return user == null ? "-" : Db.Get<string>(user["full_name"], "-");
            }
            catch
            {
                return "-";
            }
        }

        /// <summary>
        /// Makes sure the technician list of dgvSelected knows this account before a line uses it.
        /// WHY: a technician who was deactivated after the appointment was booked is no longer in
        /// GetActiveStaff, and a DataGridViewComboBoxColumn throws for a value it does not know.
        /// </summary>
        private void EnsureTechnicianInList(int technicianId)
        {
            if (technicianId <= 0) return;

            DataTable staff = colSelTechnician.DataSource as DataTable;
            if (staff == null) return;

            foreach (DataRow row in staff.Rows)
            {
                if (Db.Get<int>(row["user_id"]) == technicianId) return;
            }

            DataRow user;
            try
            {
                user = UserRepository.GetById(technicianId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            string name = user == null
                ? "Technician #" + technicianId
                : Db.Get<string>(user["full_name"]) + " (inactive)";

            staff.Rows.Add(technicianId, name);
        }

        private void FillPromotions()
        {
            _promoIds.Clear();
            cboPromo.Items.Clear();
            cboPromo.Items.Add(NoPromo);
            _promoIds.Add(0);

            try
            {
                // GetActiveValid already means "Active and valid today".
                foreach (DataRow row in PromotionRepository.GetActiveValid().Rows)
                {
                    _promoIds.Add(Db.Get<int>(row["promo_id"]));

                    decimal value = Db.Get<decimal>(row["discount_value"]);
                    cboPromo.Items.Add("[PROMO] " + Db.Get<string>(row["promo_name"]) + " - " + Money(value));
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            cboPromo.SelectedIndex = 0;
        }

        private void FillPaymentMethods()
        {
            if (cboPayMethod.Items.Count > 0) cboPayMethod.SelectedIndex = 0;   // "Cash"
            UpdatePaymentFields();
        }

        /// <summary>
        /// Reschedule mode: the appointment is loaded and everything except the date and the time
        /// is locked, because a reschedule never changes the services or the money.
        /// </summary>
        private void SetupRescheduleMode()
        {
            DataRow row;
            DataTable lines;

            try
            {
                row = AppointmentRepository.GetById(RescheduleId);
                lines = AppointmentRepository.GetLinesForBooking(RescheduleId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (row == null)
            {
                Messages.Warn("This appointment no longer exists.");
                return;
            }

            _loading = true;
            try
            {
                Text = "Reschedule Appointment";
                lblTitle.Text = "Reschedule Appointment";
                btnSave.Text = "Save Changes";

                int clientId = Db.Get<int>(row["client_id"]);
                SelectComboValue(cboClient, clientId);
                ShowClientInfo(clientId);

                // The dialog opens on the day the appointment is currently on, so the user sees
                // what is being moved and only has to change it.
                DateTime appointmentDate = Db.Get<DateTime>(row["appointment_date"]).Date;
                if (appointmentDate >= dtpDate.MinDate && appointmentDate <= dtpDate.MaxDate)
                {
                    dtpDate.Value = appointmentDate;
                }

                string source = Db.Get<string>(row["booking_source"]);
                int sourceIndex = cboSource.Items.IndexOf(source);
                if (sourceIndex >= 0) cboSource.SelectedIndex = sourceIndex;

                // The existing services are shown as they are (the user cannot change them).
                foreach (DataRow line in lines.Rows)
                {
                    int technicianId = Db.Get<int>(line[AppointmentRepository.ColTechnicianId]);
                    int assistantNurseId = lines.Columns.Contains(AppointmentRepository.ColAssistantNurseId)
                        ? Db.Get<int>(line[AppointmentRepository.ColAssistantNurseId]) : 0;

                    // A technician who has since been deactivated is not in the list of the combo
                    // column, and a value the combo does not know makes the grid throw. The name is
                    // added here so an old appointment still opens.
                    EnsureTechnicianInList(technicianId);

                    TimeSpan storedStart = Db.Get<TimeSpan>(line[AppointmentRepository.ColScheduledStart]);
                    TimeSpan storedEnd = Db.Get<TimeSpan>(line[AppointmentRepository.ColScheduledEnd]);
                    _lines.Rows.Add(
                        Db.Get<int>(line[AppointmentRepository.ColServiceId]),
                        Db.Get<string>(line[AppointmentRepository.ColServiceName]),
                        Db.Get<int>(line[AppointmentRepository.ColQuantity], 1),
                        Db.Get<decimal>(line[AppointmentRepository.ColPrice]),
                        Db.Get<int>(line[AppointmentRepository.ColDuration]),
                        PackageLabel(line),
                        Db.Get<int>(line["default_total_sessions"], 1),
                        Db.Get<int>(line[AppointmentRepository.ColPackageId]),
                        Db.Get<int>(line[AppointmentRepository.ColSessionNumber]),
                        Db.Get<int>(line[AppointmentRepository.ColTotalSessions]),
                        storedStart,
                        storedEnd,
                        storedStart > TimeSpan.Zero && storedEnd > storedStart ? Clock(storedStart) + " - " + Clock(storedEnd) : string.Empty,
                        technicianId,
                        assistantNurseId,
                        StaffNameOrDash(assistantNurseId));
                }

                // Every service keeps its own stored start time. The time column remains the
                // only editable booking field during rescheduling.
                FillTimeSlots();
                ApplyServiceSchedulesToLines();

                txtNotes.Text = Db.Get<string>(row["notes"]);

                // The promotion the bill was made with is shown too, so the totals below match
                // the original bill instead of pretending the booking has no promotion.
                ShowSavedPromo();

                // Only the date and the time may change.
                cboClient.Enabled = false;
                btnNewClient.Enabled = false;
                cboSource.Enabled = false;
                cboCategoryFilter.Enabled = false;
                dgvCatalog.Enabled = false;
                btnAddService.Enabled = false;
                btnRemoveService.Enabled = false;
                dgvSelected.ReadOnly = false;
                foreach (DataGridViewColumn column in dgvSelected.Columns)
                    column.ReadOnly = column.Name != "colSelSchedule";
                cboPromo.Enabled = false;
                grpPayment.Enabled = false;
                txtNotes.ReadOnly = true;
            }
            finally
            {
                _loading = false;
            }
        }

        /// <summary>
        /// Selects the promotion of the appointment being rescheduled (read only, the user cannot
        /// change the money of a booking that is only being moved).
        /// </summary>
        private void ShowSavedPromo()
        {
            DataRow billing;
            try
            {
                billing = BillingRepository.GetByAppointment(RescheduleId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (billing == null) return;

            int promoId = Db.Get<int>(billing["promo_id"]);
            int index = _promoIds.IndexOf(promoId);
            if (index > 0) cboPromo.SelectedIndex = index;
        }

        /// <summary>The "Session 3 of 8" / empty label of a stored appointment line.</summary>
        private static string PackageLabel(DataRow line)
        {
            int sessionNumber = Db.Get<int>(line[AppointmentRepository.ColSessionNumber]);
            int totalSessions = Db.Get<int>(line[AppointmentRepository.ColTotalSessions]);

            if (sessionNumber <= 0 || totalSessions <= 0) return string.Empty;
            return sessionNumber + " of " + totalSessions;
        }

        /// <summary>Selects the row of a bound combo box whose value column equals value.</summary>
        private static void SelectComboValue(ComboBox combo, int value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                DataRowView view = combo.Items[i] as DataRowView;
                if (view == null) continue;

                if (Db.Get<int>(view["client_id"]) == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
        }

        private void ApplyBookingUiPolish()
        {
            SuspendLayout();

            Text = RescheduleId > 0 ? "Reschedule Appointment" : "Book Appointment";
            Theme.ApplyFormDefaults(this);
            FormBorderStyle = EmbeddedMode ? FormBorderStyle.None : FormBorderStyle.Sizable;
            MaximizeBox = !EmbeddedMode;
            MinimizeBox = false;
            StartPosition = EmbeddedMode ? FormStartPosition.Manual : FormStartPosition.CenterParent;

            if (!EmbeddedMode)
            {
                Rectangle workArea = Screen.FromControl(Owner ?? this).WorkingArea;
                int targetWidth = Math.Max(1160, (int)Math.Round(workArea.Width * 0.88));
                int targetHeight = Math.Max(720, (int)Math.Round(workArea.Height * 0.88));
                targetWidth = Math.Min(targetWidth, Math.Max(1160, workArea.Width - 64));
                targetHeight = Math.Min(targetHeight, Math.Max(720, workArea.Height - 64));
                ClientSize = new Size(targetWidth, targetHeight);
                MinimumSize = new Size(1120, 680);
            }
            else
            {
                MinimumSize = Size.Empty;
            }

            flpDiscount.Visible = false;
            lblNotes.Visible = false;
            txtNotes.Visible = false;
            grpPayment.Visible = false;
            flpPromo.Visible = false;
            lblPromoNote.Visible = false;
            btnAddService.Visible = false;
            btnRemoveService.Visible = false;
            cboCategoryFilter.Visible = false;

            Controls.Clear();

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Margin = Padding.Empty;
            root.Padding = Padding.Empty;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, EmbeddedMode ? 0F : 76F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, EmbeddedMode ? 58F : 0F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, EmbeddedMode ? 0F : 68F));
            Controls.Add(root);

            // ----- Header
            // In embedded mode the MainForm header already says "New Appointment". Hiding this
            // duplicate title gives the client/date/source controls the freed vertical space.
            Panel header = new Panel();
            header.Dock = DockStyle.Fill;
            header.BackColor = Color.FromArgb(255, 251, 244);
            header.Padding = new Padding(24, 10, 24, 8);
            header.Visible = !EmbeddedMode;
            root.Controls.Add(header, 0, 0);

            lblTitle.Parent = header;
            lblTitle.Dock = DockStyle.Top;
            lblTitle.Height = 42;
            lblTitle.Text = RescheduleId > 0 ? "Reschedule Appointment" : "Book Appointment";
            lblTitle.Font = new Font("Segoe UI Semibold", 20F, FontStyle.Regular);
            lblTitle.ForeColor = Theme.PrimaryDark;
            lblTitle.TextAlign = ContentAlignment.MiddleLeft;
            header.Controls.Add(lblTitle);

            Label subtitle = new Label();
            subtitle.Dock = DockStyle.Fill;
            subtitle.Text = "Select the client, services, assigned staff, date and time for this appointment.";
            subtitle.Font = new Font("Segoe UI", 9.5F);
            subtitle.ForeColor = Theme.TextMuted;
            subtitle.TextAlign = ContentAlignment.TopLeft;
            header.Controls.Add(subtitle);
            header.Controls.Add(MakeDivider(DockStyle.Bottom, 1, Padding.Empty));

            // Same embedded-workspace toolbar used by Instant Service. Position both
            // navigation and final action immediately beneath the shared page title.
            Panel actionBar = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                BackColor = Color.FromArgb(247, 241, 232), Padding = new Padding(18, 5, 18, 5) };
            Panel actionSurface = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(255, 251, 244), Padding = new Padding(10, 4, 10, 4) };
            actionBar.Controls.Add(actionSurface);
            root.Controls.Add(actionBar, 0, 1);

            // ----- Main canvas
            Panel canvas = new Panel();
            canvas.Dock = DockStyle.Fill;
            canvas.BackColor = Color.FromArgb(247, 241, 232);
            canvas.Padding = new Padding(18, EmbeddedMode ? 6 : 14, 18, 14);
            root.Controls.Add(canvas, 0, 2);

            TableLayoutPanel body = new TableLayoutPanel();
            body.Dock = DockStyle.Fill;
            body.Margin = Padding.Empty;
            body.Padding = Padding.Empty;
            body.ColumnCount = 2;
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
            body.RowCount = 2;
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, EmbeddedMode ? 104F : 142F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            body.BackColor = canvas.BackColor;
            canvas.Controls.Add(body);

            // ----- Schedule card
            Panel scheduleCard = MakeBookingCard();
            scheduleCard.Padding = EmbeddedMode
                ? new Padding(16, 8, 16, 6)
                : new Padding(16, 12, 16, 10);
            scheduleCard.Margin = new Padding(0, 0, 0, 12);
            body.Controls.Add(scheduleCard, 0, 0);
            body.SetColumnSpan(scheduleCard, 2);

            TableLayoutPanel schedule = new TableLayoutPanel();
            schedule.Dock = DockStyle.Fill;
            schedule.Margin = Padding.Empty;
            schedule.ColumnCount = 3;
            schedule.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            schedule.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
            schedule.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
            schedule.RowCount = 4;
            schedule.RowStyles.Add(new RowStyle(SizeType.Absolute, EmbeddedMode ? 20F : 23F));
            schedule.RowStyles.Add(new RowStyle(SizeType.Absolute, EmbeddedMode ? 37F : 42F));
            schedule.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
            schedule.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            scheduleCard.Controls.Add(schedule);

            schedule.Controls.Add(MakeBookingFieldLabel("Client *"), 0, 0);
            schedule.Controls.Add(MakeBookingFieldLabel("Appointment Date *"), 1, 0);
            schedule.Controls.Add(MakeBookingFieldLabel("Booking Source"), 2, 0);

            TableLayoutPanel clientField = new TableLayoutPanel();
            clientField.Dock = DockStyle.Fill;
            clientField.Margin = new Padding(0, 0, 14, 0);
            clientField.ColumnCount = 2;
            clientField.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            clientField.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            clientField.RowCount = 1;
            clientField.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            schedule.Controls.Add(clientField, 0, 1);

            StyleFieldControl(cboClient);
            Panel clientInputHost = MakeBookingInputHost(cboClient, new Padding(0, 4, 8, 4));
            clientField.Controls.Add(clientInputHost, 0, 0);

            btnNewClient.Parent = clientField;
            btnNewClient.Dock = DockStyle.Top;
            btnNewClient.Margin = new Padding(0, 4, 0, 0);
            btnNewClient.Height = cboClient.PreferredHeight;
            btnNewClient.Text = "+ Client";
            StyleInputLikeButton(btnNewClient);
            btnNewClient.BackColor = Theme.Primary;
            btnNewClient.ForeColor = Color.White;
            btnNewClient.FlatAppearance.BorderColor = Theme.PrimaryDark;
            btnNewClient.FlatAppearance.MouseOverBackColor = Theme.PrimaryLight;
            btnNewClient.FlatAppearance.MouseDownBackColor = Theme.PrimaryDark;
            clientField.Controls.Add(btnNewClient, 1, 0);

            dtpDate.Format = DateTimePickerFormat.Custom;
            dtpDate.CustomFormat = "MMM dd, yyyy";
            StyleFieldControl(dtpDate);
            Panel dateInputHost = MakeBookingInputHost(dtpDate, new Padding(0, 4, 12, 4));
            schedule.Controls.Add(dateInputHost, 1, 1);

            // Start time is chosen per selected service below. Keeping time beside the service
            // makes multi-service bookings much clearer and allows non-overlapping times.
            StyleFieldControl(cboSource);
            Panel sourceInputHost = MakeBookingInputHost(cboSource, new Padding(0, 4, 0, 4));
            schedule.Controls.Add(sourceInputHost, 2, 1);

            Panel scheduleDivider = MakeDivider(DockStyle.Fill, 1, Padding.Empty);
            schedule.Controls.Add(scheduleDivider, 0, 2);
            schedule.SetColumnSpan(scheduleDivider, 3);

            lblClientInfo.Parent = schedule;
            lblClientInfo.Dock = DockStyle.Fill;
            lblClientInfo.Margin = new Padding(0, 7, 10, 0);
            lblClientInfo.Font = new Font("Segoe UI", 8.5F);
            lblClientInfo.ForeColor = Theme.TextMuted;
            lblClientInfo.TextAlign = ContentAlignment.TopLeft;
            schedule.Controls.Add(lblClientInfo, 0, 3);

            lblSlotInfo.Parent = schedule;
            lblSlotInfo.Dock = DockStyle.Fill;
            lblSlotInfo.Margin = new Padding(0, 7, 0, 0);
            lblSlotInfo.Font = new Font("Segoe UI", 8.5F);
            lblSlotInfo.ForeColor = Theme.TextMuted;
            lblSlotInfo.TextAlign = ContentAlignment.TopLeft;
            schedule.Controls.Add(lblSlotInfo, 1, 3);
            schedule.SetColumnSpan(lblSlotInfo, 2);

            // ----- Left workspace: Available Services on top, Selected Services below
            TableLayoutPanel leftStack = new TableLayoutPanel();
            leftStack.Dock = DockStyle.Fill;
            leftStack.Margin = new Padding(0, 0, 12, 0);
            leftStack.Padding = Padding.Empty;
            leftStack.ColumnCount = 1;
            leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            leftStack.RowCount = 2;
            leftStack.RowStyles.Add(new RowStyle(SizeType.Percent, 61F));
            leftStack.RowStyles.Add(new RowStyle(SizeType.Percent, 39F));
            body.Controls.Add(leftStack, 0, 1);

            Panel servicesCard = MakeBookingCard();
            servicesCard.Margin = new Padding(0, 0, 0, 10);
            leftStack.Controls.Add(servicesCard, 0, 0);

            TableLayoutPanel servicesLayout = new TableLayoutPanel();
            servicesLayout.Dock = DockStyle.Fill;
            servicesLayout.Margin = Padding.Empty;
            servicesLayout.Padding = new Padding(14, 10, 14, 10);
            servicesLayout.ColumnCount = 1;
            servicesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            servicesLayout.RowCount = 3;
            servicesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 126F));
            servicesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            servicesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            servicesCard.Controls.Add(servicesLayout);

            TableLayoutPanel catalogHeader = new TableLayoutPanel();
            catalogHeader.Dock = DockStyle.Fill;
            catalogHeader.Margin = Padding.Empty;
            catalogHeader.Padding = Padding.Empty;
            catalogHeader.ColumnCount = 1;
            catalogHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            catalogHeader.RowCount = 2;
            catalogHeader.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            catalogHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            servicesLayout.Controls.Add(catalogHeader, 0, 0);

            Label available = MakeSectionTitle("Available Services");
            available.Margin = Padding.Empty;
            catalogHeader.Controls.Add(available, 0, 0);

            _txtServiceSearch = null;
            _flpCategoryTabs = new TableLayoutPanel();
            _flpCategoryTabs.Dock = DockStyle.Fill;
            _flpCategoryTabs.Margin = Padding.Empty;
            _flpCategoryTabs.Padding = Padding.Empty;
            _flpCategoryTabs.BackColor = Color.FromArgb(255, 252, 247);
            _flpCategoryTabs.GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
            catalogHeader.Controls.Add(_flpCategoryTabs, 0, 1);

            dgvCatalog.Parent = servicesLayout;
            dgvCatalog.Dock = DockStyle.Fill;
            dgvCatalog.Margin = new Padding(0, 6, 0, 5);
            dgvCatalog.BackgroundColor = Theme.Surface;
            dgvCatalog.ScrollBars = ScrollBars.Vertical;
            servicesLayout.Controls.Add(dgvCatalog, 0, 1);

            _lblAvailabilityGuide = new Label();
            _lblAvailabilityGuide.Dock = DockStyle.Fill;
            _lblAvailabilityGuide.Margin = new Padding(0, 6, 0, 0);
            _lblAvailabilityGuide.Padding = new Padding(12, 6, 12, 5);
            _lblAvailabilityGuide.BackColor = Color.FromArgb(249, 239, 217);
            _lblAvailabilityGuide.ForeColor = Theme.PrimaryDark;
            _lblAvailabilityGuide.Font = new Font("Segoe UI", 8.5F);
            _lblAvailabilityGuide.UseMnemonic = false;
            _lblAvailabilityGuide.AutoEllipsis = false;
            _lblAvailabilityGuide.TextAlign = ContentAlignment.MiddleLeft;
            _lblAvailabilityGuide.Text = "TIME AVAILABILITY   •   Aesthetics: 10:00 AM – 8:00 PM   •   Massage: 1:00 PM – 10:00 PM";
            servicesLayout.Controls.Add(_lblAvailabilityGuide, 0, 2);

            Panel selectedCard = MakeBookingCard();
            selectedCard.Margin = Padding.Empty;
            // MakeBookingCard already paints the matching subtle edge; reserve one pixel
            // inside it so the docked selected-service grid cannot cover that edge.
            selectedCard.Padding = new Padding(1);
            leftStack.Controls.Add(selectedCard, 0, 1);

            TableLayoutPanel selectedLayout = new TableLayoutPanel();
            selectedLayout.Dock = DockStyle.Fill;
            selectedLayout.Margin = Padding.Empty;
            selectedLayout.Padding = new Padding(14, 8, 14, 10);
            selectedLayout.ColumnCount = 1;
            selectedLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            selectedLayout.RowCount = 2;
            selectedLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            selectedLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            selectedCard.Controls.Add(selectedLayout);

            _lblSelectedHeading = MakeSectionTitle("Selected Services (0/3)");
            _lblSelectedHeading.Margin = Padding.Empty;
            selectedLayout.Controls.Add(_lblSelectedHeading, 0, 0);

            dgvSelected.Parent = selectedLayout;
            dgvSelected.Dock = DockStyle.Fill;
            dgvSelected.Margin = new Padding(0, 4, 0, 0);
            dgvSelected.BackgroundColor = Theme.Surface;
            dgvSelected.ScrollBars = ScrollBars.Vertical;
            selectedLayout.Controls.Add(dgvSelected, 0, 1);

            // ----- Right workspace: Billing/payment stays visible while the booking is built.
            Panel paymentCard = BuildEmbeddedPaymentCard();
            paymentCard.Margin = Padding.Empty;
            body.Controls.Add(paymentCard, 1, 1);

            // ----- Footer
            Panel footer = new Panel();
            footer.Dock = DockStyle.Fill;
            footer.BackColor = Color.FromArgb(255, 251, 244);
            footer.Padding = new Padding(18, 13, 18, 13);
            footer.Controls.Add(MakeDivider(DockStyle.Top, 1, Padding.Empty));
            root.Controls.Add(footer, 0, 3);
            Panel actionHost = EmbeddedMode ? actionSurface : footer;

            // A left-aligned, fixed-height action row keeps navigation close to the
            // page title and provides the same button order in both workflows.
            FlowLayoutPanel bookingActions = new FlowLayoutPanel();
            bookingActions.Dock = DockStyle.Left;
            bookingActions.Width = EmbeddedMode ? 430 : 340;
            bookingActions.Height = 42;
            bookingActions.WrapContents = false;
            bookingActions.FlowDirection = FlowDirection.LeftToRight;
            bookingActions.Margin = Padding.Empty;
            bookingActions.Padding = Padding.Empty;
            actionHost.Controls.Add(bookingActions);

            btnCancel.Parent = bookingActions;
            btnCancel.Dock = DockStyle.None;
            btnCancel.Size = new Size(EmbeddedMode ? 180 : 116, 36);
            btnCancel.Margin = new Padding(0, 0, 8, 0);
            btnCancel.Text = EmbeddedMode ? "← Back to Schedules" : "Close";
            btnCancel.DialogResult = DialogResult.None;
            Theme.StyleSecondaryButton(btnCancel);
            bookingActions.Controls.Add(btnCancel);

            btnSave.Parent = bookingActions;
            btnSave.Dock = DockStyle.None;
            btnSave.Size = new Size(EmbeddedMode ? 232 : 205, 36);
            btnSave.Margin = Padding.Empty;
            btnSave.Text = RescheduleId > 0 ? "Save Changes" : "Book Appointment   →";
            Theme.StylePrimaryButton(btnSave);
            bookingActions.Controls.Add(btnSave);

            if (EmbeddedMode && RescheduleId <= 0)
            {
                // Keep Back to Schedules near the page title; place the primary booking
                // confirmation at the bottom-right of the visible billing panel.
                Panel paymentSubmitBand = new Panel
                {
                    Dock = DockStyle.Bottom,
                    Height = 62,
                    BackColor = Color.FromArgb(255, 252, 247),
                    Padding = new Padding(12, 10, 14, 10)
                };
                paymentCard.Controls.Add(paymentSubmitBand);
                paymentSubmitBand.BringToFront();
                btnSave.Parent = paymentSubmitBand;
                btnSave.Size = new Size(224, 38);
                btnSave.Anchor = AnchorStyles.Right | AnchorStyles.Top;
                Action positionBookingButton = delegate
                {
                    btnSave.Left = Math.Max(10, paymentSubmitBand.ClientSize.Width - btnSave.Width - 16);
                    btnSave.Top = 10;
                };
                paymentSubmitBand.Resize += delegate { positionBookingButton(); };
                positionBookingButton();
            }

            ResumeLayout(true);
        }

        private Panel BuildEmbeddedPaymentCard()
        {
            Panel card = MakeBookingCard();

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.Margin = Padding.Empty;
            layout.Padding = new Padding(14, 12, 14, 14);
            layout.ColumnCount = 1;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowCount = 8;
            // Give every input row enough vertical room at 125%-150% Windows DPI.
            // The previous 70px rows clipped the bottom of text boxes/combos on common laptop scaling.
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 94F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 94F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 92F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            card.Controls.Add(layout);

            Label heading = MakeSectionTitle("Billing / Initial Payment");
            heading.Margin = Padding.Empty;
            layout.Controls.Add(heading, 0, 0);

            Panel summary = new Panel();
            summary.Dock = DockStyle.Fill;
            summary.Margin = new Padding(0, 2, 0, 6);
            summary.Padding = new Padding(12, 9, 12, 8);
            summary.BackColor = Color.FromArgb(249, 241, 226);
            layout.Controls.Add(summary, 0, 1);

            Label summaryTitle = new Label();
            summaryTitle.Dock = DockStyle.Top;
            summaryTitle.Height = 22;
            summaryTitle.Text = "Service Summary";
            summaryTitle.Font = new Font("Segoe UI Semibold", 9.5F);
            summaryTitle.ForeColor = Theme.TextDark;
            summary.Controls.Add(summaryTitle);

            lblSubtotal.Parent = summary;
            lblSubtotal.Dock = DockStyle.Top;
            lblSubtotal.Height = 27;
            lblSubtotal.Font = new Font("Segoe UI", 9F);
            lblSubtotal.ForeColor = Theme.TextMuted;
            summary.Controls.Add(lblSubtotal);
            lblSubtotal.BringToFront();

            lblTotal.Parent = summary;
            lblTotal.Dock = DockStyle.Bottom;
            lblTotal.Height = 42;
            lblTotal.Font = new Font("Segoe UI Semibold", 16F);
            lblTotal.ForeColor = Theme.PrimaryDark;
            summary.Controls.Add(lblTotal);

            _lblPaymentMinimum = new Label();
            _lblPaymentMinimum.Dock = DockStyle.Fill;
            _lblPaymentMinimum.Margin = new Padding(0, 0, 0, 6);
            _lblPaymentMinimum.Padding = new Padding(12, 8, 12, 8);
            _lblPaymentMinimum.BackColor = Color.FromArgb(239, 247, 241);
            _lblPaymentMinimum.ForeColor = Theme.Success;
            _lblPaymentMinimum.Font = new Font("Segoe UI Semibold", 10.5F);
            _lblPaymentMinimum.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(_lblPaymentMinimum, 0, 2);

            TableLayoutPanel methodAmount = new TableLayoutPanel();
            methodAmount.Dock = DockStyle.Fill;
            methodAmount.ColumnCount = 2;
            methodAmount.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            methodAmount.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            methodAmount.Margin = new Padding(0, 2, 0, 2);
            methodAmount.RowCount = 1;
            methodAmount.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.Controls.Add(methodAmount, 0, 3);

            methodAmount.Controls.Add(MakeEmbeddedPaymentField("Payment Method *", cboPayMethod), 0, 0);
            methodAmount.Controls.Add(MakeEmbeddedPaymentField("Payment Amount *", txtPayAmount), 1, 0);

            TableLayoutPanel cashRow = new TableLayoutPanel();
            cashRow.Dock = DockStyle.Fill;
            cashRow.ColumnCount = 2;
            cashRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            cashRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            cashRow.Margin = new Padding(0, 2, 0, 2);
            cashRow.RowCount = 1;
            cashRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.Controls.Add(cashRow, 0, 4);

            _txtPayTendered = new TextBox();
            _txtPayTendered.Font = new Font("Segoe UI", 9.5F);
            _txtPayTendered.TextChanged += delegate { UpdateEmbeddedChange(); };
            cashRow.Controls.Add(MakeEmbeddedPaymentField("Cash Tendered *", _txtPayTendered), 0, 0);

            Panel change = MakeBookingCard();
            change.Margin = new Padding(6, 5, 0, 5);
            change.Padding = new Padding(10, 6, 10, 6);
            Label changeTitle = new Label();
            changeTitle.Dock = DockStyle.Top;
            changeTitle.Height = 22;
            changeTitle.Text = "Change";
            changeTitle.Font = new Font("Segoe UI", 8.8F);
            changeTitle.ForeColor = Theme.TextMuted;
            change.Controls.Add(changeTitle);
            _lblPayChange = new Label();
            _lblPayChange.Dock = DockStyle.Fill;
            _lblPayChange.Font = new Font("Segoe UI Semibold", 13F);
            _lblPayChange.ForeColor = Theme.Success;
            _lblPayChange.Text = Money(0m);
            _lblPayChange.TextAlign = ContentAlignment.MiddleLeft;
            change.Controls.Add(_lblPayChange);
            cashRow.Controls.Add(change, 1, 0);

            TableLayoutPanel referenceHandler = new TableLayoutPanel();
            referenceHandler.Dock = DockStyle.Fill;
            referenceHandler.ColumnCount = 2;
            referenceHandler.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            referenceHandler.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            referenceHandler.Margin = new Padding(0, 2, 0, 2);
            referenceHandler.RowCount = 1;
            referenceHandler.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.Controls.Add(referenceHandler, 0, 5);
            referenceHandler.Controls.Add(MakeEmbeddedPaymentField("Reference No. (E-Wallet / Bank) *", txtPayReference), 0, 0);

            _cboInitialPaymentHandler = new ComboBox();
            _cboInitialPaymentHandler.DropDownStyle = ComboBoxStyle.DropDownList;
            FillInitialPaymentHandlers();
            Label signedInProcessor = new Label { Text = Session.FullName + " (signed-in account)", Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 9F), ForeColor = Theme.TextDark, TextAlign = ContentAlignment.MiddleLeft };
            referenceHandler.Controls.Add(MakeEmbeddedPaymentField("Recorded by (automatic)", signedInProcessor), 1, 0);

            chkPayVerified.Parent = layout;
            chkPayVerified.Dock = DockStyle.Fill;
            chkPayVerified.Margin = new Padding(4, 8, 0, 6);
            chkPayVerified.Font = new Font("Segoe UI", 9F);
            chkPayVerified.Text = "Payment recorded by signed-in staff";
            chkPayVerified.Visible = false;
            layout.Controls.Add(chkPayVerified, 0, 6);

            lblRequired.Parent = layout;
            lblRequired.Dock = DockStyle.Fill;
            lblRequired.AutoSize = false;
            lblRequired.Margin = new Padding(0, 8, 0, 0);
            lblRequired.Padding = new Padding(12, 10, 12, 10);
            lblRequired.BackColor = Color.FromArgb(248, 245, 238);
            lblRequired.ForeColor = Theme.TextMuted;
            lblRequired.Font = new Font("Segoe UI", 8.7F);
            lblRequired.TextAlign = ContentAlignment.TopLeft;
            layout.Controls.Add(lblRequired, 0, 7);

            txtPayAmount.TextChanged -= txtPayAmount_TextChangedEmbedded;
            txtPayAmount.TextChanged += txtPayAmount_TextChangedEmbedded;
            UpdatePaymentFields();
            return card;
        }

        private void FillInitialPaymentHandlers()
        {
            if (_cboInitialPaymentHandler == null) return;
            try
            {
                DataTable people = UserRepository.GetActivePaymentHandlers();
                _cboInitialPaymentHandler.DisplayMember = "display_name";
                _cboInitialPaymentHandler.ValueMember = "user_id";
                _cboInitialPaymentHandler.DataSource = people;
                if (Session.UserId > 0) _cboInitialPaymentHandler.SelectedValue = Session.UserId;
                if (_cboInitialPaymentHandler.SelectedIndex < 0 && _cboInitialPaymentHandler.Items.Count > 0)
                    _cboInitialPaymentHandler.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }
        }

        private int SelectedInitialPaymentHandlerId()
        {
            return Session.UserId;
        }

        private Panel MakeEmbeddedPaymentField(string caption, Control input)
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.Margin = new Padding(0, 4, 8, 4);
            panel.Padding = new Padding(1);
            panel.BackColor = Theme.InputBorder;

            TableLayoutPanel field = new TableLayoutPanel();
            field.Dock = DockStyle.Fill;
            field.Margin = Padding.Empty;
            field.Padding = new Padding(8, 5, 8, 7);
            field.BackColor = Color.White;
            field.ColumnCount = 1;
            field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            field.RowCount = 2;
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            panel.Controls.Add(field);

            bool required = caption.EndsWith(" *", StringComparison.Ordinal);
            FlowLayoutPanel line = new FlowLayoutPanel { Dock = DockStyle.Fill,
                Margin = Padding.Empty, Padding = Padding.Empty, WrapContents = false };
            line.Controls.Add(new Label { AutoSize = true,
                Text = required ? caption.Substring(0, caption.Length - 2) : caption,
                Font = new Font("Segoe UI", 8.7F), ForeColor = Theme.TextMuted,
                Margin = new Padding(0, 1, 0, 0) });
            if (required) line.Controls.Add(new Label { Text = "*", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9F), ForeColor = Color.Firebrick,
                Margin = new Padding(2, 1, 0, 0) });
            field.Controls.Add(line, 0, 0);

            input.Parent = field;
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 1, 0, 0);
            input.MinimumSize = new Size(0, 30);
            input.Font = new Font("Segoe UI", 9.5F);
            input.BackColor = Theme.InputBack;
            input.ForeColor = Theme.TextDark;

            TextBox textBox = input as TextBox;
            if (textBox != null) textBox.BorderStyle = BorderStyle.FixedSingle;

            ComboBox combo = input as ComboBox;
            if (combo != null)
            {
                combo.FlatStyle = FlatStyle.Standard;
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
            }

            field.Controls.Add(input, 0, 1);
            return panel;
        }

        private void txtPayAmount_TextChangedEmbedded(object sender, EventArgs e)
        {
            UpdateEmbeddedChange();
        }

        private void UpdateEmbeddedChange()
        {
            if (_lblPayChange == null) return;
            decimal amount;
            decimal tendered;
            Validators.TryMoney(txtPayAmount.Text, out amount);
            if (_txtPayTendered != null && Validators.TryMoney(_txtPayTendered.Text, out tendered))
                _lblPayChange.Text = Money(Math.Max(0m, tendered - amount));
            else
                _lblPayChange.Text = Money(0m);
        }

        private static Panel MakeBookingCard()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.BackColor = Color.FromArgb(255, 252, 247);
            panel.BorderStyle = BorderStyle.None;
            panel.Paint += delegate(object sender, PaintEventArgs e)
            {
                Panel card = sender as Panel;
                if (card == null || card.ClientSize.Width <= 1 || card.ClientSize.Height <= 1) return;
                using (Pen pen = new Pen(Theme.Border))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, card.ClientSize.Width - 1, card.ClientSize.Height - 1);
                }
            };
            return panel;
        }

        private static Control MakeBookingFieldLabel(string text)
        {
            bool required = text.EndsWith(" *", StringComparison.Ordinal);
            FlowLayoutPanel line = new FlowLayoutPanel { Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0), Padding = Padding.Empty, WrapContents = false };
            line.Controls.Add(new Label { Text = required ? text.Substring(0, text.Length - 2) : text,
                Font = new Font("Segoe UI Semibold", 9.5F), AutoSize = true,
                ForeColor = Theme.TextDark, Margin = new Padding(0, 0, 0, 0) });
            if (required) line.Controls.Add(new Label { Text = "*", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9.5F), ForeColor = Color.Firebrick,
                Margin = new Padding(2, 0, 0, 0) });
            return line;
        }

        private static Label MakeSectionTitle(string text)
        {
            Label label = new Label();
            label.Dock = DockStyle.Fill;
            label.Text = text;
            label.Font = new Font("Segoe UI Semibold", 12.5F, FontStyle.Regular);
            label.ForeColor = Theme.PrimaryDark;
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private static Panel MakeDivider(DockStyle dock, int thickness, Padding margin)
        {
            Panel line = new Panel();
            line.Dock = dock;
            line.Height = dock == DockStyle.Top || dock == DockStyle.Bottom ? thickness : 0;
            line.Width = dock == DockStyle.Left || dock == DockStyle.Right ? thickness : 0;
            line.BackColor = Color.FromArgb(211, 190, 157);
            line.Margin = margin;
            return line;
        }

        private static Panel MakeBookingInputHost(Control input, Padding margin)
        {
            Panel host = new Panel();
            host.Dock = DockStyle.Fill;
            host.Margin = margin;
            host.Padding = new Padding(1);
            host.BackColor = Theme.InputBorder;

            input.Parent = host;
            input.Dock = DockStyle.Fill;
            input.Margin = Padding.Empty;
            input.BackColor = Theme.InputBack;
            input.ForeColor = Theme.TextDark;

            ComboBox combo = input as ComboBox;
            if (combo != null) combo.FlatStyle = FlatStyle.Flat;

            TextBox textBox = input as TextBox;
            if (textBox != null) textBox.BorderStyle = BorderStyle.None;

            host.Controls.Add(input);
            return host;
        }

        private static void StyleInputLikeButton(Button button)
        {
            if (button == null) return;
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.Font = new Font("Segoe UI", 9.5F);
            button.BackColor = Color.FromArgb(255, 252, 247);
            button.ForeColor = Theme.PrimaryDark;
            button.FlatAppearance.BorderColor = Color.FromArgb(191, 166, 126);
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(248, 240, 225);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(236, 223, 199);
        }

        private static void StyleFieldControl(Control control)
        {
            if (control == null) return;
            control.Font = new Font("Segoe UI", 9.5F);
            control.BackColor = Theme.InputBack;
            control.ForeColor = Theme.TextDark;
            control.Height = 32;
            control.Margin = new Padding(0, 4, 12, 4);

            ComboBox combo = control as ComboBox;
            if (combo != null) combo.FlatStyle = FlatStyle.Standard;

            TextBox textBox = control as TextBox;
            if (textBox != null) textBox.BorderStyle = BorderStyle.FixedSingle;
        }

        private void ApplyBookingGridStyle()
        {
            StyleBookingGrid(dgvCatalog, false);
            StyleBookingGrid(dgvSelected, true);

            dgvCatalog.RowTemplate.Height = 44;
            // Keep the selected-service row close to the native ComboBox height so the embedded
            // technician selector sits vertically centered instead of floating at the top.
            dgvSelected.RowTemplate.Height = 40;

            dgvCatalog.Resize -= dgvCatalog_ResponsiveResize;
            dgvCatalog.Resize += dgvCatalog_ResponsiveResize;
            AdjustCatalogGridColumns();

            dgvSelected.Resize -= dgvSelected_ResponsiveResize;
            dgvSelected.Resize += dgvSelected_ResponsiveResize;
            dgvSelected.EditingControlShowing -= dgvSelected_EditingControlShowing;
            dgvSelected.EditingControlShowing += dgvSelected_EditingControlShowing;
            AdjustSelectedGridColumns();
        }

        private static void StyleBookingGrid(DataGridView grid, bool editable)
        {
            grid.ReadOnly = !editable;
            grid.MultiSelect = false;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.BackgroundColor = Theme.Surface;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Theme.Border;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeight = 36;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.PrimaryDark;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5F);
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.PrimaryDark;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.White;
            grid.DefaultCellStyle.BackColor = Theme.Surface;
            grid.DefaultCellStyle.ForeColor = Theme.TextDark;
            grid.DefaultCellStyle.Font = new Font("Segoe UI", 9.5F);
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(238, 224, 198);
            grid.DefaultCellStyle.SelectionForeColor = Theme.TextDark;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(251, 247, 239);
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = Color.FromArgb(238, 224, 198);
            grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = Theme.TextDark;
        }

        private void dgvCatalog_ResponsiveResize(object sender, EventArgs e)
        {
            AdjustCatalogGridColumns();
        }

        private void AdjustCatalogGridColumns()
        {
            if (dgvCatalog == null || dgvCatalog.Columns.Count == 0) return;

            dgvCatalog.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            int width = Math.Max(560, dgvCatalog.ClientSize.Width);

            colCatPrice.Visible = true;
            colCatPrice.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            colCatPrice.Width = width < 760 ? 86 : 96;
            colCatPrice.MinimumWidth = 84;
            colCatPrice.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

            colCatDuration.Visible = true;
            colCatDuration.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            colCatDuration.Width = width < 760 ? 76 : 84;
            colCatDuration.MinimumWidth = 74;
            colCatDuration.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colCatDuration.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

            if (dgvCatalog.Columns["colCatAdd"] != null)
            {
                dgvCatalog.Columns["colCatAdd"].Visible = true;
                dgvCatalog.Columns["colCatAdd"].Width = 43;
                dgvCatalog.Columns["colCatAdd"].MinimumWidth = 43;
                dgvCatalog.Columns["colCatAdd"].HeaderText = string.Empty;
            }

            colCatName.Visible = true;
            colCatName.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            colCatName.MinimumWidth = 180;
        }

        private void dgvSelected_ResponsiveResize(object sender, EventArgs e)
        {
            AdjustSelectedGridColumns();
        }

        private void AdjustSelectedGridColumns()
        {
            if (dgvSelected == null || dgvSelected.Columns.Count == 0) return;

            int width = Math.Max(430, dgvSelected.ClientSize.Width);

            dgvSelected.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;

            // Appointment services are unique lines. Quantity is always one; multiple-session
            // treatments use Sessions instead, so there is no editable quantity that can silently
            // increase the bill.
            colSelQty.Visible = false;
            colSelQty.ReadOnly = true;

            colSelPackage.Visible = true;
            colSelPackage.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            colSelPackage.Width = 58;
            colSelPackage.MinimumWidth = 56;
            colSelPackage.HeaderText = "Sessions";
            colSelPackage.ReadOnly = RescheduleId > 0;
            colSelPackage.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colSelPackage.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            if (!colSelPackage.ReadOnly)
            {
                colSelPackage.DefaultCellStyle.BackColor = Theme.InputBack;
                colSelPackage.DefaultCellStyle.SelectionBackColor = Theme.InputBack;
                colSelPackage.DefaultCellStyle.SelectionForeColor = Theme.TextDark;
            }

            if (dgvSelected.Columns["colSelSchedule"] != null)
            {
                dgvSelected.Columns["colSelSchedule"].Visible = true;
                dgvSelected.Columns["colSelSchedule"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                dgvSelected.Columns["colSelSchedule"].Width = width < 720 ? 116 : 126;
                dgvSelected.Columns["colSelSchedule"].MinimumWidth = 112;
                dgvSelected.Columns["colSelSchedule"].HeaderText = "Time";
                dgvSelected.Columns["colSelSchedule"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvSelected.Columns["colSelSchedule"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvSelected.Columns["colSelSchedule"].DefaultCellStyle.BackColor = Theme.InputBack;
                dgvSelected.Columns["colSelSchedule"].DefaultCellStyle.SelectionBackColor = Theme.InputBack;
                dgvSelected.Columns["colSelSchedule"].DefaultCellStyle.SelectionForeColor = Theme.TextDark;
                dgvSelected.Columns["colSelSchedule"].DefaultCellStyle.ForeColor = Theme.TextDark;
                dgvSelected.Columns["colSelSchedule"].DefaultCellStyle.NullValue = "No available time";
            }

            colSelTechnician.Visible = true;
            colSelTechnician.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            colSelTechnician.Width = width < 720 ? 142 : 154;
            colSelTechnician.MinimumWidth = 138;
            colSelTechnician.HeaderText = "Assigned Staff";
            colSelTechnician.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colSelTechnician.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colSelTechnician.DefaultCellStyle.Padding = new Padding(4, 2, 4, 2);
            colSelTechnician.DefaultCellStyle.NullValue = "Select staff";
            colSelTechnician.DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox;
            colSelTechnician.DisplayStyleForCurrentCellOnly = false;
            colSelTechnician.FlatStyle = FlatStyle.Standard;
            colSelTechnician.DefaultCellStyle.BackColor = Theme.InputBack;
            colSelTechnician.DefaultCellStyle.SelectionBackColor = Theme.InputBack;
            colSelTechnician.DefaultCellStyle.SelectionForeColor = Theme.TextDark;

            if (dgvSelected.Columns["colSelNurseAssist"] != null)
            {
                dgvSelected.Columns["colSelNurseAssist"].Visible = true;
                dgvSelected.Columns["colSelNurseAssist"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                dgvSelected.Columns["colSelNurseAssist"].Width = width < 760 ? 102 : 118;
                dgvSelected.Columns["colSelNurseAssist"].MinimumWidth = 96;
                dgvSelected.Columns["colSelNurseAssist"].HeaderText = "Nurse Support";
                dgvSelected.Columns["colSelNurseAssist"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvSelected.Columns["colSelNurseAssist"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvSelected.Columns["colSelNurseAssist"].DefaultCellStyle.Padding = new Padding(4, 2, 4, 2);
                dgvSelected.Columns["colSelNurseAssist"].DefaultCellStyle.BackColor = Theme.InputBack;
                dgvSelected.Columns["colSelNurseAssist"].DefaultCellStyle.SelectionBackColor = Theme.InputBack;
                dgvSelected.Columns["colSelNurseAssist"].DefaultCellStyle.SelectionForeColor = Theme.TextDark;
                dgvSelected.Columns["colSelNurseAssist"].DefaultCellStyle.ForeColor = Theme.TextDark;
            }

            colSelPrice.Visible = true;
            colSelPrice.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            colSelPrice.Width = 76;
            colSelPrice.MinimumWidth = 72;
            colSelPrice.HeaderText = "Price";
            colSelPrice.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colSelPrice.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;

            if (dgvSelected.Columns["colSelRemove"] != null)
            {
                dgvSelected.Columns["colSelRemove"].Visible = true;
                dgvSelected.Columns["colSelRemove"].HeaderText = "Remove";
                dgvSelected.Columns["colSelRemove"].Width = 50;
                dgvSelected.Columns["colSelRemove"].MinimumWidth = 48;
            }

            colSelName.Visible = true;
            colSelName.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            colSelName.MinimumWidth = 120;
            colSelName.HeaderText = "Service";
        }

        private void StyleCatalogActionCells(DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            string columnName = dgvCatalog.Columns[e.ColumnIndex].Name;
            if (columnName != "colCatAdd") return;

            e.CellStyle.BackColor = Theme.Primary;
            e.CellStyle.ForeColor = Color.White;
            e.CellStyle.SelectionBackColor = Theme.Primary;
            e.CellStyle.SelectionForeColor = Color.White;
            e.CellStyle.Font = new Font("Segoe UI Semibold", 11F);
            e.CellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        }

        private void PaintCatalogAddAction(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 ||
                dgvCatalog.Columns[e.ColumnIndex].Name != "colCatAdd") return;
            // Opaque full-height button on every row, including selected/focused rows.
            // No native DataGridViewButtonCell border or focus rectangle is painted.
            using (SolidBrush background = new SolidBrush(Theme.Surface))
                e.Graphics.FillRectangle(background, e.CellBounds);
            Rectangle rect = new Rectangle(e.CellBounds.Left + 1, e.CellBounds.Top + 1,
                Math.Max(1, e.CellBounds.Width - 2), Math.Max(1, e.CellBounds.Height - 2));
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(157, 112, 43)))
                e.Graphics.FillRectangle(fill, rect);
            using (Font font = new Font("Segoe UI Semibold", 12F))
                TextRenderer.DrawText(e.Graphics, "+", font, rect, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine);
            e.Handled = true;
        }

        private void AddCatalogActionColumns()
        {
            // Service thumbnails were removed to keep the grids cleaner and give text columns more room.
            if (dgvCatalog.Columns["colCatThumb"] != null)
                dgvCatalog.Columns.Remove("colCatThumb");
            if (dgvSelected.Columns["colSelThumb"] != null)
                dgvSelected.Columns.Remove("colSelThumb");

            if (dgvCatalog.Columns["colCatRemove"] != null)
                dgvCatalog.Columns.Remove("colCatRemove");

            if (dgvCatalog.Columns["colCatAdd"] == null)
            {
                DataGridViewButtonColumn add = new DataGridViewButtonColumn();
                add.Name = "colCatAdd";
                add.HeaderText = string.Empty;
                add.Text = "+";
                add.UseColumnTextForButtonValue = true;
                add.Width = 43;
                add.MinimumWidth = 43;
                add.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                add.FlatStyle = FlatStyle.Flat;
                add.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                add.DefaultCellStyle.BackColor = Theme.Primary;
                add.DefaultCellStyle.ForeColor = Color.White;
                add.DefaultCellStyle.SelectionBackColor = Theme.Primary;
                add.DefaultCellStyle.SelectionForeColor = Color.White;
                dgvCatalog.Columns.Add(add);
            }

            colCatName.DisplayIndex = 0;
            colCatPrice.DisplayIndex = 1;
            colCatDuration.DisplayIndex = 2;
            dgvCatalog.Columns["colCatAdd"].DisplayIndex = 3;
            colCatName.HeaderText = "Service";
            colCatPrice.HeaderText = "Price";
            colCatDuration.HeaderText = "Duration";

            dgvCatalog.CellContentClick -= dgvCatalog_CellContentClick;
            dgvCatalog.CellContentClick += dgvCatalog_CellContentClick;
            dgvCatalog.CellFormatting -= dgvCatalog_CellFormattingImages;
            dgvCatalog.CellFormatting += dgvCatalog_CellFormattingImages;
            dgvCatalog.CellPainting -= PaintCatalogAddAction;
            dgvCatalog.CellPainting += PaintCatalogAddAction;

            if (dgvSelected.Columns["colSelSchedule"] == null)
            {
                _colSelSchedule = new DataGridViewComboBoxColumn();
                _colSelSchedule.Name = "colSelSchedule";
                _colSelSchedule.DataPropertyName = AppointmentRepository.ColScheduledStart;
                _colSelSchedule.HeaderText = "Time";
                _colSelSchedule.ReadOnly = false;
                _colSelSchedule.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                _colSelSchedule.Width = 128;
                _colSelSchedule.MinimumWidth = 118;
                _colSelSchedule.SortMode = DataGridViewColumnSortMode.NotSortable;
                _colSelSchedule.DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox;
                _colSelSchedule.DisplayStyleForCurrentCellOnly = false;
                _colSelSchedule.FlatStyle = FlatStyle.Standard;
                _colSelSchedule.DefaultCellStyle.BackColor = Theme.InputBack;
                _colSelSchedule.DefaultCellStyle.SelectionBackColor = Theme.InputBack;
                _colSelSchedule.DefaultCellStyle.SelectionForeColor = Theme.TextDark;
                _colSelSchedule.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvSelected.Columns.Add(_colSelSchedule);
            }

            if (dgvSelected.Columns["colSelNurseAssist"] == null)
            {
                _colSelNurseAssist = new DataGridViewComboBoxColumn();
                _colSelNurseAssist.Name = "colSelNurseAssist";
                _colSelNurseAssist.DataPropertyName = AppointmentRepository.ColAssistantNurseId;
                _colSelNurseAssist.HeaderText = "Nurse Support";
                _colSelNurseAssist.ReadOnly = false;
                _colSelNurseAssist.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                _colSelNurseAssist.Width = 118;
                _colSelNurseAssist.MinimumWidth = 104;
                _colSelNurseAssist.SortMode = DataGridViewColumnSortMode.NotSortable;
                _colSelNurseAssist.DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox;
                _colSelNurseAssist.DisplayStyleForCurrentCellOnly = false;
                _colSelNurseAssist.FlatStyle = FlatStyle.Standard;
                _colSelNurseAssist.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                _colSelNurseAssist.DefaultCellStyle.BackColor = Theme.InputBack;
                _colSelNurseAssist.DefaultCellStyle.SelectionBackColor = Theme.InputBack;
                _colSelNurseAssist.DefaultCellStyle.SelectionForeColor = Theme.TextDark;
                dgvSelected.Columns.Add(_colSelNurseAssist);
            }

            if (dgvSelected.Columns["colSelRemove"] == null)
            {
                DataGridViewButtonColumn selectedRemove = new DataGridViewButtonColumn();
                selectedRemove.Name = "colSelRemove";
                selectedRemove.HeaderText = "Remove";
                selectedRemove.Text = "−";
                selectedRemove.UseColumnTextForButtonValue = true;
                selectedRemove.Width = 64;
                selectedRemove.MinimumWidth = 64;
                selectedRemove.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                selectedRemove.FlatStyle = FlatStyle.Flat;
                selectedRemove.DefaultCellStyle.BackColor = Color.FromArgb(249, 247, 243);
                selectedRemove.DefaultCellStyle.ForeColor = Theme.Danger;
                selectedRemove.DefaultCellStyle.SelectionBackColor = Color.FromArgb(249, 247, 243);
                selectedRemove.DefaultCellStyle.SelectionForeColor = Theme.Danger;
                selectedRemove.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 14F);
                selectedRemove.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvSelected.Columns.Add(selectedRemove);
            }

            colSelName.DisplayIndex = 0;
            colSelQty.DisplayIndex = 1;
            colSelPackage.DisplayIndex = 2;
            dgvSelected.Columns["colSelSchedule"].DisplayIndex = 3;
            colSelTechnician.DisplayIndex = 4;
            dgvSelected.Columns["colSelNurseAssist"].DisplayIndex = 5;
            colSelPrice.DisplayIndex = 6;
            colSelDuration.Visible = false;
            dgvSelected.Columns["colSelRemove"].DisplayIndex = dgvSelected.Columns.Count - 1;
            colSelName.SortMode = DataGridViewColumnSortMode.NotSortable;
            colSelQty.SortMode = DataGridViewColumnSortMode.NotSortable;
            colSelPackage.SortMode = DataGridViewColumnSortMode.NotSortable;
            colSelPrice.SortMode = DataGridViewColumnSortMode.NotSortable;

            dgvSelected.CellContentClick -= dgvSelected_CellContentClickRedesign;
            dgvSelected.CellContentClick += dgvSelected_CellContentClickRedesign;
        }

        private void dgvCatalog_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            string columnName = dgvCatalog.Columns[e.ColumnIndex].Name;
            if (columnName != "colCatAdd") return;

            int serviceId = Db.Get<int>(dgvCatalog.Rows[e.RowIndex].Cells["colCatServiceId"].Value);
            if (serviceId == 0) return;

            if (serviceId < 0) AddPromotionBundle(-serviceId);
            else AddServiceById(serviceId);
        }

        private void dgvCatalog_CellFormattingImages(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            StyleCatalogActionCells(e);
        }

        private void dgvSelected_CellContentClickRedesign(object sender, DataGridViewCellEventArgs e)
        {
            if (RescheduleId > 0 || dgvSelected.ReadOnly) return;
            if (e.RowIndex < 0 || dgvSelected.Columns[e.ColumnIndex].Name != "colSelRemove") return;
            int serviceId = Db.Get<int>(dgvSelected.Rows[e.RowIndex].Cells["colSelServiceId"].Value);
            if (serviceId > 0) RemoveServiceById(serviceId);
        }

        private void RemoveServiceById(int serviceId)
        {
            if (serviceId < 0)
            {
                List<int> serviceIds;
                try { serviceIds = PromotionRepository.GetServiceIds(-serviceId); }
                catch (Exception ex) { Messages.DbError(ex); return; }

                bool removed = false;
                foreach (int itemId in serviceIds)
                {
                    DataRowView promoLine = FindLine(itemId);
                    if (promoLine == null) continue;
                    _lines.Rows.Remove(promoLine.Row);
                    removed = true;
                }

                if (removed)
                {
                    cboPromo.SelectedIndex = 0;
                    FillTimeSlots();
                    Recalculate();
                }
                return;
            }

            DataRowView line = FindLine(serviceId);
            if (line == null) return;

            _lines.Rows.Remove(line.Row);
            FillTimeSlots();
            Recalculate();
        }

        private string BuildServiceSummary()
        {
            StringBuilder builder = new StringBuilder();

            foreach (DataRow row in _lines.Rows)
            {
                if (builder.Length > 0) builder.Append(", ");

                string name = Db.Get<string>(row[AppointmentRepository.ColServiceName]);
                int qty = Db.Get<int>(row[AppointmentRepository.ColQuantity], 1);
                int totalSessions = Db.Get<int>(row[AppointmentRepository.ColTotalSessions], 1);

                builder.Append(name);
                if (totalSessions > 1) builder.Append(" (" + totalSessions + " sessions)");
                else if (qty > 1) builder.Append(" x" + qty);
            }

            return builder.Length == 0 ? "-" : builder.ToString();
        }

        private bool CollectRequiredInitialPayment(out decimal amountPaid, out string method,
            out string reference, out bool verified, out decimal tendered)
        {
            amountPaid = 0m;
            method = SelectedPaymentMethod();
            reference = string.Empty;
            verified = false;
            tendered = 0m;

            decimal totalAmount = _subtotal - _discount;
            if (totalAmount < 0m) totalAmount = 0m;
            if (totalAmount <= 0m) return true;

            bool promoFullPayment = SelectedPromoId() > 0;
            decimal minimum = promoFullPayment
                ? totalAmount
                : AppointmentRepository.MinimumInitialPayment(
                    SelectedSource(), dtpDate.Value.Date, _lines, totalAmount);
            bool fullPaymentOnly = promoFullPayment || AppointmentRepository.RequiresFullPaymentAtBooking(
                SelectedSource(), dtpDate.Value.Date, _lines);

            if (!Validators.TryMoney(txtPayAmount.Text, out amountPaid) || amountPaid <= 0m)
            {
                Messages.Warn("Enter the payment amount before booking.");
                txtPayAmount.Focus();
                return false;
            }
            if (amountPaid > totalAmount)
            {
                Messages.Warn("Payment cannot exceed the total cost of " + Money(totalAmount) + ".");
                txtPayAmount.Focus();
                return false;
            }
            if (fullPaymentOnly && amountPaid != totalAmount)
            {
                Messages.Warn(promoFullPayment
                    ? "Promotional bookings must be paid in full (" + Money(totalAmount) + ")."
                    : "Same-day walk-in single-session services must be paid in full (" + Money(totalAmount) + ").");
                txtPayAmount.Focus();
                return false;
            }
            if (!fullPaymentOnly && amountPaid < minimum)
            {
                Messages.Warn("The first payment must be at least the required 50% downpayment of " + Money(minimum) + ".");
                txtPayAmount.Focus();
                return false;
            }

            bool isCash = string.Equals(method, "Cash", StringComparison.OrdinalIgnoreCase);
            if (isCash)
            {
                if (_txtPayTendered == null || !Validators.TryMoney(_txtPayTendered.Text, out tendered))
                {
                    Messages.Warn("Enter the cash tendered.");
                    if (_txtPayTendered != null) _txtPayTendered.Focus();
                    return false;
                }
                if (tendered < amountPaid)
                {
                    Messages.Warn("Cash tendered must cover the payment amount of " + Money(amountPaid) + ".");
                    _txtPayTendered.Focus();
                    return false;
                }
            }
            else
            {
                reference = (txtPayReference.Text ?? string.Empty).Trim();
                if (!Validators.IsValidReference(reference))
                {
                    Messages.Warn("Enter a valid " + method + " reference number (6 to 30 letters or digits).");
                    txtPayReference.Focus();
                    return false;
                }
                // Recording the reference confirms payment under the establishment's desk policy.
                verified = true;
            }

            return true;
        }

        private void btnNewClient_Click(object sender, EventArgs e)
        {
            using (ClientEditForm form = new ClientEditForm())
            {
                form.EditId = 0;
                if (form.ShowDialog(this) != DialogResult.OK) return;

                // The new client is the one being booked, so the combo is refilled and selects it.
                FillClients();
                SelectComboValue(cboClient, form.SavedClientId);
                ShowClientInfo(form.SavedClientId);
            }
        }

        private void cboClient_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;

            int clientId = SelectedClientId();
            ShowClientInfo(clientId);

            // The package label and the price of a package service depend on the client,
            // so the lines are rebuilt from the catalog for the new client.
            RefreshLinePackages();
            FillTimeSlots();
            Recalculate();
        }

        private void ShowClientInfo(int clientId)
        {
            if (clientId <= 0)
            {
                lblClientInfo.Text = string.Empty;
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
                lblClientInfo.Text = "This client no longer exists.";
                lblClientInfo.ForeColor = Color.FromArgb(0xC0, 0x39, 0x2B);
                return;
            }

            bool signed = Db.Get<bool>(row["consent_status"]);
            // Client-specific medical suitability is assessed in person by the licensed
            // professional. Booking UI only enforces the administrative consent requirement.
            lblClientInfo.Text = signed ? string.Empty :
                "A signed hard-copy intake/consent form is required before booking.";
            lblClientInfo.ForeColor = Color.FromArgb(0xC0, 0x39, 0x2B);
        }

        private void cboCategoryFilter_SelectedIndexChanged(object sender, EventArgs e)
        {
            UpdateCategoryTabStyles();
            if (_loading) return;
            FilterCatalog();
        }

        private void BuildCategoryTabs()
        {
            if (_flpCategoryTabs == null) return;

            _flpCategoryTabs.SuspendLayout();
            try
            {
                _flpCategoryTabs.Controls.Clear();
                _flpCategoryTabs.ColumnStyles.Clear();
                _flpCategoryTabs.RowStyles.Clear();

                List<string> categories = new List<string>();
                foreach (object item in cboCategoryFilter.Items)
                {
                    string category = Convert.ToString(item);
                    if (!string.IsNullOrWhiteSpace(category)) categories.Add(category);
                }
                categories.Sort(delegate(string left, string right)
                {
                    return CategoryOrder(left).CompareTo(CategoryOrder(right));
                });

                // Four equal columns keeps all twelve known categories visible in three stable rows.
                // The layout is deterministic and does not depend on WinForms wrap behavior.
                const int columns = 4;
                int rows = Math.Max(1, (int)Math.Ceiling(categories.Count / (double)columns));
                _flpCategoryTabs.ColumnCount = columns;
                _flpCategoryTabs.RowCount = rows;

                for (int column = 0; column < columns; column++)
                    _flpCategoryTabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / columns));
                for (int row = 0; row < rows; row++)
                    _flpCategoryTabs.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows));

                for (int index = 0; index < categories.Count; index++)
                {
                    string category = categories[index];
                    Button button = new Button();
                    button.Dock = DockStyle.Fill;
                    button.Margin = new Padding(3);
                    button.Padding = new Padding(4, 0, 4, 0);
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderSize = 1;
                    button.FlatAppearance.BorderColor = Theme.Border;
                    button.Cursor = Cursors.Hand;
                    button.Font = new Font("Segoe UI", 8.5F);
                    button.Tag = category;
                    button.Text = CategoryCaption(category);
                    button.TextAlign = ContentAlignment.MiddleCenter;
                    button.UseMnemonic = false;
                    button.Click += delegate(object sender, EventArgs e)
                    {
                        Button clicked = sender as Button;
                        if (clicked == null) return;
                        cboCategoryFilter.SelectedItem = Convert.ToString(clicked.Tag);
                        UpdateCategoryTabStyles();
                    };
                    _flpCategoryTabs.Controls.Add(button, index % columns, index / columns);
                }
            }
            finally
            {
                _flpCategoryTabs.ResumeLayout(true);
            }

            UpdateCategoryTabStyles();
        }

        private static int CategoryOrder(string category)
        {
            if (string.Equals(category, "All categories", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(category, "Promotions", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(category, "Botox", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(category, "Face Beautification", StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(category, "Facial", StringComparison.OrdinalIgnoreCase)) return 4;
            if (string.Equals(category, "Glutathione", StringComparison.OrdinalIgnoreCase)) return 5;
            if (string.Equals(category, "Hair Removal and Whitening", StringComparison.OrdinalIgnoreCase)) return 6;
            if (string.Equals(category, "Slimming", StringComparison.OrdinalIgnoreCase)) return 7;
            if (string.Equals(category, "Nails", StringComparison.OrdinalIgnoreCase)) return 8;
            if (string.Equals(category, "Massage - Feet", StringComparison.OrdinalIgnoreCase)) return 9;
            if (string.Equals(category, "Massage - Hand", StringComparison.OrdinalIgnoreCase)) return 10;
            if (string.Equals(category, "Massage - Full Body", StringComparison.OrdinalIgnoreCase)) return 11;
            return 100;
        }

        private static string CategoryCaption(string category)
        {
            if (string.Equals(category, "All categories", StringComparison.OrdinalIgnoreCase)) return "All Services";
            if (string.Equals(category, "Promotions", StringComparison.OrdinalIgnoreCase)) return "Promos";
            if (string.Equals(category, "Hair Removal and Whitening", StringComparison.OrdinalIgnoreCase)) return "Hair Removal";
            if (string.Equals(category, "Face Beautification", StringComparison.OrdinalIgnoreCase)) return "Face Care";
            if (string.Equals(category, "Massage - Full Body", StringComparison.OrdinalIgnoreCase)) return "Full Body Massage";
            if (string.Equals(category, "Massage - Hand", StringComparison.OrdinalIgnoreCase)) return "Hand Massage";
            if (string.Equals(category, "Massage - Feet", StringComparison.OrdinalIgnoreCase)) return "Foot Massage";
            return category;
        }

        private void UpdateCategoryTabStyles()
        {
            if (_flpCategoryTabs == null) return;
            string selected = cboCategoryFilter.SelectedItem == null ? "All categories" : cboCategoryFilter.SelectedItem.ToString();
            foreach (Control control in _flpCategoryTabs.Controls)
            {
                Button button = control as Button;
                if (button == null) continue;
                bool active = string.Equals(Convert.ToString(button.Tag), selected, StringComparison.OrdinalIgnoreCase);
                button.BackColor = active ? Theme.Primary : Color.FromArgb(255, 250, 242);
                button.ForeColor = active ? Color.White : Theme.TextDark;
                button.FlatAppearance.MouseOverBackColor = active ? Theme.PrimaryLight : Color.FromArgb(246, 237, 221);
            }
        }

        private void btnAddService_Click(object sender, EventArgs e)
        {
            AddSelectedCatalogService();
        }

        private void dgvCatalog_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            AddSelectedCatalogService();
        }

        /// <summary>
        /// Adds the service selected in the catalog. A service that is already in the list only
        /// gets one more session when it is not a package, because a package has ONE price and a
        /// fixed number of sessions.
        /// </summary>
        private void AddSelectedCatalogService()
        {
            DataGridViewRow selectedCatalogRow = GridHelper.GetSelectedRow(dgvCatalog);
            if (selectedCatalogRow == null) return;
            int serviceId = Db.Get<int>(selectedCatalogRow.Cells["colCatServiceId"].Value);
            if (serviceId == 0) return;
            if (serviceId < 0)
            {
                AddPromotionBundle(-serviceId);
                return;
            }
            AddServiceById(serviceId);
        }

        private void AddPromotionBundle(int promoId)
        {
            List<int> serviceIds;
            try { serviceIds = PromotionRepository.GetServiceIds(promoId); }
            catch (Exception ex) { Messages.DbError(ex); return; }
            if (serviceIds.Count == 0) { Messages.Warn("This promotion has no included services yet."); return; }

            int newServiceCount = 0;
            foreach (int serviceId in serviceIds)
            {
                if (FindLine(serviceId) == null) newServiceCount++;
            }
            if (_lines.Rows.Count + newServiceCount > 3)
            {
                Messages.Warn("This promotion would exceed the maximum of 3 services in one appointment.");
                return;
            }

            int promoIndex = _promoIds.IndexOf(promoId);
            if (promoIndex >= 0) cboPromo.SelectedIndex = promoIndex;
            foreach (int serviceId in serviceIds)
            {
                if (FindLine(serviceId) == null) AddServiceById(serviceId);
            }
            lblPromoNote.Text = "[PROMO] bundle selected. All included services were added to the appointment.";
            Recalculate();
        }

        private void AddServiceById(int serviceId)
        {
            DataRow service;
            try { service = ServiceRepository.GetById(serviceId); }
            catch (Exception ex) { Messages.DbError(ex); return; }
            if (service == null) return;

            string serviceName = Db.Get<string>(service["service_name"]);
            int duration = Db.Get<int>(service["duration_minutes"]);
            decimal servicePrice = Db.Get<decimal>(service["price"]);

            DataRowView existing = FindLine(serviceId);
            if (existing != null)
            {
                Messages.Error("'" + serviceName + "' is already selected for this appointment. Change the Sessions value instead of adding the service twice.");
                GridHelper.SelectRowById(dgvSelected, "colSelServiceId", serviceId);
                return;
            }

            if (_lines.Rows.Count >= 3)
            {
                Messages.Warn("A client appointment can contain a maximum of 3 different services. Remove a service before adding another one.");
                return;
            }

            // Every service starts as one visit. The client may type 2, 3, 4... in the
            // Sessions column; the repository then creates weekly follow-up appointments.
            _lines.Rows.Add(serviceId, serviceName, 1, servicePrice, duration, "1", 1,
                0, 1, 1, TimeSpan.Zero, TimeSpan.Zero, string.Empty, DBNull.Value, 0, "-");
            GridHelper.SelectRowById(dgvSelected, "colSelServiceId", serviceId);
            ApplyTechnicianChoices(serviceId);
            FillTimeSlots();
            Recalculate();
        }

        private void btnRemoveService_Click(object sender, EventArgs e)
        {
            int serviceId = GridHelper.GetSelectedId(dgvSelected, "colSelServiceId");
            if (serviceId <= 0) return;
            RemoveServiceById(serviceId);
        }

        /// <summary>The line of a service in dgvSelected, or null when it is not there yet.</summary>
        private DataRowView FindLine(int serviceId)
        {
            foreach (DataRowView view in _lines.DefaultView)
            {
                if (Db.Get<int>(view[AppointmentRepository.ColServiceId]) == serviceId) return view;
            }

            return null;
        }

        /// <summary>
        /// Re-reads the treatment-plan label and correct price of every line for the selected client.
        /// Per-session services keep their normal price on every visit; whole-package services
        /// charge only the first session of the package.
        /// </summary>
        private void RefreshLinePackages()
        {
            // Treatment plans are created from THIS booking. Changing the client must never
            // attach the new booking to an older active package or alter the chosen session count.
            _loading = true;
            try
            {
                foreach (DataRow line in _lines.Rows)
                {
                    int sessions = Db.Get<int>(line[AppointmentRepository.ColTotalSessions], 1);
                    if (sessions < 1) sessions = 1;
                    line[AppointmentRepository.ColPackageId] = 0;
                    line[AppointmentRepository.ColSessionNumber] = 1;
                    line["package_label"] = "1 of " + sessions;
                }
            }
            finally
            {
                _loading = false;
            }
        }

        private void cboTime_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            ApplyServiceSchedulesToLines();
            Recalculate();
        }

        private void dtpDate_ValueChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            FillTimeSlots();
            Recalculate();
        }

        private void cboSource_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            Recalculate();
        }

        private void cboPromo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            Recalculate();
        }

        private void cboPayMethod_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            UpdatePaymentFields();
        }

        /// <summary>
        /// An E-Wallet or bank payment needs a reference number; cash does not,
        /// so those two controls follow the method.
        /// </summary>
        private void UpdatePaymentFields()
        {
            string method = SelectedPaymentMethod();
            bool needsReference = string.Equals(method, "E-Wallet", StringComparison.OrdinalIgnoreCase)
                || string.Equals(method, "Bank Transfer", StringComparison.OrdinalIgnoreCase);

            txtPayReference.Enabled = needsReference;
            chkPayVerified.Enabled = false;
            chkPayVerified.Visible = false;
            if (_txtPayTendered != null) _txtPayTendered.Enabled = !needsReference;

            if (!needsReference)
            {
                txtPayReference.Clear();
                chkPayVerified.Checked = false;
            }
            else if (_txtPayTendered != null)
            {
                _txtPayTendered.Clear();
            }

            UpdateEmbeddedChange();
        }

        private void dgvSelected_EditingControlShowing(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            if (dgvSelected.CurrentCell == null) return;

            string columnName = dgvSelected.Columns[dgvSelected.CurrentCell.ColumnIndex].Name;
            if (columnName != "colSelTechnician" && columnName != "colSelSchedule" && columnName != "colSelNurseAssist") return;

            ComboBox combo = e.Control as ComboBox;
            if (combo == null) return;

            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.FlatStyle = FlatStyle.Standard;
            combo.Font = new Font("Segoe UI", 9.5F);
            combo.BackColor = Theme.InputBack;
            combo.ForeColor = Theme.TextDark;
            combo.IntegralHeight = false;
            combo.DropDownHeight = 220;
            combo.DropDownWidth = columnName == "colSelTechnician"
                ? Math.Max(170, combo.Width)
                : columnName == "colSelNurseAssist"
                    ? Math.Max(155, combo.Width)
                    : Math.Max(130, combo.Width);
            combo.Margin = new Padding(2);
        }

        private void dgvSelected_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            // A combo box or a check box only raises CellValueChanged after the edit is committed,
            // so the change is committed as soon as the cell is dirty. Without this the totals
            // would still show the old value while the user is still inside the cell.
            if (dgvSelected.IsCurrentCellDirty)
            {
                dgvSelected.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        }


        /// <summary>
        /// Copies the values currently visible in the Selected Services grid back into the
        /// bound DataRows before validation. ComboBox cells can briefly display a selected
        /// item before the underlying DataRow has finished committing it; without this sync,
        /// the live validator can incorrectly read technician_id = 0 and show a false
        /// "qualified technician required" warning.
        /// </summary>
        private void SyncSelectedGridValuesToLines()
        {
            if (_lines == null || dgvSelected == null) return;

            bool oldLoading = _loading;
            _loading = true;
            try
            {
                if (dgvSelected.IsCurrentCellDirty)
                    dgvSelected.CommitEdit(DataGridViewDataErrorContexts.Commit);
                dgvSelected.EndEdit();

                foreach (DataGridViewRow gridRow in dgvSelected.Rows)
                {
                    DataRowView bound = gridRow.DataBoundItem as DataRowView;
                    if (bound == null) continue;

                    // ComboBox cells can show the display text before their Value has been pushed
                    // into the bound DataRow. Resolve the visible staff name from the cell's own
                    // data source as a fallback so the availability check never sees a fake id 0.
                    int selectedSessions = Db.Get<int>(gridRow.Cells["colSelPackage"].Value,
                        Db.Get<int>(bound.Row[AppointmentRepository.ColTotalSessions], 1));
                    if (selectedSessions < 1) selectedSessions = 1;
                    bound.Row[AppointmentRepository.ColTotalSessions] = selectedSessions;
                    bound.Row["package_label"] = "1 of " + selectedSessions;

                    DataGridViewComboBoxCell technicianCell =
                        gridRow.Cells["colSelTechnician"] as DataGridViewComboBoxCell;
                    int technicianId = ResolveComboUserId(technicianCell);
                    if (technicianId <= 0)
                        technicianId = Db.Get<int>(bound.Row[AppointmentRepository.ColTechnicianId]);
                    if (technicianId > 0)
                        bound.Row[AppointmentRepository.ColTechnicianId] = technicianId;

                    DataGridViewComboBoxCell nurseCell =
                        gridRow.Cells["colSelNurseAssist"] as DataGridViewComboBoxCell;
                    int nurseId = ResolveComboUserId(nurseCell);
                    if (nurseId <= 0)
                        nurseId = Db.Get<int>(bound.Row[AppointmentRepository.ColAssistantNurseId]);
                    bound.Row[AppointmentRepository.ColAssistantNurseId] = nurseId;
                    bound.Row["nurse_assist_name"] = StaffNameOrDash(nurseId);

                    object scheduleValue = gridRow.Cells["colSelSchedule"].Value;
                    TimeSpan start = Db.Get<TimeSpan>(scheduleValue);
                    if (start <= TimeSpan.Zero)
                        start = Db.Get<TimeSpan>(bound.Row[AppointmentRepository.ColScheduledStart]);
                    if (start > TimeSpan.Zero)
                    {
                        bound.Row[AppointmentRepository.ColScheduledStart] = start;
                        UpdateLineSchedule(bound.Row);
                    }
                }
            }
            finally
            {
                _loading = oldLoading;
            }
        }

        /// <summary>
        /// Returns the user id represented by a staff ComboBox cell. WinForms can temporarily
        /// expose only the formatted staff name while a bound combo is committing, so matching
        /// that visible name back to the cell DataSource keeps the display and stored id in sync.
        /// </summary>
        private static int ResolveComboUserId(DataGridViewComboBoxCell cell)
        {
            if (cell == null) return 0;

            // Normal case: the combo cell already carries the integer user_id.
            object rawValue = cell.Value;
            if (rawValue is int)
            {
                int id = (int)rawValue;
                if (id > 0) return id;
            }
            else if (rawValue != null && rawValue != DBNull.Value)
            {
                int parsed;
                if (int.TryParse(Convert.ToString(rawValue), out parsed) && parsed > 0) return parsed;
            }

            // During a WinForms combo commit the Value can briefly be blank even though the
            // selected staff name is still visible. Resolve that displayed name against every
            // supported DataSource shape instead of treating the row as unassigned.
            string visible = Convert.ToString(cell.EditedFormattedValue);
            if (string.IsNullOrWhiteSpace(visible)) visible = Convert.ToString(cell.FormattedValue);
            if (string.IsNullOrWhiteSpace(visible)) return 0;
            visible = visible.Trim();

            DataTable table = cell.DataSource as DataTable;
            if (table != null)
            {
                foreach (DataRow row in table.Rows)
                {
                    if (string.Equals(Db.Get<string>(row["full_name"]).Trim(), visible, StringComparison.OrdinalIgnoreCase))
                        return Db.Get<int>(row["user_id"]);
                }
            }

            DataView view = cell.DataSource as DataView;
            if (view != null)
            {
                foreach (DataRowView row in view)
                {
                    if (string.Equals(Db.Get<string>(row["full_name"]).Trim(), visible, StringComparison.OrdinalIgnoreCase))
                        return Db.Get<int>(row["user_id"]);
                }
            }

            BindingSource source = cell.DataSource as BindingSource;
            if (source != null)
            {
                foreach (object item in source.List)
                {
                    DataRowView row = item as DataRowView;
                    if (row != null && string.Equals(Db.Get<string>(row["full_name"]).Trim(), visible, StringComparison.OrdinalIgnoreCase))
                        return Db.Get<int>(row["user_id"]);
                }
            }

            return 0;
        }

        /// <summary>
        /// Creates the exact set of appointment lines that will be validated and saved. The
        /// snapshot is rebuilt from what the user can currently see in the grid so the green
        /// availability indicator and the final Book Appointment validation can never disagree
        /// because of a pending WinForms ComboBox edit.
        /// </summary>
        private DataTable BuildBookingLinesSnapshot()
        {
            SyncSelectedGridValuesToLines();
            DataTable snapshot = _lines.Copy();

            foreach (DataGridViewRow gridRow in dgvSelected.Rows)
            {
                DataRowView bound = gridRow.DataBoundItem as DataRowView;
                if (bound == null) continue;

                int serviceId = Db.Get<int>(bound.Row[AppointmentRepository.ColServiceId]);
                DataRow target = null;
                foreach (DataRow candidate in snapshot.Rows)
                {
                    if (Db.Get<int>(candidate[AppointmentRepository.ColServiceId]) == serviceId)
                    {
                        target = candidate;
                        break;
                    }
                }
                if (target == null) continue;

                int selectedSessions = Db.Get<int>(gridRow.Cells["colSelPackage"].Value,
                    Db.Get<int>(bound.Row[AppointmentRepository.ColTotalSessions], 1));
                if (selectedSessions < 1) selectedSessions = 1;
                target[AppointmentRepository.ColTotalSessions] = selectedSessions;
                target["package_label"] = "1 of " + selectedSessions;

                DataGridViewComboBoxCell technicianCell = gridRow.Cells["colSelTechnician"] as DataGridViewComboBoxCell;
                int technicianId = ResolveComboUserId(technicianCell);
                if (technicianId <= 0) technicianId = Db.Get<int>(bound.Row[AppointmentRepository.ColTechnicianId]);
                target[AppointmentRepository.ColTechnicianId] = technicianId;

                DataGridViewComboBoxCell nurseCell = gridRow.Cells["colSelNurseAssist"] as DataGridViewComboBoxCell;
                int nurseId = ResolveComboUserId(nurseCell);
                if (nurseId <= 0) nurseId = Db.Get<int>(bound.Row[AppointmentRepository.ColAssistantNurseId]);
                target[AppointmentRepository.ColAssistantNurseId] = nurseId;

                TimeSpan start = Db.Get<TimeSpan>(gridRow.Cells["colSelSchedule"].Value);
                if (start <= TimeSpan.Zero) start = Db.Get<TimeSpan>(bound.Row[AppointmentRepository.ColScheduledStart]);
                if (start > TimeSpan.Zero)
                {
                    target[AppointmentRepository.ColScheduledStart] = start;
                    int qty = Db.Get<int>(target[AppointmentRepository.ColQuantity], 1);
                    if (qty < 1) qty = 1;
                    int minutes = Db.Get<int>(target[AppointmentRepository.ColDuration]) * qty;
                    target[AppointmentRepository.ColScheduledEnd] = start.Add(TimeSpan.FromMinutes(minutes));
                }
            }

            return snapshot;
        }

        /// <summary>
        /// Keeps a typing mistake in the Qty column quiet: the grid is told the value is fine and
        /// the Qty cell is put back to 1 below, instead of the raw .NET error dialog.
        /// </summary>
        private void dgvSelected_DataError(object sender, DataGridViewDataErrorEventArgs e)
        {
            e.ThrowException = false;

            string badColumn = dgvSelected.Columns[e.ColumnIndex].Name;
            if (badColumn != "colSelQty" && badColumn != "colSelPackage") return;

            _loading = true;
            try { dgvSelected.Rows[e.RowIndex].Cells[badColumn].Value = 1; }
            finally { _loading = false; }
        }

        private void dgvSelected_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0) return;

            string column = dgvSelected.Columns[e.ColumnIndex].Name;

            if (column == "colSelQty")
            {
                DataGridViewCell cell = dgvSelected.Rows[e.RowIndex].Cells["colSelQty"];
                int quantity = Db.Get<int>(cell.Value, 0);

                if (quantity < 1)
                {
                    _loading = true;
                    try { cell.Value = 1; }
                    finally { _loading = false; }
                }
            }

            if (column == "colSelPackage")
            {
                DataGridViewCell cell = dgvSelected.Rows[e.RowIndex].Cells["colSelPackage"];
                int sessions = Db.Get<int>(cell.Value, 0);
                if (sessions < 1)
                {
                    sessions = 1;
                    _loading = true;
                    try { cell.Value = 1; }
                    finally { _loading = false; }
                }

                DataRowView bound = dgvSelected.Rows[e.RowIndex].DataBoundItem as DataRowView;
                if (bound != null)
                {
                    bound.Row[AppointmentRepository.ColTotalSessions] = sessions;
                    bound.Row["package_label"] = "1 of " + sessions;
                }
                Recalculate();
                return;
            }

            if (column == "colSelSchedule")
            {
                DataRowView bound = dgvSelected.Rows[e.RowIndex].DataBoundItem as DataRowView;
                if (bound != null)
                {
                    bound.Row[AppointmentRepository.ColScheduledStart] =
                        Db.Get<TimeSpan>(dgvSelected.Rows[e.RowIndex].Cells["colSelSchedule"].Value);
                    UpdateLineSchedule(bound.Row);
                }
                FillTimeSlots();
            }

            if (column == "colSelTechnician")
            {
                DataRowView bound = dgvSelected.Rows[e.RowIndex].DataBoundItem as DataRowView;
                if (bound != null)
                    bound.Row[AppointmentRepository.ColTechnicianId] =
                        Db.Get<int>(dgvSelected.Rows[e.RowIndex].Cells["colSelTechnician"].Value);
                FillTimeSlots();
            }

            if (column == "colSelNurseAssist")
            {
                DataRowView bound = dgvSelected.Rows[e.RowIndex].DataBoundItem as DataRowView;
                if (bound != null)
                {
                    int nurseId = Db.Get<int>(dgvSelected.Rows[e.RowIndex].Cells["colSelNurseAssist"].Value);
                    bound.Row[AppointmentRepository.ColAssistantNurseId] = nurseId;
                    bound.Row["nurse_assist_name"] = StaffNameOrDash(nurseId);
                }
                FillTimeSlots();
            }

            Recalculate();
        }

        // ---------------------------------------------------------------- the totals

        private int SelectedClientId()
        {
            if (cboClient.SelectedValue == null) return 0;
            return Db.Get<int>(cboClient.SelectedValue);
        }

        private int SelectedPromoId()
        {
            int index = cboPromo.SelectedIndex;
            if (index < 0 || index >= _promoIds.Count) return 0;
            return _promoIds[index];
        }

        private TimeSpan SelectedStartTime()
        {
            TimeSpan earliest = TimeSpan.Zero;
            if (_lines != null)
            {
                foreach (DataRow row in _lines.Rows)
                {
                    TimeSpan start = Db.Get<TimeSpan>(row[AppointmentRepository.ColScheduledStart]);
                    if (start <= TimeSpan.Zero) continue;
                    if (earliest <= TimeSpan.Zero || start < earliest) earliest = start;
                }
            }

            return earliest > TimeSpan.Zero ? earliest : AppointmentRepository.AestheticOpening;
        }

        private TimeSpan SelectedEndTime()
        {
            TimeSpan end = SelectedStartTime();
            if (_lines == null) return end;
            foreach (DataRow row in _lines.Rows)
            {
                TimeSpan lineEnd = Db.Get<TimeSpan>(row[AppointmentRepository.ColScheduledEnd]);
                if (lineEnd > end) end = lineEnd;
            }
            return end;
        }

        private string ScheduleSummary()
        {
            if (_lines == null || _lines.Rows.Count == 0) return string.Empty;
            List<string> parts = new List<string>();
            foreach (DataRow row in _lines.Rows)
            {
                string label = Db.Get<string>(row["schedule_label"]);
                if (string.IsNullOrWhiteSpace(label)) continue;
                parts.Add(Db.Get<string>(row[AppointmentRepository.ColServiceName]) + ": " + label);
            }
            return string.Join("   •   ", parts.ToArray());
        }

        private string SelectedSource()
        {
            return cboSource.SelectedItem == null ? "Walk-in" : cboSource.SelectedItem.ToString();
        }

        private string SelectedPaymentMethod()
        {
            return cboPayMethod.SelectedItem == null ? "Cash" : cboPayMethod.SelectedItem.ToString();
        }

        /// <summary>
        /// Recomputes everything the user can see: the end time, the subtotal, the discount, the
        /// total, the amount required now and the availability message. Every change of a choice
        /// on the dialog ends up here, so the numbers can never disagree with each other.
        /// </summary>
        private void Recalculate()
        {
            if (_loading) return;

            ApplyServiceSchedulesToLines();
            _subtotal = AppointmentRepository.Subtotal(_lines);
            _discount = 0m;

            int promoId = SelectedPromoId();

            if (promoId > 0)
            {
                string message;
                _discount = PromotionRepository.CalculateDiscount(promoId, PromoLines(), out message);
                lblPromoNote.Text = string.IsNullOrEmpty(message)
                    ? PromoNames(promoId) + " applies to: " + EligibleNames(promoId)
                    : message;
            }
            else
            {
                lblPromoNote.Text = "No promotion chosen, so the bill is the plain price of the services.";
            }

            decimal total = _subtotal - _discount;
            if (total < 0m) total = 0m;

            TimeSpan duration = AppointmentRepository.TotalDuration(_lines);
            TimeSpan scheduledEnd = SelectedEndTime();

            lblEndTime.Text = duration <= TimeSpan.Zero
                ? "Ends -"
                : "Ends " + Clock(scheduledEnd) + " (" + duration.TotalMinutes.ToString("0") + " treatment min)";

            lblSubtotal.Text = "Subtotal                                      " + Money(_subtotal);
            lblDiscount.Text = "Promo savings: " + Money(_discount);
            lblTotal.Text = "Total Cost                              " + Money(total);
            bool promoFull = SelectedPromoId() > 0;
            bool walkInFull = AppointmentRepository.RequiresFullPaymentAtBooking(SelectedSource(), dtpDate.Value.Date, _lines);
            lblRequired.Text = promoFull
                ? "Promotional bookings require full payment upfront."
                : (walkInFull
                    ? "Same-day walk-in single-session services require full payment."
                    : "A 50% downpayment of the full selected session plan is required; advance payment is also allowed.");
            if (_lblSelectedHeading != null) _lblSelectedHeading.Text = "Selected Services (" + _lines.Rows.Count + "/3)";
            UpdateEmbeddedPaymentRequirement(total);

            CheckAvailability();
        }

        private void UpdateEmbeddedPaymentRequirement(decimal total)
        {
            if (_lblPaymentMinimum == null) return;

            bool promoFull = SelectedPromoId() > 0;
            bool fullOnly = promoFull || AppointmentRepository.RequiresFullPaymentAtBooking(
                SelectedSource(), dtpDate.Value.Date, _lines);
            decimal minimum = promoFull
                ? total
                : AppointmentRepository.MinimumInitialPayment(
                    SelectedSource(), dtpDate.Value.Date, _lines, total);

            _lblPaymentMinimum.Text = total <= 0m
                ? "No payment is required for this booking."
                : fullOnly
                    ? "Required now: " + Money(total) + (promoFull ? " (promo: full payment)" : " (full payment)")
                    : "Minimum now: " + Money(minimum) + " (50% of the full selected session plan; advance payment is allowed)";

            decimal current;
            if (!Validators.TryMoney(txtPayAmount.Text, out current) || current < minimum || current > total)
            {
                txtPayAmount.Text = minimum > 0m ? minimum.ToString("0.00") : total.ToString("0.00");
            }

            UpdatePaymentFields();
            UpdateEmbeddedChange();
        }

        /// <summary>The lines of the booking in the shape the discount formula wants them.</summary>
        private DataTable PromoLines()
        {
            DataTable table = new DataTable();
            table.Columns.Add("service_id", typeof(int));
            table.Columns.Add("amount", typeof(decimal));

            foreach (DataRow row in _lines.Rows)
            {
                int quantity = Db.Get<int>(row[AppointmentRepository.ColQuantity], 1);
                if (quantity < 1) quantity = 1;

                int sessions = Db.Get<int>(row[AppointmentRepository.ColTotalSessions], 1);
                if (sessions < 1) sessions = 1;
                table.Rows.Add(Db.Get<int>(row[AppointmentRepository.ColServiceId]),
                    Db.Get<decimal>(row[AppointmentRepository.ColPrice]) * quantity * sessions);
            }

            return table;
        }

        private string PromoNames(int promoId)
        {
            DataRow promo;
            try
            {
                promo = PromotionRepository.GetById(promoId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return "The promotion";
            }

            return promo == null ? "The promotion" : Db.Get<string>(promo["promo_name"]);
        }

        /// <summary>
        /// The names of the selected services the promotion really discounts. When the promotion is
        /// linked to no service at all, it applies to the whole bill.
        /// </summary>
        private string EligibleNames(int promoId)
        {
            List<int> linked;
            try
            {
                linked = PromotionRepository.GetServiceIds(promoId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return "the whole bill";
            }

            if (linked.Count == 0) return "every service on the bill";

            List<string> names = new List<string>();
            foreach (DataRow row in _lines.Rows)
            {
                int serviceId = Db.Get<int>(row[AppointmentRepository.ColServiceId]);
                if (!linked.Contains(serviceId)) continue;

                string name = Db.Get<string>(row[AppointmentRepository.ColServiceName]);
                if (!names.Contains(name)) names.Add(name);
            }

            return names.Count == 0 ? "no service of this appointment" : string.Join(", ", names.ToArray());
        }

        /// <summary>
        /// The live availability check: the first problems are written under the schedule line,
        /// in amber when something has to change and in green when the booking is possible.
        /// </summary>
        private void CheckAvailability()
        {
            SyncSelectedGridValuesToLines();

            if (_lines.Rows.Count == 0)
            {
                lblSlotInfo.Text = string.Empty;
                return;
            }

            // This header is intentionally a simple availability indicator. Detailed validation
            // still happens on Book Appointment, but the user should not see an unrelated
            // qualification message after a valid staff member has already been selected.
            bool available = true;

            try
            {
                foreach (DataRow line in _lines.Rows)
                {
                    int serviceId = Db.Get<int>(line[AppointmentRepository.ColServiceId]);
                    int technicianId = Db.Get<int>(line[AppointmentRepository.ColTechnicianId]);
                    int nurseId = Db.Get<int>(line[AppointmentRepository.ColAssistantNurseId]);
                    TimeSpan selectedStart = Db.Get<TimeSpan>(line[AppointmentRepository.ColScheduledStart]);
                    int quantity = Db.Get<int>(line[AppointmentRepository.ColQuantity], 1);
                    if (quantity < 1) quantity = 1;
                    int minutes = Db.Get<int>(line[AppointmentRepository.ColDuration]) * quantity;

                    if (serviceId <= 0 || technicianId <= 0 || selectedStart <= TimeSpan.Zero)
                    {
                        available = false;
                        break;
                    }

                    List<TimeSpan> validTimes = AppointmentRepository.GetSelectableTimeSlotsForService(
                        dtpDate.Value.Date, SelectedClientId(), serviceId, technicianId, nurseId,
                        minutes, RescheduleId);

                    bool selectedTimeIsFree = false;
                    foreach (TimeSpan slot in validTimes)
                    {
                        if (slot == selectedStart)
                        {
                            selectedTimeIsFree = true;
                            break;
                        }
                    }

                    if (!selectedTimeIsFree)
                    {
                        available = false;
                        break;
                    }
                }

                // Also reject two services in this same booking that overlap one another.
                if (available)
                {
                    for (int i = 0; i < _lines.Rows.Count && available; i++)
                    {
                        TimeSpan firstStart = Db.Get<TimeSpan>(_lines.Rows[i][AppointmentRepository.ColScheduledStart]);
                        TimeSpan firstEnd = Db.Get<TimeSpan>(_lines.Rows[i][AppointmentRepository.ColScheduledEnd]);
                        for (int j = i + 1; j < _lines.Rows.Count; j++)
                        {
                            TimeSpan secondStart = Db.Get<TimeSpan>(_lines.Rows[j][AppointmentRepository.ColScheduledStart]);
                            TimeSpan secondEnd = Db.Get<TimeSpan>(_lines.Rows[j][AppointmentRepository.ColScheduledEnd]);
                            if (firstStart < secondEnd && firstEnd > secondStart)
                            {
                                available = false;
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (available)
            {
                lblSlotInfo.Text = _lines.Rows.Count == 1
                    ? "Service and time are available."
                    : "Selected services and times are available.";
                lblSlotInfo.ForeColor = Theme.Success;
            }
            else
            {
                lblSlotInfo.Text = "Selected time period is unavailable. Choose another available time.";
                lblSlotInfo.ForeColor = Theme.Warning;
            }
        }

        private decimal PaymentAmount()
        {
            decimal amount;
            if (!Validators.TryMoney(txtPayAmount.Text, out amount)) return 0m;
            return amount < 0m ? 0m : amount;
        }

        // ---------------------------------------------------------------- saving

        private void btnSave_Click(object sender, EventArgs e)
        {
            if (!ValidateInput()) return;

            if (RescheduleId > 0)
            {
                SaveReschedule();
                return;
            }

            SaveNewBooking();
        }

        /// <summary>The client, selected services and available schedule are checked before anything is saved.</summary>
        private bool ValidateInput()
        {
            errorProvider1.Clear();
            SyncSelectedGridValuesToLines();

            if (SelectedClientId() <= 0)
            {
                Validators.SetError(errorProvider1, cboClient, "Choose the client.");
                Messages.Warn("Choose the client first.");
                cboClient.Focus();
                return false;
            }

            if (_lines.Rows.Count == 0)
            {
                Messages.Warn("Add at least one service to the appointment.");
                return false;
            }

            // Consent is a treatment prerequisite, not merely an informational warning.
            try
            {
                DataRow client = ClientRepository.GetById(SelectedClientId());
                if (client == null || !string.Equals(Db.Get<string>(client["status"]), "Active", StringComparison.OrdinalIgnoreCase))
                {
                    Messages.Error("The selected client is no longer active. Choose another client.");
                    cboClient.Focus();
                    return false;
                }
                if (!Db.Get<bool>(client["consent_status"]))
                {
                    Messages.Error("The client's signed hard-copy intake/consent form is required before an appointment can be booked.");
                    cboClient.Focus();
                    return false;
                }
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return false;
            }

            foreach (DataRow line in _lines.Rows)
            {
                if (Db.Get<int>(line[AppointmentRepository.ColTotalSessions], 1) < 1)
                {
                    Messages.Error("Sessions must be at least 1 for every selected service.");
                    dgvSelected.Focus();
                    return false;
                }

                if (Db.Get<int>(line[AppointmentRepository.ColTechnicianId]) <= 0)
                {
                    Messages.Error("A qualified staff member must be assigned to every selected service.");
                    dgvSelected.Focus();
                    return false;
                }

                int serviceId = Db.Get<int>(line[AppointmentRepository.ColServiceId]);
                if (AppointmentRepository.ServiceRequiresNurseAssistant(serviceId) &&
                    Db.Get<int>(line[AppointmentRepository.ColAssistantNurseId]) <= 0)
                {
                    Messages.Error("'" + Db.Get<string>(line[AppointmentRepository.ColServiceName]) +
                        "' requires a Nurse to accompany the assigned aesthetician.");
                    dgvSelected.Focus();
                    return false;
                }

                TimeSpan lineStart = Db.Get<TimeSpan>(line[AppointmentRepository.ColScheduledStart]);
                if (lineStart <= TimeSpan.Zero)
                {
                    Messages.Warn("Choose a time for every selected service.");
                    dgvSelected.Focus();
                    return false;
                }

                UpdateLineSchedule(line);
                TimeSpan lineEnd = Db.Get<TimeSpan>(line[AppointmentRepository.ColScheduledEnd]);
                bool massage = IsMassageLine(line);
                TimeSpan opens = massage ? AppointmentRepository.MassageOpening : AppointmentRepository.AestheticOpening;
                TimeSpan closes = massage ? AppointmentRepository.MassageClosing : AppointmentRepository.AestheticClosing;

                if (lineStart < opens || lineEnd > closes)
                {
                    Messages.Warn("'" + Db.Get<string>(line[AppointmentRepository.ColServiceName]) +
                        "' must be scheduled between " + Clock(opens) + " and " + Clock(closes) + ".");
                    dgvSelected.Focus();
                    return false;
                }

                if (dtpDate.Value.Date == DateTime.Today && lineStart <= DateTime.Now.TimeOfDay)
                {
                    Messages.Warn("For today, every selected service must start after the current time.");
                    dgvSelected.Focus();
                    return false;
                }
            }

            ApplyServiceSchedulesToLines();
            return true;
        }

        private void SaveNewBooking()
        {
            DataTable bookingLines = BuildBookingLinesSnapshot();
            List<string> problems;

            TimeSpan bookingStart = TimeSpan.Zero;
            foreach (DataRow line in bookingLines.Rows)
            {
                TimeSpan lineStart = Db.Get<TimeSpan>(line[AppointmentRepository.ColScheduledStart]);
                if (lineStart > TimeSpan.Zero && (bookingStart <= TimeSpan.Zero || lineStart < bookingStart))
                    bookingStart = lineStart;
            }
            if (bookingStart <= TimeSpan.Zero) bookingStart = SelectedStartTime();

            try
            {
                problems = AppointmentRepository.ValidateBooking(0, SelectedClientId(), dtpDate.Value.Date,
                    bookingStart, SelectedSource(), bookingLines, SelectedPromoId(), 0m, string.Empty, string.Empty, false);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (problems.Count > 0)
            {
                // All the problems are shown at once, so the user can fix them in one go.
                Messages.Warn(string.Join(Environment.NewLine + Environment.NewLine, problems.ToArray()));
                return;
            }

            decimal initialPayment;
            decimal cashTendered;
            string paymentMethod;
            string paymentReference;
            bool paymentVerified;
            if (!CollectRequiredInitialPayment(out initialPayment, out paymentMethod,
                    out paymentReference, out paymentVerified, out cashTendered))
            {
                return;
            }

            int appointmentId;
            try
            {
                int paymentReceivedBy = SelectedInitialPaymentHandlerId();
                if (paymentReceivedBy <= 0)
                {
                    Messages.Warn("Choose the staff member who received/processed the initial payment.");
                    return;
                }
                appointmentId = AppointmentRepository.Create(SelectedClientId(), Session.UserId,
                    dtpDate.Value.Date, bookingStart, SelectedSource(), txtNotes.Text, bookingLines,
                    SelectedPromoId(), initialPayment, paymentMethod, paymentReference, paymentVerified, paymentReceivedBy);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            SavedAppointmentId = appointmentId;
            SavedAppointmentDate = dtpDate.Value.Date;

            decimal totalAmount = _subtotal - _discount;
            if (totalAmount < 0m) totalAmount = 0m;
            decimal remaining = Math.Max(0m, totalAmount - initialPayment);
            decimal change = string.Equals(paymentMethod, "Cash", StringComparison.OrdinalIgnoreCase)
                && cashTendered > initialPayment ? cashTendered - initialPayment : 0m;
            string bookedMessage = "Appointment #" + appointmentId + " was booked. Payment recorded: " + Money(initialPayment) + ".";
            bookedMessage += remaining > 0m ? " Amount due: " + Money(remaining) + "." : " The bill is fully paid.";
            if (change > 0m) bookedMessage += " Change: " + Money(change) + ".";
            if (AppointmentRepository.HasMultipleSessionTreatment(bookingLines))
                bookedMessage += " Remaining sessions were automatically scheduled weekly at the same time.";
            Messages.Info(bookedMessage);

            if (!EmbeddedMode) DialogResult = DialogResult.OK;
            Close();
        }

        private void SaveReschedule()
        {
            DataRow appointment;
            try
            {
                appointment = AppointmentRepository.GetById(RescheduleId);
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
                return;
            }

            if (appointment == null)
            {
                Messages.Warn("This appointment no longer exists.");
                return;
            }

            DateTime appointmentDate = Db.Get<DateTime>(appointment["appointment_date"]);
            string reason = string.Empty;

            // Inside the 3-day window an Admin must give a reason. The user is warned first, so the
            // prompt does not appear out of nowhere.
            int daysAway;
            if (AppointmentRepository.IsInsideNoticeWindow(appointmentDate, out daysAway) && Session.IsAdmin)
            {
                Messages.Warn("This appointment is less than " + AppointmentRepository.NoticeDays +
                    " days away, so a reason is required for the reschedule.");

                if (!AskReason(this, "Reason for rescheduling (required)", out reason)) return;
            }

            try
            {
                ApplyServiceSchedulesToLines();
                AppointmentRepository.Reschedule(RescheduleId, dtpDate.Value.Date,
                    SelectedStartTime(), reason, _lines);
            }
            catch (Exception ex)
            {
                // Reschedule spells out the rule it could not apply, so the user gets that sentence
                // instead of a database error.
                Messages.Warn(ex.Message);
                return;
            }

            SavedAppointmentId = RescheduleId;
            SavedAppointmentDate = dtpDate.Value.Date;

            Messages.Info("Appointment #" + RescheduleId + " moved to " +
                dtpDate.Value.ToString("MMM dd, yyyy") + " at " + Clock(SelectedStartTime()) + ".");

            DialogResult = DialogResult.OK;
            Close();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            if (!EmbeddedMode) DialogResult = DialogResult.Cancel;
            Close();
        }

        // ---------------------------------------------------------------- the reason prompt

        /// <summary>
        /// A small modal that asks for a reason (used by the cancel and the reschedule inside the
        /// 3-day window). It is built in code because it is a throwaway dialog with one box.
        /// Returns false when the user closes it without confirming.
        /// </summary>
        public static bool AskReason(IWin32Window owner, string heading, out string reason)
        {
            reason = string.Empty;

            using (Form dialog = new Form())
            {
                dialog.Text = "Little Erese's";
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.ClientSize = new Size(460, 220);
                dialog.MinimizeBox = false;
                dialog.MaximizeBox = false;
                dialog.BackColor = Theme.AppBack;

                Label label = new Label();
                label.Text = heading;
                label.Font = Theme.BoldFont;
                label.ForeColor = Theme.TextDark;
                label.Location = new Point(16, 16);
                label.Size = new Size(428, 40);
                dialog.Controls.Add(label);

                TextBox box = new TextBox();
                box.Multiline = true;
                box.ScrollBars = ScrollBars.Vertical;
                box.Font = Theme.BodyFont;
                box.Location = new Point(16, 62);
                box.Size = new Size(428, 96);
                dialog.Controls.Add(box);

                Button ok = new Button();
                ok.Text = "OK";
                ok.Size = new Size(96, 32);
                ok.Location = new Point(248, 172);
                Theme.StylePrimaryButton(ok);
                ok.DialogResult = DialogResult.OK;
                dialog.Controls.Add(ok);

                Button cancel = new Button();
                cancel.Text = "Cancel";
                cancel.Size = new Size(96, 32);
                cancel.Location = new Point(348, 172);
                Theme.StyleSecondaryButton(cancel);
                cancel.DialogResult = DialogResult.Cancel;
                dialog.Controls.Add(cancel);

                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                box.Focus();

                if (dialog.ShowDialog(owner) != DialogResult.OK) return false;

                reason = box.Text;
                return true;
            }
        }

        // ---------------------------------------------------------------- small helpers

        /// <summary>A time column read back safely whatever the provider hands over.</summary>
        private static TimeSpan ReadTime(object value)
        {
            if (value == null || value == DBNull.Value) return TimeSpan.Zero;
            if (value is TimeSpan) return (TimeSpan)value;
            if (value is DateTime) return ((DateTime)value).TimeOfDay;

            TimeSpan parsed;
            if (TimeSpan.TryParse(value.ToString(), out parsed)) return parsed;
            return TimeSpan.Zero;
        }

        /// <summary>"10:00 AM" for a time value, so every line reads the same way.</summary>
        private static string Clock(TimeSpan value)
        {
            return DateTime.Today.Add(value).ToString("h:mm tt");
        }

        /// <summary>Money in the project format: peso sign + #,##0.00.</summary>
        private static string Money(decimal amount)
        {
            return amount.ToString(MoneyFormat);
        }
    }
}
