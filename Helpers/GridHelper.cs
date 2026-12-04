using System;
using System.Data;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;

namespace LittleEreseSystemV3.Helpers
{
    /// <summary>
    /// Small helpers for DataGridView selection.
    /// WHY: setting CurrentCell to a cell of a HIDDEN column (for example the id column)
    /// throws InvalidOperationException ("Current cell cannot be set to an invisible cell"),
    /// so every screen selects rows through these two methods instead.
    /// </summary>
    internal static class GridHelper
    {
        /// <summary>
        /// Selects the row whose id column (<paramref name="idColumnName"/>) equals
        /// <paramref name="id"/> and puts the current cell in the first VISIBLE column of that row.
        /// Returns false when the id is not found or the grid has no visible column.
        /// Never throws.
        /// </summary>
        public static bool SelectRowById(DataGridView grid, string idColumnName, int id)
        {
            if (grid == null || string.IsNullOrEmpty(idColumnName) || id <= 0) return false;

            // A cell can only become the CurrentCell when its column is visible,
            // so bail out early instead of letting the grid throw.
            DataGridViewColumn firstVisible =
                grid.Columns.GetFirstColumn(DataGridViewElementStates.Visible);
            if (firstVisible == null) return false;

            DataGridViewRow target = null;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row == null) continue;

                int rowId = GetRowId(grid, row, idColumnName);
                if (rowId == id)
                {
                    target = row;
                    break;
                }
            }

            if (target == null) return false;

            grid.ClearSelection();
            target.Selected = true;
            grid.CurrentCell = target.Cells[firstVisible.Index];

            // Scrolling can fail when the row is neither visible nor ready yet; it is only cosmetic.
            try
            {
                grid.FirstDisplayedScrollingRowIndex = target.Index;
            }
            catch (InvalidOperationException)
            {
                // Ignore: the row is already on screen or the grid is still laying itself out.
            }

