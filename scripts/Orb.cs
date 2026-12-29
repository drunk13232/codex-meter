using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Codex Meter · 悬浮球")]
[assembly: System.Reflection.AssemblyVersion("1.7.0.0")]

sealed class Stats {
    public long today { get; set; }
    public long net { get; set; }
    public long month { get; set; }
    public long updated { get; set; }
    public long limitAt { get; set; }
    public long shortReset { get; set; }
    public long weekReset { get; set; }
    public double? hit { get; set; }
    public double? shortUsed { get; set; }
    public double? weekUsed { get; set; }
    public bool manual { get; set; }
    public bool failed { get; set; }
    public bool busy { get; set; }
    public string unit { get; set; }
    public string marker { get; set; }

    public double? Quota(bool week, long now) {
        long reset = week ? weekReset : shortReset;
        return reset > 0 && reset <= now ? null : (week ? weekUsed : shortUsed);
    }

    public string Status {
        get {
            if (failed) return "数据可能不完整";
            if (busy || updated == 0) return "正在更新…";
            return (manual ? "手动 · " : "更新于 ") + Clock(updated / 1000, "HH:mm:ss");
        }
    }

    public static string Clock(long seconds, string format) {
        return DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime.ToString(format, CultureInfo.InvariantCulture);
    }
}

sealed class Options {
    public int? x, y;
    public int size = 1, metric = 0;
    public bool pinned = true;

    public static Options Load(string path) {
        try {
            var o = new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText(path));
            if (o != null && o.size >= 0 && o.size <= 2 && o.metric >= 0 && o.metric <= 2)
                return o;
        } catch (Exception) { /* Unreadable preferences must not block the dashboard. */ }
        return new Options();
    }

    public bool Save(string path) {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
            return true;
        } catch (IOException) { return false; }
          catch (UnauthorizedAccessException) { return false; }
    }
}

// Both live mode and the rendering checks use this same transparent artwork.
static class OrbArt {
    public const int Side = 120, CardW = 268, CardH = 252;
    static readonly Color White = Color.White, Mint = Color.FromArgb(103, 244, 211);
    static readonly Color Muted = Color.FromArgb(177, 189, 218), Amber = Color.FromArgb(255, 191, 114);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Compact(long n, bool cn) {
        string[] suffix = cn ? new [] {"", "万", "亿", "万亿", "京"} : new [] {"", "K", "M", "B", "T", "Q", "E"};
        double step = cn ? 10000 : 1000, v = n;
        int i = 0;
        while (i + 1 < suffix.Length && Math.Round(v, 1) >= step) { v /= step; i++; }
        return v.ToString(i == 0 ? "0" : v < 10 ? "0.##" : "0.#", Inv) + suffix[i];
    }

    static string Percent(double? used) {
        return used.HasValue ? used.Value.ToString("0.#", Inv) + "%" : "—";
    }

    static void Text(Graphics g, string text, float x, float y, float w, float size, Color color,
                     bool bold = false, StringAlignment align = StringAlignment.Center, bool digits = false) {
        using (var brush = new SolidBrush(color))
        using (var fmt = new StringFormat(StringFormat.GenericTypographic)) {
            fmt.Alignment = align;
            fmt.LineAlignment = StringAlignment.Center;
            fmt.FormatFlags |= StringFormatFlags.NoWrap;
            string family = digits ? "Segoe UI" : "Microsoft YaHei UI";
            FontStyle style = bold ? FontStyle.Bold : FontStyle.Regular;
            using (var f = new Font(family, size, style, GraphicsUnit.Pixel)) {
                float measured = g.MeasureString(text, f, 1000, fmt).Width;
                if (measured > w) {
                    using (var fit = new Font(family, size*w/measured, style, GraphicsUnit.Pixel))
                        g.DrawString(text, fit, brush, new RectangleF(x,y-20,w,40), fmt);
                } else g.DrawString(text, f, brush, new RectangleF(x,y-20,w,40), fmt);
            }
        }
    }

