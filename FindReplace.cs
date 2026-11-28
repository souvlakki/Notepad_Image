using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

partial class ImageNotepad
{
    sealed class NoteMatch
    {
        public Doc Tab;
        public int Start, Length, Line;
        public string Source, Snippet, Result;
    }

    static List<NoteMatch> FindNoteMatches(IEnumerable<Doc> tabs, string search, string replacement, bool matchCase)
    {
        var matches = new List<NoteMatch>();
        if (search.Length == 0) return matches;
        string previewReplacement = replacement.Length > 100 ? replacement.Substring(0, 100) + "…" : replacement;
        StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (Doc tab in tabs)
        {
            string text = tab.Rtb.Text;
            int line = 1, lineStart = 0, lineEnd = text.IndexOf('\n');
            for (int offset = 0; offset < text.Length;)
            {
                int start = text.IndexOf(search, offset, comparison);
                if (start < 0) break;
                while (lineEnd >= 0 && lineEnd < start)
                {
                    line++;
                    lineStart = lineEnd + 1;
                    lineEnd = text.IndexOf('\n', lineStart);
                }
                int front = Math.Max(lineStart, start - 36);
                int end = Math.Max(start + search.Length, Math.Min(lineEnd < 0 ? text.Length : lineEnd, start + search.Length + 36));
                matches.Add(new NoteMatch
                {
                    Tab = tab, Source = text, Start = start, Length = search.Length, Line = line,
                    Snippet = (front > lineStart ? "…" : "") + text.Substring(front, end - front).TrimEnd('\r'),
                    Result = text.Substring(front, start - front) + previewReplacement +
                        text.Substring(start + search.Length, end - start - search.Length).TrimEnd('\r')
                });
                offset = start + search.Length;
            }
        }
        return matches;
    }

    bool MatchesStillCurrent(IEnumerable<NoteMatch> matches)
    {
        return matches.GroupBy(match => match.Tab)
            .All(group => strip.Docs.Contains(group.Key) && group.Key.Rtb.Text == group.First().Source);
    }

    int ReplaceNoteMatches(IList<NoteMatch> matches, string replacement)
    {
        if (!MatchesStillCurrent(matches)) return -1;
        int count = 0;
        foreach (var group in matches.GroupBy(match => match.Tab))
        {
            Doc tab = group.Key;
            int previousCount = count;
            tab.Loading = true;
            try
            {
                foreach (NoteMatch match in group.OrderByDescending(item => item.Start))
                {
                    if (match.Length == replacement.Length &&
                        string.CompareOrdinal(match.Source, match.Start, replacement, 0, match.Length) == 0) continue;
                    tab.Rtb.Select(match.Start, match.Length);
                    tab.Rtb.SelectedText = replacement;
                    count++;
                }
            }
            finally
            {
                tab.Loading = false;
                if (count != previousCount)
                {
                    tab.Dirty = true;
                    tab.WorkbookDirty = true;
                    Touch();
                }
            }
        }
        UpdateWordCount();
        return count;
    }

