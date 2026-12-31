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
[assembly: System.Reflection.AssemblyVersion("1.19.0.0")]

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
    // Keep old saved positions 0..3. Draw the minute to the left of them.
    public static readonly int[] Minutes={5,15,60,300,1};
    public static readonly int[] Counts={10,15,12,15,12};
    public static readonly string[] Labels={"5 分钟","15 分钟","1 小时","5 小时","1 分钟"};
    public static readonly string[] Short={"5m","15m","1h","5h","1m"};
    public static readonly string[] Measures={"总用量","去缓存","输出"};
    public int minutes { get; set; }
    public long previous { get; set; }
    public long[] bars { get; set; }
    public long netPrevious { get; set; }
    public long[] netBars { get; set; }
    public long outputPrevious { get; set; }
    public long[] outputBars { get; set; }
    public int[] counts { get; set; }

    public UsageWindow Select(int measure) {
        if (measure==0) return this;
        long[] selected=measure==1 ? netBars : measure==2 ? outputBars : null;
        if (selected==null || selected.Length!=bars.Length) return null;
        return new UsageWindow {minutes=minutes, bars=selected, counts=counts,
                                previous=measure==1?netPrevious:outputPrevious};
    }

    public string Responses(int index=-1) {
        if (counts==null || counts.Length!=bars.Length) return "";
        int n=0;
        if (index>=0 && index<counts.Length) n=counts[index];
        else foreach (int count in counts) n+=count;
        return " · "+n.ToString("N0",CultureInfo.InvariantCulture)+" 笔";
    }

    public string CompactRate(bool cn) {
        double perMinute=(double)Total()/minutes;
        if (perMinute<100) return Average();
        return OrbArt.Compact((long)Math.Round(perMinute,MidpointRounding.AwayFromZero),cn);
    }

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

sealed class MeterDetail {
    public long start { get; set; }
    public long end { get; set; }
    public bool focused { get; set; }
    public long? total { get; set; }
    public long fresh { get; set; }
    public long cached { get; set; }
    public long output { get; set; }
    public long reasoning { get; set; }
    public long count { get; set; }
    public long peak { get; set; }

    public string Interval {
        get {
            string from=Stats.Clock(start/1000,"MM/dd HH:mm:ss");
            if (end==0) return from+"  至今";
            bool same=Stats.Clock(start/1000,"yyyyMMdd")==Stats.Clock(end/1000,"yyyyMMdd");
            return from+" – "+Stats.Clock(end/1000,same?"HH:mm:ss":"MM/dd HH:mm:ss");
        }
    }

    // Match the live dashboard. Include idle time and avoid extrapolating
    // from a partial first minute, especially after a large initial response.
    public static long? Rate(long amount, long from, long to) {
        long ms=to-from;
        return ms<60000 ? (long?)null : (long)Math.Floor(amount*60000.0/ms+0.5);
    }

    // The dashboard's comparison uses uncached input + output per minute.
    // A real zero (all cached) differs from a task with no matched responses.
    public decimal? CompareValue(CardAction metric, long now) {
        if (!total.HasValue || count==0) return null;
        if (metric==CardAction.CompareTotal) return total.Value;
        decimal net=(decimal)fresh+output;
        if (metric==CardAction.CompareNet) return net;
        long elapsed=(end==0 ? now*1000 : end)-start;
        return elapsed<60000 ? (decimal?)null : net*60000/elapsed;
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
    public string intervalReply { get; set; }
    public long meterStart { get; set; }
    public long meterEnd { get; set; }
    public long? meterTotal { get; set; }
    public long? meterChange { get; set; }
    public long[] meterStarts { get; set; }
    public MeterDetail meterDetail { get; set; }
    public MeterDetail meterBase { get; set; }
    public bool meterSameScope { get; set; }
    public bool meterFocused { get; set; }
    public bool meterIssue { get; set; }
    public string meterReply { get; set; }
    public long updated { get; set; }
    public long scanStarted { get; set; }
    public bool startFailed { get; set; }
    public bool rereading { get; set; }
    public int? rereadCount { get; set; }
    public int failedFiles { get; set; }
    public bool partial { get; set; }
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
        return Duration(meterStart,meterEnd,now);
    }

    public static string Duration(long start, long end, long now) {
        long seconds=Math.Max(0,((end>0 ? end : now*1000)-start)/1000);
        return (seconds>=3600 ? seconds/3600+":" : "") +
               (seconds/60%60).ToString("00")+":"+(seconds%60).ToString("00");
    }

    public string TimerCommand() {
        return Running ? "timer:stop:"+meterStart.ToString(CultureInfo.InvariantCulture) : "timer:start:0";
    }

    public UsageWindow Window(int index, int measure=0) {
        if (index<0 || index>=UsageWindow.Minutes.Length || windows==null || index>=windows.Length) return null;
        var w=windows[index];
        return w!=null && w.minutes==UsageWindow.Minutes[index] && w.bars!=null &&
               w.bars.Length==UsageWindow.Counts[index] ? w.Select(measure) : null;
    }

