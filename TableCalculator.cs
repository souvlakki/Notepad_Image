using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("19.0.7.0")]
[assembly: System.Reflection.AssemblyFileVersion("19.0.7.0")]

partial class ImageNotepad
{
    void OpenTableCalculator(bool showExample = false)
    {
        Doc doc = showExample ? NewTab() : Cur;
        if (showExample)
        {
            doc.Name = "Formula Example";
            doc.Calculator = CreateCalculator(doc, true);
        }
        doc.CalculatorToggle.Checked = true;
        Touch();
    }

    void CreateWorksheet(Doc doc, bool expandAssistant)
    {
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
        doc.CalculatorToggle = new CheckBox { Text = "Table Calculator", AutoSize = true, Margin = new Padding(3, 7, 12, 3) };
        doc.DockButton = new Button { Text = "Detach worksheet", AutoSize = true };
        toolbar.Controls.Add(doc.CalculatorToggle);
        toolbar.Controls.Add(doc.DockButton);
        doc.Worksheet = new Panel { Dock = DockStyle.Fill };
        doc.NoteEditor = CreateEditorArea(doc);
        doc.Worksheet.Controls.Add(doc.NoteEditor);
        doc.Workspace = CreateAssistantArea(doc.Worksheet,
            () => doc.CalculatorToggle.Checked ? doc.Calculator.SelectedText() : doc.Rtb.SelectedText,
            expandAssistant);
        doc.Workspace.Controls.Add(toolbar);
        doc.CalculatorToggle.CheckedChanged += delegate
        {
            bool useCalculator = doc.CalculatorToggle.Checked;
            if (useCalculator && doc.Calculator == null) doc.Calculator = CreateCalculator(doc, false);
            doc.NoteEditor.Visible = !useCalculator;
            if (doc.Calculator != null) doc.Calculator.Visible = useCalculator;
            if (!doc.Loading) Touch();
        };
        doc.DockButton.Click += delegate { ToggleDetached(doc); };
    }

    TableCalculator CreateCalculator(Doc doc, bool example)
    {
        var calculator = new TableCalculator(example);
        calculator.CellsChanged += delegate
        {
            if (doc.Loading) return;
            doc.CalculatorDirty = true;
            doc.WorkbookDirty = true;
            Touch();
        };
        calculator.ResultsReady += delegate(string results)
        {
            try
            {
                ApplyFormatting(doc, box => box.SelectedText = results);
                doc.CalculatorToggle.Checked = false;
                doc.Rtb.Focus();
            }
            catch (Exception ex) { ShowEditorError("Could not insert calculator results", ex); }
        };
        doc.Worksheet.Controls.Add(calculator);
        calculator.BringToFront();
        return calculator;
    }

