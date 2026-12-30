using System;
using System.Collections.Generic;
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
[assembly: System.Reflection.AssemblyVersion("1.16.0.0")]

sealed class DayDetail {
    public long fresh { get; set; }
    public long cached { get; set; }
    public long output { get; set; }
    public long reasoning { get; set; }
    public long count { get; set; }
    public long sessions { get; set; }
    public long peak { get; set; }
    public long last { get; set; }
}

sealed class UsageWindow {
    public static readonly int[] Minutes={5,15,60,300};
    public static readonly int[] Counts={10,15,12,15};
    public static readonly string[] Labels={"5 分钟","15 分钟","1 小时","5 小时"};
    public static readonly string[] Short={"5m","15m","1h","5h"};
    public int minutes { get; set; }
    public long previous { get; set; }
    public long[] bars { get; set; }

    public long Total() {
        long n=0;
        foreach (long v in bars) n+=v;
        return n;
    }

    public string Change() {
        long n=Total();
        if (previous==n) return "持平";
        if (previous==0) return "上段无用量";
        double change=(n-previous)*100.0/previous;
        return (change>0?"增加 ":"减少 ")+OrbArt.Percent(Math.Abs(change));
    }

    public string Average() {
        double average=(double)Total()/minutes;
        return average>0 && average<0.005 ? "<0.01" : average.ToString("#,0.##",CultureInfo.InvariantCulture);
    }

    static string Age(int seconds) {
        int minutes=seconds/60;
        if (seconds%60!=0) return (minutes>0 ? minutes+"分" : "")+seconds%60+"秒";
        if (minutes>=60) return minutes/60+"小时"+(minutes%60==0 ? "" : minutes%60+"分");
        return minutes+"分钟";
    }
    public string Interval(int index) {
        int step=minutes*60/bars.Length;
        if (index<0 || index>=bars.Length) return "每格 "+Age(step);
        int end=step*(bars.Length-index-1);
        return end==0 ? "最近 "+Age(step) : Age(end+step)+" 至 "+Age(end)+"前";
    }
}

sealed class ResponseUsage {
    public long at { get; set; }
    public long total { get; set; }
    public long fresh { get; set; }
    public long cached { get; set; }
    public long output { get; set; }

    // A new frame recreates these objects. Only compare the values already
    // shown in the panel; never pass a session ID or path to the native UI.
    public bool Matches(ResponseUsage other) {
        return other!=null && at==other.at && total==other.total && fresh==other.fresh &&
               cached==other.cached && output==other.output;
    }

    public string Age(long now) {
        long age=Math.Max(0,now-at/1000);
        return age<5 ? "刚刚" : age<60 ? age+" 秒前" : age/60+" 分钟前";
    }
}

sealed class Stats {
    public long today { get; set; }
    public DayDetail dayDetail { get; set; }
    public long net { get; set; }
    public long month { get; set; }
    public long budget { get; set; }
    public UsageWindow[] windows { get; set; }
    public ResponseUsage[] latest { get; set; }
    public int refreshSeconds { get; set; }
    public long meterStart { get; set; }
    public long meterEnd { get; set; }
    public long? meterTotal { get; set; }
    public bool meterFocused { get; set; }
    public bool meterIssue { get; set; }
    public string meterReply { get; set; }
    public long updated { get; set; }
    public long scanStarted { get; set; }
    public bool startFailed { get; set; }
    public long limitAt { get; set; }
    public long shortReset { get; set; }
    public long weekReset { get; set; }
    public double? hit { get; set; }
    public double? shortUsed { get; set; }
    public double? weekUsed { get; set; }
    public bool manual { get; set; }
    public bool failed { get; set; }
    public bool busy { get; set; }
    public bool queued { get; set; }
    public string unit { get; set; }
    public string marker { get; set; }
    public string restoredLink { get; set; }

    public bool Running { get { return meterStart>0 && meterEnd==0; } }
    public ResponseUsage Last { get { return latest!=null && latest.Length>0 ? latest[0] : null; } }

    public bool Late(long now) {
        return !manual && !busy && !failed && refreshSeconds>0 && updated>0 &&
               now-updated/1000>Math.Max(30,2*refreshSeconds+10);
    }

    public string ScanAge(long now) {
        if (!busy || scanStarted<=0) return null;
        long elapsed=now-scanStarted/1000;
        if (elapsed<10) return null;
        return "扫描中 "+(elapsed<60 ? elapsed+" 秒" : elapsed/60+"分"+elapsed%60+"秒");
    }

    public string Elapsed(long now) {
        long seconds=Math.Max(0,((meterEnd>0 ? meterEnd : now*1000)-meterStart)/1000);
        return (seconds>=3600 ? seconds/3600+":" : "") +
               (seconds/60%60).ToString("00")+":"+(seconds%60).ToString("00");
    }

    public string TimerCommand() {
        return Running ? "timer:stop:"+meterStart.ToString(CultureInfo.InvariantCulture) : "timer:start:0";
    }

    public UsageWindow Window(int index) {
        if (index<0 || index>=UsageWindow.Minutes.Length || windows==null || index>=windows.Length) return null;
        var w=windows[index];
        return w!=null && w.minutes==UsageWindow.Minutes[index] && w.bars!=null &&
               w.bars.Length==UsageWindow.Counts[index] ? w : null;
    }

    public long? Amount(int metric) {
        if (metric==Options.Latest) return Last==null ? (long?)null : Last.total;
        if (metric<0 || metric>4) return null;
        long amount = today;
        if (metric == 1) amount = net;
        if (metric == 2) amount = month;
        if (metric == 3 || metric == 4) {
            var window=Window(metric==3?0:2);
            if (window==null) return null;
            amount=window.Total();
        }
        if ((updated==0 || failed) && amount==0) return null;
        return amount;
    }

    public double? Quota(bool week, long now) {
        long reset = week ? weekReset : shortReset;
        return reset > 0 && reset <= now ? null : (week ? weekUsed : shortUsed);
    }

    public double? BudgetUsed {
        get { return budget>0 && Amount(2).HasValue && !failed ? (double?) (100.0*month/budget) : null; }
    }

    public string BudgetBalance {
        get {
            if (budget<=0) return "未设置预算";
            if (!BudgetUsed.HasValue) return "等待完整数据";
            if (month==budget) return "预算已用完";
            return (month>budget ? "超出 " : "剩余 ")+Math.Abs(budget-month).ToString("N0",CultureInfo.InvariantCulture);
        }
    }

    public string Status {
        get {
            if (queued) return "刷新已排队";
            if (startFailed) return "检查未启动 · 请重试";
            if (failed) return "数据可能不完整";
            if (busy || updated == 0) return "正在更新…";
            return (manual ? "手动 · " : "检查于 ") + Clock(updated / 1000, "HH:mm:ss");
        }
    }

    public string LastUsage {
        get {
            if (dayDetail!=null && dayDetail.last>0)
                return "最近用量 "+Clock(dayDetail.last/1000,"HH:mm:ss");
            return failed || updated==0 ? "等待用量数据" : "今日暂无用量";
        }
    }

    public static string Clock(long seconds, string format) {
        return DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime.ToString(format, CultureInfo.InvariantCulture);
    }
}

sealed class Options {
    public const int Latest=7;
    public int? x, y;
    public int size = 1, metric = 0;
    public int shape = 0, edge = 0, opacity = 0, zoom = 0;
    public int chart = -1;
    public bool pinned = true;
    public bool remaining = false;
    public bool follow = true;
    public bool showChange = true;
    public bool exactOnHover = true;
    public bool compact;

    [ScriptIgnore]
    public bool Strip { get { return shape==2 || (shape==0 && edge!=0); } }
    [ScriptIgnore]
    public float CardScale { get { return zoom==2 ? 1.30f : zoom==1 ? 1.15f : 1f; } }
    public void SelectMetric(int index) {
        metric=index;
        chart=-1;
    }
    public bool ShowingChart(Stats s) {
        return chart>=0 && !(follow && s.Running);
    }
    public bool ShowingLatest(Stats s) {
        return metric==Latest && chart<0 && !(follow && s.Running);
    }
    public byte Alpha(bool active) {
        return (byte)(active || opacity==0 ? 255 : opacity==1 ? 191 : 128);
    }

    public Size Footprint(float scale) {
        int side=(int)Math.Round((size==0 ? 94 : size==2 ? 146 : OrbArt.Side)*scale);
        return new Size(side,Strip ? (int)Math.Round(side*OrbArt.StripH/(double)OrbArt.Side) : side);
    }

