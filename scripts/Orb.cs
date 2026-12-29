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
[assembly: System.Reflection.AssemblyVersion("1.9.1.0")]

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

sealed class Stats {
    public long today { get; set; }
    public DayDetail dayDetail { get; set; }
    public long net { get; set; }
    public long month { get; set; }
    public long[] trend { get; set; }
    public long meterStart { get; set; }
    public long meterEnd { get; set; }
    public long? meterTotal { get; set; }
    public bool meterFocused { get; set; }
    public bool meterIssue { get; set; }
    public string meterReply { get; set; }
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

    public bool Running { get { return meterStart>0 && meterEnd==0; } }

    public string Elapsed(long now) {
        long seconds=Math.Max(0,((meterEnd>0 ? meterEnd : now*1000)-meterStart)/1000);
        return (seconds>=3600 ? seconds/3600+":" : "") +
               (seconds/60%60).ToString("00")+":"+(seconds%60).ToString("00");
    }

    public string TimerCommand() {
        return Running ? "timer:stop:"+meterStart.ToString(CultureInfo.InvariantCulture) : "timer:start:0";
    }

    public long? Amount(int metric) {
        long amount = today;
        if (metric == 1) amount = net;
        if (metric == 2) amount = month;
        if (metric == 3 || metric == 4) {
            if (trend == null || trend.Length != 12) return null;
            amount = trend[11];
            if (metric == 4) for (int i=0; i<11; i++) amount+=trend[i];
        }
        if ((updated==0 || failed) && amount==0) return null;
        return amount;
    }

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
    public int shape = 0, edge = 0, opacity = 0;
    public bool pinned = true;
    public bool remaining = false;
    public bool follow = true;

    [ScriptIgnore]
    public bool Strip { get { return shape==2 || (shape==0 && edge!=0); } }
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
                if (o.metric<0 || o.metric>4) o.metric=0;
                if (o.shape<0 || o.shape>2) o.shape=0;
                if (o.edge < -1 || o.edge>1) o.edge=0;
                if (o.opacity<0 || o.opacity>2) o.opacity=0;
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
enum CardAction { None, Meter, Refresh, Details, Collapse }

sealed class CardState {
    public bool details, waiting;
    public string notice;
    public CardAction hot;
    public int bar=-1;

    // A single set of design coordinates drives both drawing and hit testing.
    public static readonly Rectangle[] Buttons = {
        Rectangle.Empty, new Rectangle(191,316,86,30), new Rectangle(14,365,70,29),
        new Rectangle(91,365,95,29), new Rectangle(193,365,93,29)
    };
    public static Point Local(Rectangle card, Point p) {
        if (!card.Contains(p)) return new Point(-1,-1);
        return new Point((p.X-card.X)*OrbArt.CardW/card.Width,(p.Y-card.Y)*OrbArt.CardH/card.Height);
    }
    public static CardAction Hit(Point p) {
        for (int i=1;i<Buttons.Length;i++) if (Buttons[i].Contains(p)) return (CardAction)i;
        return CardAction.None;
    }
    public static int Bucket(Point p) {
        return p.Y>=91 && p.Y<123 && p.X>=25 && p.X<277 ? (p.X-25)/21 : -1;
    }
}

static class OrbArt {
    public const int Side = 120, StripH = 50, CardW = 300, CardH = 409;
    public static readonly string[] Labels = {"今日 Token","今日去缓存","本月 Token","近 5 分钟","近 1 小时"};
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

