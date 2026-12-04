using System;
using System.Data;
using System.Data.SqlClient;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Controls
{
    /// <summary>
    /// Establishment master records and appointment policies. Backups are not file maintenance;
    /// the standalone Backup / Restore sidebar module owns them.
    /// </summary>
    public sealed class ucMasterData : UserControl
    {
        private readonly DataGridView categories;
        private readonly DataGridView specializations;
        private readonly TextBox categoryName;
        private readonly TextBox specializationName;
        private readonly ComboBox rooms;
        private readonly ComboBox categorySpecialty;
        private readonly NumericUpDown graceMinutes;
        private readonly TextBox newRoomName;
        private readonly NumericUpDown newRoomCapacity;
        private readonly DataGridView roomList;
        private readonly Label roomNameValue;
        private readonly Label roomCapacityValue;
        private readonly Label roomStatusValue;
        private Label categoryOverviewName, categoryOverviewSpecialty, categoryOverviewRooms, categoryOverviewStatus;
        private Label specializationOverviewName, specializationOverviewStatus;
        private Label assignmentOverviewRoom, assignmentOverviewCount, assignmentOverviewAllowed;
        private readonly ComboBox roomServicePicker;
        private readonly CheckedListBox roomServiceChoices;
        // Current checked state is captured to update only changed services in the selected room.
        private readonly Button saveServiceRoomsButton;
        private readonly Label roomAssignmentHint;
        private int selectedCategoryId;
        private DataTable categoryCatalog;
        private DataTable specializationCatalog;
        private TextBox categorySearch;
        private ComboBox categoryStatus;
        private TextBox specializationSearch;
        private ComboBox specializationStatus;
        private Action<int> selectMaintenanceTab;

        public void SelectSection(string section)
        {
            if (selectMaintenanceTab == null) return;
            if (string.Equals(section, "StaffManagement", StringComparison.OrdinalIgnoreCase)) selectMaintenanceTab(0);
            else if (string.Equals(section, "Services", StringComparison.OrdinalIgnoreCase)) selectMaintenanceTab(2);
            else if (string.Equals(section, "Promotions", StringComparison.OrdinalIgnoreCase)) selectMaintenanceTab(4);
        }

        private Button addCategoryButton;
        private Button editCategoryButton;
        private Button toggleSpecialtyButton;
        private Button toggleRoomButton;

        public ucMasterData()
        {
            BackColor = Theme.AppBack;
            Padding = new Padding(15, 10, 15, 13);

            // MainForm already labels this page "File Maintenance". Avoid the duplicate
            // heading and present one editable master-data section at a time.
            TableLayoutPanel shell = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                Margin = Padding.Empty, Padding = Padding.Empty
            };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 53F));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(shell);

            FlowLayoutPanel tabs = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.Surface,
                Margin = Padding.Empty,
                Padding = new Padding(10, 7, 0, 6)
            };
            shell.Controls.Add(tabs, 0, 0);
            Button staffTab = MaintenanceTabButton("Staff Accounts", 142);
            Button servicesTab = MaintenanceTabButton("Services", 120);
            Button promotionsTab = MaintenanceTabButton("Promos", 130);
            Button categoriesTab = MaintenanceTabButton("Service Categories", 174);
            Button specialtiesTab = MaintenanceTabButton("Staff Specializations", 205);
            Button rulesTab = MaintenanceTabButton("Scheduling Rules", 185);
            Button roomsTab = MaintenanceTabButton("Treatment Rooms", 170);
            Button serviceRoomsTab = MaintenanceTabButton("Service Room Assignments", 205);
            Button[] tabButtons = { staffTab, specialtiesTab, servicesTab, categoriesTab,
                promotionsTab, roomsTab, serviceRoomsTab, rulesTab };
            foreach (Button button in tabButtons) tabs.Controls.Add(button);

            Panel content = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Surface,
                Margin = new Padding(0, 9, 0, 0),
                Padding = Padding.Empty
            };
            shell.Controls.Add(content, 0, 1);

            Panel servicesPage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
            Panel promotionsPage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
            Panel staffPage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(1) };
            // Match the fine one-pixel frame used by the other File Maintenance tabs.
            staffPage.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen border = new Pen(Theme.Border))
                    e.Graphics.DrawRectangle(border, 0, 0,
                        Math.Max(0, staffPage.ClientSize.Width - 1),
                        Math.Max(0, staffPage.ClientSize.Height - 1));
            };
            ucServices servicesEditor = new ucServices { Dock = DockStyle.Fill };
            ucPromotions promotionsEditor = new ucPromotions { Dock = DockStyle.Fill };
            ucStaffManagement staffEditor = new ucStaffManagement { Dock = DockStyle.Fill };
            servicesPage.Controls.Add(servicesEditor);
            promotionsPage.Controls.Add(promotionsEditor);
            promotionsPage.Controls.Add(PromoLimitsBar());
            staffPage.Controls.Add(staffEditor);
            content.Controls.Add(staffPage);
            content.Controls.Add(servicesPage);
            content.Controls.Add(promotionsPage);

            Panel categoryBody;
            Panel categoryCard = SectionCard("01  /  Service Categories",
                "Add categories and assign a qualified staff type and compatible room.", out categoryBody);
            categoryCard.Margin = Padding.Empty;
            content.Controls.Add(categoryCard);

            TableLayoutPanel categoryForm = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 3, RowCount = 3, Padding = new Padding(2) };
            categoryForm.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
            categoryForm.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
            categoryForm.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
            categoryForm.RowStyles.Add(new RowStyle(SizeType.Absolute, 25F));
            categoryForm.RowStyles.Add(new RowStyle(SizeType.Absolute, 37F));
            categoryForm.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));
            categoryForm.Controls.Add(FieldLabel("Category name *"), 0, 0);
            categoryForm.Controls.Add(FieldLabel("Compatible room *"), 1, 0);
            categoryForm.Controls.Add(FieldLabel("Required specialization *"), 2, 0);
            categoryName = new TextBox { Dock = DockStyle.Fill, MaxLength = 100,
                Font = new Font("Segoe UI", 10F), Margin = new Padding(0, 2, 10, 3) };
            rooms = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 9.5F), Margin = new Padding(0, 2, 10, 3) };
            categorySpecialty = new ComboBox { Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9.5F),
                Margin = new Padding(0, 2, 0, 3) };
            categoryForm.Controls.Add(categoryName, 0, 1);
            categoryForm.Controls.Add(rooms, 1, 1);
            categoryForm.Controls.Add(categorySpecialty, 2, 1);

            categories = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true,
                AutoGenerateColumns = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                Margin = Padding.Empty };
            Theme.StyleGrid(categories);
            categories.SelectionChanged += delegate { ShowSelectedCategory(); };

            // Categories share the same right-side inspector as the other master records.
            MaintenanceOverview categoryOverview = new MaintenanceOverview("Category Overview",
                "Select a category to view its eligibility and room configuration.");
            // Keep the editor detached until Add or Edit opens its own dialog.
            // The overview must contain information only.
            categoryOverviewName = categoryOverview.AddValue("Category");
            categoryOverviewSpecialty = categoryOverview.AddValue("Required Specialization");
            categoryOverviewRooms = categoryOverview.AddValue("Compatible Rooms");
            categoryOverviewStatus = categoryOverview.AddValue("Status");
            editCategoryButton = categoryOverview.AddAction("Edit Category", delegate
            {
                if (selectedCategoryId <= 0) { Messages.Warn("Select a category first."); return; }
                if (!OpenEditorDialog(categoryForm, "Edit Service Category", "Save Changes",
                    delegate { return UpdateCategory(); }))
                    ShowSelectedCategory(); // discard unsaved field changes on Cancel
            }, false);
            editCategoryButton.Width = 145;
            editCategoryButton.Enabled = false;
            addCategoryButton = ActionButton("+ Add Category", true);
            addCategoryButton.Width = 146;
            addCategoryButton.Click += delegate
            {
                ClearCategoryForm();
                OpenEditorDialog(categoryForm, "Add Service Category", "Add Category",
                    delegate { return AddCategory(); });
            };
            categoryOverview.HideActionRow();
            categorySearch = new TextBox { Width = 205, Font = new Font("Segoe UI", 10F) };
            categoryStatus = new ComboBox { Width = 143, DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 9.5F) };
            categoryStatus.Items.AddRange(new object[] { "All", "Available", "Unavailable" });
            categoryStatus.SelectedIndex = 0;
            categorySearch.TextChanged += delegate { ApplyCategoryFilter(); };
            categoryStatus.SelectedIndexChanged += delegate { ApplyCategoryFilter(); };
            categoryBody.Controls.Add(WithCreationToolbar(
                MaintenanceOverview.TwoPane(MaintenanceOverview.ListWithFooter(categories), categoryOverview, 56F),
                FilterToolbar(categorySearch, categoryStatus), addCategoryButton, editCategoryButton));

            Panel specializationBody;
            Panel specializationCard = SectionCard("02  /  Staff Specializations",
                "Add qualifications available for future staff and services.", out specializationBody);
            // Match the Staff Accounts shell exactly: 1px outer border, 5px inner
            // left/right inset, 55px toolbar, and the same 56/44 list split.
            specializationCard.Padding = new Padding(1);
            specializationBody.Padding = new Padding(5, 0, 5, 9);
            specializationCard.Margin = Padding.Empty;
            content.Controls.Add(specializationCard);
            TableLayoutPanel specialtyForm = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 2 };
            specialtyForm.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            specialtyForm.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            specialtyForm.RowStyles.Add(new RowStyle(SizeType.Absolute, 20F));
            specialtyForm.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            specialtyForm.Controls.Add(FieldLabel("New specialization *"), 0, 0);
            specializationName = new TextBox { Dock = DockStyle.Fill, MaxLength = 30,
                Margin = new Padding(0, 3, 8, 0), Font = new Font("Segoe UI", 9.5F) };
            Button addSpecialty = ActionButton("+ Add Specialization", true);
            addSpecialty.Width = 176;
            addSpecialty.Click += delegate
            {
                specializationName.Clear();
                OpenEditorDialog(specialtyForm, "Add Staff Specialization", "Add Specialization",
                    delegate { return AddSpecialization(); });
            };
            specialtyForm.Controls.Add(specializationName, 0, 1);
            specialtyForm.SetColumnSpan(specializationName, 2);
            specializations = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true,
                AutoGenerateColumns = true, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, Margin = Padding.Empty };
            Theme.StyleGrid(specializations);
            specializations.RowHeadersVisible = false;
            specializations.MultiSelect = false;
            specializations.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            specializations.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            specializations.SelectionChanged += delegate { UpdateSpecializationAction(); };
            MaintenanceOverview specialtyOverview = new MaintenanceOverview("Specialization Overview",
                "Select a qualification to view its status or manage availability.");
            // Add is handled in a dialog; keep the overview read-only.
            specializationOverviewName = specialtyOverview.AddValue("Specialization");
            specializationOverviewStatus = specialtyOverview.AddValue("Availability");
            specialtyOverview.AddValue("Assignment").Text = "Used by staff and service categories";
            toggleSpecialtyButton = specialtyOverview.AddAction("Deactivate", delegate { ToggleSpecialization(); }, false);
            toggleSpecialtyButton.Width = 145;
            toggleSpecialtyButton.Enabled = false;
            specialtyOverview.HideActionRow();
            specializationSearch = new TextBox { Width = 205, Font = new Font("Segoe UI", 10F) };
            specializationStatus = new ComboBox { Width = 143, DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 9.5F) };
            specializationStatus.Items.AddRange(new object[] { "All", "Active", "Inactive" });
            specializationStatus.SelectedIndex = 0;
            specializationSearch.TextChanged += delegate { ApplySpecializationFilter(); };
            specializationStatus.SelectedIndexChanged += delegate { ApplySpecializationFilter(); };
            specializationBody.Controls.Add(WithCreationToolbar(
                MaintenanceOverview.TwoPane(MaintenanceOverview.ListWithFooter(specializations), specialtyOverview, 56F),
                FilterToolbar(specializationSearch, specializationStatus), addSpecialty, toggleSpecialtyButton));

            Panel policyBody;
            Panel policyCard = SectionCard("Scheduling Rules",
                "Late-arrival protection and operating-hour reminders.", out policyBody);
            policyCard.Margin = Padding.Empty;
            content.Controls.Add(policyCard);

            // Short, purposeful settings cards instead of a giant sheet of guidance.
            TableLayoutPanel policyLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Top, Height = 357,
                ColumnCount = 2, RowCount = 2,
                Margin = Padding.Empty, Padding = new Padding(5, 5, 5, 0),
                BackColor = Theme.Surface
            };
            policyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53F));
            policyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47F));
            policyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 221F));
            policyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 124F));
            policyBody.Controls.Add(policyLayout);

            Panel graceBody;
            Panel graceCard = SettingsCard("Late-arrival grace period", out graceBody);
            graceCard.Margin = new Padding(0, 0, 8, 10);
            policyLayout.Controls.Add(graceCard, 0, 0);
            TableLayoutPanel graceLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                Padding = new Padding(0), Margin = Padding.Empty
            };
            graceLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 33F));
            graceLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55F));
            graceLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            graceBody.Controls.Add(graceLayout);
            graceLayout.Controls.Add(Info("Keep a confirmed reservation protected for:"), 0, 0);
            FlowLayoutPanel graceEditor = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty
            };
            graceMinutes = new NumericUpDown
            {
                Minimum = 0, Maximum = 120, Width = 83, Height = 33,
                Value = 15, Font = new Font("Segoe UI", 11F),
                Margin = new Padding(0, 5, 9, 0)
            };
            Label minutesCaption = new Label
            {
                Text = "minutes", AutoSize = true, ForeColor = Theme.TextDark,
                Font = new Font("Segoe UI", 10F), Margin = new Padding(0, 11, 16, 0)
            };
            Button saveGrace = ActionButton("Save Rule", true);
            saveGrace.Width = 127;
            saveGrace.Height = 35;
            saveGrace.Margin = new Padding(0, 4, 0, 0);
            graceEditor.Controls.Add(graceMinutes);
            graceEditor.Controls.Add(minutesCaption);
            // Save Rule is placed in the uniform top-right toolbar.
            graceLayout.Controls.Add(graceEditor, 0, 1);
            graceLayout.Controls.Add(Info("Only an administrator can release a late reservation, with a documented reason."), 0, 2);
            saveGrace.Click += delegate
            {
                try
                {
                    ServiceOperationsRepository.SetGraceMinutes((int)graceMinutes.Value);
                    Messages.Info("Late-arrival grace period updated.");
                }
                catch (Exception ex) { Messages.DbError(ex); }
            };
            policyBody.Controls.Remove(policyLayout);
            policyLayout.Dock = DockStyle.Fill;
            policyBody.Controls.Add(WithCreationToolbar(policyLayout, saveGrace));

            Panel hoursBody;
            Panel hoursCard = SettingsCard("Service closing times", out hoursBody);
            hoursCard.Margin = new Padding(8, 0, 0, 10);
            policyLayout.Controls.Add(hoursCard, 1, 0);
            TableLayoutPanel hoursLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2,
                Margin = Padding.Empty, Padding = Padding.Empty
            };
            hoursLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            hoursLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            hoursLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 83F));
            hoursLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            hoursBody.Controls.Add(hoursLayout);
            hoursLayout.Controls.Add(ClosingTimeTile("AESTHETICS", "8:00 PM"), 0, 0);
            hoursLayout.Controls.Add(ClosingTimeTile("MASSAGE", "10:00 PM"), 1, 0);
            Label hoursNote = Info("Every service must finish within its applicable closing time.");
            hoursNote.Margin = new Padding(4, 8, 4, 0);
            hoursLayout.Controls.Add(hoursNote, 0, 1);
            hoursLayout.SetColumnSpan(hoursNote, 2);

            Panel priorityBody;
            Panel priorityCard = SettingsCard("Fair scheduling", out priorityBody);
            priorityCard.Margin = new Padding(0, 0, 0, 0);
            policyLayout.Controls.Add(priorityCard, 0, 1);
            policyLayout.SetColumnSpan(priorityCard, 2);
            Label priorityText = Info("Confirmed bookings keep their slot during the grace period. Afterward, an administrator may release a late reservation with a reason. Available slots are offered to eligible walk-ins in arrival order.");
            priorityText.Padding = new Padding(0, 2, 0, 0);
            priorityBody.Controls.Add(priorityText);

            Panel roomBody;
            Panel roomCard = SectionCard("04  /  Treatment Rooms",
                "Maintain the room list on the left and use the overview on the right for quick edits.", out roomBody);
            roomCard.Margin = Padding.Empty;
            content.Controls.Add(roomCard);
            // Percentage columns remain valid at different window sizes and DPI settings.
            // A hard-coded SplitterDistance can throw before the control has been sized.
            TableLayoutPanel roomSplit = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                BackColor = Theme.Surface, Margin = Padding.Empty, Padding = Padding.Empty
            };
            roomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56F));
            roomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));
            roomBody.Controls.Add(roomSplit);

            Panel roomListPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(0, 0, 7, 0) };
            roomSplit.Controls.Add(MaintenanceOverview.ListWithFooter(roomListPanel), 0, 0);
            roomList = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true,
                AutoGenerateColumns = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                RowHeadersVisible = false, Margin = Padding.Empty };
            Theme.StyleGrid(roomList);
            roomList.MultiSelect = false;
            roomList.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            roomList.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            roomList.SelectionChanged += delegate { UpdateRoomAction(); };
            roomListPanel.Controls.Add(roomList);

            MaintenanceOverview roomOverview = new MaintenanceOverview("Treatment Room",
                "Select a room on the left, or create a new one below.");
            roomOverview.Margin = new Padding(7, 0, 0, 0);
            roomSplit.Controls.Add(roomOverview, 1, 0);

            // Compact room creation fields appear above the read-only selection cards.
            TableLayoutPanel roomEditor = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2,
                Padding = new Padding(13, 8, 13, 3), Margin = Padding.Empty,
                BackColor = Theme.Surface
            };
            roomEditor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68F));
            roomEditor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
            roomEditor.RowStyles.Add(new RowStyle(SizeType.Absolute, 27F));
            roomEditor.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            roomEditor.Controls.Add(FieldLabel("New room name *"), 0, 0);
            roomEditor.Controls.Add(FieldLabel("Capacity *"), 1, 0);
            newRoomName = new TextBox
            {
                Dock = DockStyle.Fill, MaxLength = 100,
                Font = new Font("Segoe UI", 9.5F), Margin = new Padding(0, 3, 10, 5)
            };
            newRoomCapacity = new NumericUpDown
            {
                Dock = DockStyle.Left, Minimum = 1, Maximum = 50, Value = 1,
                Width = 97, Font = new Font("Segoe UI", 10F),
                Margin = new Padding(0, 3, 0, 5)
            };
            roomEditor.Controls.Add(newRoomName, 0, 1);
            roomEditor.Controls.Add(newRoomCapacity, 1, 1);
            // Room creation uses a separate dialog; only selected room values appear here.

            Button addRoom = ActionButton("+ Add Room", true);
            addRoom.Width = 128;
            addRoom.Click += delegate
            {
                newRoomName.Clear();
                newRoomCapacity.Value = 1;
                OpenEditorDialog(roomEditor, "Add Treatment Room", "Add Room",
                    delegate { return AddRoom(); });
            };
            toggleRoomButton = roomOverview.AddAction("Deactivate", delegate { ToggleRoom(); }, false);
            toggleRoomButton.Width = 140;
            toggleRoomButton.Enabled = false;

            roomNameValue = roomOverview.AddValue("Room");
            roomCapacityValue = roomOverview.AddValue("Capacity");
            roomStatusValue = roomOverview.AddValue("Availability");
            roomOverview.AddValue("Scheduling").Text = "Uses assigned services";
            roomOverview.HideActionRow();
            roomBody.Controls.Remove(roomSplit);
            roomBody.Controls.Add(WithCreationToolbar(roomSplit, addRoom, toggleRoomButton));

            // Service-level restrictions are optional; without a restriction a service
            // inherits ALL compatible rooms from its category.
            Panel assignmentBody;
            Panel assignmentCard = SectionCard("05 / Service Room Assignments",
                "Choose a room, then select the services it may perform.", out assignmentBody);
            assignmentCard.Margin = Padding.Empty;
            content.Controls.Add(assignmentCard);
            TableLayoutPanel assignmentLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
                Padding = new Padding(10, 6, 10, 10)
            };
            assignmentLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            assignmentLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
            assignmentLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            assignmentLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            assignmentBody.Controls.Add(assignmentLayout);
            assignmentLayout.Controls.Add(Info("1. Select a room.  2. Check the services allowed in that room."), 0, 0);
            roomServicePicker = new ComboBox
            {
                Dock = DockStyle.Top, Height = 34, DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 10F), Margin = new Padding(0, 4, 0, 7)
            };
            assignmentLayout.Controls.Add(roomServicePicker, 0, 1);
            roomAssignmentHint = Info("Services compatible with this room are listed below.");
            assignmentLayout.Controls.Add(roomAssignmentHint, 0, 2);
            roomServiceChoices = new CheckedListBox
            {
                Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10F), BackColor = Theme.Surface,
                Margin = new Padding(0, 0, 0, 5), IntegralHeight = false
            };
            assignmentLayout.Controls.Add(roomServiceChoices, 0, 3);
            roomServicePicker.SelectedIndexChanged += delegate { LoadRoomServiceChoices(); };
            roomServiceChoices.Enabled = false;

            assignmentLayout.Controls.Remove(roomServiceChoices);
            assignmentLayout.Controls.Remove(roomServicePicker);
            assignmentLayout.Controls.Remove(roomAssignmentHint);
            assignmentBody.Controls.Remove(assignmentLayout);
            assignmentLayout.Dispose();
            // Separate the room picker from the service checklist with a distinct
            // bordered selection card; no overlapping docked controls.
            TableLayoutPanel servicesList = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, BackColor = Theme.Surface,
                ColumnCount = 1, RowCount = 3, Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            servicesList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            servicesList.RowStyles.Add(new RowStyle(SizeType.Absolute, 43F));
            servicesList.RowStyles.Add(new RowStyle(SizeType.Absolute, 86F));
            servicesList.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Label servicesHeader = new Label
            {
                Dock = DockStyle.Fill,
                Text = "Services compatible with the selected room",
                ForeColor = Color.FromArgb(255, 250, 240),
                BackColor = Theme.PrimaryDark,
                Font = new Font("Segoe UI Semibold", 10F),
                Padding = new Padding(12, 0, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = Padding.Empty
            };
            servicesList.Controls.Add(servicesHeader, 0, 0);

            TableLayoutPanel roomPickerCard = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, BackColor = Theme.AppBack,
                BorderStyle = BorderStyle.FixedSingle,
                ColumnCount = 1, RowCount = 2,
                Margin = new Padding(12, 8, 12, 8),
                Padding = new Padding(10, 5, 10, 6)
            };
            roomPickerCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            roomPickerCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            roomPickerCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Label roomPickerLabel = new Label
            {
                Text = "Select treatment room", Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 9.5F),
                ForeColor = Theme.TextDark, TextAlign = ContentAlignment.MiddleLeft,
                Margin = Padding.Empty
            };
            roomPickerCard.Controls.Add(roomPickerLabel, 0, 0);
            roomServicePicker.Dock = DockStyle.Fill;
            roomServicePicker.Margin = Padding.Empty;
            roomServicePicker.Font = new Font("Segoe UI", 10F);
            roomServicePicker.BackColor = Theme.InputBack;
            roomServicePicker.FlatStyle = FlatStyle.Standard;
            roomPickerCard.Controls.Add(roomServicePicker, 0, 1);
            servicesList.Controls.Add(roomPickerCard, 0, 1);
            roomServiceChoices.Dock = DockStyle.Fill;
            roomServiceChoices.Margin = new Padding(0, 6, 0, 0);
            roomServiceChoices.BackColor = Theme.Surface;
            servicesList.Controls.Add(roomServiceChoices, 0, 2);

            MaintenanceOverview assignmentOverview = new MaintenanceOverview("Room Service Overview",
                "Select a room, then choose the services available there.");
            saveServiceRoomsButton = assignmentOverview.AddAction("Save Room Services",
                delegate { SaveRoomServiceAssignments(); }, true);
            saveServiceRoomsButton.Width = 190;
            saveServiceRoomsButton.Enabled = false;
            assignmentOverviewRoom = assignmentOverview.AddValue("Selected Room");
            assignmentOverviewCount = assignmentOverview.AddValue("Compatible Services");
            assignmentOverviewAllowed = assignmentOverview.AddValue("Allowed Services");
            assignmentOverview.AddValue("Scheduling Safeguard").Text = "Existing bookings stay protected";
            assignmentOverview.HideActionRow();
            assignmentBody.Controls.Add(WithCreationToolbar(
                MaintenanceOverview.TwoPane(MaintenanceOverview.ListWithFooter(servicesList), assignmentOverview, 56F), saveServiceRoomsButton));
            roomServiceChoices.ItemCheck += delegate(object sender, ItemCheckEventArgs e)
            {
                // ItemCheck fires before the collection updates; update the read-only count
                // after WinForms finishes the check/uncheck interaction.
                if (IsHandleCreated) BeginInvoke((MethodInvoker)delegate { UpdateAssignmentOverview(); });
            };
            UpdateAssignmentOverview();

            Panel[] pages = { staffPage, specializationCard, servicesPage, categoryCard,
                promotionsPage, roomCard, assignmentCard, policyCard };
            Action<int> showTab = delegate(int index)
            {
                for (int i = 0; i < pages.Length; i++)
                {
                    pages[i].Visible = i == index;
                    if (i == index) pages[i].BringToFront();
                    if (i == index) Theme.StylePrimaryButton(tabButtons[i]);
                    else Theme.StyleSecondaryButton(tabButtons[i]);
                }
            };
            selectMaintenanceTab = showTab;
            for (int i = 0; i < tabButtons.Length; i++)
            {
                int selected = i;
                tabButtons[i].Click += delegate { showTab(selected); };
            }
            showTab(0);

            Load += delegate
            {
                if (!Session.IsAdmin) { Enabled = false; return; }
                try
                {
                    RefreshLists();
                    graceMinutes.Value = Math.Min(graceMinutes.Maximum,
                        (decimal)ServiceOperationsRepository.GraceMinutes());
                    int[] minPercent, maxPercent;
                    PromotionRepository.GetDiscountLimits(out minPercent, out maxPercent);
                    for (int n = 1; n <= PromotionRepository.MaxServicesPerPromo; n++)
                    {
                        promoMinPercent[n].Value = Math.Max(promoMinPercent[n].Minimum, Math.Min(promoMinPercent[n].Maximum, minPercent[n]));
                        promoMaxPercent[n].Value = Math.Max(promoMaxPercent[n].Minimum, Math.Min(promoMaxPercent[n].Maximum, maxPercent[n]));
                    }
                }
                catch (Exception ex) { Messages.DbError(ex); }
            };
        }

        // All maintenance tabs use one top-right toolbar. Action controls retain their
        // existing handlers, permissions and selection state when reparented here.
        // Keep Search and Status at the same height as other File Maintenance filters.
        private static Control FilterToolbar(TextBox search, ComboBox status)
        {
            // Shared fixed coordinates eliminate layout jumps between tabs.
            Panel filters = new Panel
            {
                Dock = DockStyle.Left, Width = 560, Height = 55,
                BackColor = Theme.Surface, Margin = Padding.Empty
            };
            Label searchCaption = new Label
            {
                Text = "Search", AutoSize = false, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9.5F), ForeColor = Theme.TextDark
            };
            Label statusCaption = new Label
            {
                Text = "Status", AutoSize = false, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9.5F), ForeColor = Theme.TextDark
            };
            searchCaption.SetBounds(15, 13, 55, 29);
            search.AutoSize = false;
            search.SetBounds(73, 13, 245, 29);
            search.BackColor = Theme.InputBack;
            search.BorderStyle = BorderStyle.FixedSingle;
            statusCaption.SetBounds(333, 13, 55, 29);
            status.SetBounds(391, 14, 118, 27);
            filters.Controls.Add(searchCaption);
            filters.Controls.Add(search);
            filters.Controls.Add(statusCaption);
            filters.Controls.Add(status);
            return filters;
        }

        private static TableLayoutPanel WithCreationToolbar(Control workspace,
            Control filters, params Button[] actions)
        {
            TableLayoutPanel wrapper = WithCreationToolbar(workspace, actions);
            Panel bar = wrapper.GetControlFromPosition(0, 0) as Panel;
            if (bar != null && filters != null)
            {
                bar.Controls.Add(filters);
                filters.BringToFront();
            }
            return wrapper;
        }

        // Add/Edit use a modal editor: the selected-record overview never becomes a form.
        private bool OpenEditorDialog(Control editor, string title, string actionText, Func<bool> save)
        {
            if (!Session.IsAdmin) { Messages.Warn("Administrator access is required."); return false; }
            using (Form dialog = new Form())
            {
                dialog.Text = title;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MaximizeBox = false;
                dialog.MinimizeBox = false;
                dialog.ShowInTaskbar = false;
                dialog.ClientSize = new Size(title.IndexOf("Category", StringComparison.OrdinalIgnoreCase) >= 0 ? 700 : 550, 225);
                dialog.BackColor = Theme.Surface;
                dialog.Padding = new Padding(18, 16, 18, 12);
                Label heading = new Label
                {
                    Text = title, Dock = DockStyle.Top, Height = 43,
                    Font = new Font("Segoe UI Semibold", 15F),
                    ForeColor = Theme.PrimaryDark
                };
                Panel buttons = new Panel { Dock = DockStyle.Bottom, Height = 54 };
                FlowLayoutPanel actions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Right, AutoSize = true,
                    FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
                    Padding = new Padding(0, 7, 0, 0)
                };
                Button cancel = ActionButton("Cancel", false);
                Button commit = ActionButton(actionText, true);
                cancel.Width = 115; commit.Width = 145;
                cancel.Click += delegate { dialog.Close(); };
                commit.Click += delegate
                {
                    if (save != null && save())
                    {
                        dialog.DialogResult = DialogResult.OK;
                        dialog.Close();
                    }
                };
                actions.Controls.Add(cancel);
                actions.Controls.Add(commit);
                buttons.Controls.Add(actions);
                editor.Dock = DockStyle.Fill;
                editor.Margin = Padding.Empty;
                dialog.Controls.Add(editor);
                dialog.Controls.Add(buttons);
                dialog.Controls.Add(heading);
                Theme.StyleInputs(dialog);
                dialog.Shown += delegate { editor.Focus(); };
                DialogResult result;
                try { result = dialog.ShowDialog(FindForm()); }
                finally
                {
                    // A reusable editor must not be disposed with its temporary parent.
                    dialog.Controls.Remove(editor);
                    editor.Dock = DockStyle.None;
                }
                return result == DialogResult.OK;
            }
        }

        private static TableLayoutPanel WithCreationToolbar(Control workspace, params Button[] actions)
        {
            TableLayoutPanel wrapper = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                BackColor = Theme.Surface, Margin = Padding.Empty, Padding = Padding.Empty
            };
            wrapper.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            wrapper.RowStyles.Add(new RowStyle(SizeType.Absolute, 55F));
            wrapper.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Panel bar = new Panel
            {
                Dock = DockStyle.Fill, BackColor = Theme.Surface,
                Padding = new Padding(6, 5, 6, 5), Margin = Padding.Empty
            };
            MaintenanceActionLayout.Attach(bar, actions);
            wrapper.Controls.Add(bar, 0, 0);
            workspace.Dock = DockStyle.Fill;
            wrapper.Controls.Add(workspace, 0, 1);
            return wrapper;
        }

        private static Button MaintenanceTabButton(string text, int width)
        {
            Button button = new Button
            {
                Text = text,
                Width = width,
                Height = 35,
                Margin = new Padding(0, 0, 8, 0),
                AutoSize = false
            };
            Theme.StyleSecondaryButton(button);
            return button;
        }

        private static Panel SectionCard(string title, string subtitle, out Panel body)
        {
            // The selected tab already identifies the section; another large heading
            // and nested header box would repeat the same information.
            Panel card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Surface,
                BorderStyle = BorderStyle.None,
                Padding = new Padding(5, 0, 5, 9),
                AccessibleName = title,
                AccessibleDescription = subtitle
            };
            card.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Border))
                    e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, card.Width - 1), Math.Max(0, card.Height - 1));
            };
            body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = Padding.Empty };
            card.Controls.Add(body);
            return card;
        }

        private static Panel SettingsCard(string title, out Panel body)
        {
            Panel card = new Panel
            {
                Dock = DockStyle.Fill, BackColor = Theme.Surface,
                Padding = new Padding(1), Margin = Padding.Empty
            };
            card.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen border = new Pen(Theme.Border))
                    e.Graphics.DrawRectangle(border, 0, 0, Math.Max(0, card.Width - 1), Math.Max(0, card.Height - 1));
            };
            Panel header = new Panel
            {
                Dock = DockStyle.Top, Height = 45,
                BackColor = Theme.PrimaryDark, Padding = new Padding(15, 0, 10, 0)
            };
            header.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, Text = title,
                Font = new Font("Segoe UI Semibold", 11.5F),
                ForeColor = Color.FromArgb(255, 250, 240),
                TextAlign = ContentAlignment.MiddleLeft
            });
            body = new Panel
            {
                Dock = DockStyle.Fill, BackColor = Theme.Surface,
                Padding = new Padding(15, 12, 15, 11)
            };
            card.Controls.Add(body);
            card.Controls.Add(header);
            return card;
        }

        private static Panel ClosingTimeTile(string name, string time)
        {
            Panel tile = new Panel
            {
                Dock = DockStyle.Fill, BackColor = Color.FromArgb(250, 247, 241),
                Margin = new Padding(4), Padding = new Padding(12, 8, 8, 5)
            };
            tile.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen border = new Pen(Color.FromArgb(224, 210, 190)))
                    e.Graphics.DrawRectangle(border, 0, 0, Math.Max(0, tile.Width - 1), Math.Max(0, tile.Height - 1));
            };
            tile.Controls.Add(new Label
            {
                Text = time, Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 16F),
                ForeColor = Theme.PrimaryDark, TextAlign = ContentAlignment.MiddleLeft
            });
            tile.Controls.Add(new Label
            {
                Text = name, Dock = DockStyle.Top, Height = 21,
                Font = new Font("Segoe UI Semibold", 8.5F),
                ForeColor = Theme.TextMuted
            });
            return tile;
        }

        private static Panel MiniCard(string title)
        {
            Panel card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.InputBack,
                BorderStyle = BorderStyle.None,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            Label header = new Label
            {
                Dock = DockStyle.Top,
                Height = 32,
                Text = title,
                Font = new Font("Segoe UI Semibold", 10F),
                ForeColor = Theme.TextDark,
                BackColor = Theme.InputBack,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0)
            };
            card.Controls.Add(header);
            card.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Border))
                    e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, card.Width - 1), Math.Max(0, card.Height - 1));
            };
            return card;
        }

        private static Label ValueLabel(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 10F),
                ForeColor = Theme.TextDark,
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        private void ClearCategoryForm()
        {
            selectedCategoryId = 0;
            categories.ClearSelection();
            if (categories.CurrentCell != null) categories.CurrentCell = null;
            categoryName.Clear();
            if (categoryOverviewName != null) categoryOverviewName.Text = "New category";
            if (categoryOverviewSpecialty != null) categoryOverviewSpecialty.Text = "—";
            if (categoryOverviewRooms != null) categoryOverviewRooms.Text = "—";
            if (categoryOverviewStatus != null) categoryOverviewStatus.Text = "—";
            categoryName.Focus();
            if (editCategoryButton != null) editCategoryButton.Enabled = false;
            if (addCategoryButton != null) addCategoryButton.Enabled = true;
        }

        private static Label Info(string message)
        {
            return new Label { Dock = DockStyle.Fill, ForeColor = Theme.TextMuted,
                Font = new Font("Segoe UI", 9.5F), Text = message,
                TextAlign = ContentAlignment.MiddleLeft };
        }

        private static Control FieldLabel(string text)
        {
            bool required = text.EndsWith(" *", StringComparison.Ordinal);
            FlowLayoutPanel panel = new FlowLayoutPanel { Dock = DockStyle.Fill,
                WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty };
            panel.Controls.Add(new Label { Text = required ? text.Substring(0, text.Length-2) : text,
                AutoSize = true, Font = new Font("Segoe UI Semibold", 9F),
                ForeColor = Theme.TextDark, Margin = new Padding(0, 3, 0, 0) });
            if (required) panel.Controls.Add(new Label { Text = "*", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9F), ForeColor = Color.Firebrick,
                Margin = new Padding(2, 3, 0, 0) });
            return panel;
        }

        // Lowest / highest promo discount (%) for 1, 2 and 3 services (index = service count).
        private readonly NumericUpDown[] promoMinPercent = new NumericUpDown[PromotionRepository.MaxServicesPerPromo + 1];
        private readonly NumericUpDown[] promoMaxPercent = new NumericUpDown[PromotionRepository.MaxServicesPerPromo + 1];

        /// <summary>
        /// The bar above the promo list where the owner sets the allowed discount range for a
        /// promo of 1, 2 or 3 services. The promo editor refuses anything outside it.
        /// </summary>
        private Control PromoLimitsBar()
        {
            FlowLayoutPanel bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 50, WrapContents = false, AutoScroll = true,
                BackColor = Theme.InputBack, Padding = new Padding(12, 8, 8, 4)
            };
            bar.Controls.Add(BarText("Promo discount limits", true, 18));
            for (int n = 1; n <= PromotionRepository.MaxServicesPerPromo; n++)
            {
                promoMinPercent[n] = PercentBox(0);
                promoMaxPercent[n] = PercentBox(1);
                bar.Controls.Add(BarText(n + (n == 1 ? " service:" : " services:"), false, 4));
                bar.Controls.Add(promoMinPercent[n]);
                bar.Controls.Add(BarText("% to", false, 4));
                bar.Controls.Add(promoMaxPercent[n]);
                bar.Controls.Add(BarText("%", false, 20));
            }

            Button save = ActionButton("Save Limits", true);
            save.Width = 120;
            save.Margin = new Padding(0, 0, 0, 0);
            save.Click += delegate
            {
                int[] minPercent = new int[PromotionRepository.MaxServicesPerPromo + 1];
                int[] maxPercent = new int[PromotionRepository.MaxServicesPerPromo + 1];
                for (int n = 1; n <= PromotionRepository.MaxServicesPerPromo; n++)
                {
                    minPercent[n] = (int)promoMinPercent[n].Value;
                    maxPercent[n] = (int)promoMaxPercent[n].Value;
                }
                try
                {
                    PromotionRepository.SetDiscountLimits(minPercent, maxPercent);
                    Messages.Info("Promo discount limits updated. New and edited promotions must stay within them.");
                }
                catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
                catch (Exception ex) { Messages.DbError(ex); }
            };
            bar.Controls.Add(save);
            return bar;
        }

        private static NumericUpDown PercentBox(int minimum)
        {
            return new NumericUpDown { Minimum = minimum, Maximum = 99, Width = 52,
                Font = new Font("Segoe UI", 10F), Margin = new Padding(0, 3, 4, 0) };
        }

        private static Label BarText(string text, bool heading, int rightMargin)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Theme.TextDark,
                Font = new Font(heading ? "Segoe UI Semibold" : "Segoe UI", 10F),
                Margin = new Padding(0, 7, rightMargin, 0) };
        }

        private static Button ActionButton(string title, bool primary)
        {
            Button button = new Button { Text = title, Width = 162, Height = 33, Margin = new Padding(0, 1, 6, 4) };
            if (primary) Theme.StylePrimaryButton(button);
            else Theme.StyleSecondaryButton(button);
            return button;
        }

        private void AddShortcut(FlowLayoutPanel host, string caption, string page)
        {
            Button button = ActionButton(caption, false);
            button.Width = 232;
            button.Height = 44;
            button.Margin = new Padding(0, 4, 12, 4);
            button.Click += delegate
            {
                MainForm main = FindForm() as MainForm;
                if (main != null) main.Navigate(page);
            };
            host.Controls.Add(button);
        }

        private void RefreshLists()
        {
            rooms.DisplayMember = "room_name";
            rooms.ValueMember = "room_id";
            rooms.DataSource = Db.Query("SELECT room_id,room_name FROM Rooms WHERE status='Available' ORDER BY room_name");
            categorySpecialty.DisplayMember = "specialty";
            categorySpecialty.ValueMember = "specialty";
            DataTable catalog = UserRepository.GetSpecializationCatalog();
            specializationCatalog = catalog;
            DataView active = new DataView(catalog) { RowFilter = "is_active = true" };
            categorySpecialty.DataSource = active;
            ApplySpecializationFilter();
            if (specializations.Columns["specialty"] != null)
            {
                specializations.Columns["specialty"].HeaderText = "Specialization";
                specializations.Columns["specialty"].FillWeight = 76F;
            }
            if (specializations.Columns["is_active"] != null)
            {
                DataGridViewColumn available = specializations.Columns["is_active"];
                available.HeaderText = "Available";
                available.FillWeight = 24F;
                available.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                available.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }
            UpdateSpecializationAction();
            LoadCategories();
            RefreshRoomList();
            RefreshRoomServicePicker();
        }

        private void RefreshRoomList()
        {
            roomList.DataSource = Db.Query("SELECT room_id, room_name AS [Room], capacity AS [Capacity], status AS [Status] FROM Rooms ORDER BY room_name");
            if (roomList.Columns["room_id"] != null) roomList.Columns["room_id"].Visible = false;
            if (roomList.Columns["Room"] != null) roomList.Columns["Room"].FillWeight = 52F;
            if (roomList.Columns["Capacity"] != null)
            {
                roomList.Columns["Capacity"].FillWeight = 23F;
                roomList.Columns["Capacity"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                roomList.Columns["Capacity"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }
            if (roomList.Columns["Status"] != null)
            {
                roomList.Columns["Status"].FillWeight = 25F;
                roomList.Columns["Status"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                roomList.Columns["Status"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }
            roomList.RowTemplate.Height = 32;
            UpdateRoomAction();
        }

        private bool AddRoom()
        {
            if (!Session.IsAdmin) { Messages.Warn("Only the administrator may add a room."); return false; }
            string proposed = newRoomName.Text.Trim();
            if (proposed.Length < 3 || proposed.Length > 100)
            { Messages.Warn("Room name must contain 3–100 characters."); return false; }
            try
            {
                int inserted = Db.Execute("INSERT INTO Rooms(room_name, capacity, status) " +
                    "SELECT @name, @capacity, 'Available' WHERE NOT EXISTS " +
                    "(SELECT 1 FROM Rooms WITH(UPDLOCK,HOLDLOCK) WHERE UPPER(room_name)=UPPER(@name))",
                    Db.P("@name", proposed), Db.P("@capacity", (int)newRoomCapacity.Value));
                if (inserted == 0) { Messages.Warn("This room name already exists."); return false; }
                ActivityRepository.Log(Session.UserId, "Add Room", "File Maintenance", proposed);
                newRoomName.Clear(); newRoomCapacity.Value = 1;
                RefreshLists();
                Messages.Info("Room added. Choose it under Service Categories to enable compatible treatments.");
                return true;
            }
            catch (Exception ex) { Messages.DbError(ex); return false; }
        }

        private void ApplyCategoryFilter()
        {
            if (categoryCatalog == null || categories == null) return;
            string query = categorySearch == null ? "" : categorySearch.Text.Trim();
            string status = categoryStatus == null ? "All" : Convert.ToString(categoryStatus.SelectedItem);
            DataTable result = categoryCatalog.Clone();
            foreach (DataRow row in categoryCatalog.Rows)
            {
                string name = Convert.ToString(row["category_name"]);
                string specialty = Convert.ToString(row["required_specialty"]);
                string roomNames = Convert.ToString(row["permitted_rooms"]);
                string availability = Convert.ToString(row["availability"]);
                if (!string.IsNullOrEmpty(query) &&
                    name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    specialty.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    roomNames.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!string.IsNullOrEmpty(status) && status != "All" && availability != status) continue;
                result.ImportRow(row);
            }
            categories.DataSource = result;
            if (categories.Columns["category_id"] != null) categories.Columns["category_id"].Visible = false;
            if (categories.Columns["primary_room_id"] != null) categories.Columns["primary_room_id"].Visible = false;
            ShowSelectedCategory();
        }

        private void ApplySpecializationFilter()
        {
            if (specializationCatalog == null || specializations == null) return;
            string query = specializationSearch == null ? "" : specializationSearch.Text.Trim();
            string status = specializationStatus == null ? "All" : Convert.ToString(specializationStatus.SelectedItem);
            DataTable result = specializationCatalog.Clone();
            foreach (DataRow row in specializationCatalog.Rows)
            {
                string name = Convert.ToString(row["specialty"]);
                bool active = row["is_active"] != DBNull.Value && Convert.ToBoolean(row["is_active"]);
                if (!string.IsNullOrEmpty(query) && name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (status == "Active" && !active) continue;
                if (status == "Inactive" && active) continue;
                result.ImportRow(row);
            }
            specializations.DataSource = result;
            UpdateSpecializationAction();
        }

        private void LoadCategories()
        {
            categoryCatalog = Db.Query(@"SELECT sc.category_id, sc.category_name,sc.required_specialty,
(SELECT TOP 1 rsc0.room_id FROM RoomServiceCategories rsc0
 WHERE rsc0.category_id=sc.category_id ORDER BY rsc0.room_id) AS primary_room_id,
ISNULL(STUFF((SELECT ', ' + r.room_name FROM RoomServiceCategories rsc
INNER JOIN Rooms r ON r.room_id=rsc.room_id WHERE rsc.category_id=sc.category_id
FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'),1,2,''),'Not assigned') AS permitted_rooms,
CASE WHEN EXISTS (SELECT 1 FROM RoomServiceCategories rc
    INNER JOIN Rooms available ON available.room_id=rc.room_id
    WHERE rc.category_id=sc.category_id AND available.status='Available')
    THEN 'Available' ELSE 'Unavailable' END AS availability
FROM ServiceCategories sc ORDER BY sc.category_name");
            ApplyCategoryFilter();
            if (categories.Columns["category_id"] != null) categories.Columns["category_id"].Visible = false;
            if (categories.Columns["primary_room_id"] != null) categories.Columns["primary_room_id"].Visible = false;
            if (categories.Columns["category_name"] != null) categories.Columns["category_name"].HeaderText = "Service Category";
            if (categories.Columns["required_specialty"] != null) categories.Columns["required_specialty"].HeaderText = "Required Specialization";
            if (categories.Columns["permitted_rooms"] != null) categories.Columns["permitted_rooms"].HeaderText = "Compatible Rooms";
            if (categories.Columns["availability"] != null)
            {
                categories.Columns["availability"].HeaderText = "Status";
                categories.Columns["availability"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                categories.Columns["availability"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }
        }

        private void ShowSelectedCategory()
        {
            if (categories.CurrentRow == null || categories.CurrentRow.DataBoundItem == null)
            {
                selectedCategoryId = 0;
                if (categoryOverviewName != null) categoryOverviewName.Text = "Select a category";
                if (categoryOverviewSpecialty != null) categoryOverviewSpecialty.Text = "—";
                if (categoryOverviewRooms != null) categoryOverviewRooms.Text = "—";
                if (categoryOverviewStatus != null) categoryOverviewStatus.Text = "—";
                if (editCategoryButton != null) editCategoryButton.Enabled = false;
                return;
            }
            DataRowView view = categories.CurrentRow.DataBoundItem as DataRowView;
            if (view == null) return;
            selectedCategoryId = Db.Get<int>(view["category_id"]);
            categoryName.Text = Db.Get<string>(view["category_name"]);
            categorySpecialty.SelectedValue = Db.Get<string>(view["required_specialty"], "Aesthetician");
            if (editCategoryButton != null) editCategoryButton.Enabled = true;
            // Keep the top Add action accessible; it clears the selected row to start a new category.
            if (addCategoryButton != null) addCategoryButton.Enabled = true;
            if (view["primary_room_id"] != DBNull.Value)
                rooms.SelectedValue = Convert.ToInt32(view["primary_room_id"]);
            if (categoryOverviewName != null)
                categoryOverviewName.Text = Db.Get<string>(view["category_name"]);
            if (categoryOverviewSpecialty != null)
                categoryOverviewSpecialty.Text = Db.Get<string>(view["required_specialty"]);
            if (categoryOverviewRooms != null)
                categoryOverviewRooms.Text = Db.Get<string>(view["permitted_rooms"], "Not assigned");
            if (categoryOverviewStatus != null)
            {
                categoryOverviewStatus.Text = Convert.ToString(view["availability"]);
                categoryOverviewStatus.ForeColor = categoryOverviewStatus.Text == "Available"
                    ? Theme.Success : Theme.Warning;
            }
        }

        private bool AddCategory()
        {
            string title = categoryName.Text.Trim();
            if (!Session.IsAdmin) return false;
            if (title.Length < 3 || title.Length > 100) { Messages.Warn("Enter a category name (3–100 characters)."); return false; }
            if (rooms.SelectedValue == null || categorySpecialty.SelectedValue == null)
            { Messages.Warn("Choose a room and required specialization."); return false; }
            if (selectedCategoryId > 0) { Messages.Warn("Use Add Category for a new category, or Edit Category for the selected one."); return false; }
            int roomId = Convert.ToInt32(rooms.SelectedValue);
            string qualified = Convert.ToString(categorySpecialty.SelectedValue);
            try
            {
                Db.InTransaction(delegate(SqlConnection connection, SqlTransaction transaction)
                {
                    int categoryId = Convert.ToInt32(Db.Scalar(connection, transaction,
                        "INSERT ServiceCategories(category_name,required_specialty) VALUES(@name,@specialty); SELECT CAST(SCOPE_IDENTITY() AS int)",
                        Db.P("@name", title), Db.P("@specialty", qualified)));
                    Db.Execute(connection, transaction,
                        "INSERT RoomServiceCategories(room_id,category_id) VALUES(@room,@category)",
                        Db.P("@room", roomId), Db.P("@category", categoryId));
                });
                ActivityRepository.Log(Session.UserId, "Add Category", "File Maintenance", title);
                ClearCategoryForm();
                LoadCategories();
                ClearCategoryForm();
                Messages.Info("Category created. Add treatments under Services.");
                return true;
            }
            catch (Exception ex) { Messages.DbError(ex); return false; }
        }

        private bool UpdateCategory()
        {
            if (!Session.IsAdmin || selectedCategoryId <= 0)
            { Messages.Warn("Select a category from the grid first."); return false; }
            if (rooms.SelectedValue == null || categorySpecialty.SelectedValue == null)
            { Messages.Warn("Choose a room and required specialization."); return false; }
            string newName = categoryName.Text.Trim();
            if (newName.Length < 3 || newName.Length > 100)
            { Messages.Warn("Category name must contain 3–100 characters."); return false; }
            try
            {
                int id = selectedCategoryId;
                string qualified = Convert.ToString(categorySpecialty.SelectedValue);
                int roomId = Convert.ToInt32(rooms.SelectedValue);
                Db.InTransaction(delegate(SqlConnection connection, SqlTransaction transaction)
                {
                    Db.Execute(connection, transaction,
                        "UPDATE ServiceCategories SET category_name=@name, required_specialty=@specialty WHERE category_id=@id",
                        Db.P("@name", newName), Db.P("@specialty", qualified), Db.P("@id", id));
                    Db.Execute(connection, transaction,
                        "IF NOT EXISTS(SELECT 1 FROM RoomServiceCategories WHERE room_id=@room AND category_id=@id) " +
                        "INSERT RoomServiceCategories(room_id,category_id) VALUES(@room,@id)",
                        Db.P("@room", roomId), Db.P("@id", id));
                });
                ActivityRepository.Log(Session.UserId, "Update Category", "File Maintenance", "Category #" + id);
                LoadCategories();
                Messages.Info("Category name, qualification and room compatibility saved.");
                return true;
            }
            catch (Exception ex) { Messages.DbError(ex); return false; }
        }

        private DataRowView SelectedSpecialization()
        {
            return specializations.CurrentRow == null ? null :
                specializations.CurrentRow.DataBoundItem as DataRowView;
        }

        private void UpdateSpecializationAction()
        {
            if (toggleSpecialtyButton == null) return;
            DataRowView row = SelectedSpecialization();
            toggleSpecialtyButton.Enabled = row != null && Session.IsAdmin;
            bool active = row != null && row["is_active"] != DBNull.Value && Convert.ToBoolean(row["is_active"]);
            toggleSpecialtyButton.Text = active ? "Deactivate" : "Reactivate";
            if (active) Theme.StyleDangerButton(toggleSpecialtyButton);
            else Theme.StyleSuccessButton(toggleSpecialtyButton);
            if (specializationOverviewName != null)
                specializationOverviewName.Text = row == null ? "Select a specialization" : Convert.ToString(row["specialty"]);
            if (specializationOverviewStatus != null)
            {
                specializationOverviewStatus.Text = row == null ? "—" : (active ? "Available" : "Inactive");
                specializationOverviewStatus.ForeColor = row == null ? Theme.TextDark : (active ? Theme.Success : Theme.Danger);
            }
        }

        private void ToggleSpecialization()
        {
            if (!Session.IsAdmin) return;
            DataRowView row = SelectedSpecialization();
            if (row == null) { Messages.Warn("Select a specialization first."); return; }
            string specialty = Convert.ToString(row["specialty"]);
            bool active = Convert.ToBoolean(row["is_active"]);
            string action = active ? "deactivate" : "reactivate";
            if (!Messages.Confirm("Do you want to " + action + " '" + specialty + "'?")) return;
            try
            {
                UserRepository.SetSpecializationActive(specialty, !active);
                RefreshLists();
                Messages.Info("Specialization " + (active ? "deactivated" : "reactivated") + ".");
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private DataRowView SelectedRoom()
        {
            return roomList.CurrentRow == null ? null :
                roomList.CurrentRow.DataBoundItem as DataRowView;
        }

        private void UpdateRoomAction()
        {
            if (toggleRoomButton == null) return;
            DataRowView row = SelectedRoom();
            toggleRoomButton.Enabled = row != null && Session.IsAdmin;
            bool active = row != null && string.Equals(Convert.ToString(row["Status"]),
                "Available", StringComparison.OrdinalIgnoreCase);
            toggleRoomButton.Text = active ? "Deactivate" : "Reactivate";
            if (active) Theme.StyleDangerButton(toggleRoomButton);
            else Theme.StyleSuccessButton(toggleRoomButton);

            if (roomNameValue != null) roomNameValue.Text = row == null ? "No room selected" : Convert.ToString(row["Room"]);
            if (roomCapacityValue != null) roomCapacityValue.Text = row == null ? "-" : Convert.ToString(row["Capacity"]);
            if (roomStatusValue != null) roomStatusValue.Text = row == null ? "-" : Convert.ToString(row["Status"]);
            if (roomStatusValue != null && row != null) roomStatusValue.ForeColor = Theme.StatusColor(Convert.ToString(row["Status"]));
            else if (roomStatusValue != null) roomStatusValue.ForeColor = Theme.TextDark;
        }

        private void ToggleRoom()
        {
            if (!Session.IsAdmin) return;
            DataRowView row = SelectedRoom();
            if (row == null) { Messages.Warn("Select a treatment room first."); return; }
            int id = Convert.ToInt32(row["room_id"]);
            string name = Convert.ToString(row["Room"]);
            bool active = string.Equals(Convert.ToString(row["Status"]),
                "Available", StringComparison.OrdinalIgnoreCase);
            if (!Messages.Confirm((active ? "Deactivate" : "Reactivate") + " room '" + name + "'?" +
                (active ? Environment.NewLine + "Unavailable rooms cannot accept new bookings." : string.Empty))) return;
            try
            {
                Db.InTransaction(delegate(SqlConnection connection, SqlTransaction transaction)
                {
                    object current = Db.Scalar(connection, transaction,
                        "SELECT status FROM Rooms WITH(UPDLOCK,HOLDLOCK) WHERE room_id=@room",
                        Db.P("@room", id));
                    if (current == null || current == DBNull.Value)
                        throw new InvalidOperationException("This room no longer exists.");
                    if (string.Equals(Convert.ToString(current), active ? "Available" : "Unavailable",
                        StringComparison.OrdinalIgnoreCase) == false)
                        throw new InvalidOperationException("Room status changed. Refresh and try again.");
                    if (active)
                    {
                        int appointments = Convert.ToInt32(Db.Scalar(connection, transaction,
                            @"SELECT COUNT(*) FROM AppointmentRooms ar
JOIN Appointments a ON a.appointment_id=ar.appointment_id
WHERE ar.room_id=@room AND ar.status IN ('Reserved','In Use')
AND a.status NOT IN ('Cancelled','Completed','No Show')
AND (a.appointment_date>CONVERT(date, GETDATE()) OR
(a.appointment_date=CONVERT(date, GETDATE()) AND a.end_time>CONVERT(time, GETDATE())))",
                            Db.P("@room", id)));
                        int walkIns = Convert.ToInt32(Db.Scalar(connection, transaction,
                            "SELECT COUNT(*) FROM InstantServiceVisits WHERE room_id=@room " +
                            "AND status IN ('Pending Payment','In Progress') AND planned_end>GETDATE()",
                            Db.P("@room", id)));
                        if (appointments + walkIns > 0)
                            throw new InvalidOperationException("This room has upcoming or active appointments/walk-in visits. " +
                                "Reschedule or complete those services before deactivating it.");
                    }
                    Db.Execute(connection, transaction,
                        "UPDATE Rooms SET status=@status WHERE room_id=@room",
                        Db.P("@status", active ? "Unavailable" : "Available"), Db.P("@room", id));
                });
                ActivityRepository.Log(Session.UserId,
                    active ? "Deactivate Room" : "Reactivate Room", "File Maintenance", name);
                RefreshLists();
                Messages.Info("Room " + (active ? "deactivated" : "reactivated") + ".");
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void RefreshRoomServicePicker()
        {
            int selectedId = roomServicePicker.SelectedValue is int
                ? (int)roomServicePicker.SelectedValue : 0;
            roomServicePicker.DisplayMember = "room_name";
            roomServicePicker.ValueMember = "room_id";
            roomServicePicker.DataSource = Db.Query(@"SELECT room_id, room_name FROM Rooms
WHERE status='Available' ORDER BY room_name");
            if (selectedId > 0) roomServicePicker.SelectedValue = selectedId;
            LoadRoomServiceChoices();
        }

        private void LoadRoomServiceChoices()
        {
            roomServiceChoices.Items.Clear();
            int roomId = roomServicePicker.SelectedValue is int
                ? (int)roomServicePicker.SelectedValue : 0;
            roomServiceChoices.Enabled = roomId > 0;
            saveServiceRoomsButton.Enabled = roomId > 0 && Session.IsAdmin;
            if (roomId <= 0)
            {
                roomAssignmentHint.Text = "Select an available room to manage its services.";
                return;
            }
            // No explicit assignments means that a service inherits all its category's
            // compatible rooms. Explicit entries narrow which rooms may offer it.
            DataTable services = Db.Query(@"SELECT s.service_id, c.category_name, s.service_name,
CASE WHEN NOT EXISTS (SELECT 1 FROM ServiceRoomAssignments a WHERE a.service_id=s.service_id)
       OR EXISTS (SELECT 1 FROM ServiceRoomAssignments a
                  WHERE a.service_id=s.service_id AND a.room_id=@room)
     THEN 1 ELSE 0 END AS is_allowed
FROM Services s
INNER JOIN ServiceCategories c ON c.category_id=s.category_id
INNER JOIN RoomServiceCategories rsc ON rsc.category_id=s.category_id
INNER JOIN Rooms r ON r.room_id=rsc.room_id
WHERE r.room_id=@room AND r.status='Available' AND s.status='Active'
ORDER BY c.category_name, s.service_name",
                Db.P("@room", roomId));
            foreach (DataRow row in services.Rows)
            {
                int serviceId = Convert.ToInt32(row["service_id"]);
                bool permitted = Convert.ToInt32(row["is_allowed"]) == 1;
                string name = Convert.ToString(row["category_name"]) + "  /  " +
                    Convert.ToString(row["service_name"]);
                roomServiceChoices.Items.Add(new ServiceSelection(serviceId, name, permitted), permitted);
            }
            roomAssignmentHint.Text = services.Rows.Count == 0
                ? "No services have a compatible category for this room. Configure category rooms first."
                : "Checked services can use this room. Unchecking restricts the service to its other rooms.";
            UpdateAssignmentOverview();
        }

        private void UpdateAssignmentOverview()
        {
            if (assignmentOverviewRoom == null) return;
            assignmentOverviewRoom.Text = roomServicePicker.Text.Length > 0 ? roomServicePicker.Text : "Select a room";
            assignmentOverviewCount.Text = roomServiceChoices.Items.Count + " compatible";
            assignmentOverviewAllowed.Text = roomServiceChoices.CheckedItems.Count + " allowed";
        }

        private sealed class ServiceSelection
        {
            public int Id { get; private set; }
            public bool OriginallyAllowed { get; private set; }
            private readonly string name;
            public ServiceSelection(int id, string name, bool allowed)
            { Id = id; this.name = name; OriginallyAllowed = allowed; }
            public override string ToString() { return name; }
        }

        private void SaveRoomServiceAssignments()
        {
            if (!Session.IsAdmin) { Messages.Warn("Administrator permission is required."); return; }
            if (!(roomServicePicker.SelectedValue is int))
            { Messages.Warn("Select an available room first."); return; }
            int roomId = (int)roomServicePicker.SelectedValue;
            System.Collections.Generic.List<Tuple<int, bool, bool>> changes =
                new System.Collections.Generic.List<Tuple<int, bool, bool>>();
            for (int i = 0; i < roomServiceChoices.Items.Count; i++)
            {
                ServiceSelection service = roomServiceChoices.Items[i] as ServiceSelection;
                if (service == null) continue;
                bool desired = roomServiceChoices.GetItemChecked(i);
                if (desired != service.OriginallyAllowed)
                    changes.Add(Tuple.Create(service.Id, service.OriginallyAllowed, desired));
            }
            if (changes.Count == 0)
            { Messages.Info("There are no room-service changes to save."); return; }
            try
            {
                Db.InTransaction(delegate(SqlConnection connection, SqlTransaction transaction)
                {
                    object status = Db.Scalar(connection, transaction,
                        "SELECT status FROM Rooms WITH(UPDLOCK,HOLDLOCK) WHERE room_id=@room",
                        Db.P("@room", roomId));
                    if (!string.Equals(Convert.ToString(status), "Available", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("This room is not available. Refresh File Maintenance.");
                    foreach (Tuple<int, bool, bool> change in changes)
                    {
                        int serviceId = change.Item1;
                        int eligible = Convert.ToInt32(Db.Scalar(connection, transaction, @"SELECT COUNT(*)
FROM Services s
JOIN RoomServiceCategories rc ON rc.category_id=s.category_id
WHERE s.service_id=@service AND s.status='Active' AND rc.room_id=@room",
                            Db.P("@service", serviceId), Db.P("@room", roomId)));
                        if (eligible == 0)
                            throw new InvalidOperationException("The selected service is no longer compatible with this room.");

                        DataTable explicitRooms = Db.Query(connection, transaction,
                            "SELECT room_id FROM ServiceRoomAssignments WITH(UPDLOCK,HOLDLOCK) WHERE service_id=@service",
                            Db.P("@service", serviceId));
                        bool hasOverrides = explicitRooms.Rows.Count > 0;
                        bool currentAllowed = !hasOverrides;
                        foreach (DataRow row in explicitRooms.Rows)
                            if (Convert.ToInt32(row["room_id"]) == roomId) currentAllowed = true;
                        if (currentAllowed != change.Item2)
                            throw new InvalidOperationException("Room settings changed since loading. Refresh the tab and try again.");

                        if (!change.Item3)
                        {
                            // Block removing a service from a room that is reserved for a
                            // future appointment or an active instant service.
                            int scheduled = Convert.ToInt32(Db.Scalar(connection, transaction, @"SELECT COUNT(*)
FROM AppointmentRooms ar
JOIN AppointmentServices x ON x.appointment_service_id=ar.appointment_service_id
JOIN Appointments a ON a.appointment_id=ar.appointment_id
WHERE ar.room_id=@room AND x.service_id=@service
AND ar.status IN ('Reserved','In Use') AND x.status='Pending'
AND a.status IN ('Upcoming','Ongoing','Rescheduled')
AND (ISNULL(x.service_date,a.appointment_date)>CONVERT(date,GETDATE()) OR
    (ISNULL(x.service_date,a.appointment_date)=CONVERT(date,GETDATE())
     AND ISNULL(x.scheduled_end_time,a.end_time)>CONVERT(time,GETDATE())))",
                                Db.P("@service", serviceId), Db.P("@room", roomId)));
                            int instant = Convert.ToInt32(Db.Scalar(connection, transaction, @"SELECT COUNT(*)
FROM InstantServiceVisits WHERE room_id=@room AND service_id=@service
AND status IN ('Pending Payment','In Progress') AND planned_end>GETDATE()",
                                Db.P("@service", serviceId), Db.P("@room", roomId)));
                            if (scheduled + instant > 0)
                                throw new InvalidOperationException("This room has a live reservation for a service you unchecked. Complete or reschedule it first.");

                            if (hasOverrides)
                            {
                                Db.Execute(connection, transaction,
                                    "DELETE FROM ServiceRoomAssignments WHERE service_id=@service AND room_id=@room",
                                    Db.P("@service", serviceId), Db.P("@room", roomId));
                            }
                            else
                            {
                                // Convert inherited category defaults into explicit permissions
                                // for every OTHER active compatible room. A service must retain
                                // at least one usable room after an uncheck.
                                Db.Execute(connection, transaction, @"INSERT INTO ServiceRoomAssignments(service_id,room_id)
SELECT @service,r.room_id FROM Rooms r
JOIN RoomServiceCategories rc ON rc.room_id=r.room_id
JOIN Services s ON s.category_id=rc.category_id
WHERE s.service_id=@service AND r.room_id<>@room AND r.status='Available'",
                                    Db.P("@service", serviceId), Db.P("@room", roomId));
                            }
                            int remaining = Convert.ToInt32(Db.Scalar(connection, transaction, @"SELECT COUNT(*)
FROM ServiceRoomAssignments a JOIN Rooms r ON r.room_id=a.room_id
JOIN RoomServiceCategories rc ON rc.room_id=a.room_id
JOIN Services s ON s.category_id=rc.category_id
WHERE a.service_id=@service AND s.service_id=@service AND r.status='Available'",
                                Db.P("@service", serviceId)));
                            if (remaining == 0)
                                throw new InvalidOperationException("A service must remain assigned to at least one available, compatible room.");
                        }
                        else if (hasOverrides)
                        {
                            Db.Execute(connection, transaction,
                                "INSERT INTO ServiceRoomAssignments(service_id,room_id) VALUES(@service,@room)",
                                Db.P("@service", serviceId), Db.P("@room", roomId));
                        }
                        // A service with no explicit overrides is already allowed in this room.
                    }
                });
                ActivityRepository.Log(Session.UserId, "Update Room Services", "File Maintenance",
                    "Room #" + roomId + ": modified " + changes.Count + " service permission(s)");
                LoadRoomServiceChoices();
                Messages.Info("Service permissions for the selected room have been saved.");
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); LoadRoomServiceChoices(); }
            catch (Exception ex) { Messages.DbError(ex); LoadRoomServiceChoices(); }
        }

        private bool AddSpecialization()
        {
            try
            {
                UserRepository.AddSpecialization(specializationName.Text);
                specializationName.Clear();
                RefreshLists();
                Messages.Info("Specialization added. You may now assign it to a staff member and a category.");
                return true;
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); return false; }
            catch (Exception ex) { Messages.DbError(ex); return false; }
        }
    }

    /// <summary>
    /// Consistent master-record inspector used by every File Maintenance list.
    /// The colored header, small warm field cards and restrained actions avoid
    /// repeating the old large boxes that used to dominate the workspace.
    /// </summary>
    internal sealed class MaintenanceOverview : Panel
    {
        private readonly TableLayoutPanel metrics;
        private readonly TableLayoutPanel shell;
        private readonly Panel scroll;
        private readonly Panel actionBand;
        private int metricCount;
        public readonly FlowLayoutPanel Actions;
        public readonly Label Subtitle;
        public readonly Label TitleLabel;

        public MaintenanceOverview(string title, string hint)
        {
            Dock = DockStyle.Fill;
            BackColor = Theme.Surface;
            Margin = new Padding(7, 0, 0, 0);
            Padding = new Padding(1);
            BorderStyle = BorderStyle.None;
            Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen border = new Pen(Theme.Border))
                    e.Graphics.DrawRectangle(border, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
            };

            shell = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
                BackColor = Theme.Surface, Margin = Padding.Empty, Padding = Padding.Empty
            };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 84F));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));  // Optional edit fields
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 14F)); // Overview tiles, sized by AddValue
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));  // Centered actions BELOW the overview
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            Controls.Add(shell);

            Panel header = new Panel
            {
                Dock = DockStyle.Fill, BackColor = Theme.PrimaryDark,
                Margin = Padding.Empty, Padding = new Padding(17, 9, 15, 7)
            };
            TableLayoutPanel headerText = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Theme.PrimaryDark
            };
            headerText.RowStyles.Add(new RowStyle(SizeType.Absolute, 37F));
            headerText.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            TitleLabel = new Label
            {
                Text = title, Dock = DockStyle.Fill,
                Font = new Font("Segoe UI Semibold", 15F),
                ForeColor = Color.FromArgb(255, 250, 240),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            Subtitle = new Label
            {
                Text = hint, Dock = DockStyle.Fill, AutoEllipsis = true,
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(233, 218, 193),
                TextAlign = ContentAlignment.MiddleLeft
            };
            headerText.Controls.Add(TitleLabel, 0, 0);
            headerText.Controls.Add(Subtitle, 0, 1);
            header.Controls.Add(headerText);
            shell.Controls.Add(header, 0, 0);

            actionBand = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Surface,
                Margin = Padding.Empty,
                Padding = new Padding(0)
            };
            actionBand.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen line = new Pen(Color.FromArgb(235, 225, 209)))
                    e.Graphics.DrawLine(line, 16, 0, Math.Max(16, actionBand.Width - 16), 0);
            };
            Actions = new FlowLayoutPanel
            {
                Dock = DockStyle.None,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                Margin = Padding.Empty,
                BackColor = Theme.Surface,
                Padding = new Padding(0, 4, 0, 0),
                Height = 46
            };
            actionBand.Controls.Add(Actions);
            actionBand.Resize += delegate { CenterActions(); };
            shell.Controls.Add(actionBand, 0, 3);

            scroll = new Panel
            {
                Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Surface,
                Margin = Padding.Empty, Padding = new Padding(9, 8, 9, 0)
            };
            shell.Controls.Add(scroll, 0, 2);

            metrics = new TableLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = false, Height = 1,
                ColumnCount = 2, RowCount = 0,
                Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Theme.Surface
            };
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            scroll.Controls.Add(metrics);
        }

        /// <summary>Display one compact editable form above the action bar, when needed.</summary>
        public void AddEditor(Control editor, int height)
        {
            if (editor == null) return;
            editor.Dock = DockStyle.Fill;
            editor.Margin = Padding.Empty;
            shell.Controls.Add(editor, 0, 1);
            shell.RowStyles[1].Height = Math.Max(44, height);
        }

        public Label AddValue(string caption)
        {
            if (metricCount >= 10) throw new InvalidOperationException("Too many overview fields.");
            int column = metricCount % 2;
            int row = metricCount / 2;
            if (column == 0)
            {
                metrics.RowCount++;
                metrics.RowStyles.Add(new RowStyle(SizeType.Absolute, 88F));
                metrics.Height = metrics.RowCount * 88;
                // Keep actions immediately after the selected details, not at the
                // bottom of a tall empty inspector panel.
                shell.RowStyles[2].Height = metrics.Height + 17;
            }
            metricCount++;

            Panel tile = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(250, 247, 241),
                Margin = new Padding(4, 4, 4, 4),
                Padding = new Padding(12, 9, 10, 6)
            };
            tile.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen border = new Pen(Color.FromArgb(224, 210, 190)))
                    e.Graphics.DrawRectangle(border, 0, 0,
                        Math.Max(0, tile.Width - 1), Math.Max(0, tile.Height - 1));
            };
            Label label = new Label
            {
                Dock = DockStyle.Top, Height = 22,
                Text = caption.ToUpperInvariant(), AutoEllipsis = true,
                ForeColor = Theme.TextMuted,
                Font = new Font("Segoe UI Semibold", 8.2F)
            };
            Label value = new Label
            {
                Dock = DockStyle.Fill, Text = "—", AutoEllipsis = true,
                ForeColor = Theme.TextDark,
                Font = new Font("Segoe UI Semibold", 11.2F),
                TextAlign = ContentAlignment.MiddleLeft
            };
            tile.Controls.Add(value);
            tile.Controls.Add(label);
            metrics.Controls.Add(tile, column, row);
            return value;
        }

        // Moves selected-record actions to the page toolbar without leaving an empty
        // action row in the overview. Existing Click handlers remain intact.
        public void HideActionRow()
        {
            shell.RowStyles[3].Height = 0F;
            actionBand.Visible = false;
        }

        public Button AddAction(string label, Action action, bool primary)
        {
            Button button = new Button
            {
                Text = label, AutoSize = false, Width = 137, Height = 36,
                Font = new Font("Segoe UI Semibold", 9.5F),
                Margin = new Padding(0, 0, 9, 0), Cursor = Cursors.Hand,
                AutoEllipsis = true
            };
            if (primary) Theme.StylePrimaryButton(button);
            else Theme.StyleSecondaryButton(button);
            button.Click += delegate { if (action != null) action(); };
            Actions.Controls.Add(button);
            button.SizeChanged += delegate { CenterActions(); };
            shell.RowStyles[3].Height = 61F;
            CenterActions();
            return button;
        }

        // Centers the selected-record actions at the first available width.
        // If the window is narrower than the buttons, horizontal scrolling remains possible.
        private void CenterActions()
        {
            if (actionBand == null || Actions == null) return;
            int wanted = 0;
            // Count configured actions even while their parent tab is hidden.
            // Control.Visible can be false solely because an inactive tab is hidden.
            foreach (Control item in Actions.Controls)
                wanted += item.Width + item.Margin.Horizontal;
            int area = Math.Max(0, actionBand.ClientSize.Width - 20);
            Actions.Width = Math.Min(Math.Max(0, wanted + 8), area);
            Actions.Left = Math.Max(10, (actionBand.ClientSize.Width - Actions.Width) / 2);
            Actions.Top = Math.Max(3, (actionBand.ClientSize.Height - Actions.Height) / 2);
        }

        public static TableLayoutPanel ListWithFooter(Control content)
        {
            TableLayoutPanel column = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                BackColor = Theme.Surface, Margin = Padding.Empty, Padding = Padding.Empty
            };
            column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            column.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            column.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
            content.Dock = DockStyle.Fill;
            column.Controls.Add(content, 0, 0);
            column.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface }, 0, 1);
            return column;
        }

        public static TableLayoutPanel TwoPane(Control left, Control right, float leftPercent = 55F)
        {
            TableLayoutPanel split = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                BackColor = Theme.Surface, Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, leftPercent));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F - leftPercent));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            left.Dock = DockStyle.Fill;
            left.Margin = new Padding(0, 0, 7, 0);
            right.Dock = DockStyle.Fill;
            right.Margin = new Padding(7, 0, 0, 0);
            split.Controls.Add(left, 0, 0);
            split.Controls.Add(right, 1, 0);
            return split;
        }
    }
    /// <summary>
    /// Shared top-right File Maintenance action strip. Buttons are passed in the
    /// desired left-to-right order: Add, Edit, Reset/Save, Deactivate/Archive.
    /// Reparenting preserves click handlers and permission/selection state.
    /// </summary>
    internal static class MaintenanceActionLayout
    {
        public static FlowLayoutPanel Attach(Control toolbar, params Button[] buttons)
        {
            int totalWidth = 12;
            foreach (Button button in buttons)
                if (button != null) totalWidth += Math.Max(110, button.Width) + 7;

            FlowLayoutPanel strip = new FlowLayoutPanel
            {
                Dock = DockStyle.Right, Width = totalWidth, Height = 42,
                FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
                Padding = new Padding(0, 2, 0, 0), Margin = Padding.Empty,
                BackColor = toolbar.BackColor, AutoScroll = false
            };
            toolbar.Controls.Add(strip);
            strip.BringToFront();
            foreach (Button button in buttons)
            {
                if (button == null) continue;
                // Controls automatically remove themselves from their old parent.
                button.Dock = DockStyle.None;
                button.Width = Math.Max(110, button.Width);
                button.Height = 34;
                button.Margin = new Padding(0, 1, 7, 0);
                button.Anchor = AnchorStyles.Top;
                strip.Controls.Add(button);
            }
            return strip;
        }
    }

}