    static void Round(Graphics g, Color color, float x, float y, float w, float h, float radius) {
        using (var path = new GraphicsPath())
        using (var b = new SolidBrush(color)) {
            float d = Math.Min(radius*2, Math.Min(w,h));
            if (d <= 0) return;
            path.AddArc(x,y,d,d,180,90);
            path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);
            path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();
            g.FillPath(b,path);
        }
    }

    static void Disc(Graphics g, Stats s, int metric, long now) {
        var shortUsed = s.Quota(false, now);
        var weekUsed = s.Quota(true, now);
        var ratio = shortUsed ?? weekUsed ?? s.hit;
        Color accent = s.failed || ((shortUsed ?? weekUsed) >= 85) ? Amber : Mint;
        for (int i = 0; i < 6; i++)
            using (var shadow = new SolidBrush(Color.FromArgb(6+i*2, 9, 17, 61)))
                g.FillEllipse(shadow, 2+i, 4+i, 116-i*2, 116-i*2);
        var face = new Rectangle(5,5,110,110);
        using (var bg = new LinearGradientBrush(face, Color.FromArgb(78,80,208), Color.FromArgb(18,24,60), 65f))
            g.FillEllipse(bg,face);
        using (var rim = new Pen(Color.FromArgb(100, White), 1))
            g.DrawEllipse(rim, face);
        using (var track = new Pen(Color.FromArgb(44, White), 4))
            g.DrawEllipse(track,11,11,98,98);
        if (ratio > 0) {
            using (var arc = new Pen(accent,4)) {
                arc.StartCap = arc.EndCap = LineCap.Round;
                g.DrawArc(arc,11,11,98,98,-90,(float)Math.Min(360,ratio.Value*3.6));
            }
        }
        string caption = metric == 1 ? "今日去缓存" : metric == 2 ? "本月 Token" : "今日 Token";
        long amount = metric == 1 ? s.net : metric == 2 ? s.month : s.today;
        bool cn = s.unit == "cn";
        string value = (s.updated == 0 || s.failed) && amount == 0 ? "—" : Compact(amount,cn);
        string hint = shortUsed.HasValue ? "5h 已用 " + Percent(shortUsed)
                    : weekUsed.HasValue ? "7d 已用 " + Percent(weekUsed)
                    : s.hit.HasValue ? "命中 " + Percent(s.hit) : "暂无额度";
        if (s.failed) hint = "检查数据源";
        else if (s.busy && s.updated == 0) hint = "更新中…";
        Text(g,caption,23,36,74,11.5f,Color.FromArgb(222,228,255));
        Text(g,value,17,58,86,25,White,true,StringAlignment.Center,!cn);
        Text(g,hint,22,82,76,11,accent,true);
    }

    static void Quota(Graphics g, int x, Stats s, bool week, long now) {
        var value = s.Quota(week, now);
        long reset = week ? s.weekReset : s.shortReset;
        Color accent = value >= 85 ? Amber : Mint;
        Text(g,week ? "7 天" : "5 小时",x,166,52,12,Muted,false,StringAlignment.Near);
        Text(g,Percent(value),x+50,166,54,14,value.HasValue ? accent : Muted,true,StringAlignment.Far,true);
        Round(g,Color.FromArgb(55,66,97),x,179,104,4,2);
        if (value > 0) Round(g,accent,x,179,(float)Math.Min(104,1.04*value.Value),4,2);
        string note = !value.HasValue ? (reset > 0 ? "等待新快照" : "暂无快照")
                    : reset > 0 ? Stats.Clock(reset,week ? "MM/dd HH:mm" : "HH:mm") + " 重置" : "重置时间未知";
        Text(g,note,x,196,109,11,Muted,false,StringAlignment.Near);
    }

    static void Card(Graphics g, Stats s, long now, bool saved) {
        for (int i=0; i<5; i++) Round(g,Color.FromArgb(12,8,11,35),i,2+i,CardW-2*i,CardH-2-2*i,19-i);
        Round(g,Color.FromArgb(28,36,65),5,4,CardW-10,CardH-10,15);
        Round(g,s.failed ? Amber : s.busy ? Color.CornflowerBlue : Mint,21,23,7,7,4);
        Text(g,"Codex Meter",36,26,112,15,White,true,StringAlignment.Near,true);
        Text(g,s.Status,138,27,108,11,s.failed ? Amber : Muted,false,StringAlignment.Far);
        string[] names = {"今日 Token", "今日去缓存", "本月 Token", "今日缓存命中"};
        string[] values = {s.today.ToString("N0",Inv),s.net.ToString("N0",Inv),s.month.ToString("N0",Inv),Percent(s.hit)};
        for (int i=0; i<4; i++) {
            Text(g,names[i],21,54+i*22,94,12.5f,Muted,false,StringAlignment.Near);
            Text(g,values[i],111,53+i*22,135,14,White,true,StringAlignment.Far,true);
        }
        Round(g,Color.FromArgb(61,72,101),21,135,225,1,0.5f);
        string stamp = s.limitAt > 0 ? "已用额度  ·  " + Stats.Clock(s.limitAt/1000,"MM/dd HH:mm") + " 快照" : "已用额度";
        Text(g,stamp,21,147,224,10.5f,Muted,false,StringAlignment.Near);
        Quota(g,21,s,false,now);
        Quota(g,142,s,true,now);
        Round(g,Color.FromArgb(39,48,82),13,213,242,25,8);
        Text(g,saved ? "单击返回  ·  拖动移动  ·  右键设置" : "位置或偏好未能保存",15,225,238,11.5f,
             saved ? Color.FromArgb(201,212,252) : Amber);
    }

    public static Bitmap Paint(Stats s, int metric, Rectangle disc, Rectangle card, long now, bool saved) {
        int w = Math.Max(disc.Right,card.Right), h = Math.Max(disc.Bottom,card.Bottom);
        var bmp = new Bitmap(w,h,PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.TranslateTransform(disc.X,disc.Y);
            g.ScaleTransform(disc.Width/(float)Side,disc.Height/(float)Side);
            Disc(g,s,metric,now);
            if (!card.IsEmpty) {
                g.ResetTransform();
                g.TranslateTransform(card.X,card.Y);
                g.ScaleTransform(card.Width/(float)CardW,card.Height/(float)CardH);
                Card(g,s,now,saved);
            }
        }
        return bmp;
    }
}

