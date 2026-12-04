using System;
using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;

namespace LittleEreseSystemV3.Helpers
{
    /// <summary>Prints the displayed report grid, with an optional period-specific KPI header.</summary>
    internal static class GridPrinter
    {
        private const string BusinessName = "Little Erese's Aesthetics and Spa";

        internal sealed class PrintSummary
        {
            public string Period;
            public string[] Labels;
            public string[] Values;
            public string Note;
        }

        public static void Print(DataGridView grid, string title)
        {
            Print(grid, title, null);
        }

        public static void Print(DataGridView grid, string title, PrintSummary summary)
        {
            try
            {
                if (grid == null || (grid.Rows.Count == 0 && summary == null))
                {
                    Messages.Warn("There is nothing to print yet.");
                    return;
                }

                using (PrintDocument document = new PrintDocument())
                {
                    document.DocumentName = string.IsNullOrWhiteSpace(title) ? "Report" : title;
                    document.DefaultPageSettings.Landscape = true;
                    document.DefaultPageSettings.Margins = new Margins(45, 45, 42, 42);
                    GridBody body = new GridBody(grid, document.DocumentName, summary);
                    document.BeginPrint += delegate { body.Reset(); };
                    document.PrintPage += body.Draw;

                    using (PrintPreviewDialog preview = new PrintPreviewDialog())
                    {
                        preview.Document = document;
                        preview.Width = 1100;
                        preview.Height = 740;
                        preview.ShowDialog();
                    }
                }
            }
            catch (Exception ex)
            {
                Messages.Error("The report could not be printed." + Environment.NewLine + ex.Message);
            }
        }

        private sealed class GridBody
        {
            private readonly DataGridView _grid;
            private readonly string _title;
            private readonly PrintSummary _summary;
            private int _rowIndex;
            private int _pageNumber;

            public GridBody(DataGridView grid, string title, PrintSummary summary)
            {
                _grid = grid;
                _title = title;
                _summary = summary;
            }

            public void Reset() { _rowIndex = 0; _pageNumber = 0; }