            return true;
        }

        /// <summary>
        /// Explicitly selects the row a user clicked and returns it. This is used by detail panes
        /// that must refresh from the exact mouse row even while WinForms is changing CurrentRow.
        /// </summary>
        public static DataGridViewRow SelectClickedRow(DataGridView grid, int rowIndex, int columnIndex)
        {
            if (grid == null || rowIndex < 0 || rowIndex >= grid.Rows.Count) return null;

            DataGridViewRow row = grid.Rows[rowIndex];
            if (row == null) return null;

            // By the time CellClick runs, WinForms normally selected the clicked row already.
            // Only force a selection when it did not, avoiding duplicate SelectionChanged reloads.
            if (!row.Selected)
            {
                grid.ClearSelection();
                row.Selected = true;
            }

            DataGridViewCell target = null;
            if (columnIndex >= 0 && columnIndex < grid.Columns.Count && grid.Columns[columnIndex].Visible)
                target = row.Cells[columnIndex];

            if (target == null)
            {
                DataGridViewColumn firstVisible =
                    grid.Columns.GetFirstColumn(DataGridViewElementStates.Visible);
                if (firstVisible != null) target = row.Cells[firstVisible.Index];
            }

            if (target != null)
            {
                try { grid.CurrentCell = target; }
                catch (InvalidOperationException) { /* grid is being rebound; selection is enough */ }
            }

            return row;
        }

        /// <summary>
        /// Returns the row the user actually selected, or null when nothing is selected.
        /// WHY this is separate from CurrentRow: DataGridView.ClearSelection() leaves CurrentRow
        /// pointing at the old row. Treating CurrentRow as selected therefore shows stale details
        /// and leaves Edit/Archive buttons enabled even though there is no highlighted row.
        /// </summary>
        public static DataGridViewRow GetSelectedRow(DataGridView grid)
        {
            if (grid == null) return null;

            if (grid.SelectedRows != null && grid.SelectedRows.Count > 0)
                return grid.SelectedRows[0];

            DataGridViewRow current = grid.CurrentRow;
            return current != null && current.Selected ? current : null;
        }

        /// <summary>
        /// Returns CurrentRow even during the short WinForms interval where SelectedRows has not
        /// caught up yet. Detail panes use this; destructive actions should keep using
        /// GetSelectedRow/GetSelectedId so ClearSelection never targets a stale record.
        /// </summary>
        public static DataGridViewRow GetCurrentRow(DataGridView grid)
        {
            if (grid == null) return null;
            DataGridViewRow row = grid.CurrentRow;
            return row != null && !row.IsNewRow ? row : null;
        }

        /// <summary>
        /// Reads the database id represented by a grid row. The normal source is the hidden id
        /// cell, but WinForms can occasionally leave an unpainted/virtual hidden cell empty while
        /// the visible cells are already showing. In that case the bound DataRowView is the source
        /// of truth. This makes detail panes independent of the hidden column's visual state.
        /// </summary>
        public static int GetRowId(DataGridView grid, DataGridViewRow row, string idColumnName)
        {
            if (grid == null || row == null || string.IsNullOrEmpty(idColumnName)) return 0;

            try
            {
                DataGridViewColumn idColumn = grid.Columns[idColumnName];
                string propertyName = idColumn == null ? string.Empty : idColumn.DataPropertyName;

                // The bound record is the source of truth. It remains available even when a hidden
                // id cell has not been painted/populated yet after DataSource or RowFilter changes.
                DataRowView view = row.DataBoundItem as DataRowView;
                if (view != null)
                {
                    if (!string.IsNullOrEmpty(propertyName) && view.Row.Table.Columns.Contains(propertyName))
                    {
                        int boundId = Db.Get<int>(view[propertyName]);
                        if (boundId > 0)
                        {
                            row.Tag = boundId;
                            return boundId;
                        }
                    }

                    // Defensive fallback for the three primary grids in case a Designer column is
                    // renamed but the actual data column remains appointment_id/client_id/etc.
                    string inferred = InferDataColumnName(idColumnName);
                    if (!string.IsNullOrEmpty(inferred) && view.Row.Table.Columns.Contains(inferred))
                    {
                        int boundId = Db.Get<int>(view[inferred]);
                        if (boundId > 0)
                        {
                            row.Tag = boundId;
                            return boundId;
                        }
                    }
                }

                if (idColumn != null)
                {
                    DataGridViewCell cell = row.Cells[idColumn.Index];
                    int cellId = cell == null ? 0 : Db.Get<int>(cell.Value);
                    if (cellId > 0)
                    {
                        row.Tag = cellId;
                        return cellId;
                    }
                }

                if (row.Tag != null)
                {
                    int taggedId = Db.Get<int>(row.Tag);
                    if (taggedId > 0) return taggedId;
                }
            }
            catch (ArgumentException)
            {
                // A renamed/missing id column should behave as no selection, not crash the page.
            }
            catch (InvalidOperationException)
            {
                // The row may be in the middle of a rebind. The caller can try again on RowEnter.
            }

            return 0;
        }

        private static string InferDataColumnName(string idColumnName)
        {
            if (string.Equals(idColumnName, "colAppointmentId", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(idColumnName, "colQueueAppointmentId", StringComparison.OrdinalIgnoreCase))
                return "appointment_id";
            if (string.Equals(idColumnName, "colClientId", StringComparison.OrdinalIgnoreCase))
                return "client_id";
            if (string.Equals(idColumnName, "colServiceId", StringComparison.OrdinalIgnoreCase))
                return "service_id";
            if (string.Equals(idColumnName, "colPromoId", StringComparison.OrdinalIgnoreCase))
                return "promo_id";
            if (string.Equals(idColumnName, "colUserId", StringComparison.OrdinalIgnoreCase))
                return "user_id";
            return string.Empty;
        }

        /// <summary>
        /// Caches ids in Row.Tag after a bind. This gives click handlers one more stable source of
        /// identity when a DataGridView is still finishing CurrencyManager/RowFilter updates.
        /// </summary>
        public static void StampRowIds(DataGridView grid, string idColumnName)
        {
            if (grid == null) return;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row == null || row.IsNewRow) continue;
                int id = GetRowId(grid, row, idColumnName);
                if (id > 0) row.Tag = id;
            }
        }

        /// <summary>
        /// Returns the id of the row the user actually selected, or 0 when nothing is selected.
        /// Never throws.
        /// </summary>
        public static int GetSelectedId(DataGridView grid, string idColumnName)
        {
            DataGridViewRow row = GetSelectedRow(grid);
            return GetRowId(grid, row, idColumnName);
        }

        /// <summary>
        /// Returns the id represented by CurrentRow, whether or not SelectedRows has updated yet.
        /// Intended for read-only detail panes and navigation, not delete/archive actions.
        /// </summary>
        public static int GetCurrentId(DataGridView grid, string idColumnName)
        {
            DataGridViewRow selected = GetSelectedRow(grid);
            int id = GetRowId(grid, selected, idColumnName);
            if (id > 0) return id;
            return GetRowId(grid, GetCurrentRow(grid), idColumnName);
        }

        /// <summary>
        /// Selects the first data row and returns its id. Useful after a fresh load so a detail pane
        /// never looks broken when records are present. Returns 0 when the grid is empty.
        /// </summary>
        public static int SelectFirstRow(DataGridView grid, string idColumnName)
        {
            if (grid == null || grid.Rows.Count == 0) return 0;

            DataGridViewRow row = grid.Rows[0];
            grid.ClearSelection();
            row.Selected = true;

            DataGridViewColumn firstVisible = grid.Columns.GetFirstColumn(DataGridViewElementStates.Visible);
            if (firstVisible != null)
            {
                try { grid.CurrentCell = row.Cells[firstVisible.Index]; }
                catch (InvalidOperationException) { }
            }

            return GetRowId(grid, row, idColumnName);
        }
    }
}
