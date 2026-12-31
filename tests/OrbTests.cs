using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class OrbTests {
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int left,top,right,bottom; }
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr handle, out Bounds bounds);
    static Rectangle NativeBounds(Form form) {
        Bounds b;
        Check(GetWindowRect(form.Handle,out b),"native window");
        return Rectangle.FromLTRB(b.left,b.top,b.right,b.bottom);
    }
    static void Check(bool ok, string test) {
        if (!ok) throw new Exception(test);
    }

    [STAThread]
    static int Main(string[] args) {
        try {
            if (Array.IndexOf(args,"--replay-test")>=0) return ReplayTest();
            if (Array.IndexOf(args,"--refresh-test")>=0) return RefreshTest();
            if (Array.IndexOf(args,"--comparison-test")>=0) return ComparisonTest();
            return Array.IndexOf(args,"--pipe-test")>=0 ? PipeTest() : Verify();
        }
        catch (Exception ex) {
            Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message);
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }

    // Replay the ordinary private frames in a single HWND. Compare just the
    // numeric region, so a moving clock or sparkline cannot fake an update.
    static int ReplayTest() {
        var json=new JavaScriptSerializer();
        string root=Environment.GetEnvironmentVariable("METER_DATA");
        var options=new Options {chart=4,chartMeasure=1,chartRate=true,follow=false};
        Check(options.Save(Path.Combine(root,"orb.json")),"isolated rate preferences");
        var pixels=new int[76*22];
        int frames=0, days=0, inDay=0;
        long today=0;
        string day=null;
        using (var form=new OrbForm(true,root)) {
            IntPtr handle=form.Handle;
            string line;
            while ((line=Console.ReadLine())!=null) {
                var s=json.Deserialize<Stats>(line);
                long now=s.updated/1000;
                string date=Stats.Clock(now,"yyyyMMdd");
                if (date!=day) {
                    day=date;
                    today=inDay=0;
                    days++;
                }
                int total=100+frames%317;
                today+=total;
                inDay++;
                form.Apply(s);
                if (frames==0) {
                    form.TogglePanel();
                    form.Command(CardAction.Trends);
                } else if (frames%144==0) form.Command(CardAction.Compact);
                if (frames%144==72 || frames%144==84) form.Command(CardAction.Checks);
                var state=form.PanelState;
                Check(!form.Visible && handle==form.Handle && state.measure==1 && form.CurrentRange==4,
                      "stable hidden window and trend selection");
                Check(state.LastCheck.today==today && state.LastCheck.at==s.updated &&
                      state.history.Count==Math.Min(5,inDay) &&
                      (inDay==1 ? !state.LastCheck.change.HasValue : state.LastCheck.change==total),
                      "native history and day boundary at "+frames);
                var rate=s.Trend(options.chart,options.chartMeasure);
                Check(rate!=null && rate.Total()==total-20 && rate.counts[11]==1 &&
                      s.Trend(4,2).Total()==10 && s.Last.total==total,"live rate at "+frames);
                using (var bmp=OrbArt.Paint(s,options,new Rectangle(0,0,120,120),Rectangle.Empty,now,true,state)) {
                    int k=0;
                    bool changed=false;
                    for (int y=44;y<66;y++) for (int x=22;x<98;x++) {
                        int color=bmp.GetPixel(x,y).ToArgb();
                        changed|=pixels[k]!=color;
                        pixels[k++]=color;
                    }
                    Check(changed,"stale center pixels at "+frames);
                }
                frames++;
            }
            Check(frames==2016 && days==8,"seven elapsed days spanning eight calendar dates");
            form.Close();
        }
        Console.WriteLine("PASS - 2016 native frames, changing center pixels and seven midnight resets on a single hidden HWND");
        return 0;
    }

    static int RefreshTest() {
        var json=new JavaScriptSerializer();
        using (var form=new OrbForm(true,Environment.GetEnvironmentVariable("METER_DATA"))) {
            Console.WriteLine("init");
            var initial=json.Deserialize<Stats>(Console.ReadLine());
            Check(initial.today==0 && initial.manual && !initial.busy,"manual empty snapshot");
            form.Apply(initial);
            form.TogglePanel();
            form.Command(CardAction.Compact);
            form.Command(CardAction.Refresh);
            // The test has no message pump. Request frames just as the native tick does.
            using (var ticks=new System.Threading.Timer(_=>Console.WriteLine("tick"),null,150,200)) {
                Stats update;
                do {
                    update=json.Deserialize<Stats>(Console.ReadLine());
                    form.Apply(update);
                } while (update.busy);
                Check(update.failed && update.startFailed && update.today==0 && !update.queued &&
                      form.PanelState.history.Count==1 && form.PanelState.StatusLine(update,update.updated/1000)=="检查未启动 · 请重试",
                      "failed worker releases the native refresh action without a false empty scan");
                form.Command(CardAction.Refresh);
                do {
                    update=json.Deserialize<Stats>(Console.ReadLine());
                    form.Apply(update);
                } while (update.busy);
                Check(form.CompactPanel && !form.Visible && !update.failed && update.dayDetail.count==4 &&
                      update.Amount(0)==480 && update.Amount(3)==480,"open writer visible on compact panel");
                Check(form.PanelState.LastCheck.change==480 && form.PanelState.history.Count==2 &&
                      form.PanelState.StatusLine(update,update.updated/1000)=="已查 · +480","refresh result after queued scan");
                form.Command(CardAction.Checks);
                Check(form.PanelState.checks && form.CompactPanel,"inspect updates in compact panel");
                form.Command(CardAction.Refresh);
                do {
                    update=json.Deserialize<Stats>(Console.ReadLine());
                    form.Apply(update);
                } while (update.busy);
                Check(!update.failed && update.today==480 && !update.rereadCount.HasValue,
                      "ordinary refresh cannot see an older interior correction");
                form.Command(CardAction.Reread);
                do {
                    update=json.Deserialize<Stats>(Console.ReadLine());
                    form.Apply(update);
                } while (update.busy);
                Check(update.rereadCount==1 && !update.failed && !update.rereading &&
                      form.CompactPanel && form.PanelState.checks && update.today==505 &&
                      form.PanelState.LastCheck.change==25,"targeted retry recovered older correction");
                Check(update.Window(4,1).Total()==505 && update.Window(4,2).Total()==80 &&
                      update.Window(4).counts[11]==4 && update.Window(0,2).Average()=="16",
                      "minute, output and counts cross the native pipe");
                foreach (int interval in new[]{5,0}) {
                    form.Command(CardAction.Interval);
                    Check(form.PanelState.intervals && form.PanelState.Bounds(CardAction.Reread).IsEmpty,
                          "interval selector replaces the reread action");
                    form.Command(interval==5?CardAction.Seconds5:CardAction.Manual);
                    do {
                        update=json.Deserialize<Stats>(Console.ReadLine());
                        form.Apply(update);
                    } while (form.PanelState.savingInterval || update.busy);
                    Check(!form.PanelState.intervals && update.refreshSeconds==interval &&
                          update.manual==(interval==0) && update.today==505 && form.CompactPanel,
                          "saved interval without leaving the compact card");
                }
                form.Command(CardAction.Checks);
                Check(update.latest.Length==4 && update.Amount(Options.Latest)==120 && update.Last.fresh==100 &&
                      update.Last.output==20 && update.Last.cached==0,"latest four response details cross the pipe");
                form.Command(CardAction.Responses);
                form.Command(CardAction.ShowLatest);
                Check(form.CurrentTab==CardAction.Responses && !form.CompactPanel &&
                      Options.Load(Path.Combine(Environment.GetEnvironmentVariable("METER_DATA"),"orb.json")).ShowingLatest(update),
                      "compact shortcut to latest response on face");
            }
            form.Close();
        }
        return 0;
    }

    static int ComparisonTest() {
        var json=new JavaScriptSerializer();
        using (var form=new OrbForm(true,Environment.GetEnvironmentVariable("METER_DATA"))) {
            Func<Stats> read=delegate {
                var frame=json.Deserialize<Stats>(Console.ReadLine());
                form.Apply(frame);
                return frame;
            };
            Console.WriteLine("init");
            var first=read();
            form.TogglePanel();
            form.Command(CardAction.Tasks);
            read();
            form.Command(CardAction.Compare);
            var s=read();
            Check(!form.Visible && s.meterTotal==120 && s.meterBase.total==300,"open native comparison");
            for (int i=1;i<=12;i++) {
                if (i==4 || i==10) {
                    form.Command(CardAction.SwapTasks);
                    s=read();
                }
                if (i==3 || i==8) form.Command(CardAction.Compact);
                long prior=s.updated;
                form.Command(CardAction.Refresh);
                do {
                    s=read();
                    if (!s.busy && s.updated!=prior) break;
                    System.Threading.Thread.Sleep(70);
                    Console.WriteLine("tick");
                } while (true);
                bool swapped=i>=4 && i<10;
                var active=swapped?s.meterBase:s.meterDetail;
                var other=swapped?s.meterDetail:s.meterBase;
                Check(s.Running && s.meterStart==first.meterStart && !s.failed && s.meterChange==120 &&
                      form.PanelState.taskReady && form.PanelState.Comparing && other.total==300 &&
                      active.total==120*(i+1) && active.total==s.meterTotal && active.count==i+1,
                      "live task, reference and delta on native refresh "+i);
            }
            form.Command(CardAction.Collapse);
            s=read();
            Check(s.meterDetail==null && s.meterBase==null && s.meterTotal==1560 && s.Running,
                  "collapse releases both queries and keeps the live meter");
            form.Close();
        }
        return 0;
    }

    // Paired with tests/orb_bridge.py. Drive the native card's ordinary command
    // handler through redirected standard streams, without injecting OS input.
    static int PipeTest() {
        var json=new JavaScriptSerializer();
        Func<Stats> read=delegate { return json.Deserialize<Stats>(Console.ReadLine()); };
        using (var form=new OrbForm(true,Environment.GetEnvironmentVariable("METER_DATA"))) {
            Console.WriteLine("init");
            Stats s=read();
            form.Apply(s);
            Check(!s.Running && !s.meterIssue,"initial state");
            form.BeginMove(new Point(80,120),true);
            form.EndMove();
            Check(!form.Visible && form.Height>form.Width/2,"hidden click-open card");
            Check(s.budget==12500000000L,"budget transferred as 64-bit tokens");
            form.Command(CardAction.Trends);
            for (int i=0;i<4;i++) {
                form.Command(CardAction.Five+i);
                var window=s.Window(form.CurrentRange);
                Check(window!=null && window.Total()==1129 && window.previous==0,"cross-language trend data");
            }
            form.Command(CardAction.ShowChart);
            form.Command(CardAction.Quotas);
            form.Command(CardAction.FlipQuota);
            form.Command(CardAction.Meter,s.TimerCommand());
            form.Command(CardAction.Meter,s.TimerCommand());
            s=read();
            Check(s.Running && s.meterReply=="ok" && s.meterTotal==130,"live frame");
            form.Apply(s);
            Check(form.CurrentTab==CardAction.Quotas,"timer preserves current tab");
            var options=Options.Load(Path.Combine(Environment.GetEnvironmentVariable("METER_DATA"),"orb.json"));
            Check(!options.ShowingChart(s) && options.chart==3,"timer overrides saved chart");
            form.Command(CardAction.Compact);
            Check(form.CompactPanel && form.CurrentTab==CardAction.Quotas,"compact during measurement");
            form.Command(CardAction.Tasks);
            form.Apply(s=read());
            Check(form.PanelState.tasks && s.meterDetail.total==130 && s.meterDetail.count==2 &&
                  s.meterDetail.peak==100 && s.meterStarts.Length==4,"live measurement detail");
            form.Command(CardAction.Compare);
            form.Apply(s=read());
            Check(form.PanelState.Comparing && form.PanelState.taskReady && form.CompactPanel &&
                  s.meterBase.total==999 && s.meterDetail.total==130 && s.meterSameScope,
                  "compare latest and prior through the actual pipe");
            form.Command(CardAction.Meter,s.TimerCommand());
            form.Command(CardAction.CompareNet);
            form.Command(CardAction.OlderTask);
            Check(!form.PanelState.taskReady && form.PanelState.Bounds(CardAction.OlderTask).IsEmpty,
                  "cannot double-advance before the new reference arrives");
            form.Command(CardAction.OlderTask);
            form.Apply(s=read());
            Check(s.meterBase.total==0 && s.meterBase.count==0 && !s.meterBase.focused &&
                  s.meterDetail.total==130 && form.PanelState.BaseIndex==2,"no responses in comparison task");
            form.Command(CardAction.OlderTask);
            form.Apply(s=read());
            Check(s.meterBase.total==null && s.meterBase.focused && !s.meterSameScope &&
                  form.PanelState.BaseIndex==3 && form.PanelState.taskReady &&
                  form.PanelState.Bounds(CardAction.OlderTask).IsEmpty,"unmatched reference is not zero or global usage");
            form.Command(CardAction.Compact);
            Check(!form.CompactPanel && form.PanelState.compareMetric==CardAction.CompareNet &&
                  form.PanelState.Bounds(CardAction.Meter).IsEmpty,"comparison survives resize without timer control");
            form.Command(CardAction.ComparePace);
            form.Command(CardAction.NewerTask);
            form.Apply(read());
            form.Command(CardAction.NewerTask);
            form.Apply(s=read());
            Check(s.meterBase.total==999 && s.meterDetail.total==130 &&
                  form.PanelState.Bounds(CardAction.NewerTask).IsEmpty,"skip self at newer boundary");
            form.Command(CardAction.SwapTasks);
            form.Apply(s=read());
            Check(form.PanelState.compareMetric==CardAction.ComparePace && s.meterBase.total==130 &&
                  s.meterDetail.total==999 && s.meterTotal==130 && s.Running,"swap without stopping timer");
            form.Command(CardAction.Checks);
            form.Apply(s=read());
            Check(!form.PanelState.Comparing && form.PanelState.Historical && s.meterDetail.total==999 &&
                  s.meterBase==null,"back to selected task detail");
            form.Command(CardAction.CurrentTask);
            form.Apply(s=read());
            form.Command(CardAction.Compact);
            form.Command(CardAction.OlderTask);
            form.Apply(s=read());
            Check(s.meterDetail.total==999 && s.meterTotal==130 && s.Running &&
                  form.PanelState.Historical && form.PanelState.Bounds(CardAction.Meter).IsEmpty,
                  "review without changing the current measurement");
            form.Command(CardAction.Meter,s.TimerCommand());
            form.Command(CardAction.NewerTask);
            form.Apply(s=read());
            Check(s.meterDetail.total==130 && s.Running && !form.PanelState.Historical,"back to live");
            form.Command(CardAction.OlderTask);
            form.Apply(read());
            form.Command(CardAction.CurrentTask);
            form.Apply(s=read());
            Check(s.meterDetail.total==130 && s.Running,"return to latest shortcut");
            form.Command(CardAction.Checks);
            form.Apply(s=read());
            Check(!form.PanelState.tasks && !form.PanelState.checks && s.meterDetail==null &&
                  s.meterStarts==null && form.CurrentTab==CardAction.Quotas,"resume prior tab");
            form.Command(CardAction.Refresh);
            s=read();
            Check(s.Running && s.busy && s.queued && s.meterReply==null,"refresh after double submit");
            form.Apply(s);
            System.Threading.Thread.Sleep(720);
            form.Command(CardAction.Meter,s.TimerCommand());
            s=read();
            Check(!s.Running && s.meterReply=="ok" && s.meterTotal==130,"completed frame");
            form.Apply(s);
            Check(options.ShowingChart(s) && s.Window(options.chart).Total()==1129,"return to all-project chart");
            form.Command(CardAction.Tasks);
            form.Apply(s=read());
            Check(s.meterDetail.end==s.meterEnd && s.meterDetail.total==130,"finished interval");
            form.Command(CardAction.Compare);
            form.Apply(s=read());
            Check(form.PanelState.Comparing && s.meterBase.total==999,"compare after stop");
            form.Command(CardAction.Collapse);
            form.Apply(s=read());
            Check(!form.PanelState.tasks && !form.PanelState.Comparing && s.meterDetail==null &&
                  s.meterBase==null,"collapse ends inspection");
            form.PopulateMenu();
            var restart=form.ContextMenuStrip.Items[form.ContextMenuStrip.Items.Count-2];
            Check(restart.Text=="重启软件" && restart.Enabled,"native restart menu");
            restart.PerformClick();
            Check(!restart.Enabled && !form.Visible,"restart command sent once without opening the dashboard");
            form.Close();
        }
        return 0;
    }

    static UsageWindow[] ExampleWindows() {
        return new [] {
            new UsageWindow {minutes=5,previous=32728,bars=new long[]{0,0,2000,2260,2500,1500,2400,3280,4360,4040},
                netBars=new long[]{0,0,680,920,1850,330,1800,3000,1190,2060},netPrevious=8520,
                outputBars=new long[]{0,0,160,390,200,120,620,640,650,910},outputPrevious=2810,
                counts=new int[]{0,0,2,1,3,1,1,2,5,4}},
            new UsageWindow {minutes=15,previous=24480,bars=new long[]{4600,9900,12600,3000,11900,7200,1500,5000,17000,2028,0,4260,4000,5680,8400},
                counts=new int[]{2,4,3,3,7,4,1,6,7,1,0,3,4,3,9}},
            new UsageWindow {minutes=60,previous=227000,bars=new long[]{19012,32870,0,1115,26000,58481,15500,3080,5900,42000,32728,22340}},
            new UsageWindow {minutes=300,previous=580000,bars=new long[]{4000,2000,43200,19000,61000,81000,0,20000,112000,75000,123000,29000,52997,103061,102968}},
            new UsageWindow {minutes=1,previous=5680,bars=new long[]{0,1060,1320,0,1980,0,0,2300,0,0,1740,0},
                netBars=new long[]{0,370,300,0,520,0,0,1400,0,0,660,0},netPrevious=4800,
                outputBars=new long[]{0,170,220,0,260,0,0,350,0,0,560,0},outputPrevious=1260,
                counts=new int[]{0,1,2,0,2,0,0,3,0,0,1,0}}
        };
    }

    static void VerifyTrendModes(string dir, long now, Stats s, string fixture) {
        s.latest=new [] {new ResponseUsage {at=(now-7)*1000,total=1740,fresh=100,cached=1080,output=560}};
        var net=s.Window(4,1);
        var partial=new Stats {updated=now*1000,failed=true,failedFiles=1,partial=true,windows=ExampleWindows()};
        Check(partial.Trend(4,1).Total()==3250 && partial.Status=="1 份日志未读","warn with partial totals");
        partial.windows[4].counts=new int[12];
        Check(partial.Trend(4,1)==null,"no invented zero while incomplete");
        partial.partial=false;
        Check(partial.Trend(0,2)==null,"no stale chart on a failed snapshot");
        Check(net.Total()==3250 && net.previous==4800 && net.Interval(11)=="最近 5秒" &&
              net.Responses()==" · 9 笔" && net.Responses(7)==" · 3 笔","net one minute, counts and comparison");
        Check(s.Window(4,2).Total()==1560 && s.Window(4,2).previous==1260 &&
              s.Window(4,0).Total()==8400 && s.Window(4,0).previous==5680,"separate measures");
        Check(s.Window(0,2).Average()=="738" && s.Window(1,1)==null && s.Window(4,4)==null,
              "rate matches the period, no misleading fallback if unavailable");
        Check(new UsageWindow {minutes=300,bars=new long[]{1}}.CompactRate(false)=="<0.01" &&
              new UsageWindow {minutes=5,bars=new long[]{0}}.CompactRate(false)=="0","nonzero small rate");
        string root=Directory.CreateDirectory(Path.Combine(fixture,"rates")).FullName;
        string prefs=Path.Combine(root,"orb.json");
        using (var form=new OrbForm(true,root)) {
            form.Apply(s);
            form.TogglePanel();
            form.Command(CardAction.Month);
            form.Command(CardAction.Trends);
            form.Command(CardAction.Minute);
            form.Command(CardAction.ChartNet);
            form.Command(CardAction.ShowRate);
            var rate=Options.Load(prefs);
            Check(rate.chart==4 && rate.chartRate && rate.chartMeasure==1 && rate.metric==2 &&
                  rate.ChartLabel()=="1m 去缓存/分","save net rate without destroying the center metric");
            form.Command(CardAction.Five);
            form.Command(CardAction.ChartOutput);
            Check(Options.Load(prefs).ChartLabel()==rate.ChartLabel(),"browsing leaves pinned rate intact");
            form.Command(CardAction.Compact);
            form.Command(CardAction.ShowChart);
            Check(Options.Load(prefs).ChartLabel()==rate.ChartLabel(),"compact ignores covered chart controls");
            form.Command(CardAction.RecentFive);
            Check(!form.CompactPanel && form.CurrentTab==CardAction.Trends && form.CurrentRange==4 &&
                  form.PanelState.measure==1 && Options.Load(prefs).chartRate,"compact returns to the exact pinned trend");
            form.Command(CardAction.ShowChart);
            Check(!Options.Load(prefs).chartRate && Options.Load(prefs).chart==4,"switch rate to amount");
            form.Command(CardAction.ShowChart);
            Check(Options.Load(prefs).chart==-1 && Options.Load(prefs).metric==2,"restore month from pinned trend");
            form.Command(CardAction.ShowRate);
            form.Close();
        }
        using (var reopened=new OrbForm(true,root)) {
            Check(reopened.CurrentRange==4 && reopened.PanelState.measure==1,"restored trend in new orb");
        }
        foreach (bool compact in new[]{false,true}) {
            var ui=new CardState {tab=CardAction.Trends,range=compact?0:4,measure=compact?2:1,
                                  bar=compact?-1:7,compact=compact};
            var cfg=new Options {chart=ui.range,chartMeasure=ui.measure,chartRate=true,compact=compact,shape=compact?2:1};
            var area=new Rectangle(0,0,600,ui.Height*2);
            var face=new Rectangle(new Point(600,ui.Height-(compact?50:120)),cfg.Footprint(2));
            using (var bitmap=OrbArt.Paint(s,cfg,face,area,now,true,ui))
            using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
            using (var g=Graphics.FromImage(preview)) {
                g.Clear(Color.FromArgb(239,242,251));
                g.DrawImageUnscaled(bitmap,32,24);
                preview.Save(Path.Combine(dir,compact?"orb-rate-small.png":"orb-rate.png"),ImageFormat.Png);
            }
            foreach (int size in new[]{0,1,2}) {
                cfg.size=size;
                var bounds=new Rectangle(Point.Empty,cfg.Footprint(2));
                using (var normal=OrbArt.Paint(s,cfg,bounds,Rectangle.Empty,now,true))
                using (var hover=OrbArt.Paint(s,cfg,bounds,Rectangle.Empty,now,true,new CardState {hovering=true})) {
                    int different=0;
                    for (int y=0;y<normal.Height;y+=2)
                        for (int x=0;x<normal.Width;x+=2)
                            if (normal.GetPixel(x,y)!=hover.GetPixel(x,y)) different++;
                    Check(different>50,"exact trend hover is visible on round and strip at all sizes");
                }
            }
        }
        s.latest=null;
    }

    static void VerifyComparison(string dir, long now, Stats s, MeterDetail live, MeterDetail previous) {
        var ui=new CardState {tasks=true,taskStart=live.start,compareStart=previous.start};
        var cfg=new Options {follow=true};
        s.meterDetail=live;
        s.meterBase=previous;
        ui.Observe(s);
        Check(ui.Comparing && ui.taskReady && ui.TaskIndex==0 && ui.BaseIndex==1 &&
              ui.TaskTarget(CardAction.NewerTask)<0 && ui.TaskTarget(CardAction.OlderTask)==s.meterStarts[2],
              "skip primary and keep task identities");
        Check(live.CompareValue(CardAction.CompareNet,now)==28152 &&
              previous.CompareValue(CardAction.CompareNet,now)==47360 &&
              previous.CompareValue(CardAction.ComparePace,now)==47360m*60000/1102000 &&
              live.CompareValue(CardAction.ComparePace,now)==28152m*60/838,
              "uncached input plus output and rate including idle time");
        Check(OrbArt.PairChange(0,100)=="−100%" && OrbArt.PairChange(300,100)=="+200%" &&
              OrbArt.PairChange(1000001,1000000)=="+<0.01%" && OrbArt.PairChange(100,0)=="对照为 0",
              "exact relative signs and zero baseline");
        var zero=new MeterDetail {start=live.start,total=100,cached=100,count=1,end=live.start+59999};
        Check(zero.CompareValue(CardAction.CompareNet,now)==0 && zero.CompareValue(CardAction.ComparePace,now)==null &&
              new MeterDetail {total=0}.CompareValue(CardAction.CompareTotal,now)==null &&
              new MeterDetail {focused=true}.CompareValue(CardAction.CompareTotal,now)==null,"real zero vs unavailable");
        foreach (bool mini in new[]{false,true}) {
            ui.compact=mini;
            ui.compareMetric=mini?CardAction.ComparePace:CardAction.CompareNet;
            int y=ui.Height-40;
            Check(ui.Hit(new Point(48,y))==CardAction.CompareTotal && ui.Hit(new Point(122,y))==CardAction.CompareNet &&
                  ui.Hit(new Point(180,y))==CardAction.ComparePace && ui.Hit(new Point(250,y))==CardAction.SwapTasks &&
                  ui.Bounds(CardAction.CurrentTask).IsEmpty && ui.Bounds(CardAction.Meter).IsEmpty &&
                  ui.Bounds(CardAction.Tasks).IsEmpty && ui.Bounds(CardAction.Compare).IsEmpty &&
                  ui.Hit(new Point(108,109))==CardAction.None,"comparison controls cover both panel sizes");
            var area=new Rectangle(0,0,OrbArt.CardW*2,ui.Height*2);
            var face=new Rectangle(area.Right,(area.Height-(mini?100:240))/2,240,mini?100:240);
            using (var bitmap=OrbArt.Paint(s,cfg,face,area,now,true,ui))
            using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
            using (var g=Graphics.FromImage(preview)) {
                g.Clear(Color.FromArgb(239,242,251));
                g.DrawImageUnscaled(bitmap,32,24);
                preview.Save(Path.Combine(dir,mini?"orb-compare-small.png":"orb-compare.png"),ImageFormat.Png);
            }
        }
        var original=s.meterStarts;
        var extra=new Stats {meterStart=now*1000,meterStarts=new[]{now*1000,live.start,previous.start,original[2]},
                             meterDetail=live,meterBase=previous};
        ui.Observe(extra);
        Check(ui.taskReady && ui.TaskIndex==1 && ui.BaseIndex==2 && ui.TaskTarget(CardAction.NewerTask)==extra.meterStart,
              "new timer does not replace either side");
        extra.meterBase=live;
        ui.Observe(extra);
        Check(!ui.taskReady && ui.Bounds(CardAction.SwapTasks).IsEmpty,"ignore a mismatched reference frame");
        extra.meterStarts=new[]{now*1000,live.start};
        extra.meterBase=null;
        extra.meterDetail=new MeterDetail {start=now*1000};
        ui.Observe(extra);
        Check(!ui.Comparing && !ui.Historical && ui.taskReady && ui.notice!=null,"loss of reference returns to latest");
        s.meterBase=null;
    }

    static void VerifyTasks(string dir, long now, Rectangle disc, Rectangle card) {
        Check(MeterDetail.Rate(100,0,59999)==null && MeterDetail.Rate(100,0,60000)==100 &&
              MeterDetail.Rate(99,0,120000)==50 && MeterDetail.Rate(99,100,0)==null,"measurement rate");
        long current=(now-838)*1000, prior=(now-4020)*1000, oldest=(now-9900)*1000;
        var live=new MeterDetail {start=current,total=86174,fresh=19922,cached=58022,output=8230,
                                  reasoning=5164,count=7,peak=21360};
        var previous=new MeterDetail {start=prior,end=prior+1102000,focused=true,total=152480,
                                      fresh=34560,cached=105120,output=12800,reasoning=6412,count=14,peak=27140};
        var s=new Stats {updated=now*1000,meterStart=current,meterTotal=live.total,shortUsed=36,weekUsed=58,
                         meterStarts=new[]{current,prior,oldest}};
        var ui=new CardState {tasks=true,tab=CardAction.Trends};
        var cfg=new Options {follow=true};
        foreach (bool mini in new[]{false,true}) {
            ui.compact=mini;
            ui.taskStart=mini?0:prior;
            s.meterDetail=mini?live:previous;
            ui.Observe(s);
            Check(ui.Task(s)==s.meterDetail && ui.TaskIndex==(mini?0:1) &&
                  ui.TaskTarget(CardAction.OlderTask)==(mini?prior:oldest) &&
                  ui.TaskTarget(CardAction.NewerTask)==(mini?-1:0),"history page selection");
            Check(ui.Hit(new Point(90,ui.Height-41))==CardAction.Tasks &&
                  ui.Hit(new Point(217,ui.Height-38))==(mini?CardAction.Meter:CardAction.CurrentTask) &&
                  ui.Hit(new Point(90,114))==CardAction.None && ui.Bucket(new Point(90,144))<0,
                  "no underlying clicks in task details");
            var area=new Rectangle(0,0,card.Width,ui.Height*2);
            var face=new Rectangle(disc.X,(area.Height-(mini?100:240))/2,240,mini?100:240);
            using (var bitmap=OrbArt.Paint(s,cfg,face,area,now,true,ui))
            using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
            using (var g=Graphics.FromImage(preview)) {
                g.Clear(Color.FromArgb(239,242,251));
                g.DrawImageUnscaled(bitmap,32,24);
                preview.Save(Path.Combine(dir,mini?"orb-task-small.png":"orb-tasks.png"),ImageFormat.Png);
            }
            face.Location=Point.Empty;
            ui.hovering=false;
            using (var normal=OrbArt.Paint(s,cfg,face,Rectangle.Empty,now,true,ui)) {
                ui.hovering=true;
                using (var exact=OrbArt.Paint(s,cfg,face,Rectangle.Empty,now,true,ui)) {
                    int pixels=0;
                    for (int y=0;y<face.Height;y++) for (int x=0;x<face.Width;x++)
                        if (normal.GetPixel(x,y)!=exact.GetPixel(x,y)) pixels++;
                    Check(pixels>100,"hover reveals live meter digits");
                    exact.Save(Path.Combine(dir,mini?"orb-task-strip.png":"orb-task-hover.png"),ImageFormat.Png);
                }
            }
            ui.hovering=false;
            s.meterChange=12000;
            Check(ui.ChangeLabel(s,cfg,now)=="13:58 +12K" &&
                  ui.ChangeLabel(s,new Options {chart=1,follow=true},now)=="13:58 +12K" &&
                  ui.ChangeLabel(s,new Options {follow=false},now)==null &&
                  ui.ChangeLabel(s,new Options {showChange=false},now)==null &&
                  ui.ChangeLabel(s,cfg,now+30)==null,"running task delta and duration");
            using (var shown=OrbArt.Paint(s,cfg,face,Rectangle.Empty,now,true,ui))
                shown.Save(Path.Combine(dir,mini?"orb-task-delta-strip.png":"orb-task-delta.png"),ImageFormat.Png);
            s.meterChange=null;
        }
        VerifyComparison(dir,now,s,live,previous);
        ui.taskStart=prior;
        Check(ui.Task(s)==null,"no stale detail while changing pages");
        s.meterDetail=previous;
        s.meterStart=now*1000;
        s.meterStarts=new[]{s.meterStart,current,prior,oldest};
        ui.Observe(s);
        Check(ui.Task(s)==previous && ui.TaskIndex==2 &&
              ui.TaskTarget(CardAction.NewerTask)==current,"selection is stable on insert");
        s.meterStarts=new[]{s.meterStart,current};
        ui.Observe(s);
        Check(!ui.Historical && ui.Task(s)==null && !ui.taskReady,"eviction drops prior detail");
        foreach (var state in new[]{new Stats(),new Stats {meterIssue=true},new Stats {failed=true,meterStart=1},
                                   new Stats {meterStart=1,meterStarts=new long[]{1},
                                              meterDetail=new MeterDetail {start=1,focused=true}}}) {
            ui.Observe(state);
            using (var bitmap=OrbArt.Paint(state,cfg,disc,card,now,true,ui))
                Check(ui.TaskTarget(CardAction.OlderTask)<0,"empty, unavailable or unresolved measurement");
        }
    }

    static void VerifyChecks(string dir, long now, Rectangle disc, Rectangle card) {
        var ui=new CardState {checks=true,tab=CardAction.Trends};
        var cfg=new Options();
        var s=new Stats {updated=(now-150)*1000,today=2249900000,month=12449900000,net=1340000000,
                         refreshSeconds=30,shortUsed=36,weekUsed=58,dayDetail=new DayDetail {last=(now-8)*1000}};
        ui.Observe(s);
        Check(ui.LastCheck.change==null && ui.ChangeLabel(s,cfg,now-150)==null,"no first-snapshot spike");
        foreach(int amount in new []{34000,0,66000,0}) {
            s.updated+=30000;
            s.today+=amount;
            ui.Observe(s);
        }
        Check(ui.LastCheck.today==2250000000L && ui.history.Count==5,"64-bit rolling baseline");
        s.busy=true;
        s.updated+=30000;
        s.today+=12000;
        s.net+=2000;
        s.month+=45000;
        ui.Observe(s);
        Check(ui.LastCheck.today==2250000000L,"skip intermediate commits");
        s.busy=false;
        ui.Observe(s);
        ui.Observe(s);
        Check(ui.LastCheck.Difference=="+12,000" && ui.history.Count==5 && ui.history[4].change==34000,
              "exact difference, bounded history, one row per completed scan");
        Check(ui.ChangeLabel(s,cfg,now)=="今日 +12K" && ui.ChangeLabel(s,cfg,now+30)==null &&
              ui.ChangeLabel(s,new Options {showChange=false},now)==null,"transient change with opt-out");
        Check(ui.ChangeLabel(s,new Options {metric=1},now)=="去缓存 +2K" &&
              ui.ChangeLabel(s,new Options {metric=2},now)=="本月 +45K","delta follows the face");
        Check(ui.ChangeLabel(s,new Options {metric=3},now)==null &&
              ui.ChangeLabel(s,new Options {chart=1},now)==null,"leave other labels intact");
        s.meterStart=(now-5)*1000;
        Check(ui.ChangeLabel(s,cfg,now)==null,"timer has priority");
        s.meterStart=0;
        foreach (bool strip in new[]{false,true}) {
            ui.compact=strip;
            var area=new Rectangle(0,0,card.Width,ui.Height*2);
            var face=new Rectangle(disc.X,(area.Height-(strip?100:240))/2,240,strip?100:240);
            Check(ui.Hit(new Point(65,36))==CardAction.Checks && ui.Hit(new Point(88,62))==CardAction.None &&
                  ui.Bucket(new Point(70,148))<0,"inspection covers prior controls");
            Check(ui.Hit(new Point(241,90))==CardAction.Reread && ui.Hit(new Point(230,61))==CardAction.Interval,
                  "compact and detailed recovery controls");
            ui.intervals=true;
            Check(ui.Hit(new Point(241,90))==CardAction.Seconds30 && ui.Hit(new Point(225,128))==CardAction.Manual,
                  "interval choices replace recovery controls");
            if (strip) {
                using (var preview=OrbArt.Paint(s,cfg,face,area,now,true,ui))
                    preview.Save(Path.Combine(dir,"orb-interval.png"),ImageFormat.Png);
            }
            ui.savingInterval=true;
            ui.Observe(new Stats {intervalReply="write"});
            Check(ui.intervals && !ui.savingInterval && ui.intervalError!=null,"failed setting is retryable");
            ui.Observe(new Stats {intervalReply="ok"});
            Check(!ui.intervals && ui.intervalError==null,"success returns to check history");
            using (var bitmap=OrbArt.Paint(s,cfg,face,area,now,true,ui))
            using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
            using (var g=Graphics.FromImage(preview)) {
                g.Clear(Color.FromArgb(239,242,251));
                g.DrawImageUnscaled(bitmap,32,24);
                preview.Save(Path.Combine(dir,strip?"orb-checks-small.png":"orb-checks.png"),ImageFormat.Png);
            }
            // Both shapes must visibly change even if the center rounds to the same text.
            foreach(bool cn in new[]{false,true}) {
                s.unit=cn?"cn":"compact";
                Check(OrbArt.Compact(s.today,cn)==OrbArt.Compact(ui.history[1].today,cn),"rounded total");
                var r=new Rectangle(0,0,120,strip?50:120);
                using(var normal=OrbArt.Paint(s,cfg,r,Rectangle.Empty,now+30,true,ui))
                using(var changed=OrbArt.Paint(s,cfg,r,Rectangle.Empty,now,true,ui)) {
                    int pixels=0;
                    for(int y=0;y<r.Height;y++) for(int x=0;x<r.Width;x++)
                        if(normal.GetPixel(x,y)!=changed.GetPixel(x,y)) pixels++;
                    Check(pixels>100,"visible change at billions");
                }
            }
            s.unit="compact";
        }
        s.updated+=30000;
        ui.requested=true;
        ui.Observe(s);
        Check(ui.StatusLine(s,now+30)=="已查 · 无变化" && !ui.Confirmed(now+36),"manual completion, no change");
        s.updated+=30000;
        s.today-=120;
        s.failed=true;
        ui.Observe(s);
        Check(ui.LastCheck.change==0 && ui.ChangeLabel(s,cfg,now+60)==null,"failure preserves last good total");
        s.failed=false;
        ui.Observe(s);
        Check(ui.LastCheck.Difference=="-120" && ui.ChangeLabel(s,cfg,now+60)==null,"correction without spike");
        s.updated+=86400000;
        s.today=11;
        ui.Observe(s);
        Check(ui.LastCheck.change==null && ui.history.Count==1,"fresh baseline across midnight");
        s.updated-=30000;
        s.today=45;
        ui.Observe(s);
        Check(ui.LastCheck.change==null,"reset on clock rollback");
        var progress=new Stats {busy=true,scanStarted=now*1000};
        Check(progress.ScanAge(now+9)==null && ui.StatusLine(progress,now+10)=="扫描中 10 秒" &&
              progress.ScanAge(now+125)=="扫描中 2分5秒","long scan feedback even with no new data");
        progress.busy=false;
        progress.failed=progress.startFailed=true;
        Check(progress.ScanAge(now+155)==null && ui.StatusLine(progress,now+155)=="检查未启动 · 请重试",
              "distinguish unavailable worker from long scan");
    }

    static int Verify() {
        string dir = Path.GetFullPath("tests/output");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir,"orb-fixture.json");
        File.WriteAllText(file,"{");
        Check(Options.Load(file).pinned,"bad preference fallback");
        var options = new Options { x=-420, y=66, metric=2, size=0, pinned=false };
        Check(options.Save(file),"save");
        options = Options.Load(file);
        Check(options.x==-420 && options.y==66 && options.metric==2 && options.size==0 && !options.pinned,"read");
        File.WriteAllText(file,"{\"size\":100,\"metric\":-1,\"zoom\":9,\"chart\":5,\"chartMeasure\":3}");
        Check(Options.Load(file).size==1 && Options.Load(file).CardScale==1 && Options.Load(file).chart==-1 &&
              Options.Load(file).chartMeasure==0,"bad size, zoom, range or measure");
        for (int i=0;i<4;i++) {
            File.WriteAllText(file,"{\"chart\":"+i+"}");
            var prior=Options.Load(file);
            Check(prior.chart==i && !prior.chartRate && prior.chartMeasure==0 &&
                  UsageWindow.Minutes[prior.chart]==new [] {5,15,60,300}[i],"preserve all legacy ranges");
        }
        File.WriteAllText(file,"{\"size\":2,\"metric\":1,\"pinned\":false,\"x\":42,\"y\":120}");
        var old=Options.Load(file);
        Check(!old.Strip && !old.remaining && old.follow && old.showChange && old.exactOnHover && old.Alpha(false)==255 && old.metric==1 &&
              old.size==2 && old.x==42 && !old.pinned && old.CardScale==1 && old.chart==-1,"upgrade 1.7 preferences");
        // Invoke menu commands on a hidden form. No system input or window switching.
        string fixture=Directory.CreateDirectory(Path.Combine(dir,"orb-"+Guid.NewGuid().ToString("N"))).FullName;
        using (var form = new OrbForm(true,fixture)) {
            Check(!form.Visible && form.TopMost && !form.ShowInTaskbar,"hidden tool window");
            form.PopulateMenu();
            var items = form.ContextMenuStrip.Items;
            ((ToolStripMenuItem)items[3]).DropDownItems[2].PerformClick();
            ((ToolStripMenuItem)items[4]).DropDownItems[0].PerformClick();
            items[5].PerformClick();
            form.PopulateMenu();
            Check(((ToolStripMenuItem)((ToolStripMenuItem)items[3]).DropDownItems[2]).Checked,"menu selection");
            Check(!form.TopMost && !form.Visible,"unpin");
            var saved=Options.Load(Path.Combine(fixture,"orb.json"));
            Check(saved.metric==2 && saved.size==0 && !saved.pinned,"menu persistence");
            ((ToolStripMenuItem)items[3]).DropDownItems[4].PerformClick();
            ((ToolStripMenuItem)items[6]).DropDownItems[2].PerformClick();
            ((ToolStripMenuItem)items[7]).DropDownItems[2].PerformClick();
            ((ToolStripMenuItem)items[8]).DropDownItems[1].PerformClick();
            saved=Options.Load(Path.Combine(fixture,"orb.json"));
            Check(saved.metric==4 && saved.Strip && saved.remaining && saved.Alpha(false)==128 &&
                  saved.Alpha(true)==255,"saved shape, recent metric, opacity and quota mode");
            ((ToolStripMenuItem)items[9]).DropDownItems[2].PerformClick();
            var large=Options.Load(Path.Combine(fixture,"orb.json"));
            Check(large.CardScale==1.30f && large.Footprint(1)==saved.Footprint(1),"independent panel zoom");
            ((ToolStripMenuItem)items[10]).DropDownItems[1].PerformClick();
            Check(Options.Load(Path.Combine(fixture,"orb.json")).chart==4 && form.CurrentRange==4,"select one minute from menu");
            ((ToolStripMenuItem)items[10]).DropDownItems[2].PerformClick();
            Check(Options.Load(Path.Combine(fixture,"orb.json")).chart==0 && form.CurrentRange==0,"select five minutes from menu");
            ((ToolStripMenuItem)items[3]).DropDownItems[1].PerformClick();
            var reset=Options.Load(Path.Combine(fixture,"orb.json"));
            Check(reset.metric==1 && reset.chart==-1,"choose center metric to exit chart");
            foreach (ToolStripItem item in items)
                if (item.Text=="累计和计量显示增量") item.PerformClick();
            Check(!Options.Load(Path.Combine(fixture,"orb.json")).showChange,"remember change indicator setting");
            foreach (ToolStripItem item in items)
                if (item.Text=="悬停查看精确用量") item.PerformClick();
            Check(!Options.Load(Path.Combine(fixture,"orb.json")).exactOnHover,"remember hover opt-out");
        }
        string dock=Directory.CreateDirectory(Path.Combine(fixture,"dock")).FullName;
        var mini=Directory.CreateDirectory(Path.Combine(fixture,"mini")).FullName;
        string miniFile=Path.Combine(mini,"orb.json");
        using (var form=new OrbForm(true,mini)) {
            form.Apply(new Stats {today=400,updated=123456000,shortUsed=28,weekUsed=62});
            form.TogglePanel();
            var full=NativeBounds(form);
            form.Command(CardAction.Quotas);
            form.Command(CardAction.WeekQuota);
            Check(Options.Load(miniFile).metric==6,"select week on quota tab");
            form.Command(CardAction.Checks);
            form.Command(CardAction.Overview);
            form.Command(CardAction.ShortQuota);
            Check(form.PanelState.checks && form.CurrentTab==CardAction.Quotas &&
                  NativeBounds(form)==full && Options.Load(miniFile).metric==6,"no click through the check history");
            form.Command(CardAction.Compact);
            Check(form.PanelState.checks && form.CompactPanel,"keep inspection while changing height");
            form.Command(CardAction.Checks);
            Check(!form.PanelState.checks && form.CurrentTab==CardAction.Quotas,"return to previous tab");
            form.Command(CardAction.Compact);
            Check(NativeBounds(form)==full,"inspection retains placement");
            form.Command(CardAction.Compact);
            var small=NativeBounds(form);
            Check(!form.Visible && form.CompactPanel && small.Height<full.Height,"shorter native compact panel");
            form.Command(CardAction.Month);
            Check(Options.Load(miniFile).metric==6,"hidden controls do nothing");
            form.Command(CardAction.ShortQuota);
            Check(Options.Load(miniFile).metric==5,"short quota from compact panel");
            form.Command(CardAction.RecentFive);
            Check(Options.Load(miniFile).metric==3,"five minutes from compact panel");
            form.Command(CardAction.Compact);
            Check(!form.CompactPanel && form.CurrentTab==CardAction.Quotas && NativeBounds(form)==full,
                  "restore previous detailed tab in place");
            form.Command(CardAction.Overview);
            form.Command(CardAction.WeekQuota);
            form.PopulateMenu();
            foreach (ToolStripItem item in form.ContextMenuStrip.Items)
                if (item.Text=="切换为精简小窗") item.PerformClick();
            form.PointerLeft();
            Check(form.CompactPanel && NativeBounds(form)==small && Options.Load(miniFile).metric==6,
                  "menu and overview choices persist without changing ball position");
            form.Command(CardAction.Collapse);
            Check(NativeBounds(form).Width==NativeBounds(form).Height,"collapse compact");
            form.Close();
        }
        using (var form=new OrbForm(true,mini)) {
            form.Apply(new Stats {today=1200,updated=234567000});
            form.TogglePanel();
            Check(form.CompactPanel && Options.Load(miniFile).metric==6,"restore compact preference and quota");
            form.Command(CardAction.Responses);
            Check(form.CurrentTab==CardAction.Responses && !form.CompactPanel,"compact shortcut");
            var state=form.PanelState;
            var first=new ResponseUsage {at=123450000,total=120,fresh=35,output=10,cached=75};
            var second=new ResponseUsage {at=123451000,total=105,fresh=50,output=5,cached=50};
            var third=new ResponseUsage {at=123452000,total=100,fresh=60,output=15,cached=25};
            Check(state.Hit(new Point(80,269))==CardAction.None,"no empty row action");
            form.Apply(new Stats {today=1200,updated=234568000,latest=new[]{second,first}});
            Check(state.Hit(new Point(80,269))==CardAction.PriorOne && state.Hit(new Point(80,289))==CardAction.None,
                  "only populated rows can be clicked");
            form.Command(CardAction.PriorOne);
            var copy=new ResponseUsage {at=first.at,total=120,fresh=35,output=10,cached=75};
            Check(state.ReviewIndex==1 && state.Hit(new Point(201,104))==CardAction.ResumeLatest,
                  "preview prior response without changing face");
            form.Apply(new Stats {today=1300,updated=234569000,latest=new[]{third,second,copy}});
            Check(state.ReviewIndex==2 && state.review.total==120 && !first.Matches(state.Prior(CardAction.PriorOne)) &&
                  Options.Load(miniFile).metric==6,"retain same usage across refresh, reject shifted row");
            form.Command(CardAction.ResumeLatest);
            Check(state.review==null && state.Hit(new Point(201,104))==CardAction.ShowLatest,
                  "return to latest restores button");
            form.Command(CardAction.PriorTwo);
            form.Apply(new Stats {today=1300,updated=234570000,latest=new[]{third,second}});
            Check(state.review==null,"resume when record leaves recent list");
            form.Command(CardAction.ShowLatest);
            var latestOptions=Options.Load(miniFile);
            Check(latestOptions.ShowingLatest(new Stats()) && !latestOptions.ShowingLatest(new Stats {meterStart=10}),
                  "latest face yields to active timer");
            form.Command(CardAction.Collapse);
            form.TogglePanel();
            Check(form.CurrentTab==CardAction.Responses,"retain recent tab on reopen");
            form.Command(CardAction.ShowLatest);
            Check(Options.Load(miniFile).metric==0,"restore daily total from latest face");
            form.Close();
        }
        using (var form = new OrbForm(true,dock)) {
            form.Apply(new Stats {today=123,updated=123456000,windows=ExampleWindows()});
            var area=Screen.FromHandle(form.Handle).WorkingArea;
            Check(form.Width==form.Height && !form.Visible,"native disc");
            var closed=NativeBounds(form);
            form.PointerEntered();
            Check(form.PanelState.hovering && NativeBounds(form)==closed,"peek leaves the closed orb anchored");
            form.PointerLeft();
            Check(!form.PanelState.hovering && NativeBounds(form)==closed,"restore closed face on leave");
            form.BeginMove(closed.Location,true);
            form.EndMove();
            var open=NativeBounds(form);
            Check(open.Height>closed.Height && !form.Visible && form.CurrentTab==CardAction.Overview,"left click opens the native panel");
            form.PointerLeft();
            Check(NativeBounds(form)==open,"panel stays open when pointer leaves");
            string prefs=Path.Combine(dock,"orb.json");
            for (int metric=0;metric<5;metric++) {
                form.Command(CardAction.Today+metric);
                Check(Options.Load(prefs).metric==metric && NativeBounds(form)==open,"set face from overview");
            }
            form.Command(CardAction.Trends);
            for (int i=0;i<4;i++) {
                form.Command(CardAction.Five+i);
                Check(form.CurrentRange==i && NativeBounds(form)==open,"change span in place");
                form.Command(CardAction.ShowChart);
                Check(Options.Load(prefs).chart==i && Options.Load(prefs).metric==4,"preserve original metric");
            }
            form.Command(CardAction.Five);
            Check(Options.Load(prefs).chart==3,"browse independently of pinned span");
            form.Command(CardAction.FiveHours);
            form.Command(CardAction.ShowChart);
            Check(Options.Load(prefs).chart==-1 && Options.Load(prefs).metric==4,"restore preference");
            form.Command(CardAction.ShowChart);
            form.TogglePanel();
            form.TogglePanel();
            Check(form.CurrentTab==CardAction.Trends && form.CurrentRange==3 && NativeBounds(form)==open,"trend remembered on reopen");
            form.Command(CardAction.Details);
            form.Command(CardAction.Today);
            form.Command(CardAction.ShowChart);
            Check(Options.Load(prefs).chart==3,"inactive tab ignores metric and chart actions");
            Check(NativeBounds(form)==open && form.CurrentTab==CardAction.Details,"switch details without leaving");
            form.Command(CardAction.Quotas);
            form.Command(CardAction.FlipQuota);
            Check(form.CurrentTab==CardAction.Quotas && NativeBounds(form)==open &&
                  Options.Load(Path.Combine(dock,"orb.json")).remaining,"quota mode from card persists");
            form.PopulateMenu();
            var menu=(ToolStripMenuItem)form.ContextMenuStrip.Items[8];
            Check(((ToolStripMenuItem)menu.DropDownItems[1]).Checked,"quota mode reflected in context menu");
            var zoomMenu=(ToolStripMenuItem)form.ContextMenuStrip.Items[9];
            zoomMenu.DropDownItems[2].PerformClick();
            var enlarged=NativeBounds(form);
            Check(enlarged.Height>=open.Height && area.Contains(enlarged) && enlarged.Contains(closed),
                  "zoom fits available work area and keeps orb anchor");
            zoomMenu.DropDownItems[0].PerformClick();
            Check(NativeBounds(form)==open && form.CurrentTab==CardAction.Quotas,"zoom round trip preserves panel");
            form.Apply(new Stats {today=234,updated=234567000,month=567,budget=500,weekUsed=92});
            Check(form.CurrentTab==CardAction.Quotas && NativeBounds(form)==open,"refresh preserves quota view");
            form.BeginMove(open.Location,false);
            form.EndMove();
            Check(NativeBounds(form)==open,"header click leaves panel open");
            form.BeginMove(closed.Location,true);
            form.EndMove();
            Check(NativeBounds(form)==closed,"second left click collapses without moving orb");
            int y=area.Top+area.Height/3;
            for (int i=0;i<100;i++) form.MoveFace(new Point(area.Left+i*2,y),area);
            form.MoveFace(new Point(area.Right-form.Width-4,y),area);
            Check(NativeBounds(form)==form.Bounds && form.Right==area.Right-4,"free movement before release");
            form.FinishMove();
            Check(NativeBounds(form)==form.Bounds,"managed bounds match native after docking");
            Check(!form.Visible && form.Right==area.Right && form.Height<form.Width/2,"native right strip");
            var strip=NativeBounds(form);
            form.BeginMove(strip.Location,true);
            form.EndMove();
            var visibleCard=NativeBounds(form);
            Check(visibleCard.Height>strip.Height && visibleCard.Right==area.Right &&
                  form.CurrentTab==CardAction.Quotas,"strip reopens inward on last tab");
            form.Command(CardAction.Overview);
            Check(form.CurrentTab==CardAction.Overview && NativeBounds(form)==visibleCard,"return to trend");
            var header=new Point(visibleCard.Left+50,visibleCard.Top+25);
            form.BeginMove(header,false);
            form.ContinueMove(new Point(header.X,header.Y+17));
            form.EndMove();
            Check(NativeBounds(form).Height==visibleCard.Height,"drag header without collapse");
            form.Command(CardAction.Collapse);
            Check(!form.IsDisposed && form.Height==strip.Height && form.Top==strip.Top+17,"collapse after drag");
            Check(Options.Load(Path.Combine(dock,"orb.json")).edge==1,"edge saved");
            form.MoveFace(new Point(area.Left+area.Width/3,y),area);
            Check(NativeBounds(form)==form.Bounds && form.Height<form.Width/2,"strip stable while moving");
            form.FinishMove();
            Check(form.Width==form.Height && !form.Visible,"native undock");
            form.MoveFace(new Point(area.Left+2,y),area);
            form.FinishMove();
            Check(form.Left==area.Left && form.Height<form.Width/2 && form.Bounds==NativeBounds(form),"native left strip");
            form.Close();
        }
        using (var form = new OrbForm(true,dock)) {
            form.Apply(new Stats {today=1,updated=123456000});
            Check(form.CurrentRange==3,"restart remembers pinned range");
            Check(form.Height<form.Width/2 && !form.Visible,"native restart stays docked");
            form.TogglePanel();
            form.PopulateMenu();
            var first=form.ContextMenuStrip.Items[0];
            Check(first.Text=="返回主界面" && !form.IsDisposed,"right-click return menu");
            first.PerformClick();
            Check(form.IsDisposed,"only menu return closes the hidden orb");
        }
        Check(OrbArt.Compact(0,false)=="0" && OrbArt.Compact(12345678,false)=="12.3M","compact");
        Check(OrbArt.Compact(999999,false)=="1M" && OrbArt.Compact(210000000,true)=="2.1亿","units");
        var drag = new DragGesture(new Point(720,160),new Point(680,120),120);
        Check(drag.Move(new Point(722,157))==new Point(680,120) && !drag.Moved,"click tolerance");
        Check(drag.Move(new Point(695,140))==new Point(655,100) && drag.Moved,"drag displacement");
        Check(drag.Move(new Point(720,160))==new Point(680,120) && drag.Moved,"drag back stays a drag");
        var portrait = Placement.At(new Point(240,400),new Size(120,120),1,new Rectangle(0,0,600,1000),true);
        Check(!portrait.card.IsEmpty && portrait.card.Top==portrait.disc.Bottom,"portrait monitor");
        var work = new Rectangle(-1920,-400,1920,1000);
        var ui=new CardState();
        Check(ui.Hit(new Point(220,96))==CardAction.RecentFive && ui.Hit(new Point(140,27))==CardAction.None,
              "overview five minute shortcut and clear drag area");
        Check(ui.Hit(new Point(60,118))==CardAction.RecentHour && ui.Hit(new Point(220,118))==CardAction.RecentFive,
              "hour amount on left, five minutes on right");
        Check(ui.Hit(new Point(200,199))==CardAction.Today && ui.Hit(new Point(200,220))==CardAction.Net &&
              ui.Hit(new Point(200,241))==CardAction.Month,"overview daily, net, monthly order");
        ui.tab=CardAction.Details;
        Check(ui.Hit(new Point(220,96))==CardAction.None,"no controls over daily detail");
        ui.tab=CardAction.Trends;
        for (int j=0;j<5;j++) {
            ui.range=j;
            int count=UsageWindow.Counts[j];
            for (int n=0;n<count;n++) {
                int x=CardState.Chart.Left+(2*n+1)*CardState.Chart.Width/(count*2);
                Check(ui.Bucket(new Point(x,CardState.Chart.Top+CardState.ContentOffset))==n,"variable chart selection");
            }
            Check(ui.Bucket(new Point(CardState.Chart.Right,190))==-1,"outside chart");
        }
        Check(CardState.CanDrag(new Point(140,27),CardAction.None) &&
              !CardState.CanDrag(new Point(150,87),CardAction.None),"header drag region");
        ui.tab=CardAction.Quotas;
        Check(ui.Bucket(new Point(100,138))==-1,"no trend highlight in quotas");
        Check(ui.Hit(new Point(80,132))==CardAction.ShortQuota && ui.Hit(new Point(260,206))==CardAction.WeekQuota,
              "quota tab click areas");
        var smallUi=new CardState {compact=true,tab=CardAction.Trends};
        ui.Observe(new Stats {latest=new[]{new ResponseUsage(),new ResponseUsage {at=4},new ResponseUsage {at=3},
                                          new ResponseUsage {at=2},new ResponseUsage {at=1}}});
        Check(smallUi.Bucket(new Point(60,180))==-1 && smallUi.Hit(new Point(160,112))==CardAction.Responses &&
              smallUi.Hit(new Point(160,124))==CardAction.None,
              "no full-size actions behind compact view");
        foreach (var p in new [] {new Point(-2000,-500),new Point(-100,600),new Point(-900,0)})
        foreach (float scale in new [] {1f,1.25f,1.5f,2f})
        foreach (int zoom in new [] {0,1,2})
        foreach (int shape in new [] {1,2}) {
            var setting=new Options {shape=shape,zoom=zoom};
            Size size=setting.Footprint(scale);
            var a=Placement.At(p,size,scale,work,false);
            var b=Placement.At(p,size,scale*setting.CardScale,work,true);
            var c=Placement.At(p,size,scale*setting.CardScale,work,true,smallUi.Height);
            foreach (var action in new [] {CardAction.Compact,CardAction.Refresh,CardAction.Collapse,
                     CardAction.Meter,CardAction.Today,CardAction.RecentFive,CardAction.ShortQuota,CardAction.WeekQuota,
                     CardAction.Responses,CardAction.Checks,CardAction.Tasks}) {
                var rect=smallUi.Bounds(action);
                var point=new Point(c.card.Left+(rect.Left+rect.Width/2)*c.card.Width/OrbArt.CardW,
                                    c.card.Top+(rect.Top+rect.Height/2)*c.card.Height/smallUi.Height);
                Check(smallUi.Hit(smallUi.Local(c.card,point))==action,"scaled compact hit test");
            }
            c.card.Offset(c.origin);
            c.disc.Offset(c.origin);
            Check(c.disc.Location==a.origin && work.Contains(c.card) && !c.disc.IntersectsWith(c.card),
                  "compact placement anchored and visible");
            Check(a.card.IsEmpty && !b.card.IsEmpty,"hover");
            for (int i=1;i<CardState.Buttons.Length;i++) {
                ui.checks=i>=(int)CardAction.Reread && i<=(int)CardAction.Manual;
                ui.intervals=i>=(int)CardAction.Seconds5 && i<=(int)CardAction.Manual;
                ui.tasks=ui.taskReady=i>=(int)CardAction.OlderTask && i<=(int)CardAction.ComparePace;
                ui.starts=new long[]{3000,2000,1000};
                ui.taskStart=ui.tasks?2000:0;
                ui.compareStart=i>=(int)CardAction.SwapTasks && i<=(int)CardAction.ComparePace ? 1000 : 0;
                ui.review=i==(int)CardAction.ResumeLatest ? ui.Prior(CardAction.PriorOne) : null;
                ui.tab=i==(int)CardAction.ShowLatest || (i>=(int)CardAction.PriorOne && i<=(int)CardAction.ResumeLatest) ? CardAction.Responses :
                       i==(int)CardAction.FlipQuota ? CardAction.Quotas : i>=(int)CardAction.Today ?
                       CardAction.Overview : i>=(int)CardAction.Five ? CardAction.Trends : CardAction.Details;
                var r=CardState.Buttons[i];
                var center=new Point(b.card.Left+(r.Left+r.Width/2)*b.card.Width/OrbArt.CardW,
                                     b.card.Top+(r.Top+r.Height/2)*b.card.Height/OrbArt.CardH);
                var local=ui.Local(b.card,center);
                Check(ui.Hit(local)==(CardAction)i && !CardState.CanDrag(local,ui.Hit(local)),
                      "scaled card control "+(CardAction)i+" on "+ui.tab+" hit "+ui.Hit(local));
            }
            Check(ui.Hit(ui.Local(b.card,b.disc.Location))==CardAction.None,"face is separate");
            b.disc.Offset(b.origin);
            b.card.Offset(b.origin);
            Check(b.disc.Location==a.origin && work.Contains(b.disc) && work.Contains(b.card),"fixed anchor");
            Check(!b.disc.IntersectsWith(b.card),"layout");
            Check(Placement.Edge(new Point(work.Left+12,0),work,size.Width,scale)==-1,"left snap");
            Check(Placement.Edge(new Point(work.Right-size.Width-12,0),work,size.Width,scale)==1,"right snap");
            Check(Placement.Edge(new Point(-910,0),work,size.Width,scale)==0,"free");
        }
        var s = new JavaScriptSerializer().Deserialize<Stats>(
            "{\"today\":12482568,\"net\":2134085,\"month\":297312536,\"unit\":\"compact\","+
            "\"hit\":87.41,\"shortUsed\":36,\"weekUsed\":58,\"budget\":400000000}");
        long now = new DateTimeOffset(new DateTime(2026,12,28,14,26,8,DateTimeKind.Local)).ToUnixTimeSeconds();
        s.updated=now*1000;
        s.limitAt=(now-120)*1000;
        s.shortReset=now+9920;
        s.weekReset=now+164400;
        s.windows=ExampleWindows();
        Check(s.Amount(3)==22340 && s.Amount(4)==259026 && s.Amount(0)==12482568,"rolling metrics");
        var empty=new Stats {updated=1,windows=ExampleWindows()};
        empty.windows[2].bars=new long[12];
        Check(new Stats().Amount(3)==null && empty.Amount(4)==0,"unknown vs zero");
        empty.windows[2].bars=new long[11];
        Check(empty.Window(2)==null && empty.Amount(4)==null,"invalid bar count");
        Check(s.Window(1).Total()==97068 && s.Window(1).Change()=="增加 296.5%" &&
              s.Window(0).Change()=="减少 31.7%","rolling comparison");
        Check(s.Window(0).Interval(8)=="1分钟 至 30秒前" && s.Window(3).Interval(14)=="最近 20分钟" &&
              s.Window(3).Interval(0)=="5小时 至 4小时40分前","relative bar labels");
        Check(s.Window(1).Average()=="6,471.2" &&
              new UsageWindow {minutes=300,bars=new long[]{1}}.Average()=="<0.01","full-window rates including idle time");
        var baseline=new UsageWindow {minutes=5,bars=new long[10]};
        Check(baseline.Change()=="持平","zero to zero");
        baseline.bars[0]=123;
        Check(baseline.Change()=="上段无用量","no misleading percent when previous is zero");
        Check(OrbArt.PercentShown(36,true)==64 && OrbArt.PercentShown(103,true)==0 &&
              OrbArt.PercentShown(null,true)==null,"remaining");
        Check(OrbArt.Percent(99.99)==">99.9%" && OrbArt.Percent(0.01)=="<0.1%" &&
              OrbArt.Percent(100.02)==">100%" && OrbArt.Percent(100)=="100%","accurate rounding near limits");
        Check(OrbArt.Reset(now+61,now).Contains("2分后") && OrbArt.Reset(now,now)=="等待新快照","countdown");
        Check(s.Quota(false,now)==36 && s.Quota(true,now)==58,"IPC data");
        Check(s.Quota(false,s.shortReset)==null && s.Quota(true,s.weekReset+1)==null,"expired");
        var both=new Rings(s,now);
        Check(both.Dual && both.outer==36 && both.inner==58 && both.Primary==58 && both.showWeek,"dual and priority");
        var weekly=new Rings(s,s.shortReset);
        Check(!weekly.Dual && weekly.outerWeek && weekly.Primary==58,"weekly fallback");
        var hit=new Rings(s,s.weekReset);
        Check(!hit.hasQuota && !hit.Dual && hit.outer==s.hit,"expired quotas use cache ratio");
        Check(!new Rings(new Stats(),now).Primary.HasValue,"missing data does not show zero");
        var zero=new Rings(new Stats {shortUsed=0,weekUsed=0},now);
        Check(zero.Dual && zero.hasQuota && !zero.showWeek && zero.Primary==0,"valid zero with stable tie");
        var danger=new Rings(new Stats {shortUsed=91,weekUsed=85},now);
        Check(danger.Primary==91 && !danger.showWeek && OrbArt.PercentShown(danger.Primary,true)==9,"short window tighter");
        var limit=new Stats {month=105,budget=100,updated=1};
        Check(limit.BudgetUsed==105 && limit.BudgetBalance=="超出 5","over budget");
        limit.month=100;
        Check(limit.BudgetUsed==100 && limit.BudgetBalance=="预算已用完","exact budget");
        limit.failed=true;
        Check(!limit.BudgetUsed.HasValue && limit.BudgetBalance=="等待完整数据","incomplete data");
        Check(new Stats().BudgetBalance=="未设置预算" && new Stats {budget=100}.BudgetUsed==null,"no budget or no data");
        Check(s.BudgetBalance=="剩余 102,687,464","month balance");
        var card=new Rectangle(0,0,OrbArt.CardW*2,OrbArt.CardH*2);
        var disc=new Rectangle(card.Right,card.Height/2-OrbArt.Side,OrbArt.Side*2,OrbArt.Side*2);
        VerifyTrendModes(dir,now,s,fixture);
        VerifyChecks(dir,now,disc,card);
        VerifyTasks(dir,now,disc,card);
        ui.tab=CardAction.Overview;
        for (int i=0;i<12;i++) Check(ui.Bucket(new Point(34+i*21,100+CardState.ContentOffset))==i,"hover bar");
        Check(ui.Bucket(new Point(277,140))==-1 && ui.Bucket(new Point(26,129))==-1,"outside chart");
        Check(!s.Running && s.TimerCommand()=="timer:start:0","start");
        s.meterStart=(now-838)*1000;
        s.meterTotal=86174;
        Check(s.Running && s.Elapsed(now)=="13:58" && s.TimerCommand()=="timer:stop:"+s.meterStart,"live duration");
        s.dayDetail=new DayDetail {fresh=1480165,cached=10348483,output=653920,reasoning=163240,
                                   count=186,sessions=14,peak=342115,last=(now-17)*1000};
        s.hit=100.0*s.dayDetail.cached/(s.dayDetail.fresh+s.dayDetail.cached);
        var interactive=new CardState {bar=5};
        using (var bitmap=OrbArt.Paint(s,new Options(),disc,card,now,true,interactive))
        using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
        using (var g=Graphics.FromImage(preview)) {
            // The left edge here abuts the card's antialiased shadow.
            Check(bitmap.GetPixel(disc.Right-1,disc.Top).A==0 && bitmap.GetPixel(disc.Left+120,disc.Top+120).A==255,
                "per-pixel transparency");
            var outer=bitmap.GetPixel(disc.Left+220,disc.Top+120);
            var inner=bitmap.GetPixel(disc.Left+208,disc.Top+120);
            Check(outer.G>outer.R+90 && inner.B>inner.G+50,"two distinct painted quota arcs");
            g.Clear(Color.FromArgb(239,242,251));
            g.DrawImageUnscaled(bitmap,32,24);
            preview.Save(Path.Combine(dir,"orb.png"),ImageFormat.Png);
        }
        foreach (bool quotas in new [] {false,true})
        using (var bitmap=OrbArt.Paint(s,new Options {remaining=quotas},disc,card,now,true,
                                       new CardState {tab=quotas ? CardAction.Quotas : CardAction.Details}))
        using (var preview=new Bitmap(card.Width+48,card.Height+48))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            g.DrawImage(bitmap,new Rectangle(24,24,card.Width,card.Height),card,GraphicsUnit.Pixel);
            preview.Save(Path.Combine(dir,quotas?"orb-quota.png":"orb-detail.png"),ImageFormat.Png);
        }
        s.meterEnd=s.meterStart+3661000;
        Check(!s.Running && s.Elapsed(now)=="1:01:01","frozen duration");
        s.meterStart=0;
        s.meterEnd=0;
        s.meterTotal=null;
        Check(s.Status=="检查于 14:26:08" && s.LastUsage=="最近用量 14:25:51","check time vs last response");
        Check(new Stats {updated=1}.LastUsage=="今日暂无用量" &&
              new Stats {queued=true}.Status=="刷新已排队","empty and pending status");
        var miniCard=new Rectangle(0,0,OrbArt.CardW*2,OrbArt.SmallH*2);
        s.latest=new [] {
            new ResponseUsage {at=(now-17)*1000,total=22340,fresh=4620,cached=16384,output=1336},
            new ResponseUsage {at=(now-348)*1000,total=19048,fresh=3125,cached=15360,output=563},
            new ResponseUsage {at=(now-467)*1000,total=13680,fresh=2050,cached=10240,output=1390},
            new ResponseUsage {at=(now-671)*1000,total=42000,fresh=6168,cached=32768,output=3064},
            new ResponseUsage {at=(now-1440)*1000,total=7102,fresh=1136,cached=5120,output=846}
        };
        Check(s.Amount(Options.Latest)==22340 && s.Last.Age(now)=="17 秒前" &&
              s.Last.Age(now+43)=="1 分钟前" && new Stats().Amount(Options.Latest)==null,"exact latest vs absent");
        var stale=new Stats {refreshSeconds=30,updated=(now-71)*1000};
        Check(stale.Late(now) && !stale.Late(now-1),"late auto scan only after tolerance");
        stale.manual=true;
        Check(!stale.Late(now),"manual mode is never overdue");
        var recentUi=new CardState {tab=CardAction.Responses};
        recentUi.Observe(s);
        using (var bitmap=OrbArt.Paint(s,new Options {metric=Options.Latest},disc,card,now,true,recentUi))
        using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            g.DrawImageUnscaled(bitmap,32,24);
            preview.Save(Path.Combine(dir,"orb-recent.png"),ImageFormat.Png);
        }
        recentUi.review=s.latest[3];
        using (var bitmap=OrbArt.Paint(s,new Options {metric=Options.Latest},disc,card,now,true,recentUi))
        using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            g.DrawImageUnscaled(bitmap,32,24);
            preview.Save(Path.Combine(dir,"orb-review.png"),ImageFormat.Png);
        }
        using (var preview=new Bitmap(904,384))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            var sample=new Stats {today=2250012000,shortUsed=36,weekUsed=58,updated=now*1000};
            for (int i=0;i<3;i++) {
                if (i==0) sample.today=22340;
                if (i==1) sample.today=12482568;
                if (i==2) sample.today=2250012000;
                foreach (bool strip in new[]{false,true}) {
                    var box=new Rectangle(0,0,240,strip?100:240);
                    var hover=new CardState {hovering=true};
                    using(var normal=OrbArt.Paint(sample,new Options(),box,Rectangle.Empty,now,true))
                    using(var exact=OrbArt.Paint(sample,new Options(),box,Rectangle.Empty,now,true,hover))
                    using(var off=OrbArt.Paint(sample,new Options {exactOnHover=false},box,Rectangle.Empty,now,true,hover)) {
                        int changed=0;
                        for(int y=0;y<box.Height;y+=2) for(int x=0;x<box.Width;x+=2) {
                            Check(normal.GetPixel(x,y)==off.GetPixel(x,y),"hover preference");
                            if(normal.GetPixel(x,y)!=exact.GetPixel(x,y)) changed++;
                        }
                        Check(changed>100,"exact hover on both shapes");
                        g.DrawImageUnscaled(exact,41+i*291,strip?258:15);
                    }
                }
            }
            preview.Save(Path.Combine(dir,"orb-hover.png"),ImageFormat.Png);
        }
        using (var preview=new Bitmap(960,190))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            for(int i=0;i<4;i++) {
                var cfg=new Options {metric=Options.Latest,size=i==0?0:1,shape=i==0?1:2};
                var sample=i==2?new Stats {updated=now*1000}:i==3?
                    new Stats {updated=(now-90)*1000,refreshSeconds=30,latest=s.latest}:s;
                var size=cfg.Footprint(i==0?1.6f:1.9f);
                using (var bitmap=OrbArt.Paint(sample,cfg,new Rectangle(Point.Empty,size),Rectangle.Empty,now,true))
                    g.DrawImageUnscaled(bitmap,240*i+(240-size.Width)/2,(190-size.Height)/2);
            }
            preview.Save(Path.Combine(dir,"orb-latest-states.png"),ImageFormat.Png);
        }
        var miniDisc=new Rectangle(miniCard.Right,miniCard.Height/2-120,240,240);
        using (var bitmap=OrbArt.Paint(s,new Options {compact=true,metric=5,remaining=true},miniDisc,miniCard,now,true))
        using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            g.DrawImageUnscaled(bitmap,32,24);
            preview.Save(Path.Combine(dir,"orb-compact.png"),ImageFormat.Png);
        }
        using (var preview=new Bitmap(1040,340))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            for (int i=0;i<4;i++) {
                var config=new Options {metric=i==1 || i==3 ? 6 : 5,remaining=i!=1,size=i==0?0:1};
                var sample=i==3?new Stats {updated=1,hit=98}:s;
                long time=i==2?s.shortReset:now;
                using (var face=OrbArt.Paint(sample,config,new Rectangle(0,0,180,180),Rectangle.Empty,time,true))
                    g.DrawImageUnscaled(face,40+260*i,18);
                using (var strip=OrbArt.Paint(sample,config,new Rectangle(0,0,240,100),Rectangle.Empty,time,true))
                    g.DrawImageUnscaled(strip,10+260*i,212);
            }
            preview.Save(Path.Combine(dir,"orb-quota-faces.png"),ImageFormat.Png);
        }
        var trends=new CardState {tab=CardAction.Trends,range=1};
        using (var bitmap=OrbArt.Paint(s,new Options {chart=1},disc,card,now,true,trends))
        using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            g.DrawImageUnscaled(bitmap,32,24);
            var high=bitmap.GetPixel(disc.Left+128,disc.Top+150);
            Check(high.B>high.R+70,"mini chart peak visible");
            preview.Save(Path.Combine(dir,"orb-trends.png"),ImageFormat.Png);
        }
        using (var preview=new Bitmap(960,564))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            for (int i=0;i<4;i++) {
                var config=new Options {chart=i,size=i%3};
                using (var small=OrbArt.Paint(s,config,new Rectangle(Point.Empty,config.Footprint(1)),Rectangle.Empty,now,true))
                    g.DrawImageUnscaled(small,i*240+(240-small.Width)/2,4+(146-small.Height)/2);
                config.shape=2;
                config.size=1;
                using (var strip=OrbArt.Paint(s,config,new Rectangle(Point.Empty,config.Footprint(2)),Rectangle.Empty,now,true))
                    g.DrawImageUnscaled(strip,i*240,151);
            }
            for (int i=0;i<3;i++) {
                var area=new Rectangle(0,0,300,409);
                var state=new CardState {tab=CardAction.Trends,range=i==0?0:3,bar=i==0?8:-1};
                using (var test=OrbArt.Paint(i==2?new Stats {failed=true}:s,new Options(),
                       new Rectangle(300,0,120,120),area,now,true,state))
                    g.DrawImage(test,new Rectangle(10+i*320,254,300,302),new Rectangle(0,42,300,302),GraphicsUnit.Pixel);
            }
            preview.Save(Path.Combine(dir,"orb-trend-sizes.png"),ImageFormat.Png);
        }
        using (var preview=new Bitmap(1035,556))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(225,230,242));
            for (int i=0;i<3;i++) {
                var optionsForCard=new Options {zoom=i,remaining=i==1};
                float scale=optionsForCard.CardScale;
                var rect=new Rectangle(0,0,(int)Math.Round(OrbArt.CardW*scale),(int)Math.Round(OrbArt.CardH*scale));
                var sample=new Stats {month=123456789,updated=now*1000,limitAt=s.limitAt,shortReset=now-1,
                    shortUsed=86,weekUsed=92.5,weekReset=s.weekReset,budget=100000000};
                if (i==0) sample=new Stats {month=321,updated=now*1000};
                if (i==2) { sample.failed=true; sample.weekReset=now; }
                using (var bmp=OrbArt.Paint(sample,optionsForCard,new Rectangle(rect.Right,0,120,120),rect,
                                            now,true,new CardState {tab=CardAction.Quotas})) {
                    g.DrawImage(bmp,new Rectangle(new []{0,300,645}[i],10,rect.Width,rect.Height),rect,GraphicsUnit.Pixel);
                }
            }
            preview.Save(Path.Combine(dir,"orb-budget-states.png"),ImageFormat.Png);
        }
        using (var preview=new Bitmap(872,152))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            for (int i=0; i<3; i++) {
                var config=new Options {metric=new []{0,3,4}[i],shape=2,remaining=i==1};
                if (i==2) s.shortUsed=91;
                using (var bmp=OrbArt.Paint(s,config,new Rectangle(Point.Empty,config.Footprint(2)),Rectangle.Empty,now,true)) {
                    Check(bmp.GetPixel(0,0).A==0 && bmp.GetPixel(120,50).A==255,"strip transparency");
                    g.DrawImageUnscaled(bmp,36+i*280,26);
                }
            }
            s.shortUsed=36;
            preview.Save(Path.Combine(dir,"orb-strip.png"),ImageFormat.Png);
        }
        using (var preview=new Bitmap(800,200))
        using (var g=Graphics.FromImage(preview)) {
            g.Clear(Color.FromArgb(239,242,251));
            for (int i=0; i<5; i++) {
                int size=new [] {94,120,146,120,94}[i];
                if (i==1) { s.unit="cn"; s.shortUsed=95.3; }
                if (i==2) { s.month=129999990000; s.unit="full"; }
                if (i==3) s=new Stats {updated=now*1000,failed=true};
                if (i==4) s=new Stats {busy=true};
                using (var bmp=OrbArt.Paint(s,new Options {metric=i%3,size=size==94?0:size==120?1:2},new Rectangle(0,0,size,size),Rectangle.Empty,
                                            i==2 ? s.weekReset : now,true)) {
                    Check(bmp.GetPixel(0,0).A==0 && bmp.GetPixel(size-1,0).A==0 &&
                          bmp.GetPixel(0,size-1).A==0 && bmp.GetPixel(size-1,size-1).A==0,"disc corners");
                    g.DrawImageUnscaled(bmp,i*160+(160-size)/2,(200-size)/2);
                }
            }
            preview.Save(Path.Combine(dir,"orb-sizes.png"),ImageFormat.Png);
        }
        Console.WriteLine("PASS - five trends, net and output rates, compact shortcuts, exact chart hover, pin/restore, task comparisons, response review, visible 2.25B changes, checks, quota faces, dual rings, budget, zoom, drag, collapse, menu, docking, timer and DPI");
        return 0;
    }
}