    public UsageWindow Trend(int index, int measure) {
        // A bad archive must not hide new responses from readable writers.
        // Preserve the warning and never turn missing data into a real zero.
        if (updated==0 || (failed && !partial)) return null;
        var w=Window(index,measure);
        if (partial && w!=null && (w.counts==null || !Array.Exists(w.counts,n=>n>0))) return null;
        return w;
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
            if (rereading) return queued ? "重读已排队" : "正在重读日志";
            if (queued) return "刷新已排队";
            if (startFailed) return "检查未启动 · 请重试";
            if (failed && failedFiles>0) return failedFiles+" 份日志未读";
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
    public int chartMeasure;
    public bool chartRate;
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
    public string ChartLabel() {
        return UsageWindow.Short[chart]+" "+UsageWindow.Measures[chartMeasure]+(chartRate?"/分":"");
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
                if (o.chartMeasure<0 || o.chartMeasure>=UsageWindow.Measures.Length) o.chartMeasure=0;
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
    Five, Fifteen, Hour, FiveHours, Minute, ChartTotal, ChartNet, ChartOutput, ShowChart, ShowRate,
    Compact, Responses, ShowLatest, Checks, PriorOne, PriorTwo, PriorThree, PriorFour, ResumeLatest,
    Tasks, OlderTask, NewerTask, CurrentTask,
    Compare, SwapTasks, CompareTotal, CompareNet, ComparePace,
    Reread, Interval, Seconds5, Seconds15, Seconds30, Minute1, Minutes5, Manual,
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
    public bool intervals, savingInterval;
    public string intervalError;
    public static readonly int[] Seconds={5,15,30,60,300,0};
    public static readonly string[] Intervals={"5 秒","15 秒","30 秒","1 分钟","5 分钟","仅手动"};
    public bool tasks;
    public long taskStart, compareStart;
    public long[] starts=new long[0];
    public CardAction compareMetric=CardAction.CompareTotal;
    public int TaskIndex { get { return taskStart==0 ? 0 : Array.IndexOf(starts,taskStart); } }
    public int BaseIndex { get { return Array.IndexOf(starts,compareStart); } }
    public bool Comparing { get { return tasks && compareStart>0; } }
    public bool Historical { get { return tasks && !Comparing && taskStart>0; } }
    public bool taskReady;

    public long TaskTarget(CardAction action) {
        if (action==CardAction.CurrentTask && Historical) return 0;
        if (!tasks || !taskReady) return -1;
        if (action==CardAction.Compare) {
            if (Comparing || starts.Length<2 || TaskIndex<0) return -1;
            return starts[TaskIndex+1<starts.Length ? TaskIndex+1 : TaskIndex-1];
        }
        if (action==CardAction.SwapTasks) return Comparing ? compareStart : -1;
        if (action!=CardAction.OlderTask && action!=CardAction.NewerTask) return -1;
        int step=action==CardAction.OlderTask?1:-1;
        int index=(Comparing?BaseIndex:TaskIndex)+step;
        if (Comparing && index==TaskIndex) index+=step;
        if (index<0 || index>=starts.Length) return -1;
        return index==0 && !Comparing ? 0 : starts[index];
    }

    public MeterDetail Task(Stats s) {
        if (!tasks || s.meterDetail==null || s.meterIssue) return null;
        long selected=taskStart==0 ? s.meterStart : taskStart;
        return s.meterDetail.start==selected ? s.meterDetail : null;
    }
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
        if (s.intervalReply!=null) {
            savingInterval=false;
            intervalError=s.intervalReply=="write" ? "保存失败，请检查写入权限" :
                          s.intervalReply=="changed" ? "设置已变化，请重新选择" : null;
            if (intervalError==null) intervals=false;
        }
        if (tasks && s.meterStarts!=null) {
            starts=s.meterStarts;
            if (Comparing && (TaskIndex<0 || BaseIndex<0)) {
                taskStart=compareStart=0;
                notice="记录已移出，回到最新";
            }
            if (!Comparing && TaskIndex<=0) taskStart=0;
            taskReady=Task(s)!=null && (!Comparing || (s.meterBase!=null && s.meterBase.start==compareStart));
        }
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
            now<row.at/1000 || now-row.at/1000>=30 ||
            Stats.Clock(now,"yyyyMMdd")!=Stats.Clock(row.at/1000,"yyyyMMdd")) return null;
        if (s.Running && o.follow) {
            if (!s.meterTotal.HasValue || !(s.meterChange>0)) return null;
            return s.Elapsed(now)+" +"+OrbArt.Compact(s.meterChange.Value,s.unit=="cn");
        }
        if (o.chart>=0 || o.metric>2) return null;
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
    public int bar=-1, range=1, measure;
    public static readonly Rectangle Chart=new Rectangle(25,193-ContentOffset,252,45);

    // A single set of design coordinates drives both drawing and hit testing.
    public static readonly Rectangle[] Buttons = {
        Rectangle.Empty, new Rectangle(191,316+ContentOffset,86,30),
        new Rectangle(193,13,44,28), new Rectangle(242,13,44,28),
        new Rectangle(16,50,52,27), new Rectangle(178,50,52,27), new Rectangle(232,50,52,27),
        new Rectangle(184,46+ContentOffset,100,27), new Rectangle(70,50,52,27),
        new Rectangle(70,83,52,26), new Rectangle(124,83,52,26),
        new Rectangle(178,83,52,26), new Rectangle(232,83,52,26), new Rectangle(16,83,52,26),
        new Rectangle(17,115,87,25), new Rectangle(106,115,88,25), new Rectangle(196,115,87,25),
        new Rectangle(121,302,79,32), new Rectangle(205,302,79,32),
        new Rectangle(144,13,44,28),
        new Rectangle(124,50,52,27), new Rectangle(187,89,96,27),
        new Rectangle(15,26,123,20),
        new Rectangle(15,259,270,20), new Rectangle(15,279,270,20),
        new Rectangle(15,299,270,20), new Rectangle(15,319,270,20),
        new Rectangle(187,89,96,27),
        new Rectangle(15,344,171,52), new Rectangle(15,48,70,27),
        new Rectangle(215,48,70,27), new Rectangle(191,355,86,30),
        new Rectangle(149,48,61,27), new Rectangle(218,354,61,32),
        new Rectangle(20,354,61,32), new Rectangle(83,354,61,32), new Rectangle(146,354,61,32),
        new Rectangle(186,77,90,29),
        new Rectangle(185,51,92,25),
        new Rectangle(21,80,82,29), new Rectangle(109,80,82,29), new Rectangle(197,80,82,29),
        new Rectangle(21,114,82,29), new Rectangle(109,114,82,29), new Rectangle(197,114,82,29),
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
        if (action==CardAction.Compare)
            return TaskTarget(action)>0 ? Buttons[(int)action] : Rectangle.Empty;
        if (action>=CardAction.SwapTasks && action<=CardAction.ComparePace) {
            if (!Comparing || (action==CardAction.SwapTasks && !taskReady)) return Rectangle.Empty;
            var r=Buttons[(int)action];
            r.Y=Height-55;
            return r;
        }
        if (Comparing && (action==CardAction.Meter || action==CardAction.CurrentTask || action==CardAction.Tasks))
            return Rectangle.Empty;
        if (action==CardAction.Meter || action==CardAction.CurrentTask)
            return (action==CardAction.CurrentTask)==Historical ? new Rectangle(191,Height-54,86,30) : Rectangle.Empty;
        if (action==CardAction.Tasks) return new Rectangle(15,Height-65,171,52);
        if (action==CardAction.OlderTask || action==CardAction.NewerTask)
            return TaskTarget(action)>=0 ? Buttons[(int)action] : Rectangle.Empty;
        if (action==CardAction.Checks) return Buttons[(int)action];
        if (action>=CardAction.Reread && action<=CardAction.Manual) {
            if (!checks || tasks) return Rectangle.Empty;
            if (action==CardAction.Reread && intervals) return Rectangle.Empty;
            if (action>=CardAction.Seconds5 && !intervals) return Rectangle.Empty;
            return Buttons[(int)action];
        }
        if ((checks || tasks) && action!=CardAction.Refresh && action!=CardAction.Collapse && action!=CardAction.Compact)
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
            if (action>=CardAction.Five && action<=CardAction.ShowRate && tab!=CardAction.Trends)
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
        if (compact || checks || tasks) return -1;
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

    static void ExactFace(Graphics g, Stats s, Options o, long amount, bool strip, long now) {
        string label=new [] {"今日","今日去缓存","本月","近 5 分钟","近 1 小时","","","最近一笔"}[o.metric];
        string stamp=s.busy || s.queued ? "正在检查" :
                     s.updated>0 ? "检查 "+Stats.Clock(s.updated/1000,"HH:mm:ss") : "等待检查";
        string number=amount.ToString("N0",Inv);
        if (o.follow && s.Running) {
            label=(s.meterFocused?"对话 ":"计量 ")+s.Elapsed(now);
            var rate=MeterDetail.Rate(amount,s.meterStart,now*1000);
            stamp=rate.HasValue ? Compact(rate.Value,s.unit=="cn")+"/分钟" : "未满 1 分钟";
        }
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
        var series=chart?s.Trend(o.chart,o.chartMeasure):null;
        long? amount=live ? s.meterTotal : !chart ? s.Amount(o.metric) :
                     series==null ? (long?)null : series.Total();
        string elapsed=live ? (s.meterFocused?"对话 ":"计量 ")+s.Elapsed(now) : "";
        bool cn=s.unit=="cn";
        string value=!amount.HasValue ? "—" : chart && o.chartRate ? series.CompactRate(cn) : Compact(amount.Value,cn);
        string window=rings.showWeek ? "7d" : "5h", mode=o.remaining?"剩余":"已用";
        string issue=s.startFailed ? "请重试刷新" : s.failed ? "检查数据源" : s.Late(now) ? "检查延迟" :
                     s.ScanAge(now) ?? (s.busy && s.updated==0 ? "更新中…" :
                     chart && !amount.HasValue ? "走势暂不可用" : null);
        string age=latest && s.Last!=null ? s.Last.Age(now) : "近 1h 暂无";
        bool exact=hover && o.exactOnHover && !quota && issue==null && amount.HasValue;
        string chartTitle=chart ? o.ChartLabel() : "";
        Color top=Color.FromArgb(71,78,183),bottom=Color.FromArgb(16,23,56);
        if (strip) {
            for (int i=0; i<3; i++) Round(g,Color.FromArgb(25,8,16,45),i,2+i,120-i*2,48-i*2,24-i);
            Round(g,Color.FromArgb(31,40,79),2,2,116,44,22);
            if (exact && chart) {
                string exactValue=o.chartRate ? series.Average() : amount.Value.ToString("N0",Inv);
                Text(g,chartTitle+series.Responses(),8,15,104,10.5f,Mint);
                Text(g,exactValue,11,31,98,16.5f,White,true,StringAlignment.Center,true);
                return;
            }
            if (exact) {
                ExactFace(g,s,o,amount.Value,true,now);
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
                bool simple=o.chartMeasure==0 && !o.chartRate;
                Text(g,UsageWindow.Short[o.chart],12,simple?25:20,26,11.5f,White,true,StringAlignment.Center,true);
                if (!simple) Text(g,UsageWindow.Measures[o.chartMeasure],12,31,26,9,Mint,true);
                Text(g,value+(o.chartRate?"/分":""),45,17,64,17,White,true,StringAlignment.Center,!cn && !o.chartRate);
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
        if (exact && chart) {
            Text(g,chartTitle,24,36,72,12,Mint,true);
            Text(g,o.chartRate ? series.Average() : amount.Value.ToString("N0",Inv),
                 22,56,76,18,White,true,StringAlignment.Center,true);
            Text(g,"检查 "+Stats.Clock(s.updated/1000,"HH:mm:ss"),27,76,66,10.5f,Muted);
            return;
        }
        if (exact) {
            ExactFace(g,s,o,amount.Value,false,now);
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
        string caption=chart?(o.chartMeasure==0 && !o.chartRate ? "近 "+UsageWindow.Labels[o.chart] : chartTitle)
                            :live?elapsed:Labels[o.metric];
        Text(g,change ?? caption,chart?30:26,chart?37:twoRows?34:35,chart?60:68,12,
             live || change!=null?Mint:Color.FromArgb(222,228,255),change!=null);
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
        Button(g,ui,CardAction.Compact,ui.compact?"详细":"精简",baseColor,White);
        Button(g,ui,CardAction.Refresh,s.queued?"待刷新":"刷新",baseColor,s.queued?Muted:White);
        Button(g,ui,CardAction.Collapse,"收起",baseColor,White);
        if (ui.Comparing) {
            string[] tabs={"总用量","去缓存","每分钟"};
            for (int i=0;i<tabs.Length;i++) {
                var metric=CardAction.CompareTotal+i;
                bool active=ui.compareMetric==metric;
                Button(g,ui,metric,tabs[i],active?Color.FromArgb(31,81,89):Color.Transparent,active?Mint:Muted);
            }
            if (ui.taskReady) Button(g,ui,CardAction.SwapTasks,"互换",baseColor,Lilac);
            return;
        }
        bool hover=ui.hot==CardAction.Tasks;
        if (hover) Round(g,Color.FromArgb(24,Mint),15,topY,171,52,10);
        string scope=s.meterFocused?"锁定对话":"全部项目";
        string top=s.meterStart>0 ? (s.Running?"计量中":"上次计量")+" · "+scope+" · "+s.Elapsed(now) : "任务计量";
        string value=s.meterStart==0 ? "统计全部项目" :
            s.meterTotal.HasValue ? s.meterTotal.Value.ToString("N0",Inv)+" Token" :
            s.meterFocused ? "等待对话关联" : "暂时无法统计";
        var detail=ui.Task(s);
        if (!ui.Historical && detail!=null && detail.total.HasValue) {
            top=ui.StatusLine(s,now);
            value=detail.count>0 ? "平均每笔 "+Math.Floor((double)detail.total.Value/detail.count+0.5).ToString("N0",Inv) :
                  s.Running?"等待首笔响应":"这段时间暂无响应";
        }
        if (hover) top=ui.tasks?"返回小窗":"查看计量详情与历史";
        if (s.meterIssue) value="请在面板检查计量记录";
        if (!saved) top="位置或偏好未能保存";
        if (ui.notice!=null) top=ui.notice;
        Text(g,top,24,topY+15,144,11.5f,ui.notice!=null || !saved ? Amber : hover || s.Running?Mint:Muted,false,StringAlignment.Near);
        Text(g,value,24,topY+35,144,14,White,true,StringAlignment.Near);
        Text(g,ui.tasks?"‹":"›",168,topY+25,15,22,Mint,true,StringAlignment.Center,true);
        bool disabled=ui.waiting || s.meterIssue;
        if (ui.Historical)
            Button(g,ui,CardAction.CurrentTask,"回到最新",Color.FromArgb(31,81,89),Mint);
        else
            Button(g,ui,CardAction.Meter,ui.waiting?"处理中…":s.meterIssue?"计量不可用":s.Running?"结束计量":"开始计量",
                   disabled?baseColor:s.Running?Color.FromArgb(110,57,77):Color.FromArgb(89,96,218),
                   disabled?Muted:s.Running?Color.FromArgb(255,207,211):White);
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
        Round(g,Color.FromArgb(38,49,88),14,112,272,155,12);
        for (int i=0;i<UsageWindow.Measures.Length;i++) {
            bool selected=i==ui.measure;
            Button(g,ui,CardAction.ChartTotal+i,UsageWindow.Measures[i],
                   selected?Color.FromArgb(32,85,94):Color.Transparent,selected?Mint:Muted);
        }
        bool pinned=o.chart==span && o.chartMeasure==ui.measure;
        Text(g,o.follow && s.Running ? "计量结束后" : "当前球面",21,310,96,10.5f,Muted,false,StringAlignment.Near);
        Text(g,o.chart<0 ? Labels[o.metric] : o.ChartLabel(),21,326,96,12,Mint,true,StringAlignment.Near);
        for (int i=0;i<2;i++) {
            bool selected=pinned && o.chartRate==(i==1);
            Button(g,ui,CardAction.ShowChart+i,selected?"恢复原指标":i==0?"显示用量":"显示均速",
                   selected?Color.FromArgb(31,81,89):Color.FromArgb(43,55,93),selected?Mint:White);
        }
        var w=s.Trend(span,ui.measure);
        if (w==null) {
            Text(g,s.failed?"数据不完整，请检查日志":s.busy?"正在更新…":"近期用量暂不可用",21,200,258,12,Muted);
            return;
        }
        long total=w.Total();
        Text(g,(s.partial?"部分用量":"时段用量")+w.Responses(),25,154,129,11,s.partial?Amber:Muted,false,StringAlignment.Near);
        Text(g,"平均每分钟",158,154,117,11,Muted,false,StringAlignment.Far);
        Text(g,total.ToString("N0",Inv),25,175,133,19,White,true,StringAlignment.Near,true);
        Text(g,w.Average(),164,175,111,17,Mint,true,StringAlignment.Far,true);
        var r=CardState.Chart;
        r.Offset(0,CardState.ContentOffset);
        for (int i=0;i<3;i++) Round(g,Color.FromArgb(48,Muted),r.X,r.Y+r.Height*i/2,r.Width,1,0.5f);
        Bars(g,w.bars,r,ui.bar,false);
        if (ui.bar>=0 && ui.bar<w.bars.Length) {
            Text(g,w.Interval(ui.bar)+w.Responses(ui.bar),25,252,144,11,Muted,false,StringAlignment.Near);
            Text(g,w.bars[ui.bar].ToString("N0",Inv)+" Token",171,252,104,12,Mint,true,StringAlignment.Far,true);
        } else {
            Text(g,UsageWindow.Labels[span]+"前",25,252,77,11,Muted,false,StringAlignment.Near);
            Text(g,w.Interval(-1),103,252,94,11,Muted);
            Text(g,"现在",210,252,65,11,Muted,false,StringAlignment.Far);
        }
        Text(g,"上一时段",21,282,61,12,Muted,false,StringAlignment.Near);
        Text(g,w.previous.ToString("N0",Inv),82,282,98,13.5f,White,true,StringAlignment.Near,true);
        Text(g,w.Change(),182,282,96,12,total>w.previous && w.previous>0 ? Amber : total<w.previous ? Mint : Muted,
             true,StringAlignment.Far);
        Round(g,Color.FromArgb(61,72,101),21,296,257,1,0.5f);
    }

    static void Composition(Graphics g, int y, long fresh, long cached, long output) {
        long[] parts={fresh,cached,output};
        string[] labels={"未缓存输入","缓存输入","输出"};
        Color[] palette={Blue,Mint,Amber};
        double sum=(double)fresh+cached+output;
        float left=25;
        for (int i=0;i<3;i++) {
            float width=sum==0 ? 0 : (float)(250.0*parts[i]/sum);
            if (width>0) Round(g,palette[i],left,y,width,5,2);
            left+=width;
            int x=25+i*86;
            Text(g,labels[i],x,y+18,78,11,Muted,false,StringAlignment.Near);
            Text(g,parts[i].ToString("N0",Inv),x,y+36,78,13,palette[i],true,StringAlignment.Near,true);
        }
    }

    static void TaskPageButton(Graphics g, CardState ui, CardAction action, string title) {
        if (ui.TaskTarget(action)>=0)
            Button(g,ui,action,title,Color.FromArgb(43,55,93),White);
        else {
            var r=CardState.Buttons[(int)action];
            Text(g,title,r.X,r.Y+r.Height/2,r.Width,12,Color.FromArgb(126,140,170));
        }
    }

    static string PairNumber(decimal? value, CardAction metric) {
        if (!value.HasValue) return "—";
        if (metric!=CardAction.ComparePace) return value.Value.ToString("N0",Inv);
        return value>0 && value<0.1m ? "<0.1" : value.Value.ToString("#,0.#",Inv);
    }

    internal static string PairChange(decimal current, decimal reference) {
        if (reference==0) return "对照为 0";
        decimal change=(current-reference)*100/reference;
        if (change==0) return "0%";
        decimal magnitude=Math.Abs(change);
        return (change<0?"−":"+")+(magnitude<0.01m?"<0.01":magnitude.ToString("#,0.##",Inv))+"%";
    }

    static void PairBar(Graphics g, int y, string name, MeterDetail d, decimal? value, decimal max,
                        Color color, CardAction metric) {
        Text(g,name,25,y,30,12,color,true,StringAlignment.Near);
        Text(g,Stats.Clock(d.start/1000,"MM/dd HH:mm:ss"),59,y,97,11.5f,Muted,false,StringAlignment.Near,true);
        Text(g,PairNumber(value,metric),159,y,116,14,White,true,StringAlignment.Far,true);
        Round(g,Color.FromArgb(60,70,112),25,y+10,250,4,2);
        if (value>0 && max>0) Round(g,color,25,y+10,(float)(250*value.Value/max),4,2);
    }

    static void Comparison(Graphics g, Stats s, long now, CardState ui) {
        bool mini=ui.compact;
        Text(g,"对照  "+(ui.BaseIndex+1)+" / "+ui.starts.Length,87,61,126,12,Lilac,true);
        Round(g,Color.FromArgb(38,49,88),14,80,272,mini?96:128,12);
        var a=ui.Task(s);
        var b=s.meterBase;
        if (!ui.taskReady || a==null || b==null || b.start!=ui.compareStart) {
            Text(g,s.failed?"读取失败，请刷新重试":"正在读取两段计量…",25,mini?128:144,250,14,Muted);
            return;
        }
        CardAction metric=ui.compareMetric;
        bool pace=metric==CardAction.ComparePace;
        string label=pace?"去缓存 / 分钟":metric==CardAction.CompareNet?"去缓存用量":"总用量";
        string scope=s.meterSameScope?(a.focused?"同一对话":"全部项目"):
                     a.focused && b.focused?"不同对话":a.focused?"本次锁定 · 对照全部":"本次全部 · 对照锁定";
        string live=a.end==0?"本次计量中":b.end==0?"对照计量中":"";
        string state=s.failed || s.Late(now)?"数据待核实":s.busy?"刷新中":live;
        string subtitle=label+(state.Length==0?"":" · "+state);
        int meta=mini?166:96;
        Text(g,subtitle,25,meta,142,11.5f,s.failed || s.Late(now)?Amber:Muted,false,StringAlignment.Near);
        Text(g,scope,169,meta,106,11.5f,s.meterSameScope?Muted:Amber,false,StringAlignment.Far);
        decimal? x=a.CompareValue(metric,now),y=b.CompareValue(metric,now);
        bool valid=x.HasValue && y.HasValue;
        int headline=mini?96:119;
        if (valid) {
            decimal delta=x.Value-y.Value;
            string direction=pace?(delta>0?"每分多 ":"每分少 "):(delta>0?"多用 ":"少用 ");
            string summary=delta==0?"两段相同":direction+PairNumber(Math.Abs(delta),metric);
            Color ink=delta==0?White:delta<0?Mint:Amber;
            Text(g,summary,25,headline,166,mini?16:20,White,true,StringAlignment.Near);
            Text(g,PairChange(x.Value,y.Value),193,headline,82,mini?13:15,ink,true,StringAlignment.Far);
        } else {
            string reason=!a.total.HasValue || !b.total.HasValue?"等待对话关联":
                          a.count==0 || b.count==0?"暂无响应":"未满 1 分钟";
            string side=!x.HasValue && !y.HasValue?"两段":!x.HasValue?"本次":"对照";
            Text(g,side+reason+"，暂不比较",25,headline,250,mini?13:15,Amber,true,StringAlignment.Near);
        }
        decimal max=valid?Math.Max(x.Value,y.Value):0;
        PairBar(g,mini?116:145,"本次",a,x,max,Mint,metric);
        PairBar(g,mini?142:178,"对照",b,y,max,Lilac,metric);
        if (mini) return;
        Text(g,"指标",25,222,75,11,Muted,false,StringAlignment.Near);
        Text(g,"本次",103,222,80,11,Mint,true,StringAlignment.Far);
        Text(g,"对照",191,222,84,11,Lilac,true,StringAlignment.Far);
        string[] labels={"总用量","去缓存","去缓存 / 分","响应笔数","计量时长"};
        for (int i=0;i<labels.Length;i++) {
            int line=242+i*21;
            var row=CardAction.CompareTotal+i;
            bool chosen=i<3 && metric==row;
            if (chosen) Round(g,Color.FromArgb(32,Mint),15,line-10,270,20,6);
            Text(g,labels[i],25,line,75,11.5f,chosen?Mint:Muted,false,StringAlignment.Near);
            for (int column=0;column<2;column++) {
                var d=column==0?a:b;
                string value=i==4?Stats.Duration(d.start,d.end,now):i==3?
                    (d.total.HasValue?d.count.ToString("N0",Inv):"—"):PairNumber(d.CompareValue(row,now),row);
                Text(g,value,column==0?103:191,line,column==0?80:84,12.5f,
                     chosen?(column==0?Mint:Lilac):White,chosen,StringAlignment.Far,true);
            }
        }
    }

    static void Tasks(Graphics g, Stats s, long now, CardState ui) {
        var d=ui.Task(s);
        TaskPageButton(g,ui,CardAction.OlderTask,"‹  前一段");
        TaskPageButton(g,ui,CardAction.NewerTask,"后一段  ›");
        if (ui.Comparing) {
            Comparison(g,s,now,ui);
            return;
        }
        if (ui.TaskTarget(CardAction.Compare)>0) {
            Text(g,(ui.TaskIndex+1)+" / "+ui.starts.Length,86,61,61,12,ui.Historical?Lilac:Mint,true);
            Button(g,ui,CardAction.Compare,"对比",Color.FromArgb(31,81,89),Mint);
        } else Text(g,d==null || !ui.taskReady?"任务计量":"最新  1 / 1",87,61,126,12,Mint,true);
        Round(g,Color.FromArgb(38,49,88),14,80,272,ui.compact?96:132,12);
        if (d==null) {
            bool empty=s.meterStart==0 && !s.meterIssue;
            string message=s.meterIssue?"计量记录无法读取":empty?"暂无计量记录":s.failed?"暂时无法读取用量":"正在读取计量…";
            string hint=s.meterIssue?"请在主面板检查计量记录":empty?"点击下方「开始计量」记录这次任务":s.failed?"请点击上方「刷新」重试":"";
            int y=ui.compact?115:134;
            Text(g,message,20,y,260,15,White,true);
            Text(g,hint,20,y+28,260,12,Muted);
            return;
        }
        string scope=d.focused?"锁定对话":"全部项目";
        string state=s.failed || s.Late(now)?"数据待核实":s.busy?"刷新中":d.end>0?"已结束":"计量中";
        Text(g,scope+" · "+state,25,96,161,12,s.failed || s.Late(now)?Amber:Muted,false,StringAlignment.Near);
        Text(g,Stats.Duration(d.start,d.end,now),189,96,86,13,White,true,StringAlignment.Far,true);
        string total=d.total.HasValue?d.total.Value.ToString("N0",Inv)+" Token":"等待对话关联";
        Text(g,total,25,119,250,21,d.total.HasValue?White:Amber,true,StringAlignment.Near,d.total.HasValue);
        Text(g,d.Interval,25,141,250,12,Muted,false,StringAlignment.Near,true);
        if (!d.total.HasValue) {
            Text(g,"暂时无法匹配锁定的对话",25,162,250,12,Muted,false,StringAlignment.Near);
            return;
        }
        long net=d.fresh+d.output;
        string count=d.count.ToString("N0",Inv)+" 笔响应";
        if (ui.compact) {
            Text(g,count+"  ·  去缓存 "+net.ToString("N0",Inv),25,162,250,12,Mint,true,StringAlignment.Near);
            return;
        }
        Composition(g,158,d.fresh,d.cached,d.output);
        var rate=MeterDetail.Rate(d.total.Value,d.start,d.end==0?now*1000:d.end);
        string[] labels={"去缓存用量","平均每分钟","其中推理输出","单笔峰值"};
        string[] values={net.ToString("N0",Inv),rate.HasValue?rate.Value.ToString("N0",Inv):"未满 1 分钟",
                         d.reasoning.ToString("N0",Inv),d.peak.ToString("N0",Inv)};
        for (int i=0;i<4;i++) {
            int x=25+i%2*132, y=229+i/2*43;
            Text(g,labels[i],x,y,118,11.5f,Muted,false,StringAlignment.Near);
            Text(g,values[i],x,y+18,118,15,i==0?Mint:White,true,StringAlignment.Near);
        }
        Text(g,d.count==0?"这段时间暂无响应":count+"  ·  均速含等待时间",25,323,250,12,Muted,false,StringAlignment.Near);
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
        Composition(g,181,last.fresh,last.cached,last.output);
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
        int selected=Array.IndexOf(CardState.Seconds,s.refreshSeconds);
        string cadence=s.manual ? "仅手动" : selected>=0 ? "每 "+CardState.Intervals[selected] : "刷新间隔";
        Round(g,Color.FromArgb(38,49,88),14,48,272,127,12);
        Button(g,ui,CardAction.Interval,ui.intervals?"取消":cadence+"  ›",Color.FromArgb(48,63,108),Lilac);
        if (ui.intervals) {
            Text(g,"自动刷新间隔",24,64,150,13,White,true,StringAlignment.Near);
            for (int i=0;i<CardState.Seconds.Length;i++) {
                Button(g,ui,CardAction.Seconds5+i,CardState.Intervals[i],
                       i==selected?Color.FromArgb(31,81,89):Color.FromArgb(48,63,108),i==selected?Mint:White);
            }
            Text(g,ui.intervalError ?? (ui.savingInterval?"正在保存…":"选择后同时更新主面板和悬浮球"),
                 20,158,260,11.5f,ui.intervalError!=null?Amber:Muted);
        } else {
            string note=s.rereadCount.HasValue && !warning && !waiting ?
                (s.rereadCount==0 ? "没有可重读的日志" : "今日变化 · 已重读 "+s.rereadCount+" 份") : "今日变化 · 较上次检查";
            Text(g,note,25,65,154,12,Muted,false,StringAlignment.Near);
            if (!warning && !waiting && row.change.HasValue && row.change!=0) result+=" Token";
            Text(g,result,24,91,155,20,ink,true,StringAlignment.Near);
            Button(g,ui,CardAction.Reread,s.rereading?"重读中…":"重读最近 3 份",
                   Color.FromArgb(48,63,108),s.rereading?Muted:Lilac);
            Text(g,"今日总量",25,119,68,12,Muted,false,StringAlignment.Near);
            Text(g,Exact(s,0),94,118,181,16,White,true,StringAlignment.Far,true);
            Round(g,Color.FromArgb(56,Muted),25,135,250,1,0.5f);
            if (ui.hot==CardAction.Reread && !s.rereading && !ui.Confirmed(now))
                Text(g,"从头读取最近修改的 3 份普通日志",25,154,250,11.5f,Lilac);
            else {
                Text(g,"检查 "+(row==null ? "—" : Stats.Clock(row.at/1000,"HH:mm:ss")),25,154,115,11.5f,Muted,false,StringAlignment.Near);
                Text(g,s.LastUsage,141,154,134,11.5f,Muted,false,StringAlignment.Far);
            }
        }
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
        bool overlay=ui.checks || ui.tasks;
        Text(g,ui.Comparing?"计量对比":ui.tasks?"计量详情":ui.checks?"刷新记录":"Codex Meter",33,18,106,14,White,true,StringAlignment.Near,!overlay);
        bool hover=ui.hot==CardAction.Checks;
        if (hover) Round(g,Color.FromArgb(30,Mint),15,26,123,19,6);
        string status=ui.Comparing ? "‹  返回详情" : overlay ? "‹  返回小窗" : hover ? "查看刷新记录  ›" : ui.StatusLine(s,now)+"  ›";
        Text(g,status,overlay?20:22,36,114,11.5f,overlay || hover ? Mint : warning ? Amber : ui.Confirmed(now)?Mint:Muted,false,StringAlignment.Near);
        Controls(g,s,now,saved,ui);
        if (ui.tasks) {
            Tasks(g,s,now,ui);
            return;
        }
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
        string label="近 5 分钟", value=Exact(s,3);
        if (o.chart>=0) {
            var w=s.Trend(o.chart,o.chartMeasure);
            label=(s.partial?"部分 · ":"")+o.ChartLabel()+"  ›";
            value=w==null ? "—" : o.chartRate ? w.Average() : w.Total().ToString("N0",Inv);
        }
        Text(g,label,151,63,124,11.5f,s.partial?Amber:Muted,false,StringAlignment.Far);
        Text(g,Exact(s,0),25,83,117,19,White,true,StringAlignment.Near,true);
        Text(g,value,158,83,117,19,Mint,true,StringAlignment.Far,true);
        Round(g,Color.FromArgb(43,Muted),25,98,250,1,0.5f);
        if (o.chart>=0 && ui.hot==CardAction.RecentFive) {
            Text(g,"查看近 "+UsageWindow.Labels[o.chart]+"的"+UsageWindow.Measures[o.chartMeasure]+"走势  ›",25,111,250,11.5f,Mint);
        } else if (ui.hot>=CardAction.Today) {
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
    long pressedTask;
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
        ui.measure=options.chartMeasure;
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

    void SetTaskView(bool open) {
        ui.tasks=open;
        ui.taskStart=ui.compareStart=0;
        ui.compareMetric=CardAction.CompareTotal;
        ui.taskReady=false;
        ui.starts=new long[0];
        ui.checks=false;
        ui.intervals=false;
        ui.bar=-1;
        ui.hot=CardAction.None;
        Send(open?"inspect:0":"inspect:close");
    }

    void RequestTasks() {
        ui.taskReady=false;
        ui.hot=CardAction.None;
        string start=ui.taskStart.ToString(CultureInfo.InvariantCulture);
        Send(ui.Comparing ? "compare:"+start+":"+ui.compareStart.ToString(CultureInfo.InvariantCulture) :
                            "inspect:"+start);
    }

    internal void TogglePanel() {
        expanded=!expanded;
        if (!expanded && ui.tasks) SetTaskView(false);
        if (!expanded) ui.intervals=false;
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
        if ((ui.checks || ui.tasks) && ui.Bounds(action).IsEmpty) return;
        switch (action) {
            case CardAction.Tasks:
                SetTaskView(!ui.tasks);
                break;
            case CardAction.CompareTotal:
            case CardAction.CompareNet:
            case CardAction.ComparePace:
                if (!ui.Comparing) return;
                ui.compareMetric=action;
                break;
            case CardAction.Compare:
            case CardAction.SwapTasks:
            case CardAction.OlderTask:
            case CardAction.NewerTask:
            case CardAction.CurrentTask:
                long target=ui.TaskTarget(action);
                if (target<0) return;
                if (action==CardAction.Compare) {
                    // Freeze both starts even if a new timer is created in the dashboard.
                    ui.taskStart=ui.starts[ui.TaskIndex];
                    ui.compareStart=target;
                } else if (action==CardAction.SwapTasks) {
                    ui.compareStart=ui.taskStart;
                    ui.taskStart=target;
                } else if (ui.Comparing) ui.compareStart=target;
                else ui.taskStart=target;
                RequestTasks();
                break;
            case CardAction.Meter:
                if (stats.meterIssue || ui.waiting || (debounce.IsRunning && debounce.ElapsedMilliseconds<650)) return;
                if (expected!=stats.TimerCommand()) { ui.notice="计量状态已变化，请重试"; break; }
                debounce.Restart();
                ui.notice=null;
                ui.waiting=true;
                Send(expected);
                break;
            case CardAction.Interval:
                if (!ui.checks || ui.savingInterval) return;
                ui.intervalError=null;
                ui.intervals=!ui.intervals;
                ui.hot=CardAction.None;
                break;
            case CardAction.Seconds5:
            case CardAction.Seconds15:
            case CardAction.Seconds30:
            case CardAction.Minute1:
            case CardAction.Minutes5:
            case CardAction.Manual:
                if (ui.Bounds(action).IsEmpty || ui.savingInterval) return;
                ui.savingInterval=true;
                ui.intervalError=null;
                ui.hot=CardAction.None;
                Send("interval:"+stats.refreshSeconds.ToString(CultureInfo.InvariantCulture)+":"+
                     CardState.Seconds[action-CardAction.Seconds5].ToString(CultureInfo.InvariantCulture));
                break;
            case CardAction.Reread:
                if (ui.Bounds(action).IsEmpty || stats.rereading) return;
                ui.notice=null;
                ui.requested=true;
                ui.confirmed=0;
                Send("reread");
                break;
            case CardAction.Refresh:
                if (!stats.queued) { ui.notice=null; ui.requested=true; ui.confirmed=0; Send("refresh"); }
                break;
            case CardAction.Checks:
                if (ui.Comparing) {
                    ui.compareStart=0;
                    if (ui.TaskIndex==0) ui.taskStart=0;
                    RequestTasks();
                    break;
                }
                if (ui.tasks) { SetTaskView(false); break; }
                ui.checks=!ui.checks;
                ui.intervals=false;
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
            case CardAction.Minute:
                if (ui.Bounds(action).IsEmpty) return;
                ui.bar=-1;
                ui.range=action-CardAction.Five;
                break;
            case CardAction.ChartTotal:
            case CardAction.ChartNet:
            case CardAction.ChartOutput:
                if (ui.Bounds(action).IsEmpty) return;
                ui.bar=-1;
                ui.measure=action-CardAction.ChartTotal;
                break;
            case CardAction.ShowChart:
            case CardAction.ShowRate:
                if (ui.Bounds(action).IsEmpty) return;
                bool rate=action==CardAction.ShowRate;
                bool pinned=options.chart==ui.range && options.chartMeasure==ui.measure && options.chartRate==rate;
                options.chart=pinned ? -1 : ui.range;
                options.chartMeasure=ui.measure;
                options.chartRate=rate;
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
                if (ui.compact && action==CardAction.RecentFive && options.chart>=0) {
                    options.compact=ui.compact=false;
                    ui.range=options.chart;
                    ui.measure=options.chartMeasure;
                    ui.tab=CardAction.Trends;
                    ui.bar=-1;
                    ui.hot=CardAction.None;
                    Save();
                    break;
                }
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
        int[] spans={-1,4,0,1,2,3};
        AddChoices("球面走势",new [] {"关闭，显示中心数字","近 1 分钟","近 5 分钟","近 15 分钟","近 1 小时","近 5 小时"},
            Array.IndexOf(spans,options.chart),delegate(int i) {
                options.chart=spans[i];
                if (options.chart>=0) {
                    ui.range=options.chart;
                    ui.measure=options.chartMeasure;
                }
                ui.bar=-1;
            });
        menu.Items.Add(new ToolStripSeparator());
        var follow=new ToolStripMenuItem("计量时显示本次用量") {Checked=options.follow};
        follow.Click+=delegate {options.follow=!options.follow; Save(); Render();};
        menu.Items.Add(follow);
        var changes=new ToolStripMenuItem("累计和计量显示增量") {Checked=options.showChange};
        changes.Click+=delegate {options.showChange=!options.showChange; Save(); Render();};
        menu.Items.Add(changes);
        var exact=new ToolStripMenuItem("悬停查看精确用量") {Checked=options.exactOnHover};
        exact.Click+=delegate {options.exactOnHover=!options.exactOnHover; Save(); Render();};
        menu.Items.Add(exact);
        if (stats!=null) {
            string expected=stats.TimerCommand();
            var measure=new ToolStripMenuItem(stats.Running?"结束计量":"开始计量（全部项目）") {
                Enabled=!stats.meterIssue && !ui.waiting && !ui.Historical && !ui.Comparing };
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
        pressedTask=ui.TaskTarget(pressed);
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
            // A new response or measurement can shift the list during a press.
            if (action!=CardAction.None && action==ui.Hit(ui.Local(card,e.Location)) &&
                pressedTask==ui.TaskTarget(action) &&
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