static class Native {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll", SetLastError=true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr screen, ref Point dst, ref Size size,
        IntPtr buffer, ref Point origin, int key, ref Blend blend, int flags);
    [StructLayout(LayoutKind.Sequential, Pack=1)]
    struct Blend { public byte op, flags, alpha, format; }

    public static void EnableDpi() {
        try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }
        catch (EntryPointNotFoundException) { }
        SetProcessDPIAware();
    }

    public static float Scale(IntPtr hwnd) {
        try { return Math.Max(1f, GetDpiForWindow(hwnd) / 96f); }
        catch (EntryPointNotFoundException) { using (Graphics g = Graphics.FromHwnd(hwnd)) return g.DpiX / 96f; }
    }

    public static void Present(IntPtr hwnd, Bitmap bmp, Point location) {
        IntPtr screen = GetDC(IntPtr.Zero), buffer = CreateCompatibleDC(screen);
        IntPtr pixels = IntPtr.Zero, prev = IntPtr.Zero;
        try {
            pixels = bmp.GetHbitmap(Color.FromArgb(0));
            prev = SelectObject(buffer, pixels);
            var blend = new Blend {alpha=255, format=1};
            Size size = bmp.Size;
            var src = Point.Empty;
            if (!UpdateLayeredWindow(hwnd,screen,ref location,ref size,buffer,ref src,0,ref blend,2))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        } finally {
            if (prev != IntPtr.Zero) SelectObject(buffer,prev);
            if (pixels != IntPtr.Zero) DeleteObject(pixels);
            DeleteDC(buffer);
            ReleaseDC(IntPtr.Zero,screen);
        }
    }

    // Bind only to the foreground Chromium app bearing this request's one-use title.
    // Neither a window handle nor a process ID can be supplied over HTTP.
    public sealed class DashboardLink {
        IntPtr window;
        uint owner;
        bool maximized;

        static string Title(IntPtr handle) {
            var text = new StringBuilder(512);
            GetWindowText(handle,text,text.Capacity);
            return text.ToString();
        }

        public bool Minimize(string marker) {
            if (String.IsNullOrEmpty(marker) || marker.Length != 32) return false;
            IntPtr target = GetForegroundWindow();
            if (target == IntPtr.Zero || !Title(target).Contains("Codex Meter ["+marker+"]")) return false;
            var cls = new StringBuilder(80);
            GetClassName(target,cls,cls.Capacity);
            if (!cls.ToString().StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal)) return false;
            GetWindowThreadProcessId(target,out owner);
            try {
                using (var process = Process.GetProcessById((int)owner)) {
                    string name = process.ProcessName.ToLowerInvariant();
                    if (name != "msedge" && name != "chrome") return false;
                }
            } catch (Exception) { return false; }
            maximized = IsZoomed(target);
            if (GetForegroundWindow() != target || !Title(target).Contains("Codex Meter ["+marker+"]")
                || !ShowWindowAsync(target,6)) return false;
            window = target;
            return true;
        }

        public bool Restore() {
            uint pid;
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window,out pid) == 0 || pid != owner
                || !Title(window).Contains("Codex Meter")) return false;
            if (IsIconic(window) && !ShowWindowAsync(window,maximized ? 3 : 9)) return false;
            SetForegroundWindow(window);
            return true;
        }
    }
}

struct Placement {
    public Rectangle disc, card;
    public Point origin;