    void ShowFindReplace(bool replaceMode)
    {
        const int PreviewLimit = 1000;
        Doc active = Cur;
        if (active == null) return;
        using (Form dialog = new Form
        {
            Text = replaceMode ? "Find and Replace" : "Find",
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            ClientSize = new Size(replaceMode ? 790 : 610, 392), MinimumSize = new Size(435, 280)
        })
        {
            var query = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Find text" };
            string selectedText = active.Rtb.SelectedText;
            if (selectedText.Length <= 256 && !selectedText.Contains("\n") && !selectedText.Contains("\r"))
                query.Text = selectedText;
            var replacement = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Replace with" };
            var allTabs = new CheckBox { Text = "All tabs", AutoSize = true };
            var matchCase = new CheckBox { Text = "Match case", AutoSize = true };

            var fields = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fields.Controls.Add(new Label { Text = "Find", Anchor = AnchorStyles.Left, AutoSize = true }, 0, 0);
            fields.Controls.Add(query, 1, 0);
            if (replaceMode)
            {
                fields.Controls.Add(new Label { Text = "Replace with", Anchor = AnchorStyles.Left, AutoSize = true }, 0, 1);
                fields.Controls.Add(replacement, 1, 1);
            }
            var options = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            options.Controls.Add(allTabs);
            options.Controls.Add(matchCase);

            var results = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
                HideSelection = false, MultiSelect = false, AccessibleName = "Search results" };
            results.Columns.Add("Tab", 140);
            results.Columns.Add("Line", 55);
            results.Columns.Add("Match", replaceMode ? 260 : 375);
            if (replaceMode) results.Columns.Add("After replacement", 270);

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            var jump = new Button { Text = "Go to Match", AutoSize = true, Enabled = false };
            var replace = new Button { Text = "Replace Match", AutoSize = true, Enabled = false };
            var replaceAll = new Button { Text = "Replace All", AutoSize = true, Enabled = false };
            var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
            var status = new Label { AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
            buttons.Controls.Add(jump);
            if (replaceMode) { buttons.Controls.Add(replace); buttons.Controls.Add(replaceAll); }
            buttons.Controls.Add(close);
            buttons.Controls.Add(status);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), RowCount = 4 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(fields, 0, 0);
            layout.Controls.Add(options, 0, 1);
            layout.Controls.Add(results, 0, 2);
            layout.Controls.Add(buttons, 0, 3);
            dialog.Controls.Add(layout);
            dialog.AcceptButton = jump;
            dialog.CancelButton = close;

            List<NoteMatch> matches = new List<NoteMatch>();
            NoteMatch destination = null;
            Func<NoteMatch> selected = () => results.SelectedItems.Count == 0 ? null : (NoteMatch)results.SelectedItems[0].Tag;
            Action refresh = delegate
            {
                IEnumerable<Doc> scope = allTabs.Checked ? (IEnumerable<Doc>)strip.Docs :
                    strip.Docs.Contains(active) ? new[] { active } : new Doc[0];
                matches = FindNoteMatches(scope, query.Text, replacement.Text, matchCase.Checked);
                results.BeginUpdate();
                try
                {
                    results.Items.Clear();
                    foreach (NoteMatch match in matches.Take(PreviewLimit))
                    {
                        var row = new ListViewItem(match.Tab.Name) { Tag = match };
                        row.SubItems.Add(match.Line.ToString(CultureInfo.CurrentCulture));
                        row.SubItems.Add(match.Snippet);
                        if (replaceMode) row.SubItems.Add(match.Result);
                        results.Items.Add(row);
                    }
                    if (results.Items.Count > 0) results.Items[0].Selected = true;
                }
                finally { results.EndUpdate(); }
                jump.Enabled = replace.Enabled = selected() != null;
                replaceAll.Enabled = matches.Count > 0;
                status.Text = query.Text.Length == 0 ? "Enter text to find." :
                    matches.Count.ToString("N0") + " matches" +
                    (matches.Count > PreviewLimit ? " (first 1,000 shown)" : "");
            };
            Action<IList<NoteMatch>> apply = found =>
            {
                int changed = ReplaceNoteMatches(found, replacement.Text);
                refresh();
                status.Text = changed < 0 ? "The note changed. Review the updated matches." :
                    changed.ToString("N0") + " replacements made. " + status.Text;
            };
            query.TextChanged += delegate { refresh(); };
            replacement.TextChanged += delegate { refresh(); };
            allTabs.CheckedChanged += delegate { refresh(); };
            matchCase.CheckedChanged += delegate { refresh(); };
            results.SelectedIndexChanged += delegate { jump.Enabled = replace.Enabled = selected() != null; };
            jump.Click += delegate
            {
                destination = selected();
                if (destination == null) return;
                if (MatchesStillCurrent(new[] { destination })) dialog.DialogResult = DialogResult.OK;
                else refresh();
            };
            results.DoubleClick += delegate { jump.PerformClick(); };
            replace.Click += delegate
            {
                NoteMatch match = selected();
                if (match != null) apply(new[] { match });
            };
            replaceAll.Click += delegate
            {
                if (matches.Count == 0) return;
                int tabCount = matches.Select(match => match.Tab).Distinct().Count();
                if (MessageBox.Show(dialog, string.Format("Replace {0:N0} matches in {1:N0} tab(s)?", matches.Count, tabCount),
                    "Replace All", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK)
                    apply(matches);
            };
            dialog.Shown += delegate { query.Focus(); query.SelectAll(); };
            refresh();
            if (dialog.ShowDialog(this) != DialogResult.OK || destination == null ||
                !MatchesStillCurrent(new[] { destination })) return;
            SelectDoc(destination.Tab);
            destination.Tab.Rtb.Select(destination.Start, destination.Length);
            destination.Tab.Rtb.ScrollToCaret();
        }
    }
}