    static void Face(Graphics g, Stats s, Options o, long now, bool strip) {
        var shortUsed=s.Quota(false,now);
        var used=shortUsed ?? s.Quota(true,now);
        var ratio=PercentShown(used,o.remaining) ?? s.hit;
        Color accent=s.failed || used>=85 ? Amber : Mint;
        bool live=o.follow && s.Running;
        var amount=live ? s.meterTotal : s.Amount(o.metric);
        string elapsed=live ? (s.meterFocused?"对话 ":"计量 ")+s.Elapsed(now) : "";
        bool cn=s.unit=="cn";
        string value=amount.HasValue ? Compact(amount.Value,cn) : "—";
        string window=shortUsed.HasValue ? "5h" : "7d";
        string hint=used.HasValue ? window+(o.remaining?" 剩余 ":" 已用 ")+Percent(ratio)
                     : s.hit.HasValue ? "命中 "+Percent(s.hit) : "暂无额度";
        if (s.failed) hint="检查数据源";
        else if (s.busy && s.updated==0) hint="更新中…";
        Color top=Color.FromArgb(76,82,198),bottom=Color.FromArgb(19,25,61);
        if (strip) {
            for (int i=0; i<3; i++) Round(g,Color.FromArgb(25,8,16,45),i,2+i,120-i*2,48-i*2,24-i);
            Round(g,Color.FromArgb(31,40,79),2,2,116,44,22);
            using (var bg=new LinearGradientBrush(new Rectangle(6,6,38,38),top,bottom,55f))
                g.FillEllipse(bg,6,6,38,38);
            Ring(g,new RectangleF(9,9,32,32),2.6f,accent,ratio);
            string key=used.HasValue ? window+(o.remaining?"剩余":"已用") : s.hit.HasValue ? "命中" : "";
            string name=new [] {"今日","去缓存","本月","5分钟","1小时"}[o.metric];
            string title=name+(key.Length==0 ? "" : " · "+key);
            Text(g,s.failed ? "!" : Percent(ratio),12,25,26,11,accent,true,StringAlignment.Center,true);
            Text(g,live?elapsed:title,45,15,64,10.5f,live?Mint:Muted);
            Text(g,value,44,31,66,17.5f,White,true,StringAlignment.Center,!cn);
            return;
        }
        for (int i=0;i<6;i++)
            using (var shadow=new SolidBrush(Color.FromArgb(6+i*2,9,17,61)))
                g.FillEllipse(shadow,2+i,4+i,116-i*2,116-i*2);
        var face=new Rectangle(5,5,110,110);
        using (var bg=new LinearGradientBrush(face,top,bottom,65f)) g.FillEllipse(bg,face);
        using (var rim=new Pen(Color.FromArgb(100,White),1)) g.DrawEllipse(rim,face);
        Ring(g,new RectangleF(11,11,98,98),4,accent,ratio);
        Text(g,live?elapsed:Labels[o.metric],23,35,74,12,live?Mint:Color.FromArgb(222,228,255));
        Text(g,value,17,57,86,25,White,true,StringAlignment.Center,!cn);
        Text(g,hint,22,82,76,11.5f,accent,true);
    }

    public static string Reset(long reset, long now) {
        if (reset<=0) return "重置时间未知";
        if (reset<=now) return "等待新快照";
        long minutes=(reset-now+59)/60;
        long hours=(minutes+59)/60;
        string wait=minutes>=1440 ? (hours/24)+"天"+(hours%24==0 ? "" : (hours%24)+"时")
                   : minutes>=60 ? (minutes/60)+"时"+(minutes%60==0 ? "" : (minutes%60)+"分") : minutes+"分";
        bool sameDay=Stats.Clock(now,"yyyyMMdd")==Stats.Clock(reset,"yyyyMMdd");
        string approx=minutes>=1440 && minutes%60!=0 ? "约" : "";
        return Stats.Clock(reset,sameDay?"HH:mm":"MM/dd HH:mm")+" · "+approx+wait+"后";
    }

    static void Quota(Graphics g, int x, Stats s, bool week, bool remaining, long now) {
        var used=s.Quota(week,now);
        var value=PercentShown(used,remaining);
        long reset=week ? s.weekReset : s.shortReset;
        Color accent=used>=85 ? Amber : Mint;
        Text(g,week?"7 天":"5 小时",x,266,52,12,Muted,false,StringAlignment.Near);
        Text(g,Percent(value),x+54,266,66,15,value.HasValue ? accent : Muted,true,StringAlignment.Far,true);
        Round(g,Color.FromArgb(55,66,97),x,278,120,4,2);
        if (value>0) Round(g,accent,x,278,(float)Math.Min(120,1.2*value.Value),4,2);
        Text(g,!value.HasValue && reset==0 ? "暂无快照" : Reset(reset,now),x,294,123,11,Muted,false,StringAlignment.Near);
    }

    static string Exact(Stats s, int metric) {
        long? amount=s.Amount(metric);
        return amount.HasValue ? amount.Value.ToString("N0",Inv) : "—";
    }

