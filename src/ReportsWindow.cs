// The window "Hunt reports": on the left every report that was made, the newest first, and on the right its text, ready to be copied.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

public class ReportsWindow : Form
{
    readonly ReportBook book;
    readonly Func<int, int> S;
    readonly Font small, normal, strong, title;
    readonly ReportList list;
    readonly ReportText text;
    readonly ThinBar listBar, textBar;
    readonly Button copy, team, delete;
    readonly ToolTip tips = new ToolTip();
    readonly Timer calm = new Timer { Interval = 1500 };   // puts "Copy text" back after "Copied"
    const string Copy = "Copy text", CopyTeam = "Copy team";

    int version = -1;
    DateTime day;                                          // "Today" is another day after midnight
    HuntReport shown;

    // Tests replace these, so that they neither touch the clipboard of the user nor wait for an answer.
    internal Action<string> ToClipboard = delegate(string s) { Clipboard.SetDataObject(s, true, 5, 60); };
    internal Func<string, bool> Sure;

    public ReportsWindow(ReportBook book, Func<int, int> scale)
    {
        this.book = book; S = scale;
        small = Ink.Make(S, 12, false); normal = Ink.Make(S, 14, false); strong = Ink.Make(S, 14, true); title = Ink.Make(S, 16, true);
        Text = "Hunt reports"; AccessibleName = Text; AutoScaleMode = AutoScaleMode.None; StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Back; ForeColor = Theme.Text; Font = normal; DoubleBuffered = true; ResizeRedraw = true; KeyPreview = true;
        Sure = delegate(string question) { return MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.None, MessageBoxDefaultButton.Button2) == DialogResult.Yes; };

        listBar = new ThinBar(S); textBar = new ThinBar(S);
        list = new ReportList(S, listBar, strong, small) { AccessibleName = "Reports", TabIndex = 0 };
        text = new ReportText(S, textBar) { AccessibleName = "Text of the report", TabIndex = 1, Font = normal };
        text.CopyPlain = delegate(string s) { TryCopy(s); };
        copy = MakeButton(Copy, "Copies this report, ready to paste in Discord", delegate { if (shown != null) Tell(copy, TryCopy(ReportBook.Text(shown))); });
        copy.BackColor = Theme.Gold; copy.ForeColor = Color.Black; copy.TabIndex = 2;
        delete = MakeButton("Delete", "Deletes this report for good", delegate { Delete(); }); delete.TabIndex = 4;
        team = MakeButton(CopyTeam, "Copies all hunting grounds of this team as one message for Discord, the best XP first", delegate { if (shown != null) Tell(team, TryCopy(book.TeamText(shown.Team))); }); team.TabIndex = 3;
        list.Picked += delegate { Open(list.Chosen); };
        list.WantsDelete += delegate { Delete(); };
        calm.Tick += delegate { Calm(); };
        Controls.AddRange(new Control[] { list, listBar, text, textBar, copy, team, delete });

