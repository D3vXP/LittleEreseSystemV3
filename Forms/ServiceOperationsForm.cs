using System;
using System.Data;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>Standalone operational desk. Independent walk-ins are not appointments.</summary>
    internal sealed class ServiceOperationsForm : Form
    {
        private readonly TabControl tabs = new TabControl();
        private ComboBox wClient,wMethod;
        private Timer instantClockTimer;
        private TextBox wReference,pNotes,instantReviewNote;
        private DataGridView visits,payments,serviceCatalog,instantPayments;
        private Label instantPreview, selectionSummary, instantTotal;
        private Label instantDateDisplay, instantChange, instantPaymentNotice;
        private TextBox instantTendered, instantPaymentAmount;
        private TableLayoutPanel instantCategoryButtons;
        private DataTable instantCatalogTable;
        private string instantCategoryFilter = "";
        private DataGridView selectedGrid;
        private readonly List<InstantServiceLine> selectedLines = new List<InstantServiceLine>();
        private decimal instantSelectedTotalAmount;
        private bool updatingInstantSelection;
        private Button pApprove,pReject;

        public ServiceOperationsForm(int firstTab = 0)
        {
            Text=firstTab == 2 ? "Payment Verification | Little Erese's" : "Walk-in Service | Little Erese's";
            StartPosition=FormStartPosition.CenterParent;
            Size=new Size(1390,840);MinimumSize=new Size(900,610);
            WindowState = FormWindowState.Normal;
            Font=new Font("Segoe UI",9.5F);BackColor=Color.FromArgb(248,246,243);
            tabs.Dock=DockStyle.Fill;
            Controls.Add(tabs);
            // Build only the requested view: no hidden medical-screening or
            // payment-verification pages in the everyday Instant Service form.
            if (firstTab == 2)
            {
                BuildPaymentReview();
                BuildInstantPaymentReview();
            }
            else
                BuildWalkIn();
            // These pages are reached through prominent actions, not a developer-style tab strip.
            if (firstTab != 2)
            {
                tabs.Appearance = TabAppearance.FlatButtons;
                tabs.ItemSize = new Size(1, 1);
                tabs.SizeMode = TabSizeMode.Fixed;
            }
            tabs.SelectedIndex=0;
            Load+=delegate { try { Reload(); } catch(Exception ex) { Messages.DbError(ex); } };
            instantClockTimer = new Timer { Interval = 15000 };
            instantClockTimer.Tick += delegate
            {
                if (instantDateDisplay != null && !instantDateDisplay.IsDisposed)
                    instantDateDisplay.Text = DateTime.Today.ToString("MMM dd, yyyy");
                UpdateInstantClock();
            };
            instantClockTimer.Start();
            FormClosed += delegate { instantClockTimer.Stop(); instantClockTimer.Dispose(); };
        }
        private static Label Caption(string text)
        { return new Label { Text=text, AutoSize=true, TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(6,10,4,4) }; }
        private static ComboBox Combo(int width=175)
        { return new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Width=width,
            Margin=new Padding(0,0,0,2), FlatStyle=FlatStyle.Flat,
            Font=new Font("Segoe UI", 10F), BackColor=Color.White,
            ForeColor=Color.FromArgb(74, 46, 27), IntegralHeight=false }; }
        private static Button Action(string text)
        { return new Button { Text=text,AutoSize=true,MinimumSize=new Size(100,30),Margin=new Padding(4,5,8,5),BackColor=Color.FromArgb(236,226,206),FlatStyle=FlatStyle.Flat }; }
        private static DataGridView Grid()
        {
            return new DataGridView { Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                MultiSelect=false,RowHeadersVisible=false,BackgroundColor=Color.White };
        }
        private static FlowLayoutPanel Bar(int height)
        { return new FlowLayoutPanel { Dock=DockStyle.Top,Height=height,AutoScroll=true,WrapContents=true,Padding=new Padding(10,6,6,4) }; }
        private static void BindCombo(ComboBox c,DataTable table,string value,string display)
        { c.DataSource=table;c.ValueMember=value;c.DisplayMember=display; }
        private static int Selected(ComboBox c)
        { return c.SelectedValue is int?(int)c.SelectedValue:0; }
        private static int RowId(DataGridView grid,string col)
        {
            DataRowView row=grid.CurrentRow==null?null:grid.CurrentRow.DataBoundItem as DataRowView;
            return row==null?0:Db.Get<int>(row.Row[col]);
        }
        private void Reload()
        {
            // The verification-only view has no walk-in client or service catalog.
            if (wClient != null)
                BindCombo(wClient, ClientRepository.GetForCombo(), "client_id", "display_name");
            if (serviceCatalog != null)
            {
                instantCatalogTable = ServiceRepository.GetActiveForBooking().Copy();
                PopulateInstantCategories();
                FilterInstantCatalog();
                if (serviceCatalog.Rows.Count > 0)
                    serviceCatalog.ClearSelection();
            }
            UpdateInstantPreview();
            RefreshVisits(); RefreshPayments(); RefreshInstantPayments();
        }
        // Instant service starts at the next real minute, not a preconfigured interval.
        // Additional treatments for the same client are planned sequentially.
        private DateTime NextInstantStart(int serviceId)
        {
            DateTime now = DateTime.Now;
            DateTime start = new DateTime(now.Year, now.Month, now.Day,
                now.Hour, now.Minute, 0);
            DataRow service = serviceId > 0 ? ServiceRepository.GetById(serviceId) : null;
            bool massage = service != null && Convert.ToString(service["category_name"])
                .StartsWith("Massage", StringComparison.OrdinalIgnoreCase);
            DateTime opening = DateTime.Today.AddHours(massage ? 13 : 10);
            if (start < opening) start = opening;
            foreach (InstantServiceLine line in selectedLines)
            {
                DataRow prior = ServiceRepository.GetById(line.ServiceId);
                int minutes = prior == null ? 30 : Db.Get<int>(prior["duration_minutes"], 30);
                DateTime end = DateTime.Today.Add(line.StartTime).AddMinutes(minutes);
                if (start < end) start = end;
            }
            return start;
        }

        // A walk-in plan is a draft until staff press Proceed. Keep the displayed start times
        // in the future even when the operator spends several minutes selecting services.
        private void RefreshDraftStartTimes()
        {
            if (selectedLines.Count == 0) return;
            DateTime now = DateTime.Now;
            DateTime next = new DateTime(now.Year, now.Month, now.Day,
                now.Hour, now.Minute, 0);
            bool changed = false;
            foreach (InstantServiceLine line in selectedLines)
            {
                DataRow service = ServiceRepository.GetById(line.ServiceId);
                if (service == null) continue;
                bool massage = Convert.ToString(service["category_name"])
                    .StartsWith("Massage", StringComparison.OrdinalIgnoreCase);
                DateTime opens = DateTime.Today.AddHours(massage ? 13 : 10);
                if (next < opens) next = opens;
                if (line.StartTime != next.TimeOfDay)
                {
                    line.StartTime = next.TimeOfDay;
                    changed = true;
                }
                next = next.AddMinutes(Db.Get<int>(service["duration_minutes"], 30));
            }
            // Updating the visible times in place avoids tearing down an open
            // technician/nurse/room dropdown when the real clock advances.
            if (changed && selectedGrid != null && !selectedGrid.IsDisposed)
            {
                for (int row = 0; row < selectedLines.Count && row < selectedGrid.Rows.Count; row++)
                    selectedGrid.Rows[row].Cells["instantTime"].Value =
                        DateTime.Today.Add(selectedLines[row].StartTime).ToString("h:mm tt");
            }
        }

        private void UpdateInstantClock()
        {
            // All draft lines move forward with the real clock until confirmed.
            RefreshDraftStartTimes();
        }

        private void UpdateInstantPreview()
        {
            // The right column is a billing summary, as on New Appointment.
            // The service catalog selection only changes which service may be added.
            if (instantPreview != null)
                instantPreview.Text = "Subtotal                                      ₱" + instantSelectedTotalAmount.ToString("N2");
        }

        // Appointment-style cards: no floating tabs, fixed-size popups or overlapping docked headers.
        private static Panel InstantCard()
        {
            Panel card = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(255, 252, 247), BorderStyle = BorderStyle.None,
                Margin = Padding.Empty, Padding = Padding.Empty };
            card.Paint += delegate(object sender, PaintEventArgs e)
            {
                Panel current = sender as Panel;
                if (current == null || current.ClientSize.Width < 2 || current.ClientSize.Height < 2) return;
                using (Pen edge = new Pen(Theme.Border))
                    e.Graphics.DrawRectangle(edge, 0, 0,
                        current.ClientSize.Width - 1, current.ClientSize.Height - 1);
            };
            return card;
        }

        private static Label InstantHeading(string text)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI Semibold", 12.5F), ForeColor = Theme.PrimaryDark,
                Margin = Padding.Empty };
        }

        private static Label InstantFieldLabel(string text)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI Semibold", 9.5F), ForeColor = Theme.TextDark,
                Margin = Padding.Empty };
        }

        private static Control InstantBookingFieldLabel(string text)
        {
            bool required = text.EndsWith(" *", StringComparison.Ordinal);
            FlowLayoutPanel line = new FlowLayoutPanel { Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0), Padding = Padding.Empty, WrapContents = false };
            line.Controls.Add(new Label { Text = required ? text.Substring(0, text.Length - 2) : text,
                Font = new Font("Segoe UI Semibold", 9.5F), AutoSize = true,
                ForeColor = Theme.TextDark, Margin = Padding.Empty });
            if (required) line.Controls.Add(new Label { Text = "*", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9.5F), ForeColor = Color.Firebrick,
                Margin = new Padding(2, 0, 0, 0) });
            return line;
        }

        private static Panel InstantInput(Control control)
        {
            Panel frame = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 2, 8, 2),
                Padding = new Padding(6, 4, 6, 4) };
            control.Dock = DockStyle.Fill;
            control.Margin = Padding.Empty;
            TextBox txt = control as TextBox;
            if (txt != null) { txt.BorderStyle = BorderStyle.None; txt.BackColor = Color.White; }
            frame.Controls.Add(control);
            return frame;
        }

        private static Panel InstantHeaderInput(Control control, Padding margin)
        {
            Panel host = new Panel { Dock = DockStyle.Fill, Margin = margin,
                Padding = new Padding(1), BackColor = Theme.InputBorder };
            control.Dock = DockStyle.Fill;
            control.Margin = Padding.Empty;
            control.BackColor = Theme.InputBack;
            control.ForeColor = Theme.TextDark;
            ComboBox combo = control as ComboBox;
            if (combo != null) combo.FlatStyle = FlatStyle.Flat;
            host.Controls.Add(control);
            return host;
        }

        private static TableLayoutPanel InstantTwoFields()
        {
            TableLayoutPanel fields = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 2, 0, 2),
                Padding = Padding.Empty };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            return fields;
        }

        private static Panel InstantBillingField(string caption, Control input)
        {
            Panel border = new Panel { Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 8, 4), Padding = new Padding(1),
                BackColor = Theme.InputBorder };
            TableLayoutPanel field = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = Padding.Empty,
                Padding = new Padding(8, 5, 8, 7), BackColor = Color.White };
            field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            border.Controls.Add(field);
            bool required = caption.EndsWith(" *", StringComparison.Ordinal);
            FlowLayoutPanel label = new FlowLayoutPanel { Dock = DockStyle.Fill,
                Margin = Padding.Empty, Padding = Padding.Empty, WrapContents = false };
            label.Controls.Add(new Label { AutoSize = true,
                Text = required ? caption.Substring(0, caption.Length - 2) : caption,
                Font = new Font("Segoe UI", 8.7F), ForeColor = Theme.TextMuted });
            if (required) label.Controls.Add(new Label { AutoSize = true, Text = "*",
                Font = new Font("Segoe UI Semibold", 9F), ForeColor = Color.Firebrick,
                Margin = new Padding(2, 0, 0, 0) });
            field.Controls.Add(label, 0, 0);
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 1, 0, 0);
            input.MinimumSize = new Size(0, 30);
            input.Font = new Font("Segoe UI", 9.5F);
            input.BackColor = Theme.InputBack;
            input.ForeColor = Theme.TextDark;
            if (input is TextBox) ((TextBox)input).BorderStyle = BorderStyle.FixedSingle;
            ComboBox combo = input as ComboBox;
            if (combo != null) { combo.FlatStyle = FlatStyle.Standard; combo.DropDownStyle = ComboBoxStyle.DropDownList; }
            field.Controls.Add(input, 0, 1);
            return border;
        }

        private static TableLayoutPanel InstantField(string caption, Control control, bool required)
        {
            // Compact fixed-height inputs keep the layout close to New Appointment
            // and stop combo boxes from stretching vertically on taller rows.
            TableLayoutPanel field = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 3, Margin = new Padding(5, 3, 5, 1),
                Padding = Padding.Empty, BackColor = Color.White };
            field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 20F));
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            field.Controls.Add(InstantBookingFieldLabel(caption + (required ? " *" : "")), 0, 0);
            field.Controls.Add(InstantInput(control), 0, 1);
            return field;
        }

        private static Button InstantButton(string caption, bool primary)
        {
            Button button = new Button { Text = caption, AutoSize = false, Height = 36,
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                Font = new Font("Segoe UI Semibold", 9F),
                BackColor = primary ? Theme.Primary : Theme.Surface,
                ForeColor = primary ? Color.White : Color.FromArgb(144, 102, 42) };
            button.FlatAppearance.BorderColor = Color.FromArgb(174, 135, 74);
            button.FlatAppearance.BorderSize = 1;
            return button;
        }

        private static string InstantCategoryName(string name)
        {
            if (string.Equals(name, "Face Beautification", StringComparison.OrdinalIgnoreCase)) return "Face Care";
            if (string.Equals(name, "Hair Removal and Whitening", StringComparison.OrdinalIgnoreCase)) return "Hair Removal";
            if (string.Equals(name, "Massage - Feet", StringComparison.OrdinalIgnoreCase)) return "Foot Massage";
            if (string.Equals(name, "Massage - Hand", StringComparison.OrdinalIgnoreCase)) return "Hand Massage";
            if (string.Equals(name, "Massage - Full Body", StringComparison.OrdinalIgnoreCase)) return "Full Body Massage";
            return name;
        }

        private void PopulateInstantCategories()
        {
            if (instantCategoryButtons == null || instantCatalogTable == null) return;
            SortedSet<string> categories = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DataRow source in instantCatalogTable.Rows)
            {
                string category = Convert.ToString(source["category_name"]);
                if (!string.IsNullOrWhiteSpace(category)) categories.Add(category);
            }
            categories.Remove("Promotions");
            // Match the deterministic 4-column category grid from New Appointment.
            // The second shortcut matches New Appointment visually. Instant-service
            // promotions cannot be applied until the walk-in billing repository can
            // record a promotion safely; never silently charge an undiscounted price.
            const string promoShortcut = "__PROMOTIONS__";
            List<string> choices = new List<string> { "", promoShortcut };
            string[] standard = { "Botox", "Face Beautification", "Facial", "Glutathione",
                "Hair Removal and Whitening", "Slimming", "Nails", "Massage - Feet",
                "Massage - Hand", "Massage - Full Body" };
            foreach (string category in standard)
                if (categories.Remove(category)) choices.Add(category);
            choices.AddRange(categories);
            const int columns = 4;
            int rows = Math.Max(1, (choices.Count + columns - 1) / columns);
            instantCategoryButtons.SuspendLayout();
            try
            {
                instantCategoryButtons.Controls.Clear();
                instantCategoryButtons.ColumnStyles.Clear();
                instantCategoryButtons.RowStyles.Clear();
                instantCategoryButtons.ColumnCount = columns;
                instantCategoryButtons.RowCount = rows;
                for (int column = 0; column < columns; column++)
                    instantCategoryButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
                for (int row = 0; row < rows; row++)
                    instantCategoryButtons.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows));
                for (int index = 0; index < choices.Count; index++)
                {
                    string category = choices[index];
                    bool active = string.Equals(category, instantCategoryFilter, StringComparison.OrdinalIgnoreCase);
                    bool promoOnly = category == promoShortcut;
                    Button button = InstantButton(promoOnly ? "Promos" :
                        category.Length == 0 ? "All Services" : InstantCategoryName(category), active);
                    button.FlatAppearance.BorderColor = Theme.Border;
                    button.BackColor = active ? Theme.Primary : Color.FromArgb(255, 250, 242);
                    button.ForeColor = active ? Color.White : Theme.TextDark;
                    button.FlatAppearance.MouseOverBackColor = active ? Theme.PrimaryLight : Color.FromArgb(246, 237, 221);
                    button.Tag = category;
                    button.Dock = DockStyle.Fill;
                    button.Font = new Font("Segoe UI", 8.5F);
                    button.Margin = new Padding(3);
                    button.Padding = new Padding(4, 0, 4, 0);
                    button.UseMnemonic = false;
                    button.Click += delegate
                    {
                        if (promoOnly)
                        {
                            Messages.Info("Promotions are currently processed through New Appointment. " +
                                "Walk-in Service cannot apply a promo until its billing calculations are integrated.");
                            return;
                        }
                        instantCategoryFilter = Convert.ToString(button.Tag);
                        FilterInstantCatalog();
                        foreach (Control item in instantCategoryButtons.Controls)
                        {
                            Button other = item as Button;
                            if (other == null) continue;
                            bool chosen = string.Equals(Convert.ToString(other.Tag), instantCategoryFilter,
                                StringComparison.OrdinalIgnoreCase);
                            other.BackColor = chosen ? Theme.Primary : Color.FromArgb(255, 250, 242);
                            other.ForeColor = chosen ? Color.White : Theme.TextDark;
                            other.FlatAppearance.MouseOverBackColor = chosen ? Theme.PrimaryLight : Color.FromArgb(246, 237, 221);
                        }
                    };
                    instantCategoryButtons.Controls.Add(button, index % columns, index / columns);
                }
            }
            finally { instantCategoryButtons.ResumeLayout(true); }
        }

        private void FilterInstantCatalog()
        {
            if (instantCatalogTable == null || serviceCatalog == null) return;
            DataView view = new DataView(instantCatalogTable);
            if (!string.IsNullOrWhiteSpace(instantCategoryFilter))
                view.RowFilter = "category_name = '" + instantCategoryFilter.Replace("'", "''") + "'";
            serviceCatalog.DataSource = view;
            if (serviceCatalog.Rows.Count > 0) serviceCatalog.ClearSelection();
        }

        private IWin32Window InstantDialogOwner()
        {
            // Instant Service is hosted as a non-top-level Form inside Appointments.
            // Dialog ownership must therefore use the containing top-level window.
            Form owner = this.TopLevel ? this : this.ParentForm;
            return owner != null && owner.TopLevel ? (IWin32Window)owner : null;
        }

        private void BuildWalkIn()
        {
            TabPage page = new TabPage("Walk-in Service") { BackColor = Color.FromArgb(247, 241, 232) };
            tabs.TabPages.Add(page);
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Color.FromArgb(247, 241, 232) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            page.Controls.Add(root);

            // The Back and Proceed actions sit directly below the page title,
            // identical to the embedded New Appointment workspace toolbar.
            Panel actionBar = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                BackColor = Color.FromArgb(247, 241, 232), Padding = new Padding(18, 5, 18, 5) };
            Panel actionSurface = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(255, 251, 244), Padding = new Padding(10, 4, 10, 4) };
            actionBar.Controls.Add(actionSurface);
            root.Controls.Add(actionBar, 0, 0);

            // Mirror the embedded New Appointment workspace: identical canvas margin,
            // full-width 104px client header and a 64/36 service/payment split.
            Panel canvas = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(247, 241, 232),
                Padding = new Padding(18, 6, 18, 14) };
            root.Controls.Add(canvas, 0, 1);
            TableLayoutPanel body = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 104F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            canvas.Controls.Add(body);

            // ----- Client, date and walk-in source: same hierarchy as New Appointment.
            Panel headerCard = InstantCard();
            headerCard.Margin = new Padding(0, 0, 0, 12);
            headerCard.Padding = new Padding(16, 8, 16, 6);
            body.Controls.Add(headerCard, 0, 0);
            body.SetColumnSpan(headerCard, 2);
            TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 3, RowCount = 4, Margin = Padding.Empty };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 20F));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 37F));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            headerCard.Controls.Add(header);
            header.Controls.Add(InstantBookingFieldLabel("Client *"), 0, 0);
            header.Controls.Add(InstantBookingFieldLabel("Service Date *"), 1, 0);
            header.Controls.Add(InstantBookingFieldLabel("Service Type"), 2, 0);
            TableLayoutPanel clientPick = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 14, 0) };
            clientPick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            clientPick.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            clientPick.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            header.Controls.Add(clientPick, 0, 1);
            wClient = Combo(300);
            clientPick.Controls.Add(InstantHeaderInput(wClient, new Padding(0, 4, 8, 4)), 0, 0);
            wClient.SelectedValueChanged += delegate
            {
                if (selectedLines.Count == 0) return;
                selectedLines.Clear();
                UpdateSelectedServices();
            };
            Button addClient = InstantButton("+ Client", true);
            addClient.Dock = DockStyle.Top;
            addClient.Height = wClient.PreferredHeight;
            addClient.Margin = new Padding(0, 4, 0, 0);
            addClient.FlatAppearance.MouseOverBackColor = Theme.PrimaryLight;
            addClient.FlatAppearance.MouseDownBackColor = Theme.PrimaryDark;
            clientPick.Controls.Add(addClient, 1, 0);
            addClient.Click += delegate
            {
                using (ClientEditForm editor = new ClientEditForm())
                {
                    editor.EditId = 0;
                    if (editor.ShowDialog(InstantDialogOwner()) != DialogResult.OK) return;
                    try { Reload(); wClient.SelectedValue = editor.SavedClientId; }
                    catch (Exception ex) { Messages.DbError(ex); }
                }
            };
            instantDateDisplay = new Label { Text = DateTime.Today.ToString("MMM dd, yyyy"),
                Dock = DockStyle.Fill, BackColor = Theme.InputBack,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0),
                ForeColor = Theme.TextDark, Font = new Font("Segoe UI", 9.5F) };
            header.Controls.Add(InstantHeaderInput(instantDateDisplay, new Padding(0, 4, 12, 4)), 1, 1);
            Label serviceType = new Label { Text = "Walk-in Service",
                Dock = DockStyle.Fill, BackColor = Theme.InputBack,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0),
                ForeColor = Theme.TextDark, Font = new Font("Segoe UI", 9.5F) };
            header.Controls.Add(InstantHeaderInput(serviceType, new Padding(0, 4, 0, 4)), 2, 1);
            Panel headerDivider = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(211, 190, 157), Margin = Padding.Empty };
            header.Controls.Add(headerDivider, 0, 2);
            header.SetColumnSpan(headerDivider, 3);

            // ----- Left workspace: the same 61/39 split as New Appointment.
            TableLayoutPanel leftStack = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 12, 0),
                Padding = Padding.Empty };
            leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            leftStack.RowStyles.Add(new RowStyle(SizeType.Percent, 61F));
            leftStack.RowStyles.Add(new RowStyle(SizeType.Percent, 39F));
            body.Controls.Add(leftStack, 0, 1);

            // Available Services card, with category shortcuts and the familiar + column.
            Panel availableCard = InstantCard();
            availableCard.Margin = new Padding(0, 0, 0, 10);
            availableCard.Padding = Padding.Empty;
            leftStack.Controls.Add(availableCard, 0, 0);
            TableLayoutPanel availableLayout = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 3, Margin = Padding.Empty,
                Padding = new Padding(14, 10, 14, 10) };
            availableLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            availableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 126F));
            availableLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            availableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            availableCard.Controls.Add(availableLayout);
            TableLayoutPanel catalogHeader = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            catalogHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            catalogHeader.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            catalogHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            availableLayout.Controls.Add(catalogHeader, 0, 0);
            catalogHeader.Controls.Add(InstantHeading("Available Services"), 0, 0);
            instantCategoryButtons = new TableLayoutPanel { Dock = DockStyle.Fill,
                AutoScroll = false, Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Color.FromArgb(255, 252, 247),
                GrowStyle = TableLayoutPanelGrowStyle.FixedSize };
            catalogHeader.Controls.Add(instantCategoryButtons, 0, 1);
            serviceCatalog = new DataGridView { Dock = DockStyle.Fill, BackgroundColor = Color.White,
                AutoGenerateColumns = false, ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                RowHeadersVisible = false, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Margin = new Padding(0, 6, 0, 5) };
            StyleInstantBookingGrid(serviceCatalog, false);
            serviceCatalog.RowTemplate.Height = 44;
            serviceCatalog.AllowUserToResizeRows = false;
            serviceCatalog.ColumnHeadersHeight = 36;
            serviceCatalog.BorderStyle = BorderStyle.None;
            serviceCatalog.ScrollBars = ScrollBars.Vertical;
            serviceCatalog.Columns.Add(new DataGridViewTextBoxColumn {
                DataPropertyName = "service_name", HeaderText = "Service",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 180 });
            serviceCatalog.Columns.Add(new DataGridViewTextBoxColumn {
                DataPropertyName = "price", HeaderText = "Price", MinimumWidth = 84,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 96,
                DefaultCellStyle = new DataGridViewCellStyle { Format = "₱#,##0.00" } });
            serviceCatalog.Columns.Add(new DataGridViewTextBoxColumn {
                DataPropertyName = "duration_minutes", HeaderText = "Duration", MinimumWidth = 74,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 84,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter } });
            DataGridViewButtonColumn plus = new DataGridViewButtonColumn {
                Name = "instantAdd", HeaderText = "", Text = "+", UseColumnTextForButtonValue = true,
                FlatStyle = FlatStyle.Flat, Width = 43, MinimumWidth = 43,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None };
            plus.DefaultCellStyle.BackColor = Color.FromArgb(157, 112, 43);
            plus.DefaultCellStyle.ForeColor = Color.White;
            plus.DefaultCellStyle.SelectionBackColor = Color.FromArgb(157, 112, 43);
            plus.DefaultCellStyle.SelectionForeColor = Color.White;
            plus.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 12F);
            serviceCatalog.Columns.Add(plus);
            serviceCatalog.Resize += delegate
            {
                if (serviceCatalog.Columns.Count < 4) return;
                int width = Math.Max(560, serviceCatalog.ClientSize.Width);
                serviceCatalog.Columns[1].Width = width < 760 ? 86 : 96;
                serviceCatalog.Columns[2].Width = width < 760 ? 76 : 84;
            };
            // Draw every + with the same visible gold fill; alternating-row styles
            // otherwise cause the Windows Forms button cells to look blank.
            serviceCatalog.CellPainting += delegate(object sender, DataGridViewCellPaintingEventArgs e)
            {
                if (e.RowIndex >= 0 && e.ColumnIndex >= 0 &&
                    serviceCatalog.Columns[e.ColumnIndex].Name == "instantAdd")
                    PaintInstantAction(e, true);
            };
            serviceCatalog.CellContentClick += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 ||
                    serviceCatalog.Columns[e.ColumnIndex].Name != "instantAdd") return;
                DataRowView item = serviceCatalog.Rows[e.RowIndex].DataBoundItem as DataRowView;
                if (item == null) return;
                try { AddSelectedInstantService(Db.Get<int>(item["service_id"])); }
                catch (Exception ex) { Messages.DbError(ex); }
            };
            availableLayout.Controls.Add(serviceCatalog, 0, 1);
            Label hours = new Label { Dock = DockStyle.Fill,
                Text = "TIME AVAILABILITY   •   Aesthetics: 10:00 AM – 8:00 PM   •   Massage: 1:00 PM – 10:00 PM",
                BackColor = Color.FromArgb(249, 239, 217),
                ForeColor = Color.FromArgb(106, 75, 36), Font = new Font("Segoe UI", 8.5F),
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 0, 0),
                Margin = new Padding(0, 6, 0, 0) };
            availableLayout.Controls.Add(hours, 0, 2);

            // Selected Services card, identical add/remove principle to New Appointment.
            Panel selectedCard = InstantCard();
            selectedCard.Padding = new Padding(14, 8, 14, 10);
            selectedCard.Margin = Padding.Empty;
            leftStack.Controls.Add(selectedCard, 0, 1);
            TableLayoutPanel selectedLayout = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            selectedLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            selectedLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            selectedLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            selectedCard.Controls.Add(selectedLayout);
            selectionSummary = InstantHeading("Selected Services (0/3)");
            selectedLayout.Controls.Add(selectionSummary, 0, 0);
            selectedGrid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false,
                ReadOnly = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                RowHeadersVisible = false, MultiSelect = false, BackgroundColor = Color.White,
                EditMode = DataGridViewEditMode.EditOnEnter,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Margin = new Padding(0, 4, 0, 0) };
            StyleInstantBookingGrid(selectedGrid, true);
            // Theme defaults to a read-only list; override it for these per-line
            // assignment dropdowns after applying the common colors and fonts.
            selectedGrid.ReadOnly = false;
            selectedGrid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            selectedGrid.EditMode = DataGridViewEditMode.EditOnEnter;
            selectedGrid.RowTemplate.Height = 40;
            selectedGrid.ColumnHeadersHeight = 36;
            selectedGrid.BorderStyle = BorderStyle.None;
            selectedGrid.ScrollBars = ScrollBars.Vertical;
            selectedGrid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "instantServiceName", HeaderText = "Service", FillWeight = 24F, ReadOnly = true });
            selectedGrid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "instantTime", HeaderText = "Time", FillWeight = 12F, ReadOnly = true });
            selectedGrid.Columns.Add(new DataGridViewComboBoxColumn {
                Name = "instantTech", HeaderText = "Assigned Staff", FillWeight = 21F,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat });
            selectedGrid.Columns.Add(new DataGridViewComboBoxColumn {
                Name = "instantNurse", HeaderText = "Nurse Support", FillWeight = 17F,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat });
            selectedGrid.Columns.Add(new DataGridViewComboBoxColumn {
                Name = "instantRoom", HeaderText = "Room", FillWeight = 16F,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat });
            selectedGrid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "instantPrice", HeaderText = "Price", FillWeight = 10F, ReadOnly = true });
            DataGridViewButtonColumn minus = new DataGridViewButtonColumn {
                Name = "instantRemove", HeaderText = "", Text = "−", UseColumnTextForButtonValue = true,
                FlatStyle = FlatStyle.Flat, Width = 42, MinimumWidth = 42, ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None };
            selectedGrid.Columns.Add(minus);
            foreach (DataGridViewColumn column in selectedGrid.Columns)
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
            selectedGrid.CurrentCellDirtyStateChanged += delegate
            {
                if (selectedGrid.IsCurrentCellDirty)
                    selectedGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            selectedGrid.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (updatingInstantSelection || e.RowIndex < 0 || e.RowIndex >= selectedLines.Count ||
                    e.ColumnIndex < 0) return;
                UpdateInstantLineAssignment(e.RowIndex, selectedGrid.Columns[e.ColumnIndex].Name);
            };
            selectedGrid.CellContentClick += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.RowIndex >= selectedLines.Count || e.ColumnIndex < 0 ||
                    selectedGrid.Columns[e.ColumnIndex].Name != "instantRemove") return;
                selectedLines.RemoveAt(e.RowIndex);
                UpdateSelectedServices();
                UpdateInstantClock();
            };
            selectedGrid.CellPainting += delegate(object sender, DataGridViewCellPaintingEventArgs e)
            {
                if (e.RowIndex >= 0 && e.ColumnIndex >= 0 &&
                    selectedGrid.Columns[e.ColumnIndex].Name == "instantRemove")
                    PaintInstantAction(e, false);
            };
            selectedGrid.DataError += delegate(object sender, DataGridViewDataErrorEventArgs e)
            {
                // A choice may become inactive while the form is open. Server-side
                // validation will reject it at save; do not crash during grid repaint.
                e.ThrowException = false;
            };
            selectedLayout.Controls.Add(selectedGrid, 0, 1);
            UpdateSelectedServices();

            // ----- Billing / Initial Payment mirrors New Appointment. Staff and room
            // assignments are made while adding a service, not in this billing panel.
            Panel billingCard = InstantCard();
            billingCard.Padding = Padding.Empty;
            body.Controls.Add(billingCard, 1, 1);
            TableLayoutPanel billing = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 9, Margin = Padding.Empty,
                Padding = new Padding(14, 12, 14, 14) };
            billing.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            billing.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            billing.RowStyles.Add(new RowStyle(SizeType.Absolute, 120F));
            billing.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));
            billing.RowStyles.Add(new RowStyle(SizeType.Absolute, 94F));
            billing.RowStyles.Add(new RowStyle(SizeType.Absolute, 94F));
            billing.RowStyles.Add(new RowStyle(SizeType.Absolute, 92F));
            billing.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));
            billing.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            billing.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));
            billingCard.Controls.Add(billing);
            billing.Controls.Add(InstantHeading("Billing / Payment"), 0, 0);

            // On shorter screens the bottom of this card (instruction text and the
            // "Proceed with Walk-in Service" button) was cut off. Let the card scroll
            // vertically once it is shorter than the height its rows need. Row heights
            // are read at runtime because Windows display scaling enlarges them.
            billingCard.AutoScroll = true;
            EventHandler fitBillingCard = delegate
            {
                float needed = billing.Padding.Vertical + 56F; // 56 = room for the instruction text
                foreach (RowStyle style in billing.RowStyles)
                {
                    if (style.SizeType == SizeType.Absolute) needed += style.Height;
                }
                int minHeight = (int)Math.Ceiling(needed);
                if (billingCard.AutoScrollMinSize.Height != minHeight)
                    billingCard.AutoScrollMinSize = new Size(0, minHeight);
            };
            billingCard.SizeChanged += fitBillingCard;
            fitBillingCard(billingCard, EventArgs.Empty);

            Panel summary = new Panel { Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(249, 241, 226), Margin = new Padding(0, 2, 0, 6),
                Padding = new Padding(12, 9, 12, 8) };
            billing.Controls.Add(summary, 0, 1);
            Label summaryTitle = new Label { Text = "Service Summary", Dock = DockStyle.Top,
                Height = 22, Font = new Font("Segoe UI Semibold", 9.5F),
                ForeColor = Theme.TextDark };
            summary.Controls.Add(summaryTitle);
            instantPreview = new Label { Dock = DockStyle.Top, Height = 27,
                Font = new Font("Segoe UI", 9F), ForeColor = Theme.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Subtotal                                      ₱0.00" };
            summary.Controls.Add(instantPreview);
            instantPreview.BringToFront();
            instantTotal = new Label { Dock = DockStyle.Bottom, Height = 42,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Total Cost                              ₱0.00",
                Font = new Font("Segoe UI Semibold", 16F),
                ForeColor = Theme.PrimaryDark };
            summary.Controls.Add(instantTotal);

            instantPaymentNotice = new Label { Dock = DockStyle.Fill,
                Text = "No payment is required for this booking.",
                BackColor = Color.FromArgb(239, 247, 241), ForeColor = Theme.Success,
                Font = new Font("Segoe UI Semibold", 10.5F),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 8, 12, 8),
                Margin = new Padding(0, 0, 0, 6) };
            billing.Controls.Add(instantPaymentNotice, 0, 2);
            wMethod = Combo(140);
            wMethod.Items.AddRange(new object[] { "Cash", "E-Wallet", "Bank Transfer" });
            wMethod.SelectedIndex = 0;
            instantPaymentAmount = new TextBox { ReadOnly = true, BackColor = Theme.InputBack,
                Text = "0.00", Font = new Font("Segoe UI Semibold", 10F), TextAlign = HorizontalAlignment.Left };
            instantTendered = new TextBox { Font = new Font("Segoe UI", 10F), TextAlign = HorizontalAlignment.Left };
            instantChange = new Label { Text = "₱0.00", Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0),
                Font = new Font("Segoe UI Semibold", 10F), ForeColor = Color.FromArgb(32, 125, 87),
                BackColor = Color.FromArgb(236, 247, 241) };
            wReference = new TextBox { Font = new Font("Segoe UI", 10F) };
            Label recordedBy = new Label { Text = (Session.FullName ?? "Signed-in staff") + " (signed-in account)",
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9F), BackColor = Color.FromArgb(249, 241, 226),
                ForeColor = Color.FromArgb(89, 59, 32), Padding = new Padding(8, 0, 0, 0) };

            TableLayoutPanel payment1 = InstantTwoFields();
            payment1.Controls.Add(InstantBillingField("Payment Method *", wMethod), 0, 0);
            payment1.Controls.Add(InstantBillingField("Payment Amount *", instantPaymentAmount), 1, 0);
            billing.Controls.Add(payment1, 0, 3);
            TableLayoutPanel payment2 = InstantTwoFields();
            payment2.Controls.Add(InstantBillingField("Cash Tendered *", instantTendered), 0, 0);
            Panel changeCard = InstantCard();
            changeCard.Margin = new Padding(6, 5, 0, 5);
            changeCard.Padding = new Padding(10, 6, 10, 6);
            Label changeTitle = new Label { Text = "Change", Dock = DockStyle.Top, Height = 22,
                Font = new Font("Segoe UI", 8.8F), ForeColor = Theme.TextMuted };
            changeCard.Controls.Add(changeTitle);
            instantChange.Dock = DockStyle.Fill;
            instantChange.Padding = Padding.Empty;
            instantChange.BackColor = Color.FromArgb(255, 252, 247);
            instantChange.Font = new Font("Segoe UI Semibold", 13F);
            changeCard.Controls.Add(instantChange);
            payment2.Controls.Add(changeCard, 1, 0);
            billing.Controls.Add(payment2, 0, 4);
            TableLayoutPanel payment3 = InstantTwoFields();
            payment3.Controls.Add(InstantBillingField("Reference No. (E-Wallet / Bank) *", wReference), 0, 0);
            payment3.Controls.Add(InstantBillingField("Recorded by (automatic)", recordedBy), 1, 0);
            billing.Controls.Add(payment3, 0, 5);

            Label verificationStatus = new Label { Dock = DockStyle.Fill,
                Margin = new Padding(4, 8, 0, 6), Font = new Font("Segoe UI", 9F),
                ForeColor = Theme.TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            billing.Controls.Add(verificationStatus, 0, 6);
            Label billingInstruction = new Label { Dock = DockStyle.Fill,
                Margin = new Padding(0, 8, 0, 0), Padding = new Padding(12, 10, 12, 10),
                BackColor = Color.FromArgb(248, 245, 238), ForeColor = Theme.TextMuted,
                Font = new Font("Segoe UI", 8.7F), TextAlign = ContentAlignment.TopLeft,
                Text = "Same-day walk-in single-session services require full payment." };
            billing.Controls.Add(billingInstruction, 0, 7);
            wMethod.SelectedIndexChanged += delegate
            {
                bool cash = Convert.ToString(wMethod.SelectedItem) == "Cash";
                wReference.Enabled = !cash;
                instantTendered.Enabled = cash;
                instantTendered.BackColor = cash ? Color.White : Color.FromArgb(244, 239, 231);
                verificationStatus.Text = cash ? "Cash payment recorded upon confirmation" :
                    "Electronic payment recorded using the entered reference";
                UpdateInstantChange();
            };
            verificationStatus.Text = "Cash payment recorded upon confirmation";
            instantTendered.TextChanged += delegate { UpdateInstantChange(); };
            wReference.Enabled = false;
            UpdateSelectedServices();
            UpdateInstantClock();

            // Keep navigation near the title; place the primary checkout action below Billing.
            FlowLayoutPanel instantActions = new FlowLayoutPanel();
            instantActions.Dock = DockStyle.Left;
            instantActions.Width = 200;
            instantActions.Height = 42;
            instantActions.WrapContents = false;
            instantActions.FlowDirection = FlowDirection.LeftToRight;
            instantActions.Margin = Padding.Empty;
            instantActions.Padding = Padding.Empty;
            actionSurface.Controls.Add(instantActions);

            Button back = InstantButton("← Back to Schedules", false);
            back.Dock = DockStyle.None;
            back.Size = new Size(180, 36);
            back.Margin = new Padding(0, 0, 8, 0);
            Theme.StyleSecondaryButton(back);
            instantActions.Controls.Add(back);
            back.Click += delegate { Close(); };

            // Place the final checkout button directly beneath the billing details,
            // aligned to the right edge of that card, instead of in the page header.
            TableLayoutPanel checkoutActions = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Margin = Padding.Empty, Padding = new Padding(0, 9, 0, 0),
                BackColor = Theme.Surface
            };
            checkoutActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            checkoutActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 244F));
            checkoutActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            checkoutActions.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            billing.Controls.Add(checkoutActions, 0, 8);
            Button proceed = InstantButton("Proceed with Walk-in Service   →", true);
            proceed.Dock = DockStyle.None;
            proceed.Size = new Size(232, 36);
            proceed.Margin = Padding.Empty;
            Theme.StylePrimaryButton(proceed);
            proceed.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            proceed.Margin = new Padding(6, 0, 6, 0);
            checkoutActions.Controls.Add(proceed, 1, 0);

            proceed.Click += delegate
            {
                if (Selected(wClient) <= 0 || selectedLines.Count < 1 || selectedLines.Count > 3)
                { Messages.Warn("Choose a client and add one to three services before proceeding."); return; }
                bool cashPayment = Convert.ToString(wMethod.SelectedItem) == "Cash";
                if (!cashPayment && string.IsNullOrWhiteSpace(wReference.Text))
                { Messages.Warn("Enter the bank or E-Wallet transfer reference."); return; }
                if (cashPayment)
                {
                    decimal tendered;
                    if (!decimal.TryParse(instantTendered.Text, out tendered) || tendered < InstantSelectedTotal())
                    { Messages.Warn("Cash tendered must cover the full cost of the selected services."); return; }
                }
                // Check the inline dropdown values before committing the atomic visit.
                foreach (InstantServiceLine line in selectedLines)
                {
                    if (line.TechnicianId <= 0 || line.RoomId <= 0)
                    { Messages.Warn("Assign an active technician and room to every selected service."); return; }
                    if (AppointmentRepository.ServiceRequiresNurseAssistant(line.ServiceId) &&
                        (line.NurseId <= 0 || line.NurseId == line.TechnicianId))
                    { Messages.Warn("Assign a separate Nurse to every treatment that requires nurse support."); return; }
                }
                // Reassign start times using the current clock at confirmation, not
                // the time the page was first opened or a fixed scheduling interval.
                RefreshDraftStartTimes();
                try
                {
                    if (!Messages.Confirm("Proceed with " + selectedLines.Count +
                        " walk-in service(s) today? All staff and room slots will be reserved.")) return;
                    int id = ServiceOperationsRepository.StartInstantVisits(Selected(wClient),
                        new List<InstantServiceLine>(selectedLines), Convert.ToString(wMethod.SelectedItem), wReference.Text);
                    selectedLines.Clear(); UpdateSelectedServices();
                    instantTendered.Clear(); wReference.Clear(); UpdateInstantChange();
                    RefreshVisits();
                    Messages.Info("Walk-in service transaction #" + id + " saved. " +
                        "Electronic payments require independent verification in Billing.");
                }
                catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
                catch (Exception ex) { Messages.DbError(ex); }
            };
        }

        private void ShowInstantVisits()
        {
            using (Form dialog = new Form())
            {
                dialog.Text = "Today's Walk-in Services | Little Erese's";
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.Size = new Size(1120, 650);
                dialog.MinimumSize = new Size(780, 470);
                dialog.BackColor = Color.FromArgb(247, 241, 232);
                dialog.Font = new Font("Segoe UI", 9.5F);
                TableLayoutPanel visitLayout = new TableLayoutPanel { Dock = DockStyle.Fill,
                    ColumnCount = 1, RowCount = 3, Padding = Padding.Empty };
                visitLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                visitLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));
                visitLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
                visitLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65F));
                dialog.Controls.Add(visitLayout);
                Panel toolbar = new Panel { Dock = DockStyle.Fill,
                    Padding = new Padding(15, 12, 15, 6), BackColor = Color.White };
                visitLayout.Controls.Add(toolbar, 0, 0);
                Label heading = new Label { Text = "Today's Walk-in Services", Dock = DockStyle.Top,
                    Height = 37, Font = new Font("Segoe UI Semibold", 17F),
                    ForeColor = Color.FromArgb(75, 49, 30) };
                toolbar.Controls.Add(heading);
                visits = Grid();
                Theme.StyleGrid(visits);
                visits.RowTemplate.Height = 32;
                Panel gridHost = new Panel { Dock = DockStyle.Fill,
                    Padding = new Padding(15, 8, 15, 4) };
                gridHost.Controls.Add(visits);
                visitLayout.Controls.Add(gridHost, 0, 1);
                Panel bottom = new Panel { Dock = DockStyle.Fill,
                    Padding = new Padding(14, 11, 14, 12), BackColor = Color.White };
                visitLayout.Controls.Add(bottom, 0, 2);
                Button complete = InstantButton("Complete Selected Visit", true);
                complete.Width = 184; complete.Dock = DockStyle.Right;
                bottom.Controls.Add(complete);
                Button print = InstantButton("Print Service Statement", false);
                print.Width = 187; print.Dock = DockStyle.Right;
                bottom.Controls.Add(print);
                Button close = InstantButton("Close", false);
                close.Width = 105; close.Dock = DockStyle.Left;
                bottom.Controls.Add(close);
                close.Click += delegate { dialog.Close(); };
                complete.Click += delegate
                {
                    int id = RowId(visits, "visit_id");
                    if (id == 0) return;
                    if (!Messages.Confirm("Confirm this service actually finished? The room becomes free.")) return;
                    try { ServiceOperationsRepository.CompleteInstantVisit(id); RefreshVisits(); }
                    catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
                    catch (Exception ex) { Messages.DbError(ex); }
                };
                print.Click += delegate
                {
                    int id = RowId(visits, "visit_id");
                    if (id > 0) PrintVisit(id);
                };
                try { RefreshVisits(); dialog.ShowDialog(InstantDialogOwner()); }
                finally { visits = null; }
            }
        }
        private void RefreshVisits()
        { if(visits!=null && !visits.IsDisposed)visits.DataSource=ServiceOperationsRepository.GetInstantVisits(); }
        // Render the service-specific assignments inline (the same interaction as
        // New Appointment). Technicians and nurses are editable per service line.
        private void UpdateSelectedServices()
        {
            if (selectedGrid == null || selectionSummary == null) return;
            updatingInstantSelection = true;
            try
            {
                selectedGrid.Rows.Clear();
                decimal total = 0m;
                foreach (InstantServiceLine line in selectedLines)
                {
                    DataRow service = ServiceRepository.GetById(line.ServiceId);
                    if (service == null) continue;
                    decimal price = Db.Get<decimal>(service["price"]);
                    total += price;
                    int rowIndex = selectedGrid.Rows.Add();
                    DataGridViewRow row = selectedGrid.Rows[rowIndex];
                    row.Cells["instantServiceName"].Value = Convert.ToString(service["service_name"]);
                    row.Cells["instantTime"].Value = DateTime.Today.Add(line.StartTime).ToString("h:mm tt");
                    row.Cells["instantPrice"].Value = "₱" + price.ToString("N2");

                    string specialty = UserRepository.RequiredSpecialtyForCategory(
                        Convert.ToString(service["category_name"]));
                    DataTable staff = UserRepository.GetActiveStaffBySpecialty(specialty);
                    DataGridViewComboBoxCell technician = (DataGridViewComboBoxCell)row.Cells["instantTech"];
                    technician.DisplayMember = "full_name";
                    technician.ValueMember = "user_id";
                    technician.DataSource = staff;
                    if (ContainsUserId(staff, line.TechnicianId)) technician.Value = line.TechnicianId;

                    bool nurseRequired = AppointmentRepository.ServiceRequiresNurseAssistant(line.ServiceId);
                    DataTable nurses = NurseChoices(nurseRequired);
                    DataGridViewComboBoxCell nurse = (DataGridViewComboBoxCell)row.Cells["instantNurse"];
                    nurse.DisplayMember = "full_name";
                    nurse.ValueMember = "user_id";
                    nurse.DataSource = nurses;
                    if (ContainsUserId(nurses, line.NurseId)) nurse.Value = line.NurseId;

                    DataTable rooms = ServiceOperationsRepository.GetActiveRooms(line.ServiceId);
                    DataGridViewComboBoxCell room = (DataGridViewComboBoxCell)row.Cells["instantRoom"];
                    room.DisplayMember = "display_name";
                    room.ValueMember = "room_id";
                    room.DataSource = rooms;
                    if (ContainsUserId(rooms, line.RoomId, "room_id")) room.Value = line.RoomId;
                }
                instantSelectedTotalAmount = total;
                selectionSummary.Text = "Selected Services (" + selectedLines.Count + "/3)";
                if (instantTotal != null) instantTotal.Text = "Total Cost                              ₱" + total.ToString("N2");
                UpdateInstantPreview();
                if (instantPaymentAmount != null) instantPaymentAmount.Text = total.ToString("N2");
                if (instantPaymentNotice != null)
                    instantPaymentNotice.Text = total <= 0m
                        ? "No payment is required for this booking."
                        : "Same-day walk-in services require full payment.";
            }
            finally { updatingInstantSelection = false; }
            UpdateInstantChange();
        }

        private static bool ContainsUserId(DataTable options, int id, string idColumn = "user_id")
        {
            foreach (DataRow candidate in options.Rows)
                if (Db.Get<int>(candidate[idColumn]) == id) return true;
            return false;
        }

        private static string ChoiceDisplay(DataGridViewComboBoxCell cell, int id)
        {
            DataTable options = cell.DataSource as DataTable;
            if (options == null) return "";
            foreach (DataRow choice in options.Rows)
                if (Db.Get<int>(choice[cell.ValueMember]) == id)
                    return Convert.ToString(choice[cell.DisplayMember]);
            return "";
        }

        private static DataTable NurseChoices(bool required)
        {
            DataTable result = new DataTable();
            result.Columns.Add("user_id", typeof(int));
            result.Columns.Add("full_name", typeof(string));
            if (!required) result.Rows.Add(0, "Not required");
            DataTable nurses = ServiceOperationsRepository.GetActiveNurses();
            foreach (DataRow nurse in nurses.Rows)
                result.Rows.Add(Db.Get<int>(nurse["user_id"]), Db.Get<string>(nurse["full_name"]));
            return result;
        }

        private void UpdateInstantLineAssignment(int rowIndex, string columnName)
        {
            InstantServiceLine line = selectedLines[rowIndex];
            DataGridViewRow row = selectedGrid.Rows[rowIndex];
            int id;
            if (columnName == "instantTech")
            {
                DataGridViewComboBoxCell cell = (DataGridViewComboBoxCell)row.Cells["instantTech"];
                id = Db.Get<int>(cell.Value);
                line.TechnicianId = id;
                line.TechnicianName = ChoiceDisplay(cell, id);
            }
            else if (columnName == "instantNurse")
            {
                line.NurseId = Db.Get<int>(row.Cells["instantNurse"].Value);
            }
            else if (columnName == "instantRoom")
            {
                DataGridViewComboBoxCell cell = (DataGridViewComboBoxCell)row.Cells["instantRoom"];
                id = Db.Get<int>(cell.Value);
                line.RoomId = id;
                line.RoomName = ChoiceDisplay(cell, id);
            }
        }

        private decimal InstantSelectedTotal()
        {
            return instantSelectedTotalAmount;
        }

        private void UpdateInstantChange()
        {
            if (instantChange == null) return;
            decimal tendered;
            decimal.TryParse(instantTendered == null ? "" : instantTendered.Text, out tendered);
            decimal change = tendered - InstantSelectedTotal();
            instantChange.Text = "₱" + (change > 0m ? change : 0m).ToString("N2");
        }

        private void AddSelectedInstantService(int serviceId)
        {
            if (selectedLines.Count >= 3)
            { Messages.Warn("An instant transaction may contain only one to three services."); return; }
            if (serviceId <= 0) return;
            DataRow service = ServiceRepository.GetById(serviceId);
            if (service == null) { Messages.Warn("The selected service is no longer available."); return; }
            foreach (InstantServiceLine existing in selectedLines)
                if (existing.ServiceId == serviceId)
                { Messages.Warn("This service is already selected. Remove it before adding it again."); return; }
            string specialty = UserRepository.RequiredSpecialtyForCategory(
                Convert.ToString(service["category_name"]));
            DataTable technicians = UserRepository.GetActiveStaffBySpecialty(specialty);
            DataTable rooms = ServiceOperationsRepository.GetActiveRooms(serviceId);
            if (technicians.Rows.Count == 0 || rooms.Rows.Count == 0)
            { Messages.Warn("An active " + specialty + " and a compatible treatment room are needed."); return; }
            bool nurseRequired = AppointmentRepository.ServiceRequiresNurseAssistant(serviceId);
            DataTable nurseChoices = NurseChoices(nurseRequired);
            if (nurseRequired && nurseChoices.Rows.Count == 0)
            { Messages.Warn("This service requires an active nurse. Activate one in Staff Management first."); return; }
            int duration = Db.Get<int>(service["duration_minutes"], 30);
            DateTime proposed = NextInstantStart(serviceId);
            TimeSpan at = proposed.TimeOfDay;
            bool massage = Convert.ToString(service["category_name"])
                .StartsWith("Massage", StringComparison.OrdinalIgnoreCase);
            TimeSpan closing = TimeSpan.FromHours(massage ? 22 : 20);
            if (proposed.Date != DateTime.Today || at.Add(TimeSpan.FromMinutes(duration)) > closing)
            { Messages.Warn("There is not enough time today to finish this service before closing."); return; }
            DataRow tech = technicians.Rows[0];
            DataRow room = rooms.Rows[0];
            selectedLines.Add(new InstantServiceLine {
                ServiceId = serviceId,
                TechnicianId = Db.Get<int>(tech["user_id"]),
                NurseId = nurseRequired ? Db.Get<int>(nurseChoices.Rows[0]["user_id"]) : 0,
                RoomId = Db.Get<int>(room["room_id"]),
                StartTime = at,
                TechnicianName = Db.Get<string>(tech["full_name"]),
                RoomName = Db.Get<string>(room["display_name"])
            });
            UpdateSelectedServices();
            UpdateInstantClock();
        }

        // Mirrors AppointmentForm.StyleBookingGrid, so the two screens use the
        // same row heights, colors, selection behavior and painted action cells.
        private static void StyleInstantBookingGrid(DataGridView grid, bool editable)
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

        // Uniform action cells so + and − remain visible on alternate rows.
        private static void PaintInstantAction(DataGridViewCellPaintingEventArgs e, bool add)
        {
            // Use the same opaque button painting and geometry as AppointmentForm.
            // This avoids white focus boxes and differently sized buttons on alternate rows.
            using (SolidBrush background = new SolidBrush(Theme.Surface))
                e.Graphics.FillRectangle(background, e.CellBounds);
            Rectangle rect = new Rectangle(e.CellBounds.Left + 1, e.CellBounds.Top + 1,
                Math.Max(1, e.CellBounds.Width - 2), Math.Max(1, e.CellBounds.Height - 2));
            using (SolidBrush brush = new SolidBrush(add ? Color.FromArgb(157, 112, 43) :
                Color.FromArgb(160, 71, 61)))
                e.Graphics.FillRectangle(brush, rect);
            using (Font actionFont = new Font("Segoe UI Semibold", 12F))
                TextRenderer.DrawText(e.Graphics, add ? "+" : "−", actionFont,
                    rect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine);
            e.Handled = true;
        }

        private void BuildPaymentReview()
        {
            TabPage page=new TabPage("Owner Payment Verification");tabs.TabPages.Add(page);
            payments=Grid();page.Controls.Add(payments);
            FlowLayoutPanel top=Bar(80);page.Controls.Add(top);
            top.Controls.Add(Caption("Confirmation details / bank evidence / rejection reason"));
            pNotes=new TextBox{Width=365,Height=58,Multiline=true,ScrollBars=ScrollBars.Vertical};top.Controls.Add(pNotes);
            pApprove=Action("Confirm Received");pReject=Action("Reject Payment");
            top.Controls.Add(pApprove);top.Controls.Add(pReject);
            Button refresh=Action("Refresh Pending");top.Controls.Add(refresh);
            pApprove.Click+=delegate { ReviewBill(true); };pReject.Click+=delegate { ReviewBill(false); };
            refresh.Click+=delegate { RefreshPayments(); };
            pApprove.Enabled=Session.IsAdmin;pReject.Enabled=Session.IsAdmin;
            Label notice=new Label{Dock=DockStyle.Bottom,Height=45,Text="Only the Admin may verify transfer settlement against an independent bank/e-wallet record. A screenshot or client-entered reference is not verification.",Padding=new Padding(16,8,8,4)};
            page.Controls.Add(notice);
        }
        private void BuildInstantPaymentReview()
        {
            TabPage page = new TabPage("Walk-in Service Payments");
            tabs.TabPages.Add(page);
            instantPayments = Grid();
            Theme.StyleGrid(instantPayments);
            page.Controls.Add(instantPayments);
            FlowLayoutPanel toolbar = Bar(95);
            page.Controls.Add(toolbar);
            toolbar.Controls.Add(Caption("Verification evidence / independent bank or E-Wallet transaction (required)"));
            instantReviewNote = new TextBox { Width = 380, Height = 64,
                Multiline = true, ScrollBars = ScrollBars.Vertical };
            toolbar.Controls.Add(instantReviewNote);
            Button approve = Action("Confirm Received");
            Button reject = Action("Reject Payment");
            Button refresh = Action("Refresh");
            toolbar.Controls.Add(approve);
            toolbar.Controls.Add(reject);
            toolbar.Controls.Add(refresh);
            approve.Enabled = Session.IsAdmin;
            reject.Enabled = Session.IsAdmin;
            approve.Click += delegate { ReviewInstantFromBilling(true); };
            reject.Click += delegate { ReviewInstantFromBilling(false); };
            refresh.Click += delegate { RefreshInstantPayments(); };
        }
        private void RefreshInstantPayments()
        {
            if (instantPayments != null) instantPayments.DataSource = ServiceOperationsRepository.GetPendingInstantPayments();
        }
        private void ReviewInstantFromBilling(bool approve)
        {
            int id = RowId(instantPayments, "visit_id");
            if (id <= 0) { Messages.Warn("Select an instant payment first."); return; }
            if (string.IsNullOrWhiteSpace(instantReviewNote.Text))
            { Messages.Warn("Provide independent bank/E-Wallet evidence or a reason for rejection."); return; }
            try
            {
                ServiceOperationsRepository.ReviewInstantPayment(id, approve, instantReviewNote.Text.Trim());
                instantReviewNote.Clear();
                RefreshInstantPayments();
                Messages.Info("Instant payment review saved.");
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private void RefreshPayments()
        { if(payments!=null)payments.DataSource=ServiceOperationsRepository.PendingPayments(); }
        private void ReviewBill(bool approve)
        {
            int id=RowId(payments,"payment_id");if(id<=0)return;
            try
            {
                ServiceOperationsRepository.ReviewPayment(id,approve,pNotes.Text);
                RefreshPayments();pNotes.Clear();Messages.Info("Payment #"+id+" reviewed and billing totals refreshed.");
            }
            catch(InvalidOperationException ex) { Messages.Warn(ex.Message); }
            catch(Exception ex) { Messages.DbError(ex); }
        }
        public static void PrintVisit(int id)
        {
            try
            {
                DataTable lines = ServiceOperationsRepository.GetInstantReceiptItems(id);
                if (lines.Rows.Count == 0) throw new InvalidOperationException("Visit not found.");
                DataRow main = lines.Rows[0];
                using (PrintDocument document = new PrintDocument())
                {
                    document.DocumentName = "LEAS-Service-Statement-" + id;
                    // Receipt length scales with service count, avoiding clipped multi-service totals.
                    document.DefaultPageSettings.PaperSize = new PaperSize("ServiceStatement80", 315,
                        Math.Max(760, 460 + lines.Rows.Count * 105));
                    document.DefaultPageSettings.Margins = new Margins(16, 16, 16, 16);
                    document.PrintPage += delegate(object sender, PrintPageEventArgs e)
                    {
                        float x = e.MarginBounds.Left;
                        float y = e.MarginBounds.Top;
                        float width = e.MarginBounds.Width;
                        Color dark = Color.FromArgb(83, 58, 41);
                        Color goldColor = Color.FromArgb(157, 113, 48);
                        Color ivory = Color.FromArgb(250, 243, 232);
                        using (Font brand = new Font("Georgia", 17F, FontStyle.Italic))
                        using (Font section = new Font("Segoe UI Semibold", 9F))
                        using (Font body = new Font("Segoe UI", 8.2F))
                        using (Font small = new Font("Segoe UI", 7.1F))
                        using (Font amount = new Font("Segoe UI Semibold", 15F))
                        using (Brush coffee = new SolidBrush(dark))
                        using (Brush gold = new SolidBrush(goldColor))
                        using (Brush light = new SolidBrush(ivory))
                        using (Pen line = new Pen(Color.FromArgb(210, 186, 148), 0.8F))
                        using (StringFormat centered = new StringFormat { Alignment = StringAlignment.Center,
                            LineAlignment = StringAlignment.Center })
                        using (StringFormat right = new StringFormat { Alignment = StringAlignment.Far })
                        {
                            // Elegant, centered brand masthead with a gold underline.
                            e.Graphics.FillRectangle(light, x, y, width, 100);
                            e.Graphics.DrawString("Little Erese's", brand, coffee,
                                new RectangleF(x + 3, y + 8, width - 6, 35), centered);
                            e.Graphics.DrawString("A E S T H E T I C S   &   S P A", small, gold,
                                new RectangleF(x + 3, y + 45, width - 6, 19), centered);
                            e.Graphics.DrawString("SERVICE PAYMENT ACKNOWLEDGMENT", small, coffee,
                                new RectangleF(x + 3, y + 68, width - 6, 17), centered);
                            e.Graphics.DrawLine(line, x + 14, y + 93, x + width - 14, y + 93);
                            y += 114;
                            e.Graphics.DrawString("REFERENCE", small, gold, x + 7, y);
                            e.Graphics.DrawString("LEAS-" + id.ToString("D6"), section, coffee,
                                new RectangleF(x + width / 2, y - 1, width / 2 - 9, 22), right); y += 26;
                            e.Graphics.DrawString("SERVICE DATE", small, gold, x + 7, y);
                            e.Graphics.DrawString(Db.Get<DateTime>(main["planned_start"]).ToString("MMM dd, yyyy"), body, coffee,
                                new RectangleF(x + width / 2 - 8, y, width / 2, 22), right); y += 25;
                            e.Graphics.DrawString("CLIENT", small, gold, x + 7, y); y += 18;
                            string client = Convert.ToString(main["first_name"]) + " " + Convert.ToString(main["last_name"]);
                            e.Graphics.DrawString(client, section, coffee, new RectangleF(x + 7, y, width - 14, 34)); y += 39;
                            e.Graphics.DrawLine(line, x + 5, y, x + width - 5, y); y += 12;
                            e.Graphics.DrawString("SERVICES AVAILED", small, gold, x + 7, y); y += 24;
                            decimal total = 0m;
                            int lineNumber = 1;
                            foreach (DataRow item in lines.Rows)
                            {
                                decimal price = Db.Get<decimal>(item["price"]); total += price;
                                e.Graphics.DrawString(lineNumber + ".  " + Convert.ToString(item["service_name"]), section, coffee,
                                    new RectangleF(x + 7, y, width - 14, 29)); y += 29;
                                e.Graphics.DrawString(Db.Get<DateTime>(item["planned_start"]).ToString("h:mm tt") +
                                    "  |  " + Convert.ToString(item["technician"]), small, coffee,
                                    new RectangleF(x + 12, y, width - 24, 22)); y += 24;
                                e.Graphics.DrawString("PHP " + price.ToString("N2"), body, gold,
                                    new RectangleF(x + 7, y, width - 14, 22), right); y += 27;
                                lineNumber++;
                            }
                            e.Graphics.DrawLine(line, x + 5, y + 2, x + width - 5, y + 2); y += 16;
                            e.Graphics.FillRectangle(light, x + 2, y, width - 4, 67);
                            e.Graphics.DrawString("TOTAL PAID", section, coffee, x + 14, y + 11);
                            e.Graphics.DrawString("PHP " + total.ToString("N2"), amount, coffee,
                                new RectangleF(x + 10, y + 31, width - 20, 32), right); y += 81;
                            e.Graphics.DrawString("PAYMENT", small, gold, x + 7, y);
                            e.Graphics.DrawString(Convert.ToString(main["payment_method"]), body, coffee,
                                new RectangleF(x + width / 2, y, width / 2 - 9, 22), right); y += 25;
                            e.Graphics.DrawString("STATUS", small, gold, x + 7, y);
                            e.Graphics.DrawString(Convert.ToString(main["verification_status"]), body, coffee,
                                new RectangleF(x + width / 2, y, width / 2 - 9, 22), right); y += 26;
                            string reference = Convert.ToString(main["reference_number"]);
                            if (!string.IsNullOrWhiteSpace(reference))
                            {
                                e.Graphics.DrawString("PAYMENT REFERENCE", small, gold, x + 7, y); y += 17;
                                e.Graphics.DrawString(reference, body, coffee,
                                    new RectangleF(x + 7, y, width - 14, 30)); y += 30;
                            }
                            e.Graphics.DrawString("Processed by " + Convert.ToString(main["recorded_by"]), small, coffee,
                                new RectangleF(x + 7, y, width - 14, 29)); y += 38;
                            e.Graphics.DrawLine(line, x + 5, y, x + width - 5, y); y += 13;
                            e.Graphics.DrawString("Thank you for visiting Little Erese's", section, gold,
                                new RectangleF(x + 3, y, width - 6, 34), centered); y += 35;
                            e.Graphics.DrawString("Payment acknowledgment only. Not a BIR-registered tax invoice.", small, coffee,
                                new RectangleF(x + 9, y, width - 18, 43), centered);
                        }
                        e.HasMorePages = false;
                    };
                    using (PrintPreviewDialog dialog = new PrintPreviewDialog
                        { Document = document, Width = 650, Height = 780 })
                        dialog.ShowDialog();
                }
            }
            catch (InvalidOperationException ex) { Messages.Warn(ex.Message); }
            catch (Exception ex) { Messages.DbError(ex); }
        }
        public static void ShowRescheduleService(IWin32Window owner,int serviceLineId)
        {
            if(serviceLineId<=0) { Messages.Warn("Select the service to reschedule first.");return; }
            using(Form dialog=new Form {Text="Reschedule Only This Service",Width=460,Height=350,
                StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false,MinimizeBox=false,Font=new Font("Segoe UI",10F)})
            {
                Label info=new Label{Text="Only this unused service moves. The original bill, payments and other services are unchanged.",
                    Left=20,Top=15,Width=410,Height=55};dialog.Controls.Add(info);
                DateTimePicker day=new DateTimePicker{Left=20,Top=80,Width=190,MinDate=DateTime.Today};dialog.Controls.Add(day);
                DateTimePicker time=new DateTimePicker{Left=230,Top=80,Width=170,Format=DateTimePickerFormat.Time,ShowUpDown=true};dialog.Controls.Add(time);
                Label label=new Label{Left=20,Top=125,Width=400,Height=24,Text="Reason (required; Admin approval within 3 days):"};dialog.Controls.Add(label);
                TextBox reason=new TextBox{Left=20,Top=153,Width=380,Height=70,Multiline=true};dialog.Controls.Add(reason);
                Button save=Action("Save Selected Service Only");save.Left=150;save.Top=238;save.Width=250;dialog.Controls.Add(save);
                save.Click+=delegate
                {
                    try
                    {
                        ServiceOperationsRepository.RescheduleService(serviceLineId,day.Value.Date,time.Value.TimeOfDay,reason.Text);
                        dialog.DialogResult=DialogResult.OK;dialog.Close();
                    }
                    catch(InvalidOperationException ex) { Messages.Warn(ex.Message); }
                    catch(Exception ex) { Messages.DbError(ex); }
                };
                if(dialog.ShowDialog(owner)==DialogResult.OK)Messages.Info("Only the selected service was rescheduled. Payments were not duplicated.");
            }
        }
    }
}