    static void Trend(Graphics g, Stats s, int selected) {
        Round(g,Color.FromArgb(38,49,88),14,44,272,100,12);
        Text(g,"近 1 小时",25,60,108,11.5f,Muted,false,StringAlignment.Near);
        Text(g,"近 5 分钟",165,60,110,11.5f,Muted,false,StringAlignment.Far);
        Text(g,Exact(s,4),25,79,120,18,White,true,StringAlignment.Near,true);
        Text(g,Exact(s,3),154,79,121,18,Mint,true,StringAlignment.Far,true);
        var trend=s.trend;
        if (trend==null || trend.Length!=12) {
            Text(g,"近期用量暂不可用",25,114,250,12,Muted);
            return;
        }
        long peak=1;
        foreach (long n in trend) peak=Math.Max(n,peak);
        for (int i=0; i<12; i++) {
            float h=trend[i]>0 ? Math.Max(1.5f,26f*trend[i]/peak) : 1.5f;
            Color ink=trend[i]==0 ? Color.FromArgb(76,91,133) : i==11 ? Mint : Color.FromArgb(139,150,255);
            if (i==selected) Round(g,Color.FromArgb(66,82,130),24+i*21,91,20,30,4);
            Round(g,i==selected?White:ink,25+i*21,119-h,18,h,2.5f);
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
        var r=CardState.Buttons[(int)action];
        Round(g,fill,r.X,r.Y,r.Width,r.Height,8);
        if (ui.hot==action) Round(g,Color.FromArgb(32,White),r.X,r.Y,r.Width,r.Height,8);
        Text(g,title,r.X+4,r.Y+r.Height/2f,r.Width-8,12,ink,true);
    }

    static void Controls(Graphics g, Stats s, long now, bool saved, CardState ui) {
        Round(g,Color.FromArgb(36,47,83),14,305,272,52,10);
        Color baseColor=Color.FromArgb(43,55,93);
        string scope=s.meterFocused?"锁定对话":"全部项目";
        string top=s.meterStart>0 ? (s.Running?"计量中":"上次计量")+" · "+scope+" · "+s.Elapsed(now) : "任务计量";
        string value=s.meterStart==0 ? "统计全部项目" :
            s.meterTotal.HasValue ? s.meterTotal.Value.ToString("N0",Inv)+" Token" :
            s.meterFocused ? "等待对话关联" : "暂时无法统计";
        if (s.meterIssue) value="请在面板检查计量记录";
        if (!saved) top="位置或偏好未能保存";
        if (ui.notice!=null) top=ui.notice;
        Text(g,top,24,320,160,11.5f,ui.notice!=null || !saved ? Amber : s.Running?Mint:Muted,false,StringAlignment.Near);
        Text(g,value,24,340,160,14,White,true,StringAlignment.Near);
        bool disabled=ui.waiting || s.meterIssue;
        Button(g,ui,CardAction.Meter,ui.waiting?"处理中…":s.meterIssue?"计量不可用":s.Running?"结束计量":"开始计量",
               disabled?baseColor:s.Running?Color.FromArgb(110,57,77):Color.FromArgb(89,96,218),
               disabled?Muted:s.Running?Color.FromArgb(255,207,211):White);
        Button(g,ui,CardAction.Refresh,s.busy?"更新中":"刷新",baseColor,Muted);
        Button(g,ui,CardAction.Details,ui.details?"用量总览":"今日明细",Color.FromArgb(31,81,89),Mint);
        Button(g,ui,CardAction.Collapse,"收起小窗",baseColor,White);
    }

    static void Card(Graphics g, Stats s, Options o, long now, bool saved, CardState ui) {
        for (int i=0; i<5; i++) Round(g,Color.FromArgb(12,8,11,35),i,2+i,CardW-2*i,CardH-2-2*i,19-i);
        Round(g,Color.FromArgb(24,32,59),5,4,CardW-10,CardH-10,15);
        Round(g,s.failed ? Amber : s.busy ? Color.CornflowerBlue : Mint,21,22,7,7,4);
        Text(g,"Codex Meter",36,25,112,15,White,true,StringAlignment.Near,true);
        Text(g,s.Status,150,26,128,11.5f,s.failed ? Amber : Muted,false,StringAlignment.Far);
        if (ui.details) Detail(g,s);
        else Overview(g,s,o,now,ui);
        Controls(g,s,now,saved,ui);
    }

    static void Overview(Graphics g, Stats s, Options o, long now, CardState ui) {
        Trend(g,s,ui.bar);
        for (int i=0; i<4; i++) {
            Text(g,i==3 ? "今日缓存命中率" : Labels[i],21,160+i*21,104,12.5f,Muted,false,StringAlignment.Near);
            Text(g,i==3 ? Percent(s.hit) : Exact(s,i),124,159+i*21,154,14,White,true,StringAlignment.Far,true);
        }
        Round(g,Color.FromArgb(61,72,101),21,236,257,1,0.5f);
        Text(g,o.remaining?"剩余额度":"已用额度",21,248,70,11,Muted,false,StringAlignment.Near);
        if (s.limitAt>0)
            Text(g,Stats.Clock(s.limitAt/1000,"MM/dd HH:mm")+" 快照",130,248,148,11,Muted,false,StringAlignment.Far);
        Quota(g,21,s,false,o.remaining,now);
        Quota(g,158,s,true,o.remaining,now);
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
        Color[] palette={Color.FromArgb(143,152,255),Mint,Amber};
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
            Face(g,s,options,now,strip);
            if (!card.IsEmpty) {
                g.ResetTransform();
                g.TranslateTransform(card.X,card.Y);
                g.ScaleTransform(card.Width/(float)CardW,card.Height/(float)CardH);
                Card(g,s,options,now,saved,ui ?? new CardState());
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

    public static Placement At(Point anchor, Size size, float scale, Rectangle work, bool expanded) {
        Point p=Clamp(anchor,work,size);
        var ball=new Rectangle(p,size);
        Rectangle info=Rectangle.Empty;
        if (expanded) {
            // Keep the reading under the pointer, even on a portrait or high-DPI display.
            int left=ball.Left-work.Left, right=work.Right-ball.Right;
            int above=ball.Top-work.Top, below=work.Bottom-ball.Bottom;
            float horizontal=Math.Min(Math.Max(left,right)/(float)OrbArt.CardW,work.Height/(float)OrbArt.CardH);
            float vertical=Math.Min(work.Width/(float)OrbArt.CardW,Math.Max(above,below)/(float)OrbArt.CardH);
            bool side=horizontal>=scale || horizontal>=vertical;
            float fit=Math.Min(scale,side?horizontal:vertical);
            if (fit>0) {
                int w=(int)Math.Round(OrbArt.CardW*fit), h=(int)Math.Round(OrbArt.CardH*fit);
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
                (expanded && now/60!=lastPaint/60) ||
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
        Placement p = Placement.At(anchor,footprint,lastScale,workArea,expanded);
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
        stats = update;
        int period=stats.Running?1000:2000;
        if (tick.Interval!=period) tick.Interval=period;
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

    internal void TogglePanel() {
        expanded=!expanded;
        ui.bar=-1;
        ui.hot=CardAction.None;
        ui.details=false;
        Render();
    }

    internal void PointerLeft() {
        active=false;
        ui.bar=-1;
        ui.hot=CardAction.None;
        if (expanded || options.opacity!=0) Render();
    }

    internal void Command(CardAction action, string expected=null) {
        if (stats==null) return;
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
                if (!stats.busy) { ui.notice=null; Send("refresh"); }
                break;
            case CardAction.Details:
                ui.bar=-1;
                ui.details=!ui.details;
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
        menu.Items.Add("立即刷新",null,delegate { Send("refresh"); });
        menu.Items.Add(new ToolStripSeparator());
        AddChoices("中心数字",OrbArt.Labels,options.metric,
            delegate(int i) { options.metric=i; });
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
        menu.Items.Add(new ToolStripSeparator());
        var follow=new ToolStripMenuItem("计量时显示本次用量") {Checked=options.follow};
        follow.Click+=delegate {options.follow=!options.follow; Save(); Render();};
        menu.Items.Add(follow);
        if (stats!=null) {
            string expected=stats.TimerCommand();
            var measure=new ToolStripMenuItem(stats.Running?"结束计量":"开始计量（全部项目）") {
                Enabled=!stats.meterIssue && !ui.waiting };
            measure.Click+=delegate {Command(CardAction.Meter,expected);};
            menu.Items.Add(measure);
            menu.Items.Add(expanded?"收起小窗":"展开小窗",null,delegate {TogglePanel();});
        }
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
        leave.Stop();
        if (!active) {
            active=true;
            if (options.opacity!=0) Render();
        }
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        leave.Start();
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Point local=CardState.Local(card,e.Location);
        if (local.Y>=43) {
            pressed=CardState.Hit(local);
            pressedCommand=stats.TimerCommand();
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
            var local=CardState.Local(card,e.Location);
            var hot=CardState.Hit(local);
            int bar=ui.details?-1:CardState.Bucket(local);
            Cursor=local.X<0 || hot!=CardAction.None ? Cursors.Hand : local.Y<43 ? Cursors.SizeAll : Cursors.Default;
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
            if (action!=CardAction.None && action==CardState.Hit(CardState.Local(card,e.Location)))
                Command(action,pressedCommand);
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