        ClientSize = new Size(S(880), S(640)); MinimumSize = SizeFromClientSize(new Size(S(620), S(300)));
        Refill(null);
    }

    Button MakeButton(string says, string tip, EventHandler click)
    {
        // A fixed size, so that nothing moves when it says "Copied".
        Button b = Theme.MakeButton(says, tip, tips, click); Font own = b.Font; b.Font = small; own.Dispose();
        b.AccessibleName = says; b.AccessibleDescription = tip; b.AutoSize = false; b.Size = new Size(S(92), S(28)); b.Margin = b.Padding = Padding.Empty;
        return b;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { calm.Dispose(); tips.Dispose(); foreach (var f in new[] { small, normal, strong, title }) f.Dispose(); }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1; Native.DwmSetWindowAttribute(Handle, 20, ref on, 4); // dark title bar
    }

    // The cross only hides it: the dashboard shows the same window again.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { e.Handled = e.SuppressKeyPress = true; Hide(); }
    }

    // ---- What is shown ----

    // Selects a report, or the newest one for null. It does not show the window itself.
    public void ShowReport(HuntReport r)
    {
        Refill(r != null && book.All.Contains(r) ? r : book.All.Count > 0 ? book.All[0] : null);
    }

    // Cheap to call often. The user keeps the report that is open, also when a newer one comes in.
    public void Present() { if (version != book.Version || day != QuietWindow.Clock().Date) Refill(shown); }

    void Refill(HuntReport select)
    {
        IList<HuntReport> all = book.All; bool changed = version != book.Version;
        version = book.Version; day = QuietWindow.Clock().Date;
        if (select == null || !all.Contains(select)) select = all.Count > 0 ? all[0] : null;
        list.Fill(all, select); Open(select, changed);
        bool any = all.Count > 0; foreach (Control c in new Control[] { list, text, copy, team, delete }) c.Visible = any;
        if (!any) listBar.Visible = textBar.Visible = false;
        Arrange(); Invalidate();
    }

    void Open(HuntReport r) { Open(r, false); }
    void Open(HuntReport r, bool again)
    {
        // Setting the same text would lose the place and what the user has marked in it.
        string now = r == null ? "" : ReportBook.Text(r);
        bool other = r != shown; shown = r;
        if (other) Calm();
        if (other || again && now != text.Plain) text.Fill(r == null ? new List<ReportLine>() : ReportBook.Lines(r), now, normal, strong, title);
    }

    void Calm() { calm.Stop(); copy.Text = Copy; team.Text = CopyTeam; }
    void Tell(Button on, bool done) { Calm(); on.Text = done ? "Copied" : "Try again"; calm.Start(); }

    // Another program can hold the clipboard for a moment.
    bool TryCopy(string s) { try { ToClipboard(s); return true; } catch (ExternalException) { return false; } }

    void Delete()
    {
        HuntReport r = shown; if (r == null) return;
        string what = (r.Place == "" ? "Unknown place" : r.Place) + ", " + r.At.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        if (!Sure("Delete this report?\n\n" + what + "\n\nIt cannot be brought back.")) return;
        // The one below takes its place, or the one above when it was the last.
        int i = book.All.IndexOf(r); book.Remove(r); int left = book.All.Count;
        Refill(left == 0 ? null : book.All[Math.Max(0, Math.Min(i, left - 1))]);
    }

    // ---- Where it all is ----

    protected override void OnResize(EventArgs e) { base.OnResize(e); if (textBar != null) Arrange(); }

    int Side { get { return Math.Min(S(250), ClientSize.Width * 2 / 5); } }   // how wide the list is
    Rectangle ListArea { get { return new Rectangle(S(8), S(8), Side, ClientSize.Height - S(16)); } }
    Rectangle TextArea { get { return new Rectangle(Side + S(16), S(8), ClientSize.Width - Side - S(24), ClientSize.Height - S(16)); } }

    void Arrange()
    {
        if (ClientSize.Width < S(100) || ClientSize.Height < S(100)) return; // while it is being minimized
        Rectangle l = ListArea, r = TextArea; int bar = S(11), foot = S(48), pad = S(18);
        listBar.Bounds = new Rectangle(l.Right - bar, l.Y, bar, l.Height); list.Bounds = l;
        text.Bounds = new Rectangle(r.X + pad, r.Y + S(14), r.Width - pad - bar - S(4), r.Height - foot - S(20));
        textBar.Bounds = new Rectangle(r.Right - bar, text.Top, bar, text.Height);
        copy.Location = new Point(r.X + pad, r.Bottom - foot + (foot - copy.Height) / 2);
        team.Location = new Point(copy.Right + S(8), copy.Top);
        delete.Location = new Point(r.Right - pad - delete.Width, copy.Top);
        listBar.BringToFront(); list.Keep(); text.Keep();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        if (book.All.Count == 0)
        {
            var box = new Rectangle(S(8), S(8), ClientSize.Width - S(16), ClientSize.Height - S(16)); int middle = box.Y + box.Height / 2;
            Ink.Fill(g, Theme.Bar, box);
            Ink.Write(g, "No hunt reports yet.", title, new Rectangle(box.X, middle - S(30), box.Width, S(26)), Theme.Text, 0);
            TextRenderer.DrawText(g, "Make one on the Places page while a team is hunting. It is kept here.", normal, new Rectangle(box.X + S(20), middle + S(2), box.Width - S(40), S(50)), Theme.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        Rectangle r = TextArea; Ink.Fill(g, Theme.Bar, ListArea); Ink.Fill(g, Theme.Bar, r);
        Ink.Fill(g, Ink.Line, new Rectangle(r.X + S(18), r.Bottom - S(48), r.Width - S(36), 1));
    }

    // ---- The parts ----

    // The thin scroll bar of the dashboard. It is only there when there is something to scroll.
    class ThinBar : Control
    {
        readonly Func<int, int> S;
        int total, page, value, dragFrom = -1, dragValue;
        public event Action<int> Moved;

        public ThinBar(Func<int, int> scale) { S = scale; BackColor = Theme.Bar; DoubleBuffered = true; ResizeRedraw = true; TabStop = false; SetStyle(ControlStyles.Selectable, false); AccessibleRole = AccessibleRole.ScrollBar; }

        public void Set(int total, int page, int value)
        {
            if (this.total == total && this.page == page && this.value == value) return;
            this.total = total; this.page = page; this.value = value; Visible = total > page; Invalidate();
        }

        Rectangle Thumb
        {
            get
            {
                if (total <= page || Height < 1) return Rectangle.Empty;
                int high = Math.Min(Height, Math.Max(S(28), (int)((long)Height * page / total)));
                return new Rectangle(Width - S(8), (int)((long)(Height - high) * Math.Min(value, total - page) / (total - page)), S(5), high);
            }
        }

        protected override void OnPaint(PaintEventArgs e) { Rectangle t = Thumb; if (!t.IsEmpty) Ink.Fill(e.Graphics, dragFrom >= 0 ? Theme.Dim : Ink.Grip, t); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Rectangle t = Thumb; if (e.Button != MouseButtons.Left || t.IsEmpty) return;
            if (e.Y >= t.Top && e.Y < t.Bottom) { dragFrom = e.Y; dragValue = value; Invalidate(); }
            else if (Moved != null) Moved(value + (e.Y < t.Top ? -page : page)); // beside the thumb: a page further
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); int room = Height - Thumb.Height;
            if (dragFrom >= 0 && room > 0 && Moved != null) Moved(dragValue + (int)((long)(e.Y - dragFrom) * (total - page) / room));
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragFrom = -1; Invalidate(); }
        // Another window can take the mouse in the middle of a drag; the button-up then never arrives here.
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (dragFrom >= 0 && !Capture) { dragFrom = -1; Invalidate(); } }
    }

    // The list on the left, painted by hand like the pages of the dashboard.
    class ReportList : Control
    {
        readonly Func<int, int> S;
        readonly ThinBar bar;
        readonly Font strong, small;
        IList<HuntReport> all = new HuntReport[0];
        int chosen = -1, hot = -1, scroll;

        public event Action Picked, WantsDelete;
        public HuntReport Chosen { get { return chosen >= 0 && chosen < all.Count ? all[chosen] : null; } }

        public ReportList(Func<int, int> scale, ThinBar bar, Font strong, Font small)
        {
            S = scale; this.bar = bar; this.strong = strong; this.small = small;
            BackColor = Theme.Bar; DoubleBuffered = true; ResizeRedraw = true; TabStop = true; AccessibleRole = AccessibleRole.List;
            SetStyle(ControlStyles.Selectable, true); bar.Moved += delegate(int to) { ScrollTo(to); };
        }

        int High { get { return S(50); } }

        public void Fill(IList<HuntReport> reports, HuntReport select)
        {
            bool moved = select != Chosen; all = reports; chosen = select == null ? -1 : all.IndexOf(select); hot = -1;
            if (moved) Reveal(); else Keep();
            Invalidate();
        }

        public void Keep() { ScrollTo(scroll); }
        void ScrollTo(int to)
        {
            to = Math.Max(0, Math.Min(to, all.Count * High - Height)); if (to != scroll) { scroll = to; Invalidate(); }
            bar.Set(all.Count * High, Height, scroll);
        }
        void Reveal() { int y = Math.Max(0, chosen) * High; ScrollTo(y < scroll ? y : y + High > scroll + Height ? y + High - Height : scroll); }

        void Choose(int i)
        {
            i = Math.Max(0, Math.Min(i, all.Count - 1)); if (all.Count == 0) return;
            bool other = i != chosen; chosen = i; Reveal(); Invalidate();
            if (other && Picked != null) Picked();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; DateTime now = QuietWindow.Clock(); int right = Width - S(20);
            for (int i = Math.Max(0, scroll / High); i < all.Count && i * High - scroll < Height; i++)
            {
                HuntReport r = all[i]; var row = new Rectangle(0, i * High - scroll, Width, High); int x = S(16);
                if (i == chosen) Ink.Fill(g, Theme.Btn, row); else if (i == hot) Ink.Fill(g, Ink.Hover, row);
                if (i > 0) Ink.Fill(g, Ink.Line, new Rectangle(0, row.Y, Width, 1));
                Ink.Fill(g, OverviewPage.TeamColor(Math.Max(0, r.Team)), new Rectangle(0, row.Y, S(5), row.Height));
                Ink.Write(g, r.Place == "" ? "Unknown place" : r.Place, strong, new Rectangle(x, row.Y + S(5), right - x, S(21)), i == chosen ? Theme.Gold : Theme.Text, -1);
                string team = r.TeamName != "" ? r.TeamName : "Team " + (r.Team + 1), when = (r.At.Year == now.Year || (now - r.At).TotalDays < 200 ? Say.Day(r.At, now) : r.At.ToString("d MMM yyyy", CultureInfo.InvariantCulture)) + " " + Say.Time(r.At);
                int wide = Ink.Wide(when, small) + S(10);
                Ink.Write(g, when, small, new Rectangle(x, row.Y + S(25), right - x, S(18)), i == chosen ? Theme.Text : Theme.Dim, -1);
                Ink.Write(g, team, small, new Rectangle(x + wide, row.Y + S(25), right - x - wide, S(18)), i == chosen ? Theme.Text : Theme.Dim, 1);
            }
        }

        int At(Point p) { int i = p.Y < 0 || p.Y >= Height || p.X < 0 || p.X >= Width ? -1 : (p.Y + scroll) / High; return i < all.Count ? i : -1; }
        void Heat(Point p) { int i = At(p); if (i == hot) return; hot = i; Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Heat(e.Location); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Heat(new Point(-1, -1)); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); int i = At(e.Location); if (i >= 0 && e.Button == MouseButtons.Left) Choose(i); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollTo(scroll - Math.Sign(e.Delta) * High * 2); Heat(e.Location); }

        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); int page = Math.Max(1, Height / High - 1);
            switch (e.KeyCode)
            {
                case Keys.Up: Choose(chosen - 1); break;
                case Keys.Down: Choose(chosen + 1); break;
                case Keys.PageUp: Choose(chosen - page); break;
                case Keys.PageDown: Choose(chosen + page); break;
                case Keys.Home: Choose(0); break;
                case Keys.End: Choose(all.Count - 1); break;
                case Keys.Delete: if (WantsDelete != null) WantsDelete(); break;
                default: return;
            }
            e.Handled = true;
        }
    }

    // The text on the right. Windows draws and selects it; only the colours and the scroll bar are ours.
    class ReportText : RichTextBox
    {
        const int GetScroll = 0x4DD, SetScroll = 0x4DE, Redraw = 0xB, Wheel = 0x20A;
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, ref Point p);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

        readonly Func<int, int> S;
        readonly ThinBar bar;
        int high;                                          // of the whole text
        public string Plain = "";
        public Action<string> CopyPlain = delegate { };

        public ReportText(Func<int, int> scale, ThinBar bar)
        {
            S = scale; this.bar = bar; ReadOnly = true; BorderStyle = BorderStyle.None; BackColor = Theme.Bar; ForeColor = Theme.Text;
            ScrollBars = RichTextBoxScrollBars.None; WordWrap = true; DetectUrls = false; HideSelection = false;
            bar.Moved += delegate(int to) { ScrollTo(to); };
        }

        public void Fill(List<ReportLine> lines, string plain, Font normal, Font strong, Font title)
        {
            Plain = plain; SendMessage(Handle, Redraw, IntPtr.Zero, IntPtr.Zero);
            try
            {
                Clear();
                for (int i = 0; i < lines.Count; i++)
                {
                    ReportLine l = lines[i]; int from = TextLength; AppendText((i == 0 ? "" : "\n") + l.Text); if (i > 0) from++;
                    Select(from, l.Text.Length);
                    SelectionFont = l.Kind == ReportInk.Title ? title : l.Kind == ReportInk.Head ? strong : normal;
                    SelectionColor = l.Kind == ReportInk.Head ? Theme.Gold : l.Kind == ReportInk.Dim ? Theme.Dim : l.Kind == ReportInk.Note ? Ink.Warn : Theme.Text;
                    // A loss in the colour that losses have everywhere.
                    Match loss = Regex.Match(l.Text, @"(?<=: )-[\d.]+[kmb]?(/h)?"); if (loss.Success) { Select(from + loss.Index, loss.Length); SelectionColor = Ink.Warn; }
                }
                Select(0, 0); ScrollTo(0);
            }
            finally { SendMessage(Handle, Redraw, (IntPtr)1, IntPtr.Zero); Invalidate(); }
        }

        int Now { get { var p = new Point(); SendMessage(Handle, GetScroll, IntPtr.Zero, ref p); return p.Y; } }
        void ScrollTo(int to)
        {
            if (!IsHandleCreated) return;
            var p = new Point(0, Math.Max(0, Math.Min(to, high - Height))); SendMessage(Handle, SetScroll, IntPtr.Zero, ref p); Sync();
        }
        void Sync() { if (IsHandleCreated) bar.Set(high, Height, Now); }
        public void Keep() { if (IsHandleCreated) ScrollTo(Now); }

        protected override void OnContentsResized(ContentsResizedEventArgs e) { base.OnContentsResized(e); high = e.NewRectangle.Height; Sync(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Wheel) { ScrollTo(Now - Math.Sign((short)((long)m.WParam >> 16)) * S(60)); return; }
            base.WndProc(ref m);
        }
        // Marking text with the mouse can move it.
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (e.Button != MouseButtons.None) Sync(); }
        protected override void OnSelectionChanged(EventArgs e) { base.OnSelectionChanged(e); Sync(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // Copied without the colours: light letters would vanish on white paper.
            if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.Insert)) { if (SelectionLength > 0) CopyPlain(SelectedText.Replace("\n", Environment.NewLine)); e.Handled = true; return; }
            if (e.Shift || e.Control) return;
            // Nobody writes in here, so the arrows turn the pages instead of moving a cursor.
            int to = e.KeyCode == Keys.Up ? Now - S(20) : e.KeyCode == Keys.Down ? Now + S(20) : e.KeyCode == Keys.PageUp ? Now - Height : e.KeyCode == Keys.PageDown ? Now + Height : e.KeyCode == Keys.Home ? 0 : e.KeyCode == Keys.End ? high : int.MinValue;
            if (to != int.MinValue) { ScrollTo(to); e.Handled = true; }
        }
    }
}
