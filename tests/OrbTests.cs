using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class OrbTests {
    static void Check(bool ok, string test) {
        if (!ok) throw new Exception(test);
    }

    [STAThread]
    static int Main() {
        try { return Verify(); }
        catch (Exception ex) {
            Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message);
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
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
        }
        Check(OrbArt.Compact(0,false)=="0" && OrbArt.Compact(12345678,false)=="12.3M","compact");
        Check(OrbArt.Compact(999999,false)=="1M" && OrbArt.Compact(210000000,true)=="2.1亿","units");
        var drag = new DragGesture(new Point(720,160),new Point(680,120),120);
        Check(drag.Move(new Point(722,157))==new Point(680,120) && !drag.Moved,"click tolerance");
        Check(drag.Move(new Point(695,140))==new Point(655,100) && drag.Moved,"drag displacement");
        Check(drag.Move(new Point(720,160))==new Point(680,120) && drag.Moved,"drag back stays a drag");
        var portrait = Placement.At(new Point(240,400),120,1,new Rectangle(0,0,600,1000),true);
        Check(!portrait.card.IsEmpty && portrait.card.Top==portrait.disc.Bottom,"portrait monitor");
        var work = new Rectangle(-1920,-400,1920,1000);
        foreach (var p in new [] {new Point(-2000,-500),new Point(-100,600),new Point(-900,0)})
        foreach (float scale in new [] {1f,1.25f,1.5f,2f}) {
            int size=(int)(OrbArt.Side*scale);
            var a=Placement.At(p,size,scale,work,false);
            var b=Placement.At(p,size,scale,work,true);
            Check(a.card.IsEmpty && !b.card.IsEmpty,"hover");
            b.disc.Offset(b.origin);
            b.card.Offset(b.origin);
            Check(b.disc.Location==a.origin && work.Contains(b.disc) && work.Contains(b.card),"fixed anchor");
            Check(!b.disc.IntersectsWith(b.card),"layout");
        }
        var s = new JavaScriptSerializer().Deserialize<Stats>(
            "{\"today\":12482568,\"net\":2134085,\"month\":297312536,\"unit\":\"compact\","+
            "\"hit\":87.41,\"shortUsed\":36,\"weekUsed\":58}");
        long now = new DateTimeOffset(new DateTime(2026,12,28,14,26,8,DateTimeKind.Local)).ToUnixTimeSeconds();
        s.updated=now*1000;
        s.limitAt=(now-120)*1000;
        s.shortReset=now+9920;
        s.weekReset=now+164400;
        Check(s.Quota(false,now)==36 && s.Quota(true,now)==58,"IPC data");
        Check(s.Quota(false,s.shortReset)==null && s.Quota(true,s.weekReset+1)==null,"expired");
        var card=new Rectangle(0,0,OrbArt.CardW*2,OrbArt.CardH*2);
        var disc=new Rectangle(card.Right,card.Height/2-OrbArt.Side,OrbArt.Side*2,OrbArt.Side*2);
        using (var bitmap=OrbArt.Paint(s,0,disc,card,now,true))
        using (var preview=new Bitmap(bitmap.Width+64,bitmap.Height+48))
        using (var g=Graphics.FromImage(preview)) {
            // The left edge here abuts the card's antialiased shadow.
            Check(bitmap.GetPixel(disc.Right-1,disc.Top).A==0 && bitmap.GetPixel(disc.Left+120,disc.Top+120).A==255,
                "per-pixel transparency");
            g.Clear(Color.FromArgb(239,242,251));
            g.DrawImageUnscaled(bitmap,32,24);
            preview.Save(Path.Combine(dir,"orb.png"),ImageFormat.Png);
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
                using (var bmp=OrbArt.Paint(s,i%3,new Rectangle(0,0,size,size),Rectangle.Empty,
                                            i==2 ? s.weekReset : now,true)) {
                    Check(bmp.GetPixel(0,0).A==0 && bmp.GetPixel(size-1,0).A==0 &&
                          bmp.GetPixel(0,size-1).A==0 && bmp.GetPixel(size-1,size-1).A==0,"disc corners");
                    g.DrawImageUnscaled(bmp,i*160+(160-size)/2,(200-size)/2);
                }
            }
            preview.Save(Path.Combine(dir,"orb-sizes.png"),ImageFormat.Png);
        }
        Console.WriteLine("PASS - native orb data, preferences, formats, quota expiry, DPI and transparency");
        return 0;
    }
}