    void ToggleDetached(Doc doc)
    {
        if (doc == null) return;
        if (doc.DetachedWindow != null)
        {
            doc.DetachedWindow.Close();
            return;
        }

        var window = new Form
        {
            Text = doc.Name + " - " + AppName,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(820, 560),
            MinimumSize = new Size(500, 420),
            KeyPreview = true
        };
        doc.DetachedWindow = window;
        doc.DockButton.Text = "Reattach worksheet";
        window.Controls.Add(doc.Workspace);
        doc.Workspace.Visible = true;
        window.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.KeyData != (Keys.Control | Keys.S)) return;
            e.SuppressKeyPress = true;
            Save(doc);
        };
        window.Activated += delegate { if (doc.DetachedWindow == window) SelectDoc(doc); };
        window.FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason != CloseReason.UserClosing || doc.DetachedWindow != window) return;
            doc.DetachedWindow = null;
            doc.DockButton.Text = "Detach worksheet";
            content.Controls.Add(doc.Workspace);
            SelectDoc(doc);
        };
        window.Show(this);
        SelectDoc(doc);
    }

    void DisposeWorksheet(Doc doc)
    {
        Form window = doc.DetachedWindow;
        doc.DetachedWindow = null;
        doc.Workspace.Dispose();
        if (window != null) window.Dispose();
    }

    void AddStartupWorksheetSettings(ToolStripMenuItem settings)
    {
        var startup = AddItem(settings, "Startup &Worksheets", Keys.None, null);
        var first = AddItem(startup, "First tab uses Table Calculator", Keys.None, null);
        var showSecond = AddItem(startup, "Open a second tab", Keys.None, null);
        var second = AddItem(startup, "Second tab uses Table Calculator", Keys.None, null);
        string path = Path.Combine(SettingsFolder, "startup-worksheets.txt");
        try
        {
            string saved = File.ReadAllText(path);
            if (saved.Length == 3 && saved.All(c => c == '0' || c == '1'))
            {
                firstTabCalculator = saved[0] == '1';
                startWithSecondTab = saved[1] == '1';
                secondTabCalculator = saved[2] == '1';
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        first.Checked = firstTabCalculator;
        showSecond.Checked = startWithSecondTab;
        second.Checked = secondTabCalculator;
        second.Enabled = showSecond.Checked;
        first.CheckOnClick = showSecond.CheckOnClick = second.CheckOnClick = true;
        EventHandler save = delegate
        {
            try
            {
                Directory.CreateDirectory(SettingsFolder);
                WriteNotebook(path, (first.Checked ? "1" : "0") +
                    (showSecond.Checked ? "1" : "0") + (second.Checked ? "1" : "0"));
                firstTabCalculator = first.Checked;
                startWithSecondTab = showSecond.Checked;
                secondTabCalculator = second.Checked;
                second.Enabled = showSecond.Checked;
            }
            catch (Exception ex)
            {
                first.Checked = firstTabCalculator;
                showSecond.Checked = startWithSecondTab;
                second.Checked = secondTabCalculator;
                ShowEditorError("Could not save startup worksheet settings", ex);
            }
        };
        first.Click += save;
        showSecond.Click += save;
        second.Click += save;
    }

}

sealed class TableCalculator : UserControl
{
    const int RowCount = 20;
    const int ColumnCount = 25;
    readonly DataGridView grid = new DataGridView();
    readonly TextBox formula = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = "Cell formula" };
    readonly Label address = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
    readonly Label result = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
    readonly ComboBox operation = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CellFormulas formulas;
    DataGridViewCell activeCell;
    public event Action CellsChanged;
    public event Action<string> ResultsReady;

    public TableCalculator(bool showExample)
    {
        Dock = DockStyle.Fill;
        grid.Dock = DockStyle.Fill;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.Single;
        grid.GridColor = Color.FromArgb(224, 228, 232);
        grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToOrderColumns = false;
        grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        // Native headers stay at the viewport edges on both scroll axes.
        grid.ScrollBars = ScrollBars.Both;
        grid.ColumnHeadersVisible = true;
        grid.RowHeadersVisible = true;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        grid.RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing;
        grid.RowHeadersWidth = 52;
        grid.EnableHeadersVisualStyles = false;
        for (int i = 0; i < ColumnCount; i++)
        {
            string name = ((char)('A' + i)).ToString();
            grid.Columns.Add(new DataGridViewColumn(new FormulaCell(Display)) { Name = name, HeaderText = name });
            grid.Columns[i].Width = 76;
            grid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        grid.Rows.Add(RowCount);
        for (int i = 0; i < RowCount; i++) grid.Rows[i].HeaderCell.Value = (i + 1).ToString();
        formulas = new CellFormulas(Raw, RowCount, ColumnCount);

        var apply = new Button { Text = "Apply", AutoSize = true };
        // The formula bar has its own layout row outside the scrolling grid.
        var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 1 };
        top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(address, 0, 0);
        top.Controls.Add(new Label { Text = "fx", AutoSize = true, Anchor = AnchorStyles.Left }, 1, 0);
        top.Controls.Add(formula, 2, 0);
        top.Controls.Add(apply, 3, 0);

        operation.Items.AddRange(new object[] { "Sum", "Average", "Multiply" });
        operation.SelectedIndex = 0;
        var calculate = new Button { Text = "Calculate selection", AutoSize = true };
        var insert = new Button { Text = "Insert into note", AutoSize = true };
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        bottom.Controls.AddRange(new Control[] { operation, calculate, insert, result });

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(8) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(top, 0, 0);
        layout.Controls.Add(grid, 0, 1);
        layout.Controls.Add(bottom, 0, 2);
        Controls.Add(layout);

        grid.CurrentCellChanged += delegate { ShowFormula(); };
        grid.CellValueChanged += delegate
        {
            formulas.Clear();
            grid.Invalidate();
            result.Text = "";
            ShowFormula();
            if (CellsChanged != null) CellsChanged();
        };
        apply.Click += delegate { ApplyFormula(); };
        formula.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            ApplyFormula();
        };
        calculate.Click += delegate { CalculateSelection(); };
        insert.Click += delegate { InsertResults(); };
        if (showExample)
        {
            grid.Rows[0].Cells[0].Value = "1";
            grid.Rows[1].Cells[0].Value = "3";
            grid.Rows[2].Cells[1].Value = "=A1+A2";
        }
        grid.CurrentCell = showExample ? grid.Rows[2].Cells[1] : grid.Rows[0].Cells[0];
        ShowFormula();
    }

    public Dictionary<int, string> ReadCells()
    {
        var cells = new Dictionary<int, string>();
        for (int row = 0; row < RowCount; row++)
            for (int col = 0; col < ColumnCount; col++)
            {
                string value = Raw(row, col);
                if (value.Length > 0) cells.Add(row * ColumnCount + col, value);
            }
        return cells;
    }

    public void RestoreCells(Dictionary<int, string> cells)
    {
        foreach (var cell in cells)
            if (cell.Key >= 0 && cell.Key < RowCount * ColumnCount)
                grid.Rows[cell.Key / ColumnCount].Cells[cell.Key % ColumnCount].Value = cell.Value;
    }

    public string SelectedText()
    {
        return string.Join(Environment.NewLine, grid.SelectedCells.Cast<DataGridViewCell>()
            .OrderBy(cell => cell.RowIndex).ThenBy(cell => cell.ColumnIndex)
            .Select(cell => Display(cell.RowIndex, cell.ColumnIndex)).Where(value => value.Length > 0));
    }

    sealed class FormulaCell : DataGridViewTextBoxCell
    {
        Func<int, int, string> display;
        public FormulaCell() { }
        public FormulaCell(Func<int, int, string> render) { display = render; }

        public override object Clone()
        {
            var cell = (FormulaCell)base.Clone();
            cell.display = display;
            return cell;
        }

        protected override object GetFormattedValue(object value, int rowIndex,
            ref DataGridViewCellStyle style, System.ComponentModel.TypeConverter valueConverter,
            System.ComponentModel.TypeConverter formattedConverter, DataGridViewDataErrorContexts context)
        {
            string text = value as string;
            if (display != null && rowIndex >= 0 && ColumnIndex >= 0 &&
                (context & DataGridViewDataErrorContexts.Display) != 0 &&
                text != null && text.StartsWith("="))
                return display(rowIndex, ColumnIndex);
            return base.GetFormattedValue(value, rowIndex, ref style, valueConverter, formattedConverter, context);
        }
    }

    string Raw(int row, int col)
    {
        return Convert.ToString(grid.Rows[row].Cells[col].Value) ?? "";
    }

    string Display(int row, int col)
    {
        string raw = Raw(row, col);
        if (!raw.StartsWith("=")) return raw;
        try { return formulas.Value(row, col).ToString(CultureInfo.InvariantCulture); }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    void ShowFormula()
    {
        var cell = grid.CurrentCell;
        if (activeCell != cell)
        {
            StyleHeaders(activeCell, Color.Empty, Color.Empty);
            activeCell = cell;
            StyleHeaders(activeCell, SystemColors.Highlight, SystemColors.HighlightText);
        }
        if (cell == null)
        {
            address.Text = "";
            formula.Clear();
            return;
        }
        address.Text = grid.Columns[cell.ColumnIndex].Name + (cell.RowIndex + 1);
        formula.Text = Raw(cell.RowIndex, cell.ColumnIndex);
    }

    void StyleHeaders(DataGridViewCell cell, Color background, Color foreground)
    {
        if (cell == null) return;
        if (cell.OwningRow == null || cell.OwningColumn == null) return;
        var column = cell.OwningColumn.HeaderCell.Style;
        var row = cell.OwningRow.HeaderCell.Style;
        column.BackColor = column.SelectionBackColor = background;
        column.ForeColor = column.SelectionForeColor = foreground;
        row.BackColor = row.SelectionBackColor = background;
        row.ForeColor = row.SelectionForeColor = foreground;
    }

    void ApplyFormula()
    {
        var cell = grid.CurrentCell;
        if (cell == null) return;
        string value = formula.Text;
        if (grid.EndEdit()) cell.Value = value;
    }

    void CalculateSelection()
    {
        if (!grid.EndEdit()) return;
        try
        {
            var values = new List<decimal>();
            foreach (DataGridViewCell cell in grid.SelectedCells)
            {
                string raw = Raw(cell.RowIndex, cell.ColumnIndex);
                if (string.IsNullOrWhiteSpace(raw)) continue;
                values.Add(formulas.Value(cell.RowIndex, cell.ColumnIndex));
            }
            if (values.Count == 0) throw new InvalidOperationException("Select cells containing numbers.");
            decimal total;
            switch (operation.SelectedIndex)
            {
                case 1: total = values.Average(); break;
                case 2: total = values.Aggregate(1m, (product, value) => product * value); break;
                default: total = values.Sum(); break;
            }
            result.Text = operation.Text + " = " + total.ToString(CultureInfo.InvariantCulture);
        }
        catch (InvalidOperationException ex) { result.Text = ex.Message; }
        catch (OverflowException) { result.Text = "#NUMBER!"; }
    }

    void InsertResults()
    {
        if (!grid.EndEdit()) return;
        int lastRow = -1;
        int lastCol = -1;
        for (int row = 0; row < RowCount; row++)
            for (int col = 0; col < ColumnCount; col++)
                if (Raw(row, col).Length != 0)
                {
                    lastRow = row;
                    lastCol = Math.Max(lastCol, col);
                }
        var lines = new List<string>();
        for (int row = 0; row <= lastRow; row++)
        {
            int currentRow = row;
            lines.Add(string.Join("\t", Enumerable.Range(0, lastCol + 1).Select(col => Display(currentRow, col))));
        }
        if (lastRow < 0) return;
        if (ResultsReady != null) ResultsReady(string.Join(Environment.NewLine, lines));
    }
}