    public static Point Clamp(Point p, Rectangle area, int size) {
        return new Point(Math.Max(area.Left,Math.Min(p.X,area.Right-size)),
                         Math.Max(area.Top,Math.Min(p.Y,area.Bottom-size)));
    }

    public static Placement At(Point anchor, int size, float scale, Rectangle work, bool expanded) {
        Point p = Clamp(anchor,work,size);
        Rectangle ball = new Rectangle(p,new Size(size,size)), info = Rectangle.Empty;
        if (expanded) {
            int w = (int)Math.Round(OrbArt.CardW*scale), h = (int)Math.Round(OrbArt.CardH*scale);
            int x = ball.Right + w <= work.Right ? ball.Right : ball.Left - w;
            int y = Math.Max(work.Top,Math.Min(work.Bottom-h,p.Y+(size-h)/2));
            if (x >= work.Left && x+w <= work.Right && h <= work.Height) {
                info = new Rectangle(x,y,w,h);
            } else if (w <= work.Width) {
                // A portrait monitor may have more room above or below the orb.
                x = Math.Max(work.Left,Math.Min(work.Right-w,p.X+(size-w)/2));
                y = ball.Bottom+h <= work.Bottom ? ball.Bottom : ball.Top-h;
                if (y >= work.Top) info = new Rectangle(x,y,w,h);
            }
        }
        Point origin = info.IsEmpty ? p : Rectangle.Union(ball,info).Location;
        ball.Offset(-origin.X,-origin.Y);
        if (!info.IsEmpty) info.Offset(-origin.X,-origin.Y);
        return new Placement { origin=origin, disc=ball, card=info };
    }
}

sealed class DragGesture {
    readonly Point down, start;
    readonly int threshold;
    public bool Moved { get; private set; }

    public DragGesture(Point pointer, Point anchor, int side) {
        down=pointer;
        start=anchor;
        threshold=Math.Max(4,side/24);
    }

    public Point Move(Point pointer) {
        int dx=pointer.X-down.X, dy=pointer.Y-down.Y;
        if (Math.Max(Math.Abs(dx),Math.Abs(dy)) >= threshold) Moved=true;
        return Moved ? new Point(start.X+dx,start.Y+dy) : start;
    }
}

