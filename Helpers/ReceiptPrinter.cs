using System;
using System.Data;
using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;

namespace LittleEreseSystemV3.Helpers
{
    /// <summary>
    /// Narrow 80mm counter payment acknowledgment / service statement.
    /// This is not a tax invoice or an Official Receipt number sequence.
    /// </summary>
    internal static class ReceiptPrinter
    {
        private const int PaperWidth = 302; // printer units (approx. 80 mm)

        public static void Print(int billingId, bool preview)
        {
            try
            {
                if (billingId <= 0) { Messages.Warn("There is no statement to print."); return; }
                DataTable data = BillingRepository.GetReceiptData(billingId);
                if (data == null || data.Rows.Count == 0)
                { Messages.Warn("This bill has no printable services."); return; }
                PrintData(data, "STMT-" + DateTime.Now.ToString("yyyyMMdd") + "-" + billingId, preview);
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        public static void PrintPayment(int paymentId, bool preview)
        {
            try
            {
                if (paymentId <= 0) { Messages.Warn("Select a payment to print."); return; }
                DataTable data = BillingRepository.GetReceiptDataForPayment(paymentId);
                if (data == null || data.Rows.Count == 0)
                { Messages.Warn("No printable record was found for this payment."); return; }
                DateTime date = Db.Get<DateTime>(data.Rows[0]["payment_date"], DateTime.Now);
                PrintData(data, "PAY-" + date.ToString("yyyyMMdd") + "-P" + paymentId, preview);
            }
            catch (Exception ex) { Messages.DbError(ex); }
        }

        private static void PrintData(DataTable data, string number, bool preview)
        {
            using (PrintDocument document = new PrintDocument())
            {
                document.DocumentName = number;
                try
                {
                    // Shorter than the previous full 900-unit page, but grow for multi-service bills.
                    int height = Math.Min(32000, Math.Max(700, 575 + data.Rows.Count * 75));
                    document.DefaultPageSettings.PaperSize = new PaperSize("Receipt80mm", PaperWidth, height);
                    document.DefaultPageSettings.Margins = new Margins(13, 13, 13, 13);
                }
                catch (InvalidOperationException) { /* Printer's paper selection remains in effect. */ }

                ReceiptBody body = new ReceiptBody(data, number);
                document.BeginPrint += delegate { body.Reset(); };
                document.PrintPage += body.Draw;
                if (preview)
                {
                    using (PrintPreviewDialog dialog = new PrintPreviewDialog())
                    {
                        dialog.Document = document;
                        dialog.Width = 585;
                        dialog.Height = 740;
                        dialog.ShowDialog();
                    }
                }
                else document.Print();
            }
        }

        private sealed class ReceiptBody
        {
            private readonly DataTable _data;
            private readonly string _number;
            private int _nextLine;

            public ReceiptBody(DataTable data, string number)
            {
                _data = data;
                _number = number;
            }

            public void Reset() { _nextLine = 0; }

            public void Draw(object sender, PrintPageEventArgs e)
            {
                if (_data == null || _data.Rows.Count == 0 || e.Graphics == null)
                { e.HasMorePages = false; return; }

                DataRow first = _data.Rows[0];
                bool payment = _number.StartsWith("PAY-", StringComparison.Ordinal);
                int x = e.MarginBounds.Left;
                int width = e.MarginBounds.Width;
                int y = e.MarginBounds.Top;
                Color brown = Color.FromArgb(80, 55, 38);
                Color accent = Color.FromArgb(157, 111, 51);
                Color muted = Color.FromArgb(109, 92, 78);
                Color paper = Color.FromArgb(247, 238, 225);

                using (Font brand = new Font("Segoe UI Semibold", 13F))
                using (Font heading = new Font("Segoe UI Semibold", 9F))
                using (Font body = new Font("Segoe UI", 8.8F))
                using (Font bold = new Font("Segoe UI Semibold", 9.3F))
                using (Font small = new Font("Segoe UI", 7.7F))
                using (Brush darkBrush = new SolidBrush(brown))
                using (Brush accentBrush = new SolidBrush(accent))
                using (Brush mutedBrush = new SolidBrush(muted))
                using (Brush creamBrush = new SolidBrush(paper))
                {
                    if (_nextLine == 0)
                    {
                        e.Graphics.FillRectangle(creamBrush, x, y, width, 99);
                        y += 6;
                        Center(e, "Little Erese's", brand, darkBrush, x, width, ref y);
                        Center(e, "AESTHETICS & SPA", heading, accentBrush, x, width, ref y);
                        Center(e, "San Nicolas Poblacion", small, mutedBrush, x, width, ref y);
                        Center(e, "Concepcion, Tarlac", small, mutedBrush, x, width, ref y);
                        y = e.MarginBounds.Top + 108;
                        Rule(e, x, width, y, accent);
                        y += 10;
                        Center(e, payment ? "PAYMENT ACKNOWLEDGMENT" : "SERVICE STATEMENT",
                            heading, accentBrush, x, width, ref y);
                        Center(e, _number, small, darkBrush, x, width, ref y);
                        y += 5;
                        DateTime issued = DateTime.Now;
                        object paidValue = first["payment_date"];
                        if (payment && paidValue != DBNull.Value)
                            issued = Db.Get<DateTime>(paidValue, DateTime.Now);
                        Pair(e, "Payment date", payment ? issued.ToString("MMM dd, yyyy h:mm tt") : "—",
                            body, darkBrush, x, width, ref y);
                        Pair(e, "Printed", DateTime.Now.ToString("MMM dd, yyyy h:mm tt"),
                            small, mutedBrush, x, width, ref y);
                        DateTime visit = Db.Get<DateTime>(first["appointment_date"], DateTime.Today);
                        Pair(e, "Service date", visit.ToString("MMM dd, yyyy"),
                            body, darkBrush, x, width, ref y);
                        y += 3;
                        LabelAndValue(e, "CLIENT", Db.Get<string>(first["client_name"], "-"),
                            x, width, ref y, small, bold, mutedBrush, darkBrush);
                        y += 8;
                        Rule(e, x, width, y, accent);
                        y += 10;
                        e.Graphics.DrawString("SERVICES AVAILED", heading, darkBrush, x + 2, y);
                        y += 18;
                    }
                    else
                    {
                        Center(e, "SERVICE DETAILS (CONTINUED)", heading, darkBrush, x, width, ref y);
                        y += 7;
                    }

                    while (_nextLine < _data.Rows.Count)
                    {
                        DataRow row = _data.Rows[_nextLine];
                        string name = Db.Get<string>(row["service_name"], "Service");
                        int qty = Math.Max(1, Db.Get<int>(row["quantity"], 1));
                        decimal unit = Db.Get<decimal>(row["price"]);
                        decimal extended = qty * unit;
                        // A service name may wrap. Amounts stay in their own aligned column.
                        SizeF measured = e.Graphics.MeasureString(name, body, width - 8);
                        int itemHeight = Math.Max(16, (int)Math.Ceiling(measured.Height));
                        if (y + itemHeight + 42 > e.MarginBounds.Bottom - 160)
                        { e.HasMorePages = true; return; }
                        e.Graphics.DrawString(name, body, darkBrush,
                            new RectangleF(x + 2, y, width - 4, itemHeight + 5));
                        y += itemHeight + 4;
                        Pair(e, qty + " × " + Currency(unit), Currency(extended), small, mutedBrush, x + 5,
                            width - 10, ref y);
                        y += 4;
                        _nextLine++;
                    }
                    y += 3;
                    Rule(e, x, width, y, accent);
                    y += 10;
                    DataRow total = _data.Rows[_data.Rows.Count - 1];
                    decimal subtotal = Db.Get<decimal>(total["subtotal"]);
                    decimal discount = Db.Get<decimal>(total["discount_amount"]);
                    decimal totalAmount = Db.Get<decimal>(total["total_amount"]);
                    decimal amountPaid = Db.Get<decimal>(total["amount_paid"]);
                    decimal due = Db.Get<decimal>(total["balance_due"]);
                    Pair(e, "Subtotal", Currency(subtotal), body, darkBrush, x, width, ref y);
                    Pair(e, "Discount", Currency(discount), body, darkBrush, x, width, ref y);
                    y += 4;
                    e.Graphics.FillRectangle(creamBrush, x, y, width, 29);
                    int totalY = y + 5;
                    Pair(e, "TOTAL CHARGES", Currency(totalAmount), bold, darkBrush, x + 5, width - 10, ref totalY);
                    y += 34;
                    Pair(e, payment ? "This payment" : "Paid to date", Currency(amountPaid), body, darkBrush,
                        x, width, ref y);
                    Pair(e, "Amount due (current)", Currency(due), bold, darkBrush, x, width, ref y);
                    string method = Db.Get<string>(total["payment_method"]);
                    if (!string.IsNullOrWhiteSpace(method))
                        Pair(e, "Method", method, body, darkBrush, x, width, ref y);
                    string reference = Db.Get<string>(total["reference_number"]);
                    if (!string.IsNullOrWhiteSpace(reference))
                        LabelAndValue(e, "PAYMENT REFERENCE", reference, x, width, ref y,
                            small, body, mutedBrush, darkBrush);
                    string processor = _data.Columns.Contains("payment_handler")
                        ? Db.Get<string>(total["payment_handler"]) : "";
                    if (!string.IsNullOrWhiteSpace(processor))
                        LabelAndValue(e, "RECORDED BY", processor, x, width, ref y,
                            small, body, mutedBrush, darkBrush);
                    string attending = Db.Get<string>(total["staff_names"]);
                    if (!string.IsNullOrWhiteSpace(attending) && attending != "-")
                        LabelAndValue(e, "SERVICE STAFF", attending, x, width, ref y,
                            small, body, mutedBrush, darkBrush);
                    y += 7;
                    Rule(e, x, width, y, accent);
                    y += 12;
                    Center(e, "Thank you for choosing Little Erese's!", small, accentBrush, x, width, ref y);
                    Center(e, "Payment acknowledgement only.", small, mutedBrush, x, width, ref y);
                    Center(e, "Not a BIR-registered tax invoice.", small, mutedBrush, x, width, ref y);
                    e.HasMorePages = false;
                }
            }

            private static string Currency(decimal amount) { return "₱" + amount.ToString("N2"); }

            private static void Rule(PrintPageEventArgs e, int x, int width, int y, Color color)
            {
                using (Pen pen = new Pen(color, 0.8F))
                    e.Graphics.DrawLine(pen, x, y, x + width, y);
            }

            private static void Center(PrintPageEventArgs e, string text, Font font, Brush brush,
                int x, int width, ref int y)
            {
                using (StringFormat centered = new StringFormat { Alignment = StringAlignment.Center })
                    e.Graphics.DrawString(text, font, brush, new RectangleF(x, y, width, font.Height + 5), centered);
                y += font.Height + 3;
            }

            private static void Pair(PrintPageEventArgs e, string label, string value, Font font, Brush brush,
                int x, int width, ref int y)
            {
                if (string.IsNullOrEmpty(value)) value = "—";
                // Keep the value right aligned, never overlapping a long label.
                float leftWidth = e.Graphics.MeasureString(label, font).Width;
                float rightWidth = e.Graphics.MeasureString(value, font).Width;
                if (leftWidth + rightWidth + 8 > width)
                {
                    e.Graphics.DrawString(label, font, brush, x, y);
                    y += font.Height + 2;
                    using (StringFormat right = new StringFormat { Alignment = StringAlignment.Far })
                        e.Graphics.DrawString(value, font, brush,
                            new RectangleF(x, y, width, font.Height + 3), right);
                    y += font.Height + 4;
                }
                else
                {
                    e.Graphics.DrawString(label, font, brush, x, y);
                    using (StringFormat right = new StringFormat { Alignment = StringAlignment.Far })
                        e.Graphics.DrawString(value, font, brush,
                            new RectangleF(x, y, width, font.Height + 4), right);
                    y += font.Height + 5;
                }
            }

            private static void LabelAndValue(PrintPageEventArgs e, string caption, string value,
                int x, int width, ref int y, Font captionFont, Font valueFont, Brush captionBrush, Brush valueBrush)
            {
                e.Graphics.DrawString(caption, captionFont, captionBrush, x, y);
                y += captionFont.Height + 3;
                using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.Word })
                {
                    SizeF needed = e.Graphics.MeasureString(value, valueFont, width);
                    float height = Math.Max(valueFont.Height + 2, needed.Height + 2);
                    e.Graphics.DrawString(value, valueFont, valueBrush,
                        new RectangleF(x, y, width, height), wrap);
                    y += (int)Math.Ceiling(height) + 3;
                }
            }
        }
    }
}