sealed class CellFormulas
{
    static readonly Regex Tokens = new Regex(@"\b(SUM|AVERAGE|PRODUCT)\(\s*([A-Z][1-9][0-9]*):([A-Z][1-9][0-9]*)\s*\)|\b[A-Z][1-9][0-9]*\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Arithmetic = new Regex(@"\A[0-9.()+*/\-\s]+\z");
    readonly Dictionary<int, decimal> values = new Dictionary<int, decimal>();
    readonly HashSet<int> visiting = new HashSet<int>();
    readonly Func<int, int, string> raw;
    readonly int rows, columns;

    public CellFormulas(Func<int, int, string> read, int rowCount, int columnCount)
    {
        raw = read;
        rows = rowCount;
        columns = columnCount;
    }

    public void Clear() { values.Clear(); }

    public decimal Value(int row, int col)
    {
        int key = row * columns + col;
        decimal value;
        if (values.TryGetValue(key, out value)) return value;
        if (!visiting.Add(key)) throw new InvalidOperationException("#CYCLE!");
        try
        {
            string text = raw(row, col).Trim();
            if (text.Length == 0) value = 0;
            else if (text.StartsWith("=")) value = Evaluate(text.Substring(1));
            else if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
                throw new InvalidOperationException("#VALUE!");
            values[key] = value;
            return value;
        }
        finally { visiting.Remove(key); }
    }

    decimal Evaluate(string expression)
    {
        if (expression.Length > 512) throw new InvalidOperationException("#FORMULA!");
        try
        {
            // Resolve complete range functions and cell references in one pass so that
            // generated numeric literals never get interpreted as further references.
            expression = Tokens.Replace(expression, match =>
            {
                decimal value = match.Groups[1].Success ? Aggregate(match) : ReadCell(match.Value);
                return "(" + value.ToString(CultureInfo.InvariantCulture) + ")";
            });
            if (!Arithmetic.IsMatch(expression) || expression.Contains("--"))
                throw new InvalidOperationException("#FORMULA!");
            using (var table = new DataTable { Locale = CultureInfo.InvariantCulture })
            {
                object computed = table.Compute(expression, "");
                if (computed is double && (double.IsInfinity((double)computed) || double.IsNaN((double)computed)))
                    throw new InvalidOperationException("#DIV/0!");
                return Convert.ToDecimal(computed, CultureInfo.InvariantCulture);
            }
        }
        catch (DivideByZeroException) { throw new InvalidOperationException("#DIV/0!"); }
        catch (OverflowException) { throw new InvalidOperationException("#NUMBER!"); }
        catch (DataException) { throw new InvalidOperationException("#FORMULA!"); }
        catch (InvalidCastException) { throw new InvalidOperationException("#FORMULA!"); }
    }

    Point Address(string cell)
    {
        int row;
        int col = char.ToUpperInvariant(cell[0]) - 'A';
        if (!int.TryParse(cell.Substring(1), out row) || row > rows || col >= columns)
            throw new InvalidOperationException("#REF!");
        return new Point(col, row - 1);
    }

    decimal ReadCell(string cell)
    {
        Point address = Address(cell);
        return Value(address.Y, address.X);
    }

    decimal Aggregate(Match match)
    {
        Point start = Address(match.Groups[2].Value);
        Point end = Address(match.Groups[3].Value);
        var range = new List<decimal>();
        for (int row = Math.Min(start.Y, end.Y); row <= Math.Max(start.Y, end.Y); row++)
            for (int col = Math.Min(start.X, end.X); col <= Math.Max(start.X, end.X); col++)
                if (!string.IsNullOrWhiteSpace(raw(row, col))) range.Add(Value(row, col));
        switch (match.Groups[1].Value.ToUpperInvariant())
        {
            case "PRODUCT": return range.Count == 0 ? 0 : range.Aggregate(1m, (product, value) => product * value);
            case "AVERAGE": return range.Count == 0 ? 0 : range.Average();
            default: return range.Sum();
        }
    }
}
