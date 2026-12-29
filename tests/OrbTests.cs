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
        try { return Array.IndexOf(args,"--pipe-test")>=0 ? PipeTest() : Verify(); }
        catch (Exception ex) {
            Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message);
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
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
            form.Command(CardAction.Hold);
            Check(!form.Visible && form.Height>form.Width/2,"hidden pinned card");
            form.Command(CardAction.Meter,s.TimerCommand());
            form.Command(CardAction.Meter,s.TimerCommand());
            s=read();
            Check(s.Running && s.meterReply=="ok" && s.meterTotal==130,"live frame");
            form.Apply(s);
            form.Command(CardAction.Refresh);
            s=read();
            Check(s.Running && s.busy && s.meterReply==null,"refresh after double submit");
            form.Apply(s);
            System.Threading.Thread.Sleep(720);
            form.Command(CardAction.Meter,s.TimerCommand());
            s=read();
            Check(!s.Running && s.meterReply=="ok" && s.meterTotal==130,"completed frame");
            form.Apply(s);
            form.Command(CardAction.Hold);
            form.Close();
        }
        return 0;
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
        File.WriteAllText(file,"{\"size\":100,\"metric\":-1}");
        Check(Options.Load(file).size==1,"bad size");
        File.WriteAllText(file,"{\"size\":2,\"metric\":1,\"pinned\":false,\"x\":42,\"y\":120}");
        var old=Options.Load(file);
        Check(!old.Strip && !old.remaining && old.follow && old.Alpha(false)==255 && old.metric==1 &&
              old.size==2 && old.x==42 && !old.pinned,"upgrade 1.7 preferences");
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
        }
        string dock=Directory.CreateDirectory(Path.Combine(fixture,"dock")).FullName;
        using (var form = new OrbForm(true,dock)) {
            form.Apply(new Stats {today=123,updated=123456000,trend=new long[12]});
            var area=Screen.FromHandle(form.Handle).WorkingArea;
            Check(form.Width==form.Height && !form.Visible,"native disc");
            var closed=NativeBounds(form);
            form.Command(CardAction.Hold);
            Check(NativeBounds(form).Height>closed.Height && !form.Visible,"pin the native card");
            form.Command(CardAction.Hold);
            Check(NativeBounds(form)==closed,"close without moving orb");
            int y=area.Top+area.Height/3;
            for (int i=0;i<100;i++) form.MoveFace(new Point(area.Left+i*2,y),area);
            form.MoveFace(new Point(area.Right-form.Width-4,y),area);
            Check(NativeBounds(form)==form.Bounds && form.Right==area.Right-4,"free movement before release");
            form.FinishMove();
            Check(NativeBounds(form)==form.Bounds,"managed bounds match native after docking");
            Check(!form.Visible && form.Right==area.Right && form.Height<form.Width/2,"native right strip");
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
            Check(form.Height<form.Width/2 && !form.Visible,"native restart stays docked");
            form.Close();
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
        foreach (var p in new [] {new Point(-2000,-500),new Point(-100,600),new Point(-900,0)})
        foreach (float scale in new [] {1f,1.25f,1.5f,2f})
        foreach (int shape in new [] {1,2}) {
            Size size=new Options {shape=shape}.Footprint(scale);
            var a=Placement.At(p,size,scale,work,false);
            var b=Placement.At(p,size,scale,work,true);
            Check(a.card.IsEmpty && !b.card.IsEmpty,"hover");
            for (int i=1;i<CardState.Buttons.Length;i++) {
                var r=CardState.Buttons[i];
                var center=new Point(b.card.Left+(r.Left+r.Width/2)*b.card.Width/OrbArt.CardW,
                                     b.card.Top+(r.Top+r.Height/2)*b.card.Height/OrbArt.CardH);
                Check(CardState.Hit(CardState.Local(b.card,center))==(CardAction)i,"scaled card control");
            }
            Check(CardState.Hit(CardState.Local(b.card,b.disc.Location))==CardAction.None,"face is separate");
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
            "\"hit\":87.41,\"shortUsed\":36,\"weekUsed\":58}");
        long now = new DateTimeOffset(new DateTime(2026,12,28,14,26,8,DateTimeKind.Local)).ToUnixTimeSeconds();
        s.updated=now*1000;
        s.limitAt=(now-120)*1000;
        s.shortReset=now+9920;
        s.weekReset=now+164400;
        s.trend=new long[]{19012,32870,0,1115,26000,58481,15500,3080,5900,42000,32728,22340};
        Check(s.Amount(3)==22340 && s.Amount(4)==259026 && s.Amount(0)==12482568,"rolling metrics");
        Check(new Stats().Amount(3)==null && new Stats {updated=1,trend=new long[12]}.Amount(4)==0,"unknown vs zero");
        Check(OrbArt.PercentShown(36,true)==64 && OrbArt.PercentShown(103,true)==0 &&
              OrbArt.PercentShown(null,true)==null,"remaining");
        Check(OrbArt.Reset(now+61,now).Contains("2分后") && OrbArt.Reset(now,now)=="等待新快照","countdown");
        Check(s.Quota(false,now)==36 && s.Quota(true,now)==58,"IPC data");
        Check(s.Quota(false,s.shortReset)==null && s.Quota(true,s.weekReset+1)==null,"expired");
        var card=new Rectangle(0,0,OrbArt.CardW*2,OrbArt.CardH*2);
        var disc=new Rectangle(card.Right,card.Height/2-OrbArt.Side,OrbArt.Side*2,OrbArt.Side*2);
        for (int i=0;i<12;i++) Check(CardState.Bucket(new Point(34+i*21,100))==i,"hover bar");
        Check(CardState.Bucket(new Point(277,101))==-1 && CardState.Bucket(new Point(26,90))==-1,"outside chart");
        Check(!s.Running && s.TimerCommand()=="timer:start:0","start");
        s.meterStart=(now-838)*1000;
        s.meterTotal=86174;
        Check(s.Running && s.Elapsed(now)=="13:58" && s.TimerCommand()=="timer:stop:"+s.meterStart,"live duration");
        var interactive=new CardState {held=true,bar=5};
        using (var bitmap=OrbArt.Paint(s,new Options(),disc,card,now,true,interactive))
        using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
        using (var g=Graphics.FromImage(preview)) {
            // The left edge here abuts the card's antialiased shadow.
            Check(bitmap.GetPixel(disc.Right-1,disc.Top).A==0 && bitmap.GetPixel(disc.Left+120,disc.Top+120).A==255,
                "per-pixel transparency");
            g.Clear(Color.FromArgb(239,242,251));
            g.DrawImageUnscaled(bitmap,32,24);
            preview.Save(Path.Combine(dir,"orb.png"),ImageFormat.Png);
        }
        s.meterEnd=s.meterStart+3661000;
        Check(!s.Running && s.Elapsed(now)=="1:01:01","frozen duration");
        s.meterStart=0;
        s.meterEnd=0;
        s.meterTotal=null;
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
                using (var bmp=OrbArt.Paint(s,new Options {metric=i%3},new Rectangle(0,0,size,size),Rectangle.Empty,
                                            i==2 ? s.weekReset : now,true)) {
                    Check(bmp.GetPixel(0,0).A==0 && bmp.GetPixel(size-1,0).A==0 &&
                          bmp.GetPixel(0,size-1).A==0 && bmp.GetPixel(size-1,size-1).A==0,"disc corners");
                    g.DrawImageUnscaled(bmp,i*160+(160-size)/2,(200-size)/2);
                }
            }
            preview.Save(Path.Combine(dir,"orb-sizes.png"),ImageFormat.Png);
        }
        Console.WriteLine("PASS - native orb docking, strip/ball, persistence, rolling metrics, quota, countdown, DPI and transparency");
        return 0;
    }
}