            public void Draw(object sender, PrintPageEventArgs e)
            {
                if (e == null || e.Graphics == null) return;

                using (Font brand = new Font("Segoe UI Semibold", 10F))
                using (Font heading = new Font("Segoe UI Semibold", 16F))
                using (Font caption = new Font("Segoe UI", 8.5F))
                using (Font label = new Font("Segoe UI", 8F))
                using (Font value = new Font("Segoe UI Semibold", 11.5F))
                using (Font header = new Font("Segoe UI Semibold", 8.5F))
                using (Font cell = new Font("Segoe UI", 8.5F))
                using (Brush ink = new SolidBrush(Color.FromArgb(52, 41, 32)))
                using (Brush muted = new SolidBrush(Color.FromArgb(108, 88, 71)))
                using (Brush cream = new SolidBrush(Color.FromArgb(246, 239, 229)))
                using (Brush beige = new SolidBrush(Color.FromArgb(234, 220, 197)))
                using (Brush dark = new SolidBrush(Color.FromArgb(91, 67, 41)))
                using (Brush white = new SolidBrush(Color.White))
                using (StringFormat noWrap = new StringFormat { Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                {
                    Rectangle bounds = e.MarginBounds;
                    _pageNumber++;
                    int x0 = bounds.Left;
                    int y = bounds.Top;
                    int width = bounds.Width;

                    // Simple printed identity, title and exact reporting range.
                    e.Graphics.DrawString(BusinessName.ToUpperInvariant(), brand, dark, x0, y);
                    using (StringFormat rightHeader = new StringFormat { Alignment = StringAlignment.Far })
                        e.Graphics.DrawString("Generated " + DateTime.Now.ToString("MMM dd, yyyy  h:mm tt"), caption, muted,
                            new RectangleF(x0 + width / 2, y, width / 2, 20), rightHeader);
                    y += 24;
                    e.Graphics.DrawString(_title, heading, ink, x0, y);
                    y += 30;
                    if (_summary != null && !string.IsNullOrWhiteSpace(_summary.Period))
                    {
                        e.Graphics.DrawString(_summary.Period, caption, muted, x0, y);
                        y += 20;
                    }
                    else y += 5;
                    e.Graphics.DrawLine(new Pen(Color.FromArgb(191, 160, 118)), x0, y, x0 + width, y);
                    y += 13;

                    // KPI strip only on the first page; subsequent pages keep space for data.
                    if (_pageNumber == 1 && _summary != null && _summary.Labels != null &&
                        _summary.Values != null && _summary.Labels.Length == _summary.Values.Length &&
                        _summary.Labels.Length > 0)
                    {
                        int count = _summary.Labels.Length;
                        int gap = 7;
                        // Six financial KPIs need two spacious rows, not six unreadable tiles.
                        int columns = count > 4 ? 3 : count;
                        int rows = (count + columns - 1) / columns;
                        int cardWidth = (width - gap * (columns - 1)) / columns;
                        for (int i = 0; i < count; i++)
                        {
                            int column = i % columns;
                            int row = i / columns;
                            Rectangle card = new Rectangle(x0 + column * (cardWidth + gap),
                                y + row * (57 + gap), cardWidth, 57);
                            e.Graphics.FillRectangle(beige, card);
                            e.Graphics.DrawString(_summary.Labels[i], label, muted,
                                new RectangleF(card.X + 8, card.Y + 5, card.Width - 16, 17), noWrap);
                            e.Graphics.DrawString(_summary.Values[i], value, ink,
                                new RectangleF(card.X + 8, card.Y + 24, card.Width - 16, 26), noWrap);
                        }
                        y += rows * 57 + (rows - 1) * gap + 8;
                        if (!string.IsNullOrWhiteSpace(_summary.Note))
                        {
                            e.Graphics.DrawString(_summary.Note, caption, muted,
                                new RectangleF(x0 + 3, y, width - 6, 30));
                            y += 32;
                        }
                    }

                    int[] widths = ColumnWidths(width);
                    const int rowHeight = 28;
                    const int headingHeight = 32;
                    e.Graphics.FillRectangle(dark, new Rectangle(x0, y, width, headingHeight));
                    int x = x0;
                    int colIndex = 0;
                    foreach (DataGridViewColumn column in _grid.Columns)
                    {
                        if (!column.Visible) continue;
                        if (colIndex >= widths.Length) break;
                        RectangleF r = new RectangleF(x + 7, y + 1, Math.Max(1, widths[colIndex] - 14), headingHeight - 2);
                        e.Graphics.DrawString(PrintedHeader(column), header, white, r, noWrap);
                        x += widths[colIndex++];
                    }
                    y += headingHeight;

                    while (_rowIndex < _grid.Rows.Count)
                    {
                        DataGridViewRow row = _grid.Rows[_rowIndex];
                        if (row.IsNewRow) { _rowIndex++; continue; }
                        if (y + rowHeight > bounds.Bottom - 34)
                        {
                            Footer(e, caption, muted, bounds);
                            e.HasMorePages = true;
                            return;
                        }
                        if ((_rowIndex % 2) == 0)
                            e.Graphics.FillRectangle(cream, new Rectangle(x0, y, width, rowHeight));
                        x = x0;
                        colIndex = 0;
                        foreach (DataGridViewColumn column in _grid.Columns)
                        {
                            if (!column.Visible) continue;
                            if (colIndex >= widths.Length) break;
                            object cellValue = row.Cells[column.Index].FormattedValue;
                            string text = cellValue == null || cellValue == DBNull.Value ? "" : cellValue.ToString();
                            e.Graphics.DrawString(text, cell, ink,
                                new RectangleF(x + 7, y, Math.Max(1, widths[colIndex] - 14), rowHeight), noWrap);
                            x += widths[colIndex++];
                        }
                        _rowIndex++;
                        y += rowHeight;
                    }
                    Footer(e, caption, muted, bounds);
                    e.HasMorePages = false;
                }
            }

            private static string PrintedHeader(DataGridViewColumn column)
            {
                // The UI can use longer descriptions; paper headers must remain readable.
                switch (column.DataPropertyName)
                {
                    case "net_sales": return "Net service sales";
                    case "gross_sales": return "Gross sales";
                    case "discount_total": return "Promo savings";
                    case "services_count": return "Services";
                    default: return column.HeaderText;
                }
            }

            private void Footer(PrintPageEventArgs e, Font font, Brush ink, Rectangle bounds)
            {
                int y = bounds.Bottom - 20;
                using (Pen line = new Pen(Color.FromArgb(191, 160, 118)))
                    e.Graphics.DrawLine(line, bounds.Left, y - 8, bounds.Right, y - 8);
                e.Graphics.DrawString("Little Erese's  |  Internal management report", font, ink, bounds.Left, y);
                string page = "Page " + _pageNumber;
                SizeF size = e.Graphics.MeasureString(page, font);
                e.Graphics.DrawString(page, font, ink, bounds.Right - size.Width, y);
            }

            private int[] ColumnWidths(int pageWidth)
            {
                int count = 0, total = 0;
                foreach (DataGridViewColumn col in _grid.Columns)
                {
                    if (!col.Visible) continue;
                    count++;
                    total += Math.Max(40, col.Width);
                }
                if (count == 0) return new int[0];
                int[] result = new int[count];
                int index = 0, used = 0;
                foreach (DataGridViewColumn col in _grid.Columns)
                {
                    if (!col.Visible) continue;
                    result[index] = (int)((long)pageWidth * Math.Max(40, col.Width) / total);
                    used += result[index];
                    index++;
                }
                result[count - 1] += pageWidth - used;
                return result;
            }
        }
    }
}
