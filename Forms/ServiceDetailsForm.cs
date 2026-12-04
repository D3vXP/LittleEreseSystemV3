using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Forms
{
    public sealed class ServiceDetailsForm : Form
    {
        public int ServiceId { get; set; }

        private Label lblCategoryValue;
        private Label lblNameValue;
        private Label lblPriceValue;
        private Label lblDurationValue;
        private Label lblSessionsValue;
        private Label lblStatusValue;
        private Label lblDescriptionValue;

        public ServiceDetailsForm()
        {
            BuildUi();
            Load += ServiceDetailsForm_Load;
        }

        private void BuildUi()
        {
            Text = "Service Details";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(620, 500);
            MinimumSize = new Size(580, 460);
            BackColor = Theme.AppBack;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(22, 18, 22, 18);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
            Controls.Add(root);

            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Text = "Service Details";
            title.Font = new Font("Segoe UI Semibold", 20F);
            title.ForeColor = Theme.TextDark;
            title.TextAlign = ContentAlignment.MiddleLeft;
            root.Controls.Add(title, 0, 0);

            root.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Border, Margin = new Padding(0) }, 0, 1);

            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(0, 16, 0, 8);
            card.Padding = new Padding(18);
            card.BackColor = Theme.Surface;
            card.BorderStyle = BorderStyle.FixedSingle;
            root.Controls.Add(card, 0, 2);

            TableLayoutPanel details = new TableLayoutPanel();
            details.Dock = DockStyle.Fill;
            details.ColumnCount = 2;
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            details.RowCount = 5;
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            details.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            card.Controls.Add(details);

            lblNameValue = AddField(details, 0, 0, "Service Name", true);
            lblCategoryValue = AddField(details, 1, 0, "Category", false);
            lblPriceValue = AddField(details, 0, 1, "Price", true);
            lblDurationValue = AddField(details, 1, 1, "Duration", false);
            lblSessionsValue = AddField(details, 0, 2, "Sessions", false);
            lblStatusValue = AddField(details, 1, 2, "Status", false);

            Label descriptionTitle = new Label();
            descriptionTitle.Dock = DockStyle.Fill;
            descriptionTitle.Text = "Description";
            descriptionTitle.Font = new Font("Segoe UI Semibold", 9F);
            descriptionTitle.ForeColor = Color.White;
            descriptionTitle.BackColor = Theme.PrimaryDark;
            descriptionTitle.TextAlign = ContentAlignment.MiddleLeft;
            descriptionTitle.Padding = new Padding(10, 0, 0, 0);
            descriptionTitle.Margin = new Padding(0, 4, 0, 2);
            details.Controls.Add(descriptionTitle, 0, 3);
            details.SetColumnSpan(descriptionTitle, 2);

            Panel descriptionBox = new Panel();
            descriptionBox.Dock = DockStyle.Fill;
            descriptionBox.Margin = new Padding(0);
            descriptionBox.Padding = new Padding(12, 10, 12, 10);
            descriptionBox.BackColor = Theme.InputBack;
            descriptionBox.BorderStyle = BorderStyle.FixedSingle;
            details.Controls.Add(descriptionBox, 0, 4);
            details.SetColumnSpan(descriptionBox, 2);

            lblDescriptionValue = new Label();
            lblDescriptionValue.Dock = DockStyle.Fill;
            lblDescriptionValue.Font = new Font("Segoe UI", 10F);
            lblDescriptionValue.ForeColor = Theme.TextDark;
            lblDescriptionValue.TextAlign = ContentAlignment.TopLeft;
            descriptionBox.Controls.Add(lblDescriptionValue);

            FlowLayoutPanel footer = new FlowLayoutPanel();
            footer.Dock = DockStyle.Fill;
            footer.FlowDirection = FlowDirection.RightToLeft;
            footer.WrapContents = false;
            footer.Padding = new Padding(0, 9, 0, 0);
            root.Controls.Add(footer, 0, 3);

            Button close = new Button { Text = "Close", Width = 108, Height = 34 };
            Theme.StylePrimaryButton(close);
            close.Click += delegate { Close(); };
            footer.Controls.Add(close);
        }

        private static Label AddField(TableLayoutPanel table, int column, int row, string caption, bool emphasize)
        {
            // Only the field LABEL is dark. The information/value area below stays light, matching
            // the requested Service Name / Category / Price / Duration card style.
            TableLayoutPanel panel = new TableLayoutPanel();
            panel.Dock = DockStyle.Fill;
            panel.Margin = new Padding(column == 0 ? 0 : 7, 0, column == 0 ? 7 : 0, 7);
            panel.Padding = Padding.Empty;
            panel.BackColor = Theme.Surface;
            panel.CellBorderStyle = TableLayoutPanelCellBorderStyle.Single;
            panel.ColumnCount = 1;
            panel.RowCount = 2;
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            table.Controls.Add(panel, column, row);

            Label captionLabel = new Label();
            captionLabel.Dock = DockStyle.Fill;
            captionLabel.Margin = Padding.Empty;
            captionLabel.Padding = new Padding(9, 0, 0, 0);
            captionLabel.Text = caption;
            captionLabel.Font = new Font("Segoe UI", 8.75F);
            captionLabel.BackColor = Theme.PrimaryDark;
            captionLabel.ForeColor = Color.White;
            captionLabel.TextAlign = ContentAlignment.MiddleLeft;
            panel.Controls.Add(captionLabel, 0, 0);

            Label value = new Label();
            value.Dock = DockStyle.Fill;
            value.Margin = Padding.Empty;
            value.Padding = new Padding(9, 0, 9, 0);
            value.BackColor = Theme.InputBack;
            value.Font = new Font("Segoe UI Semibold", emphasize ? 12F : 10.5F);
            value.ForeColor = Theme.TextDark;
            value.TextAlign = ContentAlignment.MiddleLeft;
            panel.Controls.Add(value, 0, 1);
            return value;
        }

        private void ServiceDetailsForm_Load(object sender, EventArgs e)
        {
            if (DesignTime.IsDesignMode) return;
            Theme.ApplyFormDefaults(this);
            if (ServiceId <= 0) { Close(); return; }

            DataRow row;
            try { row = ServiceRepository.GetById(ServiceId); }
            catch (Exception ex) { Messages.DbError(ex); Close(); return; }

            if (row == null)
            {
                Messages.Warn("This service no longer exists.");
                Close();
                return;
            }

            lblNameValue.Text = Db.Get<string>(row["service_name"], "-");
            lblCategoryValue.Text = Db.Get<string>(row["category_name"], "-");
            lblPriceValue.Text = Db.Get<decimal>(row["price"]).ToString("₱#,##0.00") + " • per session";
            lblDurationValue.Text = Db.Get<int>(row["duration_minutes"]) + " minutes";
            lblSessionsValue.Text = "Client-selected at booking • weekly repeats";
            lblStatusValue.Text = Db.Get<string>(row["status"], "-");
            lblStatusValue.ForeColor = string.Equals(lblStatusValue.Text, "Active", StringComparison.OrdinalIgnoreCase)
                ? Theme.Success
                : Theme.Danger;
            string description = Db.Get<string>(row["description"]);
            lblDescriptionValue.Text = string.IsNullOrWhiteSpace(description) ? "No description provided." : description;
        }
    }
}