sealed class OrbForm : Form {
    readonly bool hidden;
    readonly string file;
    readonly Options options;
    readonly Native.DashboardLink dashboard = new Native.DashboardLink();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval=2000 };
    readonly System.Windows.Forms.Timer hover = new System.Windows.Forms.Timer { Interval=260 };
    Stats stats;
    Point anchor;
    DragGesture drag;
    bool expanded, saved=true;
    Rectangle workArea;
    long lastPaint;
    float lastScale;
    int side;

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x80; return p; } // layered tool window
    }

    public OrbForm(bool offscreen, string dir) {
        hidden = offscreen;
        file = Path.Combine(dir,"orb.json");
        options = Options.Load(file);
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = options.pinned;
        Cursor = Cursors.Hand;
        Text = "Codex Meter · 悬浮球";
        var work = Screen.PrimaryScreen.WorkingArea;
        anchor = options.x.HasValue && options.y.HasValue ?
            new Point(options.x.Value,options.y.Value) : new Point(work.Right-200,work.Top+work.Height/3);
        var area = Screen.FromPoint(anchor).WorkingArea;
        Location = anchor = Placement.Clamp(anchor,area,1);
        Size = new Size(OrbArt.Side,OrbArt.Side);
        tick.Tick += delegate {
            // Even when the index hasn't changed, quota windows may expire or
            // a monitor may disappear. Otherwise keep the existing bitmap.
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (stats.Quota(false,now)!=stats.Quota(false,lastPaint) ||
                stats.Quota(true,now)!=stats.Quota(true,lastPaint) ||
                workArea!=Screen.FromPoint(anchor).WorkingArea || Native.Scale(Handle)!=lastScale)
                Render();
            Send("tick");
        };
        hover.Tick += delegate {
            hover.Stop();
            if (drag==null && !menu.Visible) { expanded=true; Render(); }
        };
        menu.Opening += delegate(object sender, CancelEventArgs e) { PopulateMenu(); e.Cancel=false; };
        ContextMenuStrip = menu;
        FormClosed += delegate {
            tick.Dispose();
            hover.Dispose();
            menu.Dispose();
            Application.ExitThread();
        };
    }

    void Send(string command) {
        try { Console.Out.WriteLine(command); Console.Out.Flush(); }
        catch (IOException) { Close(); }
    }

    void Render() {
        if (stats == null || IsDisposed) return;
        lastScale = Native.Scale(Handle);
        side = (int)Math.Round((options.size == 0 ? 94 : options.size == 2 ? 146 : OrbArt.Side)*lastScale);
        workArea = Screen.FromPoint(anchor).WorkingArea;
        anchor = Placement.Clamp(anchor,workArea,side);
        Placement p = Placement.At(anchor,side,lastScale,workArea,expanded);
        lastPaint = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using (var bitmap = OrbArt.Paint(stats,options.metric,p.disc,p.card,lastPaint,saved))
            Native.Present(Handle,bitmap,p.origin);
    }

    void Apply(Stats update) {
        bool initial = stats == null;
        stats = update;
        Render();
        if (!initial) return;
        if (!hidden) Show();
        // Only a successfully painted, visible orb can request minimization.
        bool linked = !hidden && Visible && dashboard.Minimize(stats.marker);
        Send(linked ? "linked" : "ready");
        tick.Start();
    }

    public void Connect() {
        // Create a real HWND also in headless verification, without ever showing it.
        var handle = Handle;
        var reader = new Thread(delegate() {
            try {
                var json = new JavaScriptSerializer();
                string line;
                while ((line = Console.In.ReadLine()) != null) {
                    var next = json.Deserialize<Stats>(line);
                    if (next == null) break;
                    BeginInvoke(new Action<Stats>(Apply),next);
                }
            } catch (IOException) { }
              catch (ArgumentException) { }
              catch (InvalidOperationException) { }
            try { BeginInvoke(new Action(Close)); }
            catch (InvalidOperationException) { }
        });
        reader.IsBackground = true;
        reader.Start();
        Send("init");
    }

    void Save() {
        options.x=anchor.X;
        options.y=anchor.Y;
        saved=options.Save(file);
    }

    void ReturnToDashboard() {
        if (!hidden && !dashboard.Restore()) Send("reopen");
        Close();
    }

    internal void PopulateMenu() {
        hover.Stop();
        if (expanded) { expanded=false; Render(); }
        while (menu.Items.Count > 0) {
            var item = menu.Items[0];
            menu.Items.RemoveAt(0);
            item.Dispose();
        }
        menu.Items.Add("返回主面板",null,delegate { ReturnToDashboard(); });
        menu.Items.Add("立即刷新",null,delegate { Send("refresh"); });
        menu.Items.Add(new ToolStripSeparator());
        AddChoices("中心数字",new [] {"今日 Token","今日去缓存","本月 Token"},options.metric,
            delegate(int i) { options.metric=i; });
        AddChoices("悬浮球大小",new [] {"小","标准","大"},options.size,
            delegate(int i) { options.size=i; });
        var pin = new ToolStripMenuItem("始终置顶") { Checked=options.pinned };
        pin.Click += delegate { TopMost=options.pinned=!options.pinned; Save(); };
        menu.Items.Add(pin);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("关闭悬浮球",null,delegate { Close(); });
    }

    void AddChoices(string title, string[] choices, int selected, Action<int> choose) {
        var sub = new ToolStripMenuItem(title);
        for (int i=0; i<choices.Length; i++) {
            int index=i;
            var item = new ToolStripMenuItem(choices[i]) { Checked=i==selected };
            item.Click += delegate { choose(index); Render(); Save(); };
            sub.DropDownItems.Add(item);
        }
        menu.Items.Add(sub);
    }

    protected override void OnMouseEnter(EventArgs e) {
        base.OnMouseEnter(e);
        if (drag==null && !menu.Visible) hover.Start();
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        hover.Stop();
        if (expanded) { expanded=false; Render(); }
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        hover.Stop();
        if (e.Button != MouseButtons.Left) return;
        drag=new DragGesture(PointToScreen(e.Location),anchor,side);
        Capture=true;
        if (expanded) { expanded=false; Render(); }
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (drag==null) return;
        anchor=drag.Move(PointToScreen(e.Location));
        if (drag.Moved) Render();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if (drag==null || e.Button != MouseButtons.Left) return;
        bool moved=drag.Moved;
        drag=null;
        Capture=false;
        if (moved) Save();
        else ReturnToDashboard();
    }

    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if (!Capture) drag=null;
    }

    [STAThread]
    static int Main(string[] args) {
        try {
            Native.EnableDpi();
            Application.EnableVisualStyles();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            using (var orb = new OrbForm(Array.IndexOf(args,"--offscreen")>=0,
                                        Environment.GetEnvironmentVariable("METER_DATA"))) {
                orb.Connect();
                Application.Run();
            }
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