    public static Options Load(string path) {
        try {
            var o = new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText(path));
            if (o != null) {
                if (o.size<0 || o.size>2) o.size=1;
                if (o.metric<0 || o.metric>=OrbArt.Labels.Length) o.metric=0;
                if (o.shape<0 || o.shape>2) o.shape=0;
                if (o.edge < -1 || o.edge>1) o.edge=0;
                if (o.opacity<0 || o.opacity>2) o.opacity=0;
                if (o.zoom<0 || o.zoom>2) o.zoom=0;
                if (o.chart < -1 || o.chart>=UsageWindow.Minutes.Length) o.chart=-1;
                return o;
            }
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
enum CardAction {
    None, Meter, Refresh, Collapse, Overview, Details, Quotas, FlipQuota, Trends,
    Five, Fifteen, Hour, FiveHours, ShowChart,
    Compact, Responses, ShowLatest, Checks, PriorOne, PriorTwo, PriorThree, PriorFour, ResumeLatest,
    Today, Net, Month, RecentFive, RecentHour, ShortQuota, WeekQuota
}

// Keep only completed observations from this orb session. Intermediate commits
// during a large scan, clock ticks and changes of tab are not new checks.
sealed class CheckRow {
    public readonly long at, today, net, month;
    public readonly long? change, netChange, monthChange;
    public CheckRow(Stats s, CheckRow previous) {
        at=s.updated;
        today=s.today;
        net=s.net;
        month=s.month;
        if (previous!=null) {
            change=today-previous.today;
            netChange=net-previous.net;
            monthChange=month-previous.month;
        }
    }
    public string Difference {
        get { return !change.HasValue ? "首次记录" : change==0 ? "无变化" :
            change.Value.ToString("+#,0;-#,0;0",CultureInfo.InvariantCulture); }
    }
}

sealed class CardState {
    public const int HeaderHeight=46, ContentOffset=39;
    public CardAction tab=CardAction.Overview;
    public bool compact;
    public bool checks;
    public bool hovering;
    ResponseUsage[] responses;
    public ResponseUsage review;

    public int ReviewIndex {
        get {
            if (review!=null && responses!=null)
                for (int i=1;i<Math.Min(5,responses.Length);i++)
                    if (review.Matches(responses[i])) return i;
            return -1;
        }
    }

    public ResponseUsage Prior(CardAction action) {
        if (action<CardAction.PriorOne || action>CardAction.PriorFour || responses==null) return null;
        int i=1+(action-CardAction.PriorOne);
        return i<responses.Length ? responses[i] : null;
    }
    public readonly List<CheckRow> history=new List<CheckRow>(5);
    public CheckRow LastCheck { get { return history.Count==0 ? null : history[0]; } }
    public bool requested;
    public long confirmed;

    public void Observe(Stats s) {
        responses=s.latest;
        if (review!=null && ReviewIndex<0) review=null;
        if (s.busy || s.queued) return;
        if (s.failed) { requested=false; confirmed=0; return; }
        if (s.updated<=0) return;
        var last=LastCheck;
        if (last!=null && last.at==s.updated) return;
        if (last!=null && (s.updated<last.at ||
            Stats.Clock(s.updated/1000,"yyyyMMdd")!=Stats.Clock(last.at/1000,"yyyyMMdd")))
            history.Clear();
        history.Insert(0,new CheckRow(s,LastCheck));
        if (history.Count>5) history.RemoveAt(5);
        confirmed=requested ? s.updated/1000 : 0;
        requested=false;
    }

    public string ChangeLabel(Stats s, Options o, long now) {
        var row=LastCheck;
        if (!o.showChange || row==null || row.at!=s.updated || s.busy || s.failed || s.Late(now) ||
            o.chart>=0 || o.metric>2 || (s.Running && o.follow) ||
            now<row.at/1000 || now-row.at/1000>=30 ||
            Stats.Clock(now,"yyyyMMdd")!=Stats.Clock(row.at/1000,"yyyyMMdd")) return null;
        long? delta=o.metric==0 ? row.change : o.metric==1 ? row.netChange : row.monthChange;
        if (!delta.HasValue || delta<=0) return null;
        string label=o.metric==0 ? "今日" : o.metric==1 ? "去缓存" : "本月";
        return label+" +"+OrbArt.Compact(delta.Value,s.unit=="cn");
    }

    public bool Confirmed(long now) {
        return confirmed>0 && now>=confirmed && now-confirmed<6;
    }

    public string StatusLine(Stats s, long now) {
        string scanning=s.ScanAge(now);
        if (scanning!=null && !s.failed) return scanning;
        if (s.failed || s.busy || s.queued) return s.Status;
        if (s.Late(now)) return "检查延迟 · 请刷新";
        if (Confirmed(now) && LastCheck!=null) return "已查 · "+LastCheck.Difference;
        return s.Status;
    }
    public int Height { get { return compact ? OrbArt.SmallH : OrbArt.CardH; } }
    public bool waiting;
    public string notice;
    public CardAction hot;
    public int bar=-1, range=1;
    public static readonly Rectangle Chart=new Rectangle(25,137,252,53);

    // A single set of design coordinates drives both drawing and hit testing.
    public static readonly Rectangle[] Buttons = {
        Rectangle.Empty, new Rectangle(191,316+ContentOffset,86,30),
        new Rectangle(193,13,44,28), new Rectangle(242,13,44,28),
        new Rectangle(16,50,52,27), new Rectangle(178,50,52,27), new Rectangle(232,50,52,27),
        new Rectangle(184,46+ContentOffset,100,27), new Rectangle(70,50,52,27),
        new Rectangle(16,46+ContentOffset,64,27), new Rectangle(84,46+ContentOffset,64,27),
        new Rectangle(152,46+ContentOffset,64,27), new Rectangle(220,46+ContentOffset,64,27),
        new Rectangle(178,264+ContentOffset,108,32),
        new Rectangle(144,13,44,28),
        new Rectangle(124,50,52,27), new Rectangle(187,89,96,27),
        new Rectangle(15,26,123,20),
        new Rectangle(15,259,270,20), new Rectangle(15,279,270,20),
        new Rectangle(15,299,270,20), new Rectangle(15,319,270,20),
        new Rectangle(187,89,96,27),
        new Rectangle(15,149+ContentOffset,270,21), new Rectangle(15,170+ContentOffset,270,21),
        new Rectangle(15,191+ContentOffset,270,21),
        // The saved metric order is five minutes then one hour. Overview draws the hour on the left.
        new Rectangle(153,48+ContentOffset,128,42), new Rectangle(19,48+ContentOffset,128,42),
        new Rectangle(14,256+ContentOffset,134,48), new Rectangle(152,256+ContentOffset,134,48)
    };
    public Point Local(Rectangle card, Point p) {
        if (!card.Contains(p)) return new Point(-1,-1);
        return new Point((p.X-card.X)*OrbArt.CardW/card.Width,(p.Y-card.Y)*Height/card.Height);
    }
    public Rectangle Bounds(CardAction action) {
        if (action==CardAction.Meter) return new Rectangle(191,Height-54,86,30);
        if (action==CardAction.Checks) return Buttons[(int)action];
        if (checks && action!=CardAction.Refresh && action!=CardAction.Collapse && action!=CardAction.Compact)
            return Rectangle.Empty;
        if (compact) {
            if (action==CardAction.Today) return new Rectangle(16,50,131,47);
            if (action==CardAction.RecentFive) return new Rectangle(153,50,131,47);
            if (action==CardAction.ShortQuota) return new Rectangle(14,128,134,50);
            if (action==CardAction.WeekQuota) return new Rectangle(152,128,134,50);
            if (action==CardAction.Responses) return new Rectangle(16,99,268,24);
            if (action!=CardAction.Refresh && action!=CardAction.Collapse && action!=CardAction.Compact)
                return Rectangle.Empty;
        } else {
            if (action==CardAction.ShowLatest && (tab!=CardAction.Responses || review!=null)) return Rectangle.Empty;
            if (action==CardAction.ResumeLatest && (tab!=CardAction.Responses || review==null)) return Rectangle.Empty;
            if (action>=CardAction.PriorOne && action<=CardAction.PriorFour &&
                (tab!=CardAction.Responses || Prior(action)==null)) return Rectangle.Empty;
            if (action==CardAction.FlipQuota && tab!=CardAction.Quotas) return Rectangle.Empty;
            if (action>=CardAction.Five && action<=CardAction.ShowChart && tab!=CardAction.Trends)
                return Rectangle.Empty;
            if (action>=CardAction.ShortQuota && tab==CardAction.Quotas)
                return new Rectangle(14,ContentOffset+(action==CardAction.ShortQuota?75:134),272,54);
            if (action>=CardAction.Today && tab!=CardAction.Overview) return Rectangle.Empty;
        }
        return Buttons[(int)action];
    }
    public CardAction Hit(Point p) {
        for (int i=1;i<Buttons.Length;i++) {
            CardAction action=(CardAction)i;
            if (Bounds(action).Contains(p)) return action;
        }
        return CardAction.None;
    }
    public static bool CanDrag(Point p, CardAction action) {
        return p.Y<HeaderHeight && action==CardAction.None;
    }
    public int Bucket(Point p) {
        if (compact || checks) return -1;
        int y=p.Y-ContentOffset;
        if (tab==CardAction.Trends && Chart.Contains(p.X,y))
            return (p.X-Chart.X)*UsageWindow.Counts[range]/Chart.Width;
        return tab==CardAction.Overview && y>=91 && y<123 && p.X>=25 && p.X<277 ? (p.X-25)/21 : -1;
    }
}

struct Rings {
    public readonly double? outer, inner;
    public readonly bool outerWeek, showWeek, hasQuota;
    public bool Dual { get { return inner.HasValue; } }

    public Rings(Stats s, long now) {
        double? shortUsed=s.Quota(false,now), weekUsed=s.Quota(true,now);
        outerWeek=!shortUsed.HasValue && weekUsed.HasValue;
        hasQuota=shortUsed.HasValue || weekUsed.HasValue;
        outer=shortUsed ?? weekUsed ?? s.hit;
        inner=shortUsed.HasValue ? weekUsed : null;
        // On the narrow strip show the tightest window, even in remaining mode.
        showWeek=outerWeek || weekUsed>shortUsed;
    }
    public double? Primary { get { return showWeek && Dual ? inner : outer; } }
}

static class OrbArt {
    public const int Side = 120, StripH = 50, CardW = 300, CardH = 409, SmallH = 248;
    public static readonly string[] Labels = {"今日 Token","今日去缓存","本月 Token","近 5 分钟","近 1 小时","5 小时额度","7 天额度","最近一笔"};
    static readonly Color White = Color.White, Mint = Color.FromArgb(103, 244, 211);
    static readonly Color Lilac = Color.FromArgb(182, 179, 255), Blue = Color.FromArgb(149, 154, 255);
    static readonly Color Muted = Color.FromArgb(177, 189, 218), Amber = Color.FromArgb(255, 191, 114);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Compact(long n, bool cn) {
        string[] suffix = cn ? new [] {"", "万", "亿", "万亿", "京"} : new [] {"", "K", "M", "B", "T", "Q", "E"};
        double step = cn ? 10000 : 1000, v = n;
        int i = 0;
        while (i + 1 < suffix.Length && Math.Round(v, 1) >= step) { v /= step; i++; }
        return v.ToString(i == 0 ? "0" : v < 10 ? "0.##" : "0.#", Inv) + suffix[i];
    }

    internal static string Percent(double? used) {
        // Rounding must not turn a nearly full window into an exhausted one.
        if (!used.HasValue) return "—";
        if (used>0 && used<0.05) return "<0.1%";
        if (used>=99.95 && used<100) return ">99.9%";
        if (used>100 && used<100.05) return ">100%";
        return used.Value.ToString("0.#", Inv) + "%";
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

    static void Ring(Graphics g, RectangleF bounds, float width, Color color, double? percent) {
        using (var track = new Pen(Color.FromArgb(44,White),width)) g.DrawEllipse(track,bounds);
        if (percent > 0) {
            using (var arc = new Pen(color,width)) {
                arc.StartCap=arc.EndCap=LineCap.Round;
                if (percent>=100) g.DrawEllipse(arc,bounds);
                else g.DrawArc(arc,bounds,-90,(float)(percent.Value*3.6));
            }
        }
    }

    public static double? PercentShown(double? used, bool remaining) {
        if (!used.HasValue || !remaining) return used;
        return Math.Max(0,100-used.Value);
    }

    static Color QuotaColor(double? used, bool week) {
        return used>=85 ? Amber : week ? Lilac : Mint;
    }

    static void Bars(Graphics g, long[] values, RectangleF plot, int selected, bool mini) {
        long peak=1;
        foreach (long n in values) peak=Math.Max(n,peak);
        float dx=plot.Width/values.Length, gap=mini?1:3;
        for (int i=0;i<values.Length;i++) {
            float x=plot.X+i*dx+gap/2;
            float h=values[i]==0 ? 1.5f : Math.Max(mini?2.5f:3,plot.Height*values[i]/peak);
            Color ink=values[i]==0 ? Color.FromArgb(85,98,142) : i==values.Length-1 ? Mint : Blue;
            if (selected==i) {
                Round(g,Color.FromArgb(68,83,132),x-1,plot.Y-2,dx-gap+2,plot.Height+4,4);
                ink=White;
            }
            Round(g,ink,x,plot.Bottom-h,dx-gap,h,mini?1:3);
        }
    }

    static void ExactFace(Graphics g, Stats s, Options o, long amount, bool strip) {
        string label=new [] {"今日","今日去缓存","本月","近 5 分钟","近 1 小时","","","最近一笔"}[o.metric];
        string stamp=s.busy || s.queued ? "正在检查" :
                     s.updated>0 ? "检查 "+Stats.Clock(s.updated/1000,"HH:mm:ss") : "等待检查";
        string number=amount.ToString("N0",Inv);
        if (strip) {
            Text(g,label+" · "+stamp,8,15,104,10.5f,Mint);
            Text(g,number,11,31,98,16.5f,White,true,StringAlignment.Center,true);
            return;
        }
        Text(g,label,25,36,70,12.5f,Mint,true);
        Text(g,number,22,56,76,18,White,true,StringAlignment.Center,true);
        Text(g,stamp,27,76,66,10.5f,Muted);
    }

    static void Face(Graphics g, Stats s, Options o, long now, bool strip, string change, bool hover) {
        var rings=new Rings(s,now);
        bool live=o.follow && s.Running;
        bool chart=o.ShowingChart(s);
        bool latest=o.ShowingLatest(s);
        bool quota=!live && !chart && (o.metric==5 || o.metric==6);
        bool invert=rings.hasQuota && o.remaining;
        bool missing=quota && !s.Quota(o.metric==6,now).HasValue;
        double? outer=missing ? null : PercentShown(rings.outer,invert);
        double? inner=PercentShown(rings.inner,invert);
        Color first=s.failed ? Amber : rings.hasQuota ? QuotaColor(rings.outer,rings.outerWeek) : Mint;
        Color second=QuotaColor(rings.inner,true);
        Color primary=rings.showWeek && rings.Dual ? second : first;
        double? highlighted=PercentShown(rings.Primary,invert);
        var series=chart?s.Window(o.chart):null;
        long? amount=live ? s.meterTotal : !chart ? s.Amount(o.metric) :
                     series==null || s.failed || s.updated==0 ? (long?)null : series.Total();
        string elapsed=live ? (s.meterFocused?"对话 ":"计量 ")+s.Elapsed(now) : "";
        bool cn=s.unit=="cn";
        string value=amount.HasValue ? Compact(amount.Value,cn) : "—";
        string window=rings.showWeek ? "7d" : "5h", mode=o.remaining?"剩余":"已用";
        string issue=s.startFailed ? "请重试刷新" : s.failed ? "检查数据源" : s.Late(now) ? "检查延迟" :
                     s.ScanAge(now) ?? (s.busy && s.updated==0 ? "更新中…" :
                     chart && !amount.HasValue ? "走势暂不可用" : null);
        string age=latest && s.Last!=null ? s.Last.Age(now) : "近 1h 暂无";
        bool exact=hover && o.exactOnHover && !quota && !live && !chart && issue==null && amount.HasValue;
        Color top=Color.FromArgb(71,78,183),bottom=Color.FromArgb(16,23,56);
        if (strip) {
            for (int i=0; i<3; i++) Round(g,Color.FromArgb(25,8,16,45),i,2+i,120-i*2,48-i*2,24-i);
            Round(g,Color.FromArgb(31,40,79),2,2,116,44,22);
            if (exact) {
                ExactFace(g,s,o,amount.Value,true);
                return;
            }
            using (var bg=new LinearGradientBrush(new Rectangle(6,6,38,38),top,bottom,55f))
                g.FillEllipse(bg,6,6,38,38);
            Ring(g,new RectangleF(7,7,36,36),2.4f,first,outer);
            if (rings.Dual && issue==null) Ring(g,new RectangleF(10.5f,10.5f,29,29),2,second,inner);
            if (quota) {
                FocusQuota(g,s,o,now,true,issue);
                return;
            }
            if (latest) {
                Text(g,"上笔",12,25,26,11,White,true);
                Text(g,issue ?? age,45,15,65,11,issue!=null?Amber:Mint);
                Text(g,value,44,31,66,17.5f,White,true,StringAlignment.Center,!cn);
                return;
            }
            if (chart && issue==null) {
                Text(g,UsageWindow.Short[o.chart],12,25,26,11.5f,White,true,StringAlignment.Center,true);
                Text(g,value,45,17,64,17,White,true,StringAlignment.Center,!cn);
                Bars(g,series.bars,new RectangleF(47,28,59,11),-1,true);
                return;
            }
            string key=rings.hasQuota ? window+mode : s.hit.HasValue ? "命中" : "";
            string name=live ? s.Elapsed(now) : chart ? UsageWindow.Short[o.chart] :
                        new [] {"今日","去缓存","本月","5分钟","1小时"}[o.metric];
            string title=name+(key.Length==0 ? "" : " · "+key);
            Text(g,issue!=null ? "!" : Percent(highlighted),12.5f,25,25,11,
                 issue!=null ? Amber : primary,true,StringAlignment.Center,true);
            Text(g,issue ?? change ?? title,45,15,65,10.5f,issue!=null ? Amber : live || change!=null?Mint:Muted,change!=null);
            Text(g,value,44,31,66,17.5f,White,true,StringAlignment.Center,!cn);
            return;
        }
        for (int i=0;i<6;i++)
            using (var shadow=new SolidBrush(Color.FromArgb(6+i*2,9,17,61)))
                g.FillEllipse(shadow,2+i,4+i,116-i*2,116-i*2);
        var face=new Rectangle(5,5,110,110);
        using (var bg=new LinearGradientBrush(face,top,bottom,65f)) g.FillEllipse(bg,face);
        using (var rim=new Pen(Color.FromArgb(100,White),1)) g.DrawEllipse(rim,face);
        Ring(g,new RectangleF(10,10,100,100),4,first,outer);
        bool dual=rings.Dual && issue==null, twoRows=dual && o.size!=0;
        if (dual) Ring(g,new RectangleF(16,16,88,88),3,second,inner);
        if (exact) {
            ExactFace(g,s,o,amount.Value,false);
            return;
        }
        if (quota) {
            FocusQuota(g,s,o,now,false,issue);
            return;
        }
        if (latest) {
            Text(g,"最近一笔",27,35,66,12,Muted);
            Text(g,value,21,55,78,24,White,true,StringAlignment.Center,!cn);
            Text(g,issue ?? age,26,78,68,12,issue!=null?Amber:s.Last==null?Muted:Mint,true);
            return;
        }
        string caption=chart?"近 "+UsageWindow.Labels[o.chart]:live?elapsed:Labels[o.metric];
        Text(g,change ?? caption,26,twoRows?34:35,68,12,live || change!=null?Mint:Color.FromArgb(222,228,255),change!=null);
        if (chart && issue==null) {
            Text(g,value,21,55,78,24,White,true,StringAlignment.Center,!cn);
            Bars(g,series.bars,new RectangleF(30,71,60,15),-1,true);
            return;
        }
        Text(g,value,dual?21:18,twoRows?53:57,dual?78:84,twoRows?23:25,White,true,StringAlignment.Center,!cn);
        if (twoRows) {
            Text(g,"5h "+mode+" "+Percent(outer),22,72,76,11.5f,first,true);
            Text(g,"7d "+mode+" "+Percent(inner),29,85,62,11.5f,second,true);
        } else {
            string hint=rings.hasQuota ? window+" "+mode+" "+Percent(highlighted)
                     : s.hit.HasValue ? "命中 "+Percent(s.hit) : "暂无额度";
            Text(g,issue ?? hint,dual?26:22,dual?79:82,dual?68:76,dual?12:11.5f,issue!=null?Amber:primary,true);
        }
    }

    static string WaitTime(long reset, long now) {
        long minutes=(reset-now+59)/60;
        long hours=(minutes+59)/60;
        string wait=minutes>=1440 ? (hours/24)+"天"+(hours%24==0 ? "" : (hours%24)+"时")
                   : minutes>=60 ? (minutes/60)+"时"+(minutes%60==0 ? "" : (minutes%60)+"分") : minutes+"分";
        string approx=minutes>=1440 && minutes%60!=0 ? "约" : "";
        return approx+wait+"后";
    }

    static string ResetTime(long reset,long now) {
        bool sameDay=Stats.Clock(now,"yyyyMMdd")==Stats.Clock(reset,"yyyyMMdd");
        return Stats.Clock(reset,sameDay?"HH:mm":"MM/dd HH:mm");
    }

    public static string Reset(long reset, long now) {
        if (reset<=0) return "重置时间未知";
        if (reset<=now) return "等待新快照";
        return ResetTime(reset,now)+" · "+WaitTime(reset,now);
    }

    // The chosen window never silently switches to the other quota or to cache hit rate.
    static void FocusQuota(Graphics g, Stats s, Options o, long now, bool strip, string issue) {
        bool week=o.metric==6;
        var used=s.Quota(week,now);
        long reset=week ? s.weekReset : s.shortReset;
        string mode=o.remaining?"剩余":"已用";
        string pct=Percent(PercentShown(used,o.remaining));
        Color color=issue!=null ? Amber : used.HasValue ? QuotaColor(used,week) : Muted;
        string note=issue ?? (!used.HasValue ? (reset>0 && reset<=now ? "等待新快照" : "暂无快照") :
                    reset>now ? ResetTime(reset,now)+" 重置" : "重置时间未知");
        if (strip) {
            Text(g,week?"7d":"5h",12,25,26,12,color,true,StringAlignment.Center,true);
            Text(g,mode+" "+pct,45,17,65,14,White,true);
            Text(g,note,45,33,65,10.5f,color);
            return;
        }
        bool detail=o.size!=0 && used.HasValue && reset>now && issue==null;
        Text(g,(week?"7 天":"5 小时")+mode,27,detail?33:36,66,12,color,true);
        Text(g,pct,22,detail?53:56,76,25,White,true,StringAlignment.Center,true);
        Text(g,note,25,detail?72:79,70,11.5f,color,true);
        if (detail) Text(g,WaitTime(reset,now),31,85,58,10.5f,Muted);
    }

    static void Quota(Graphics g, int x, Stats s, bool week, bool remaining, long now, bool compact=false) {
        int y=compact?140:266;
        var used=s.Quota(week,now);
        var value=PercentShown(used,remaining);
        long reset=week ? s.weekReset : s.shortReset;
        Color accent=QuotaColor(used,week);
        string label=(week?"7 天":"5 小时")+(compact?(remaining?"剩余":"已用"):"");
        int split=compact?62:54;
        Text(g,label,x,y,split,compact?11.5f:12,Muted,false,StringAlignment.Near);
        Text(g,Percent(value),x+split,y,120-split,15,value.HasValue ? accent : Muted,true,StringAlignment.Far,true);
        Round(g,Color.FromArgb(55,66,97),x,y+12,120,4,2);
        if (value>0) Round(g,accent,x,y+12,(float)Math.Min(120,1.2*value.Value),4,2);
        Text(g,!value.HasValue && reset==0 ? "暂无快照" : Reset(reset,now),x,y+28,123,11,Muted,false,StringAlignment.Near);
    }

    static string Exact(Stats s, int metric) {
        long? amount=s.Amount(metric);
        return amount.HasValue ? amount.Value.ToString("N0",Inv) : "—";
    }

    static void MetricHighlight(Graphics g, Options o, CardState ui, int metric, int offset=CardState.ContentOffset) {
        var action=CardAction.Today+metric;
        var rect=ui.Bounds(action);
        bool chosen=o.chart<0 && o.metric==metric;
        int y=rect.Top-offset;
        if (ui.hot==action) Round(g,Color.FromArgb(38,White),rect.X,y,rect.Width,rect.Height,6);
        if (chosen) Round(g,Mint,rect.X+1,y+4,3,rect.Height-8,1.5f);
    }

    static void Trend(Graphics g, Stats s, Options o, CardState ui) {
        int selected=ui.bar;
        Round(g,Color.FromArgb(38,49,88),14,44,272,100,12);
        MetricHighlight(g,o,ui,3);
        MetricHighlight(g,o,ui,4);
        Text(g,"近 1 小时",25,60,108,11.5f,Muted,false,StringAlignment.Near);
        Text(g,"近 5 分钟",165,60,110,11.5f,Muted,false,StringAlignment.Far);
        Text(g,Exact(s,4),25,79,120,18,White,true,StringAlignment.Near,true);
        Text(g,Exact(s,3),154,79,121,18,Mint,true,StringAlignment.Far,true);
        var hourly=s.Window(2);
        if (hourly==null) {
            Text(g,"近期用量暂不可用",25,114,250,12,Muted);
            return;
        }
        var trend=hourly.bars;
        Bars(g,trend,new RectangleF(25,93,252,26),selected,false);
        if (ui.hot>=CardAction.Today) {
            int index=ui.hot-CardAction.Today;
            bool selectedMetric=o.chart<0 && o.metric==index;
            string note=o.follow && s.Running ? (selectedMetric?"计量后显示":"点击设为计量后显示") :
                        selectedMetric?"已选球面指标":"点击设为球面指标";
            Text(g,note+" · "+Labels[index],25,131,250,11.5f,Mint);
            return;
        }
        if (selected>=0 && selected<12) {
            int ago=(11-selected)*5;
            Text(g,ago==0?"最近 5 分钟":(ago+5)+" 至 "+ago+" 分钟前",25,131,119,11.5f,Muted,false,StringAlignment.Near);
            Text(g,trend[selected].ToString("N0",Inv)+" Token",143,131,132,12,Mint,true,StringAlignment.Far,true);
            return;
        }
        Text(g,"60 分钟前",25,130,70,10,Muted,false,StringAlignment.Near);
        Text(g,"每格 5 分钟",106,130,88,10,Muted);
        Text(g,"现在",215,130,60,10,Muted,false,StringAlignment.Far);
    }

    static void Button(Graphics g, CardState ui, CardAction action, string title, Color fill, Color ink) {
        var r=ui.Bounds(action);
        Round(g,fill,r.X,r.Y,r.Width,r.Height,8);
        if (ui.hot==action) Round(g,Color.FromArgb(32,White),r.X,r.Y,r.Width,r.Height,8);
        Text(g,title,r.X+4,r.Y+r.Height/2f,r.Width-8,12,ink,true);
    }

    static void Controls(Graphics g, Stats s, long now, bool saved, CardState ui) {
        int topY=ui.Height-65;
        Round(g,Color.FromArgb(36,47,83),14,topY,272,52,10);
        Color baseColor=Color.FromArgb(43,55,93);
        string scope=s.meterFocused?"锁定对话":"全部项目";
        string top=s.meterStart>0 ? (s.Running?"计量中":"上次计量")+" · "+scope+" · "+s.Elapsed(now) : "任务计量";
        string value=s.meterStart==0 ? "统计全部项目" :
            s.meterTotal.HasValue ? s.meterTotal.Value.ToString("N0",Inv)+" Token" :
            s.meterFocused ? "等待对话关联" : "暂时无法统计";
        if (s.meterIssue) value="请在面板检查计量记录";
        if (!saved) top="位置或偏好未能保存";
        if (ui.notice!=null) top=ui.notice;
        Text(g,top,24,topY+15,160,11.5f,ui.notice!=null || !saved ? Amber : s.Running?Mint:Muted,false,StringAlignment.Near);
        Text(g,value,24,topY+35,160,14,White,true,StringAlignment.Near);
        bool disabled=ui.waiting || s.meterIssue;
        Button(g,ui,CardAction.Meter,ui.waiting?"处理中…":s.meterIssue?"计量不可用":s.Running?"结束计量":"开始计量",
               disabled?baseColor:s.Running?Color.FromArgb(110,57,77):Color.FromArgb(89,96,218),
               disabled?Muted:s.Running?Color.FromArgb(255,207,211):White);
        Button(g,ui,CardAction.Compact,ui.compact?"详细":"精简",baseColor,White);
        Button(g,ui,CardAction.Refresh,s.queued?"待刷新":"刷新",baseColor,s.queued?Muted:White);
        Button(g,ui,CardAction.Collapse,"收起",baseColor,White);
    }

    static void Tab(Graphics g, CardState ui, CardAction action, string title) {
        bool selected=ui.tab==action;
        Button(g,ui,action,title,selected ? Color.FromArgb(35,83,92) : Color.Transparent,selected ? Mint : Muted);
    }

    static void Trends(Graphics g, Stats s, Options o, CardState ui) {
        int span=ui.range;
        for (int i=0;i<UsageWindow.Labels.Length;i++) {
            Button(g,ui,CardAction.Five+i,UsageWindow.Labels[i],
                   i==span ? Color.FromArgb(76,85,173) : Color.Transparent,i==span?White:Muted);
        }
        bool pinned=o.chart==span;
        Button(g,ui,CardAction.ShowChart,pinned?"恢复原指标":"显示到球面",
               pinned?Color.FromArgb(43,55,93):Color.FromArgb(31,81,89),pinned?White:Mint);
        var state=g.Save();
        g.TranslateTransform(0,CardState.ContentOffset);
        string title=o.follow && s.Running ? "计量结束后显示" : "当前球面";
        string face=o.chart<0 ? Labels[o.metric] : "近 "+UsageWindow.Labels[o.chart]+"走势";
        Text(g,title,21,270,150,11,Muted,false,StringAlignment.Near);
        Text(g,face,21,288,150,13,Mint,true,StringAlignment.Near);

        Round(g,Color.FromArgb(38,49,88),14,79,272,143,12);
        var w=s.Window(span);
        if (w==null || s.failed || s.updated==0) {
            Text(g,s.failed?"数据不完整，请检查日志":s.busy?"正在更新…":"近期用量暂不可用",21,150,258,12,Muted);
            g.Restore(state);
            return;
        }
        long total=w.Total();
        Text(g,"近 "+UsageWindow.Labels[span]+"用量",25,95,127,11.5f,Muted,false,StringAlignment.Near);
        Text(g,"平均每分钟",158,95,117,11.5f,Muted,false,StringAlignment.Far);
        Text(g,total.ToString("N0",Inv),25,116,136,20,White,true,StringAlignment.Near,true);
        Text(g,w.Average(),166,116,109,17,Mint,true,StringAlignment.Far,true);
        var r=CardState.Chart;
        for (int i=0;i<3;i++) Round(g,Color.FromArgb(48,Muted),r.X,r.Y+r.Height*i/2,r.Width,1,0.5f);
        Bars(g,w.bars,r,ui.bar,false);
        if (ui.bar>=0 && ui.bar<w.bars.Length) {
            Text(g,w.Interval(ui.bar),25,206,119,11,Muted,false,StringAlignment.Near);
            Text(g,w.bars[ui.bar].ToString("N0",Inv)+" Token",145,206,130,12,Mint,true,StringAlignment.Far,true);
        } else {
            Text(g,UsageWindow.Labels[span]+"前",25,206,77,11,Muted,false,StringAlignment.Near);
            Text(g,w.Interval(-1),103,206,94,11,Muted);
            Text(g,"现在",210,206,65,11,Muted,false,StringAlignment.Far);
        }
        Text(g,"上一时段",21,240,61,12,Muted,false,StringAlignment.Near);
        Text(g,w.previous.ToString("N0",Inv),82,240,98,13.5f,White,true,StringAlignment.Near,true);
        Text(g,w.Change(),182,240,96,12,total>w.previous && w.previous>0 ? Amber : total<w.previous ? Mint : Muted,
             true,StringAlignment.Far);
        Round(g,Color.FromArgb(61,72,101),21,256,257,1,0.5f);
        g.Restore(state);
    }

    static void Responses(Graphics g, Stats s, Options o, CardState ui) {
        bool selected=o.chart<0 && o.metric==Options.Latest;
        bool reading=ui.review!=null && s.Last!=null;
        string heading=reading ? "最新 "+Stats.Clock(s.Last.at/1000,"HH:mm:ss")+" · "+Compact(s.Last.total,s.unit=="cn") :
                       selected && o.follow && s.Running ? "计量后显示最近一笔" : "近 1 小时 · 最多 5 笔";
        Text(g,heading,21,102,162,12,reading?Mint:Muted,false,StringAlignment.Near);
        if (reading)
            Button(g,ui,CardAction.ResumeLatest,"回到最新",Color.FromArgb(31,81,89),Mint);
        else
            Button(g,ui,CardAction.ShowLatest,selected?"改回今日总量":"显示到球面",
                   selected?Color.FromArgb(43,55,93):Color.FromArgb(31,81,89),selected?White:Mint);
        var last=reading?ui.review:s.Last;
        Round(g,Color.FromArgb(38,49,88),14,122,272,111,12);
        if (last==null) {
            string empty=s.failed?"用量记录暂不可用":s.updated==0?"正在读取日志…":"近 1 小时暂无用量";
            Text(g,empty,20,164,260,15,White,true);
            Text(g,s.manual?"点上方刷新，检查新增日志":"新记录写入后会在此显示",20,193,260,12,Muted);
            return;
        }
        Text(g,reading?"正在回看":"最近一笔",25,138,109,12,reading?Lilac:Mint,true,StringAlignment.Near);
        Text(g,Stats.Clock(last.at/1000,"HH:mm:ss"),140,138,135,12,Muted,false,StringAlignment.Far,true);
        Text(g,last.total.ToString("N0",Inv)+" Token",25,161,250,21,White,true,StringAlignment.Near,true);
        long[] parts={last.fresh,last.cached,last.output};
        string[] labels={"未缓存输入","缓存输入","输出"};
        Color[] palette={Blue,Mint,Amber};
        double sum=(double)parts[0]+parts[1]+parts[2];
        float left=25;
        for(int i=0;i<3;i++){
            float width=sum==0 ? 0 : (float)(250*parts[i]/sum);
            if(width>0) Round(g,palette[i],left,181,width,5,2);
            left+=width;
            int x=25+i*86;
            Text(g,labels[i],x,199,78,11,Muted,false,StringAlignment.Near);
            Text(g,parts[i].ToString("N0",Inv),x,217,78,13,palette[i],true,StringAlignment.Near,true);
        }
        if (s.latest.Length==1) {
            Text(g,"近 1 小时仅此一笔",20,281,260,12,Muted);
            return;
        }
        Text(g,"点击回看",22,248,74,11,Muted,false,StringAlignment.Near);
        Text(g,"去缓存",98,248,81,11,Muted,false,StringAlignment.Far);
        Text(g,"总 Token",182,248,83,11,Muted,false,StringAlignment.Far);
        for(int i=1;i<Math.Min(5,s.latest.Length);i++){
            var r=s.latest[i];
            int y=249+20*i;
            bool marked=reading && ui.ReviewIndex==i;
            bool hover=ui.hot==CardAction.PriorOne+(i-1);
            if (marked || hover) Round(g,marked?Color.FromArgb(48,Blue):Color.FromArgb(28,White),15,y-10,270,20,6);
            if (marked) Round(g,Lilac,15,y-7,2.5f,14,1);
            Text(g,Stats.Clock(r.at/1000,"HH:mm:ss"),22,y,74,12,marked?White:Muted,false,StringAlignment.Near,true);
            Text(g,(r.fresh+r.output).ToString("N0",Inv),98,y,81,12.5f,Lilac,true,StringAlignment.Far,true);
            Text(g,r.total.ToString("N0",Inv),182,y,83,13,White,true,StringAlignment.Far,true);
            Text(g,"›",267,y-1,14,15,marked?Lilac:hover?Mint:Muted,true);
        }
    }

    static void Checks(Graphics g, Stats s, long now, CardState ui) {
        var row=ui.LastCheck;
        bool warning=s.failed || s.Late(now);
        bool waiting=s.busy || s.queued || row==null;
        string result=warning || waiting ? ui.StatusLine(s,now) : row.Difference;
        Color ink=warning ? Amber : waiting || row.change==null || row.change==0 ? White : row.change>0 ? Mint : Amber;
        string cadence=s.manual ? "仅手动" : "每 "+s.refreshSeconds+" 秒";
        Round(g,Color.FromArgb(38,49,88),14,48,272,127,12);
        Text(g,"今日变化 · 较上次检查",25,65,167,12,Muted,false,StringAlignment.Near);
        Text(g,cadence,195,65,80,11.5f,Lilac,true,StringAlignment.Far);
        if (!warning && !waiting && row.change.HasValue && row.change!=0) result+=" Token";
        Text(g,result,24,91,252,22,ink,true,StringAlignment.Near);
        Text(g,"今日总量",25,119,68,12,Muted,false,StringAlignment.Near);
        Text(g,Exact(s,0),94,118,181,16,White,true,StringAlignment.Far,true);
        Round(g,Color.FromArgb(56,Muted),25,135,250,1,0.5f);
        Text(g,"检查 "+(row==null ? "—" : Stats.Clock(row.at/1000,"HH:mm:ss")),25,154,115,11.5f,Muted,false,StringAlignment.Near);
        Text(g,s.LastUsage,141,154,134,11.5f,Muted,false,StringAlignment.Far);
        if (ui.compact) return;
        Text(g,"检查时间",23,192,73,11.5f,Muted,false,StringAlignment.Near);
        Text(g,"变化",94,192,67,11.5f,Muted,false,StringAlignment.Far);
        Text(g,"今日总量",165,192,112,11.5f,Muted,false,StringAlignment.Far);
        for (int i=0;i<Math.Min(5,ui.history.Count);i++) {
            var check=ui.history[i];
            int y=216+i*24;
            if (i==0) Round(g,Color.FromArgb(28,Mint),15,y-11,270,23,7);
            Color accent=check.change>0 ? Mint : check.change<0 ? Amber : Muted;
            Text(g,Stats.Clock(check.at/1000,"HH:mm:ss"),23,y,69,12,Muted,false,StringAlignment.Near,true);
            Text(g,check.Difference,87,y,74,12.5f,accent,true,StringAlignment.Far);
            Text(g,check.today.ToString("N0",Inv),165,y,112,12.5f,White,true,StringAlignment.Far,true);
        }
        if (row==null) Text(g,"等待首次完整检查",20,237,260,12,Muted);
        Text(g,"本次打开后 · 最近 5 次完整检查",22,333,199,10.5f,Muted,false,StringAlignment.Near);
        Text(g,"v"+typeof(OrbForm).Assembly.GetName().Version.ToString(3),222,333,55,10.5f,Muted,false,StringAlignment.Far,true);
    }

    static void Card(Graphics g, Stats s, Options o, long now, bool saved, CardState ui) {
        for (int i=0; i<5; i++) Round(g,Color.FromArgb(12,8,11,35),i,2+i,CardW-2*i,ui.Height-2-2*i,19-i);
        Round(g,Color.FromArgb(24,32,59),5,4,CardW-10,ui.Height-10,15);
        bool warning=s.failed || s.Late(now);
        Round(g,warning ? Amber : s.busy ? Color.CornflowerBlue : Mint,19,15,7,7,4);
        Text(g,ui.checks?"刷新记录":"Codex Meter",33,18,106,14,White,true,StringAlignment.Near,!ui.checks);
        bool hover=ui.hot==CardAction.Checks;
        if (hover) Round(g,Color.FromArgb(30,Mint),15,26,123,19,6);
        string status=ui.checks ? "‹  返回小窗" : hover ? "查看刷新记录  ›" : ui.StatusLine(s,now)+"  ›";
        Text(g,status,ui.checks?20:22,36,114,11.5f,ui.checks || hover ? Mint : warning ? Amber : ui.Confirmed(now)?Mint:Muted,false,StringAlignment.Near);
        Controls(g,s,now,saved,ui);
        if (ui.checks) {
            Checks(g,s,now,ui);
            return;
        }
        if (ui.compact) {
            SmallCard(g,s,o,now,ui);
            return;
        }
        Round(g,Color.FromArgb(14,22,46),14,48,272,31,10);
        Tab(g,ui,CardAction.Overview,"总览");
        Tab(g,ui,CardAction.Trends,"走势");
        Tab(g,ui,CardAction.Responses,"逐笔");
        Tab(g,ui,CardAction.Details,"今日");
        Tab(g,ui,CardAction.Quotas,"额度");
        if (ui.tab==CardAction.Trends) Trends(g,s,o,ui);
        else if (ui.tab==CardAction.Responses) Responses(g,s,o,ui);
        else {
            var state=g.Save();
            g.TranslateTransform(0,CardState.ContentOffset);
            if (ui.tab==CardAction.Details) Detail(g,s);
            else if (ui.tab==CardAction.Quotas) Quotas(g,s,o,now,ui);
            else Overview(g,s,o,now,ui);
            g.Restore(state);
        }
        if (ui.tab==CardAction.Quotas)
            Button(g,ui,CardAction.FlipQuota,o.remaining?"切换为已用":"切换为剩余",Color.FromArgb(43,55,93),White);
    }

    static void SmallCard(Graphics g, Stats s, Options o, long now, CardState ui) {
        Round(g,Color.FromArgb(38,49,88),14,48,272,76,12);
        MetricHighlight(g,o,ui,0,0);
        MetricHighlight(g,o,ui,3,0);
        Text(g,"今日 Token",25,63,117,11.5f,Muted,false,StringAlignment.Near);
        Text(g,"近 5 分钟",158,63,117,11.5f,Muted,false,StringAlignment.Far);
        Text(g,Exact(s,0),25,83,117,19,White,true,StringAlignment.Near,true);
        Text(g,Exact(s,3),158,83,117,19,Mint,true,StringAlignment.Far,true);
        Round(g,Color.FromArgb(43,Muted),25,98,250,1,0.5f);
        if (ui.hot>=CardAction.Today) {
            string hint=o.follow && s.Running ? "设为计量后显示" : "设为球面指标";
            Text(g,hint+" · "+Labels[ui.hot-CardAction.Today],25,111,250,11.5f,Mint);
        } else {
            if (ui.hot==CardAction.Responses) Round(g,Color.FromArgb(32,White),16,99,268,24,8);
            string detail=s.LastUsage;
            string hint="查看近 1 小时的最后 5 笔";
            if (s.dayDetail!=null && s.dayDetail.count>0)
                hint="今日 "+s.dayDetail.count.ToString("N0",Inv)+" 条 · 查看最近 5 笔";
            if (s.Last!=null) detail="上笔 "+Stats.Clock(s.Last.at/1000,"HH:mm:ss")+" · "+s.Last.total.ToString("N0",Inv)+" Token";
            else if (s.dayDetail!=null && s.dayDetail.count>0) detail+=" · 今日 "+s.dayDetail.count.ToString("N0",Inv)+" 条";
            Text(g,ui.hot==CardAction.Responses?hint:detail,25,111,199,11,Muted,false,StringAlignment.Near);
            Text(g,"逐笔  ›",228,111,48,11.5f,Mint,true,StringAlignment.Far);
        }
        MetricHighlight(g,o,ui,5,0);
        MetricHighlight(g,o,ui,6,0);
        Quota(g,21,s,false,o.remaining,now,true);
        Quota(g,158,s,true,o.remaining,now,true);
    }

    static void Overview(Graphics g, Stats s, Options o, long now, CardState ui) {
        Trend(g,s,o,ui);
        for (int i=0; i<4; i++) {
            if (i<3) MetricHighlight(g,o,ui,i);
            Text(g,i==3 ? "今日缓存命中率" : Labels[i],24,160+i*21,100,12.5f,Muted,false,StringAlignment.Near);
            Text(g,i==3 ? Percent(s.hit) : Exact(s,i),124,159+i*21,154,14,White,true,StringAlignment.Far,true);
        }
        Round(g,Color.FromArgb(61,72,101),21,236,257,1,0.5f);
        Text(g,o.remaining?"剩余额度":"已用额度",21,248,70,11,Muted,false,StringAlignment.Near);
        if (s.limitAt>0)
            Text(g,Stats.Clock(s.limitAt/1000,"MM/dd HH:mm")+" 快照",130,248,148,11,Muted,false,StringAlignment.Far);
        MetricHighlight(g,o,ui,5);
        MetricHighlight(g,o,ui,6);
        Quota(g,21,s,false,o.remaining,now);
        Quota(g,158,s,true,o.remaining,now);
    }

    static void Quotas(Graphics g, Stats s, Options o, long now, CardState ui) {
        string stamp=s.limitAt>0 ? Stats.Clock(s.limitAt/1000,"MM/dd HH:mm")+" 快照" : "暂无额度快照";
        if (ui.hot==CardAction.ShortQuota || ui.hot==CardAction.WeekQuota)
            stamp=o.follow && s.Running ? "点击设为计量后显示" : "点击设为球面指标";
        Text(g,stamp,21,59,158,12,Muted,false,StringAlignment.Near);
        for (int i=0;i<2;i++) {
            MetricHighlight(g,o,ui,i+5);
            int y=101+i*59;
            bool week=i==1;
            double? used=s.Quota(week,now), pct=PercentShown(used,o.remaining);
            long reset=week ? s.weekReset : s.shortReset;
            Color ink=used.HasValue ? QuotaColor(used,week) : Muted;
            Ring(g,new RectangleF(22,y-18,36,36),3.5f,ink,pct);
            Text(g,week?"7d":"5h",24,y,32,13,ink,true,StringAlignment.Center,true);
            string label=week ? "7 天额度" : "5 小时额度";
            Text(g,label,72,y-9,92,13,White,true,StringAlignment.Near);
            if (pct.HasValue) Text(g,o.remaining?"剩余":"已用",164,y-9,34,11.5f,Muted,false,StringAlignment.Far);
            Text(g,Percent(pct),201,y-10,77,19,ink,true,StringAlignment.Far,true);
            string wait=!pct.HasValue && reset==0 ? "该时段暂无快照" : Reset(reset,now);
            if (reset>now) wait+="重置";
            Text(g,wait,72,y+13,206,12,Muted,false,StringAlignment.Near);
        }
        Round(g,Color.FromArgb(61,72,101),72,131,206,1,0.5f);
        Round(g,Color.FromArgb(38,49,88),14,195,272,102,12);
        Text(g,"本月 Token 预算",25,212,124,12,Muted,false,StringAlignment.Near);
        double? ratio=s.BudgetUsed;
        Color accent=ratio>=80 ? Amber : Mint;
        if (ratio.HasValue) {
            Text(g,"已用 "+Percent(ratio),150,212,125,12.5f,accent,true,StringAlignment.Far);
            Round(g,Color.FromArgb(65,78,118),25,256,250,6,3);
            if (ratio>0) Round(g,accent,25,256,(float)Math.Min(250,ratio.Value*2.5),6,3);
        }
        Text(g,s.BudgetBalance,25,236,250,18,ratio>=100 ? Amber : White,true,StringAlignment.Near);
        string detail="可在主界面「额度与费用」设置";
        if (s.budget>0)
            detail=(ratio.HasValue ? "已用 "+Exact(s,2)+" / " : "预算上限 ")+s.budget.ToString("N0",Inv);
        else if (!s.failed) Text(g,"本月已用 "+Exact(s,2),25,258,250,12,White,false,StringAlignment.Near);
        Text(g,detail,25,279,250,12,Muted,false,StringAlignment.Near);
    }

    static void Detail(Graphics g, Stats s) {
        var d=s.dayDetail;
        if (d==null) {
            Text(g,"今日明细暂不可用",20,160,260,13,Muted);
            return;
        }
        Round(g,Color.FromArgb(38,49,88),14,44,272,76,12);
        Text(g,"今日总 Token",25,60,120,12,Muted,false,StringAlignment.Near);
        Text(g,d.count.ToString("N0",Inv)+" 条记录",145,60,130,11.5f,Muted,false,StringAlignment.Far);
        Text(g,Exact(s,0),25,82,250,22,White,true,StringAlignment.Near,true);
        Color[] palette={Blue,Mint,Amber};
        string[] labels={"未缓存输入","缓存输入","输出","其中推理输出","活跃会话","单次峰值","最近一条用量"};
        long[] values={d.fresh,d.cached,d.output,d.reasoning,d.sessions,d.peak};
        double parts=(double)d.fresh+d.cached+d.output;
        float x=25;
        Round(g,Color.FromArgb(55,66,97),25,102,250,6,3);
        if (parts>0) for (int i=0;i<3;i++) {
            float w=(float)(250*values[i]/parts);
            if (w>0) Round(g,palette[i],x,102,w,6,1.5f);
            x+=w;
        }
        for (int i=0;i<labels.Length;i++) {
            int y=137+i*23+(i>=4?10:0);
            if (i<3) Round(g,palette[i],22,y-3,6,6,3);
            string value=i==6 ? (d.last==0?"—":Stats.Clock(d.last/1000,"HH:mm:ss")) : values[i].ToString("N0",Inv);
            Text(g,labels[i],i==3?48:i<3?36:22,y,104,i==3?11.5f:12.5f,Muted,false,StringAlignment.Near);
            Text(g,value,127,y,151,14,i==3?Muted:White,true,StringAlignment.Far,true);
        }
        Round(g,Color.FromArgb(61,72,101),21,222,257,1,0.5f);
    }

    public static Bitmap Paint(Stats s, Options options, Rectangle disc, Rectangle card, long now, bool saved,
                               CardState ui=null) {
        int w = Math.Max(disc.Right,card.Right), h = Math.Max(disc.Bottom,card.Bottom);
        var bmp = new Bitmap(w,h,PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.TranslateTransform(disc.X,disc.Y);
            bool strip=disc.Height<disc.Width;
            g.ScaleTransform(disc.Width/(float)Side,disc.Height/(float)(strip?StripH:Side));
            Face(g,s,options,now,strip,ui==null ? null : ui.ChangeLabel(s,options,now),
                 ui!=null && ui.hovering && card.IsEmpty);
            if (!card.IsEmpty) {
                g.ResetTransform();
                g.TranslateTransform(card.X,card.Y);
                if (ui==null) ui=new CardState {compact=options.compact};
                g.ScaleTransform(card.Width/(float)CardW,card.Height/(float)ui.Height);
                Card(g,s,options,now,saved,ui);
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

    public static void Present(IntPtr hwnd, Bitmap bmp, Point location, byte alpha) {
        IntPtr screen = GetDC(IntPtr.Zero), buffer = CreateCompatibleDC(screen);
        IntPtr pixels = IntPtr.Zero, prev = IntPtr.Zero;
        try {
            pixels = bmp.GetHbitmap(Color.FromArgb(0));
            prev = SelectObject(buffer, pixels);
            var blend = new Blend {alpha=alpha, format=1};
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

        public string Ticket() {
            return window.ToInt64()+":"+owner+":"+(maximized?"1":"0");
        }

        public bool Resume(string ticket) {
            string[] fields=ticket.Split(':');
            long handle;
            uint pid,actual;
            if (fields.Length!=3 || !long.TryParse(fields[0],out handle) || !uint.TryParse(fields[1],out pid)) return false;
            var target=new IntPtr(handle);
            if (target==IntPtr.Zero || GetWindowThreadProcessId(target,out actual)==0 || actual!=pid ||
                !Title(target).Contains("Codex Meter")) return false;
            window=target;
            owner=pid;
            maximized=fields[2]=="1";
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

    public static Point Clamp(Point p, Rectangle area, Size size) {
        return new Point(Math.Max(area.Left,Math.Min(p.X,area.Right-size.Width)),
                         Math.Max(area.Top,Math.Min(p.Y,area.Bottom-size.Height)));
    }

    public static int Edge(Point p, Rectangle area, int width, float scale) {
        int margin=(int)Math.Round(14*scale);
        if (p.X-area.Left<=margin) return -1;
        if (area.Right-(p.X+width)<=margin) return 1;
        return 0;
    }

    public static Point Refit(Point p, Size oldSize, Size size, int edge, Rectangle area) {
        if (!oldSize.IsEmpty) p.Offset((oldSize.Width-size.Width)/2,(oldSize.Height-size.Height)/2);
        if (edge<0) p.X=area.Left;
        if (edge>0) p.X=area.Right-size.Width;
        return Clamp(p,area,size);
    }

    public static Placement At(Point anchor, Size size, float scale, Rectangle work, bool expanded,
                               int height=OrbArt.CardH) {
        Point p=Clamp(anchor,work,size);
        var ball=new Rectangle(p,size);
        Rectangle info=Rectangle.Empty;
        if (expanded) {
            // Keep the reading under the pointer, even on a portrait or high-DPI display.
            int left=ball.Left-work.Left, right=work.Right-ball.Right;
            int above=ball.Top-work.Top, below=work.Bottom-ball.Bottom;
            float horizontal=Math.Min(Math.Max(left,right)/(float)OrbArt.CardW,work.Height/(float)height);
            float vertical=Math.Min(work.Width/(float)OrbArt.CardW,Math.Max(above,below)/(float)height);
            bool side=horizontal>=scale || horizontal>=vertical;
            float fit=Math.Min(scale,side?horizontal:vertical);
            if (fit>0) {
                int w=(int)Math.Round(OrbArt.CardW*fit), h=(int)Math.Round(height*fit);
                int x=side ? (right>=w ? ball.Right : ball.Left-w) : p.X+(size.Width-w)/2;
                int y=side ? p.Y+(size.Height-h)/2 : (below>=h ? ball.Bottom : ball.Top-h);
                var cardSize=new Size(w,h);
                info=new Rectangle(Clamp(new Point(x,y),work,cardSize),cardSize);
            }
        }
        Point origin=info.IsEmpty ? p : Rectangle.Union(ball,info).Location;
        ball.Offset(-origin.X,-origin.Y);
        if (!info.IsEmpty) info.Offset(-origin.X,-origin.Y);
        return new Placement {origin=origin,disc=ball,card=info};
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
    readonly System.Windows.Forms.Timer leave = new System.Windows.Forms.Timer { Interval=320 };
    readonly CardState ui=new CardState();
    readonly Stopwatch debounce=new Stopwatch();
    Rectangle card;
    CardAction pressed;
    ResponseUsage pressedRow;
    string pressedCommand;
    Stats stats;
    Point anchor, faceOffset;
    DragGesture drag;
    bool dragFromFace;
    bool expanded, active, saved=true;
    Rectangle workArea;
    long lastPaint;
    float lastScale;
    Size footprint;

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x80; return p; } // layered tool window
    }

    public OrbForm(bool offscreen, string dir) {
        hidden = offscreen;
        file = Path.Combine(dir,"orb.json");
        options = Options.Load(file);
        ui.compact=options.compact;
        if (options.chart>=0) ui.range=options.chart;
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
        Location = anchor = Placement.Clamp(anchor,area,new Size(1,1));
        Size = new Size(OrbArt.Side,OrbArt.Side);
        tick.Tick += delegate {
            // Even when the index hasn't changed, quota windows may expire or
            // a monitor may disappear. Otherwise keep the existing bitmap.
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (stats.Quota(false,now)!=stats.Quota(false,lastPaint) ||
                stats.Quota(true,now)!=stats.Quota(true,lastPaint) ||
                (stats.Running && (expanded || options.follow) && now!=lastPaint) ||
                stats.Late(now)!=stats.Late(lastPaint) ||
                stats.ScanAge(now)!=stats.ScanAge(lastPaint) ||
                ui.Confirmed(now)!=ui.Confirmed(lastPaint) ||
                ui.ChangeLabel(stats,options,now)!=ui.ChangeLabel(stats,options,lastPaint) ||
                (options.ShowingLatest(stats) && stats.Last!=null && stats.Last.Age(now)!=stats.Last.Age(lastPaint)) ||
                ((expanded || options.metric>=5) && now/60!=lastPaint/60) ||
                workArea!=Screen.FromPoint(anchor).WorkingArea || Native.Scale(Handle)!=lastScale)
                Render();
            Send("tick");
        };
        leave.Tick += delegate {
            leave.Stop();
            if (drag!=null || menu.Visible) return;
            PointerLeft();
        };
        menu.Opening += delegate(object sender, CancelEventArgs e) { PopulateMenu(); e.Cancel=false; };
        menu.Closed += delegate { if (!IsDisposed) leave.Start(); };
        ContextMenuStrip = menu;
        FormClosed += delegate {
            tick.Dispose();
            leave.Dispose();
            menu.Dispose();
            Application.ExitThread();
        };
    }

    void Send(string command) {
        try { Console.Out.WriteLine(command); Console.Out.Flush(); }
        catch (IOException) { Close(); }
    }

    void Render() {
        if (stats==null || IsDisposed || (drag!=null && drag.Moved)) return;
        lastScale = Native.Scale(Handle);
        workArea = Screen.FromPoint(anchor).WorkingArea;
        Size size=options.Footprint(lastScale);
        anchor=Placement.Refit(anchor,footprint,size,options.edge,workArea);
        footprint=size;
        Placement p = Placement.At(anchor,footprint,lastScale*options.CardScale,workArea,expanded,ui.Height);
        card=p.card;
        faceOffset=p.disc.Location;
        lastPaint = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using (var bitmap = OrbArt.Paint(stats,options,p.disc,p.card,lastPaint,saved,ui))
            Native.Present(Handle,bitmap,p.origin,options.Alpha(active || expanded || menu.Visible));
        // UpdateLayeredWindow changes the HWND directly. Synchronize the
        // WinForms bounds before the next drag uses the Location property.
        UpdateBounds();
    }

    internal void Apply(Stats update) {
        bool initial = stats == null;
        if (update.meterReply!=null) {
            ui.waiting=false;
            ui.notice=update.meterReply=="write" ? "写入失败，请检查权限" :
                      update.meterReply=="changed" ? "状态或时间已变化，请重试" : null;
        } else if (!initial && stats.meterStart!=update.meterStart) ui.notice=null;
        ui.Observe(update);
        stats = update;
        // Poll promptly after manual refresh, then fall back to the idle cadence.
        int period=stats.queued?350:(stats.Running || options.ShowingLatest(stats))?1000:2000;
        if (tick.Interval!=period) tick.Interval=period;
        Render();
        if (!initial) return;
        if (!hidden) Show();
        // Only a successfully painted, visible orb can request minimization.
        bool linked = !hidden && Visible && (stats.restoredLink==null ?
            dashboard.Minimize(stats.marker) : dashboard.Resume(stats.restoredLink));
        Send(linked ? "linked:"+dashboard.Ticket() : "ready");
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

    internal void TogglePanel() {
        expanded=!expanded;
        if (!expanded) ui.review=null;
        ui.bar=-1;
        ui.hot=CardAction.None;
        Render();
    }

    internal CardAction CurrentTab { get { return ui.tab; } }
    internal int CurrentRange { get { return ui.range; } }
    internal bool CompactPanel { get { return ui.compact; } }
    internal CardState PanelState { get { return ui; } }

    internal void PointerLeft() {
        active=false;
        ui.hovering=false;
        ui.bar=-1;
        ui.hot=CardAction.None;
        if (expanded || options.opacity!=0 || options.exactOnHover) Render();
    }

    internal void Command(CardAction action, string expected=null) {
        if (stats==null) return;
        if (ui.checks && ui.Bounds(action).IsEmpty) return;
        switch (action) {
            case CardAction.Meter:
                if (stats.meterIssue || ui.waiting || (debounce.IsRunning && debounce.ElapsedMilliseconds<650)) return;
                if (expected!=stats.TimerCommand()) { ui.notice="计量状态已变化，请重试"; break; }
                debounce.Restart();
                ui.notice=null;
                ui.waiting=true;
                Send(expected);
                break;
            case CardAction.Refresh:
                if (!stats.queued) { ui.notice=null; ui.requested=true; ui.confirmed=0; Send("refresh"); }
                break;
            case CardAction.Checks:
                ui.checks=!ui.checks;
                ui.hot=CardAction.None;
                ui.bar=-1;
                break;
            case CardAction.Compact:
                options.compact=ui.compact=!ui.compact;
                ui.review=null;
                ui.hot=CardAction.None;
                ui.bar=-1;
                Save();
                break;
            case CardAction.Responses:
                ui.review=null;
                if (ui.compact) {
                    options.compact=ui.compact=false;
                    Save();
                }
                ui.hot=CardAction.None;
                ui.bar=-1;
                ui.tab=action;
                break;
            case CardAction.ShowLatest:
                if (ui.Bounds(action).IsEmpty) return;
                options.SelectMetric(options.chart<0 && options.metric==Options.Latest ? 0 : Options.Latest);
                Save();
                break;
            case CardAction.PriorOne:
            case CardAction.PriorTwo:
            case CardAction.PriorThree:
            case CardAction.PriorFour:
                if (ui.Bounds(action).IsEmpty) return;
                ui.review=ui.Prior(action);
                break;
            case CardAction.ResumeLatest:
                ui.review=null;
                ui.hot=CardAction.None;
                break;
            case CardAction.Overview:
            case CardAction.Trends:
            case CardAction.Details:
            case CardAction.Quotas:
                ui.review=null;
                ui.bar=-1;
                ui.tab=action;
                break;
            case CardAction.Five:
            case CardAction.Fifteen:
            case CardAction.Hour:
            case CardAction.FiveHours:
                if (ui.tab!=CardAction.Trends) return;
                ui.bar=-1;
                ui.range=action-CardAction.Five;
                break;
            case CardAction.ShowChart:
                if (ui.tab!=CardAction.Trends) return;
                options.chart=options.chart==ui.range ? -1 : ui.range;
                Save();
                break;
            case CardAction.Today:
            case CardAction.Net:
            case CardAction.Month:
            case CardAction.RecentFive:
            case CardAction.RecentHour:
            case CardAction.ShortQuota:
            case CardAction.WeekQuota:
                if (ui.Bounds(action).IsEmpty) return;
                options.SelectMetric(action-CardAction.Today);
                Save();
                break;
            case CardAction.FlipQuota:
                if (ui.tab!=CardAction.Quotas) return;
                options.remaining=!options.remaining;
                Save();
                break;
            case CardAction.Collapse:
                if (expanded) TogglePanel();
                return;
            default: return;
        }
        Render();
    }

    internal void PopulateMenu() {
        leave.Stop();
        while (menu.Items.Count > 0) {
            var item = menu.Items[0];
            menu.Items.RemoveAt(0);
            item.Dispose();
        }
        // Returning to the dashboard is deliberately limited to the context menu.
        menu.Items.Add("返回主界面",null,delegate { ReturnToDashboard(); });
        menu.Items.Add("立即刷新",null,delegate { Command(CardAction.Refresh); });
        menu.Items.Add(new ToolStripSeparator());
        AddChoices("中心数字",OrbArt.Labels,options.chart<0 ? options.metric : -1,options.SelectMetric);
        AddChoices("悬浮球大小",new [] {"小","标准","大"},options.size,
            delegate(int i) { options.size=i; });
        var pin = new ToolStripMenuItem("始终置顶") { Checked=options.pinned };
        pin.Click += delegate { TopMost=options.pinned=!options.pinned; Save(); };
        menu.Items.Add(pin);
        AddChoices("外观",new [] {"靠边变窄条","常驻圆球","常驻窄条"},options.shape,
            delegate(int i) {
                options.shape=i;
                options.edge=i==0 ? Placement.Edge(anchor,workArea,footprint.Width,lastScale) : 0;
            });
        AddChoices("空闲时不透明度",new [] {"100%","75%","50%"},options.opacity,
            delegate(int i) { options.opacity=i; });
        AddChoices("额度显示",new [] {"已用比例","剩余比例"},options.remaining?1:0,
            delegate(int i) { options.remaining=i==1; });
        AddChoices("小窗缩放",new [] {"100%","115%","130%"},options.zoom,
            delegate(int i) { options.zoom=i; });
        AddChoices("球面走势",new [] {"关闭，显示中心数字","近 5 分钟","近 15 分钟","近 1 小时","近 5 小时"},
            options.chart+1,delegate(int i) {
                options.chart=i-1;
                if (options.chart>=0) ui.range=options.chart;
                ui.bar=-1;
            });
        menu.Items.Add(new ToolStripSeparator());
        var follow=new ToolStripMenuItem("计量时显示本次用量") {Checked=options.follow};
        follow.Click+=delegate {options.follow=!options.follow; Save(); Render();};
        menu.Items.Add(follow);
        var changes=new ToolStripMenuItem("累计用量显示增量") {Checked=options.showChange};
        changes.Click+=delegate {options.showChange=!options.showChange; Save(); Render();};
        menu.Items.Add(changes);
        var exact=new ToolStripMenuItem("悬停查看精确用量") {Checked=options.exactOnHover};
        exact.Click+=delegate {options.exactOnHover=!options.exactOnHover; Save(); Render();};
        menu.Items.Add(exact);
        if (stats!=null) {
            string expected=stats.TimerCommand();
            var measure=new ToolStripMenuItem(stats.Running?"结束计量":"开始计量（全部项目）") {
                Enabled=!stats.meterIssue && !ui.waiting };
            measure.Click+=delegate {Command(CardAction.Meter,expected);};
            menu.Items.Add(measure);
            menu.Items.Add(expanded?"收起小窗":"展开小窗",null,delegate {TogglePanel();});
            menu.Items.Add(ui.compact?"切换为详细小窗":"切换为精简小窗",null,delegate {Command(CardAction.Compact);});
        }
        menu.Items.Add(new ToolStripSeparator());
        var restart=new ToolStripMenuItem("重启软件") {Enabled=!ui.waiting};
        restart.Click+=delegate {
            if (ui.waiting) return;
            restart.Enabled=false;
            ui.notice="正在重启…";
            Render();
            Send("restart");
        };
        menu.Items.Add(restart);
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
        PointerEntered();
    }

    internal void PointerEntered() {
        leave.Stop();
        if (!active) {
            active=true;
            ui.hovering=true;
            if (options.opacity!=0 || (options.exactOnHover && !expanded)) Render();
        }
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        leave.Start();
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Point local=ui.Local(card,e.Location);
        pressed=ui.Hit(local);
        pressedRow=ui.Prior(pressed);
        if (!CardState.CanDrag(local,pressed)) {
            pressedCommand=pressed==CardAction.Meter ? stats.TimerCommand() : null;
            Capture=true;
            return;
        }
        BeginMove(PointToScreen(e.Location),local.Y<0);
        Capture=true;
    }

    internal void BeginMove(Point pointer, bool face) {
        drag=new DragGesture(pointer,anchor,footprint.Width);
        dragFromFace=face;
        ui.bar=-1;
        ui.hot=CardAction.None;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (drag==null) {
            var local=ui.Local(card,e.Location);
            var hot=ui.Hit(local);
            int bar=ui.Bucket(local);
            Cursor=local.X<0 || hot!=CardAction.None ? Cursors.Hand : CardState.CanDrag(local,hot) ? Cursors.SizeAll : Cursors.Default;
            if (hot!=ui.hot || bar!=ui.bar) { ui.hot=hot; ui.bar=bar; Render(); }
            return;
        }
        ContinueMove(PointToScreen(e.Location));
    }

    internal void ContinueMove(Point pointer) {
        Point next=drag.Move(pointer);
        if (drag.Moved) MoveFace(next,Screen.FromPoint(pointer).WorkingArea);
    }

    internal void MoveFace(Point next, Rectangle area) {
        // Windows already owns the layered bitmap. Move it intact during the
        // gesture and render the latest data at the destination DPI on release.
        Point p=Placement.Clamp(next,area,footprint);
        if (anchor!=p) {
            anchor=p;
            Location=new Point(p.X-faceOffset.X,p.Y-faceOffset.Y);
        }
    }

    internal void FinishMove() {
        var area=Screen.FromPoint(anchor).WorkingArea;
        options.edge=options.shape==0 ? Placement.Edge(anchor,area,footprint.Width,Native.Scale(Handle)) : 0;
        Render();
        Save();
        leave.Start();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (drag==null) {
            CardAction action=pressed;
            pressed=CardAction.None;
            Capture=false;
            // A new response can shift the list between press and release.
            if (action!=CardAction.None && action==ui.Hit(ui.Local(card,e.Location)) &&
                (pressedRow==null || pressedRow.Matches(ui.Prior(action))))
                Command(action,pressedCommand);
            pressedRow=null;
            return;
        }
        EndMove();
    }

    internal void EndMove() {
        bool moved=drag.Moved;
        drag=null;
        Capture=false;
        if (moved) FinishMove();
        else if (dragFromFace) TogglePanel();
    }

    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if (!Capture) pressed=CardAction.None;
        if (!Capture && drag!=null) {
            bool moved=drag.Moved;
            drag=null;
            if (moved) FinishMove();
        }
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
