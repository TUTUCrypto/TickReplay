using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Drawing;
using System.Globalization;
using System.Xml.Serialization;
using TickReplay;

class Checks {
    static void Ok(bool v,string name){if(!v)throw new Exception(name);}
    static void Equal(double a,double b,string name){Ok(Math.Abs(a-b)<1e-7*Math.Max(1,Math.Abs(a)),name+": "+a+" vs "+b);}
    static object Call(object a,string fn,params object[] args){return a.GetType().GetMethod(fn,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(a,args);}
    static T Field<T>(object o,string n){return (T)o.GetType().GetField(n,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(o);}
    static void CheckSpeed(App app){
        var slider=Field<TrackBar>(app,"speed");
        var label=Field<Label>(app,"speedLabel");
        slider.Focus();
        foreach(var key in new[]{Keys.Up,Keys.Down}){
            var msg=Message.Create(slider.Handle,0x100,(IntPtr)key,IntPtr.Zero);
            Ok(slider.PreProcessMessage(ref msg),"speed arrow handled");
            Equal(Field<double>(app,"rate"),key==Keys.Up?2:1,"speed shortcut direction");
        }
        slider.Value=slider.Maximum;
        Equal(Field<double>(app,"rate"),1000,"speed slider");
        Ok(label.Text=="1000×","speed label");
        slider.Value=2;
    }
    static void CheckDailySharpe(){
        var b=new Broker();
        long day=1440*Time.Minute;
        int count;
        b.MarkDay(0,95);b.MarkDay(1,100);b.MarkDay(day,110);
        Ok(double.IsNaN(b.DailySharpe(out count))&&count==0,"exclude open day");
        b.MarkDay(2*day,110);b.MarkDay(3*day,101);
        Equal(b.DailySharpe(out count),1/Math.Sqrt(2),"sample daily Sharpe");
        Ok(count==2,"two complete consecutive returns");
        b.MarkDay(6*day,99);b.MarkDay(7*day,96);
        b.DailySharpe(out count);Ok(count==3,"exclude data gap");
        b=new Broker();for(int i=0;i<4;i++)b.MarkDay(i*day,100);
        Ok(double.IsNaN(b.DailySharpe(out count))&&count==2,"zero volatility");
    }
    static DeltaBar Candle(CvdSeries series,long t){
        DeltaBar bar;
        Ok(series.TryGet(t,out bar),"CVD candle missing");
        return bar;
    }
    static void CheckCvd(string dir){
        long t=Time.Us(new DateTime(2026,9,28)),minute=Time.Minute;
        string path=Path.Combine(dir,"flow.csv"),folder=Path.Combine(dir,"flow");
        File.WriteAllLines(path,new[]{"timestamp,price,qty",t+",10,3",t+",11,5",(t+9)+",9,4",(t+minute)+",8,1"});
        Ingest.Import(path,folder,s=>{});
        long[] days={t/CvdFeed.Day};
        Ok(CvdWindow.Missing(folder,days).Length==1,"legacy tape needs sides");
        File.WriteAllLines(path,new[]{"timestamp,price,qty,is_buyer_maker",t+",10,3,false",t+",11,5,true",(t+9)+",9,4,false",(t+minute)+",8,1,true"});
        Ingest.Import(path,folder,s=>{});
        Ok(CvdWindow.Missing(folder,days).Length==0,"backfill directions on identical tape");
        using(var tape=new Tape(folder))
        using(var flow=new CvdFeed(tape,0)){
            flow.Build("1m","15m",1);
            Equal(Candle(flow.Views[0],t).C,3,"same-time future contract tick hidden");
            flow.Advance(2);
            Equal(Candle(flow.Views[0],t).C,-2,"maker buyer is aggressive sell");
            flow.Advance(tape.Count,t+8);
            Equal(Candle(flow.Views[0],t).C,-2,"no future spot tick");
            flow.Advance(tape.Count,t+9);
            Equal(Candle(flow.Views[0],t).C,2,"spot timestamp boundary");
            flow.Advance(tape.Count);
            var a=Candle(flow.Views[0],t);
            Ok(a.O==0&&a.H==3&&a.L==-2&&a.C==2,"intraminute path");
            var b=Candle(flow.Views[0],t+minute);
            Ok(b.O==2&&b.H==2&&b.L==1&&b.C==1,"carry across minutes");
            flow.Build("1m","15m",4);
            var all=Candle(flow.Views[1],t);
            Ok(all.O==0&&all.H==3&&all.L==-2&&all.C==1,"minute index preserves extremes");
        }
        string spot=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data","SPOT-TESTUSDT");
        File.WriteAllLines(path,new[]{"1,19,1,19,"+(t+1000000)+",True,True","2,20,4,80,"+(t+2000000)+",False,True",
            "3,20,7,140,"+(t+23*60*minute)+",False,True"});
        Ingest.Import(path,spot,s=>{});
        Console.WriteLine("PASS: CVD directions, legacy upgrade, partial ticks, timestamp alignment, OHLC and intervals.");
    }
    static void Ui(){
        using(var app=new App()){
            app.ShowInTaskbar=false;app.WindowState=FormWindowState.Normal;app.StartPosition=FormStartPosition.Manual;
            app.Location=new Point(-30000,-30000);app.Show();Application.DoEvents();
            var tape=Field<Tape>(app,"tape");var charts=Field<Chart[]>(app,"charts");var broker=Field<Broker>(app,"broker");
            CheckSpeed(app);
            Ok(tape.Count>1000,"real archive");long i=Field<long>(app,"idx");
            string result=string.Format("real trades={0}; minute bars={1}; start cursor={2}",tape.Count,tape.Minutes.Count,i);Console.WriteLine(result);
            foreach(var chart in charts){Equal(chart.S.B.Last().C,tape.At(i).P,"chart last");}
            Call(app,"Order",1);Ok(broker.Qty==0&&broker.Pending==1,"pending");
            Call(app,"Step");Ok(broker.Qty>0,"filled");
            Call(app,"ChangeProtection",broker.Entry-1,broker.Entry+2);
            Call(app,"Open","UM-AMDUSDT");broker=Field<Broker>(app,"broker");tape=Field<Tape>(app,"tape");
            CheckSharedProtection(charts,broker);Call(app,"Order",2);Call(app,"Step");Ok(broker.Deals.Count==1,"closed");
            var chart0=charts[0];chart0.Size=new Size(700,470);
            using(var bmp=new Bitmap(700,470)){
                chart0.DrawToBitmap(bmp,new Rectangle(0,0,700,470));
                foreach(string kind in new[]{"线段","射线","斐波那契","锚定 VWAP","成交量分布"}){
                    chart0.Tool=kind;Call(chart0,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,80,95,0));
                    if(kind!="锚定 VWAP")Call(chart0,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,350,180,0));
                }
                Ok(chart0.Drawings.Count==5,"chart tools");var profile=chart0.Drawings.Last();
                int a=chart0.S.Index(profile.A),b=chart0.S.Index(profile.B);double total=0;
                for(long j=chart0.S.B[a].First;j<chart0.S.B[b].End;j++)total+=tape.At(j).Q;
                Equal(profile.Bins.Sum(),total,"fixed range volume");
                chart0.DrawToBitmap(bmp,new Rectangle(0,0,700,470));
                using(var journal=new Journal(broker,tape.At(i+2),"TEST")){journal.DrawToBitmap(bmp,new Rectangle(0,0,700,470));}
            }
            charts[0].Panes.RsiHeight=116;charts[1].Panes.MacdFolded=true;charts[1].Panes.Spacing=12;
            charts[0].Drawings[0].Argb=Color.Orchid.ToArgb();
            Call(app,"Save");Call(app,"Open","UM-AMDUSDT");
            Ok(charts[0].Panes.RsiHeight==116&&charts[1].Panes.MacdFolded&&charts[1].Panes.Spacing==12&&charts[0].Drawings[0].Argb==Color.Orchid.ToArgb(),"restore per-chart layout/color");
            Ok(Field<long>(app,"idx")==i+2,"resume cursor");
            Ok(Field<Broker>(app,"broker").Deals.Count==1&&charts[0].Drawings.Count==5,"restore account/drawings");
            long prev=charts[0].S.B.Last().T;Call(app,"NextBar");
            while(charts[0].S.B.Last().T==prev)Call(app,"PlayFrame");
            Ok(Field<Tape>(app,"tape").At(Field<long>(app,"idx")-1).T<charts[0].S.B.Last().T,"first tick of next candle");
            app.WindowState=FormWindowState.Normal;app.Size=new Size(1366,850);app.PerformLayout();
            Call(app,"SetCvd","");
            Ok(charts[0].ContractCvd!=null&&charts[0].SpotCvd==null,"contract only");
            Call(app,"SetCvd","TESTUSDT");
            long t=Time.Bucket(Field<Tape>(app,"tape").At(0).T,"1d");
            Equal(Candle(charts[1].SpotCvd,t).C,3,"spot headerless trade direction");
            DeltaBar future;
            Ok(!charts[0].SpotCvd.TryGet(t+23*60*Time.Minute,out future),"future spot candle hidden");
            Field<ComboBox[]>(app,"frames")[1].Text="1h";Call(app,"Frame",1);
            Equal(Candle(charts[1].SpotCvd,t).C,3,"spot rebuild");
            Call(app,"Save");Call(app,"Open","UM-AMDUSDT");
            Ok(charts.All(c=>c.ContractCvd!=null&&c.SpotCvd!=null),"restore paired CVD panes");
            using(var preview=new Bitmap(app.Width,app.Height)){app.DrawToBitmap(preview,new Rectangle(0,0,app.Width,app.Height));preview.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui.png"));}
            Field<Tape>(app,"tape").Dispose();
        }
    }
    static void CheckSharedProtection(Chart[] c,Broker b){
        Ok(c[0].Account==b&&c[1].Account==b&&b.Stop==b.Entry-1&&b.Target==b.Entry+2,"saved protection visible on both charts");
    }
    static void CheckLegacy(string oldSession){
        string dest=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sessions","UM-AMDUSDT.xml");File.Copy(oldSession,dest,true);
        Session old;using(var f=File.OpenRead(dest))old=(Session)new XmlSerializer(typeof(Session)).Deserialize(f);
        using(var app=new App()){
            app.ShowInTaskbar=false;app.WindowState=FormWindowState.Normal;app.StartPosition=FormStartPosition.Manual;app.Location=new Point(-30000,-30000);app.Show();Application.DoEvents();
            var cs=Field<Chart[]>(app,"charts");var b=Field<Broker>(app,"broker");
            Ok(cs[0].Panes.Spacing==8&&b.Deals.Count==old.Broker.Deals.Count&&cs[0].Drawings.Count==old.Draw1.Count&&Field<Tick>(app,"last").T==old.T,"original v1 session");
            Call(app,"Save");Field<Tape>(app,"tape").Dispose();
        }
        Console.WriteLine("PASS: v1 session upgrade");
    }
    static void CheckProjects(){
        using(var app=new App()){
            app.ShowInTaskbar=false;app.WindowState=FormWindowState.Normal;app.StartPosition=FormStartPosition.Manual;app.Location=new Point(-30000,-30000);app.Show();Application.DoEvents();
            string key="UM-AMDUSDT";long start=Field<Tick>(app,"last").T;
            Call(app,"CreateRun","突破","早盘",key,start,new Broker());string first=Field<string>(app,"runId");
            Call(app,"Order",1);Call(app,"Step");Call(app,"Order",2);Call(app,"Step");
            Call(app,"CreateRun","突破","午盘",key,start,new Broker());string second=Field<string>(app,"runId");Ok(first!=second&&Field<Broker>(app,"broker").Deals.Count==0,"separate runs");
            Call(app,"CreateRun","回调","早盘",key,start,new Broker());
            Call(app,"OpenSession",key,first);Ok(Field<Broker>(app,"broker").Deals.Count==1,"resume correct strategy trades");
            var summaries=(System.Collections.Generic.List<RunSummary>)Call(app,"Runs");Ok(summaries.Count==3&&summaries.Count(r=>r.Project=="突破")==2&&summaries.Single(r=>r.Id==first).Trades==1,"project comparison");
            bool refused=false;try{Call(app,"CreateRun","突破","早盘",key,start,new Broker());}catch(TargetInvocationException){refused=true;}Ok(refused&&Field<string>(app,"runId")==first,"duplicate session guarded");
            Call(app,"Save");Field<Tape>(app,"tape").Dispose();
        }
        using(var app=new App()){Call(app,"Startup");Ok(Field<string>(app,"projectName")=="突破"&&Field<string>(app,"runName")=="早盘"&&Field<Broker>(app,"broker").Deals.Count==1,"last named run restart");Field<Tape>(app,"tape").Dispose();}
        Console.WriteLine("PASS: isolated runs, comparison, project switching and restart.");
    }
    [STAThread] static int Main(string[] args){
        try{Verify(args);return 0;}catch(Exception ex){for(Exception e=ex;e!=null;e=e.InnerException){Console.WriteLine(e.GetType().FullName+" "+e.Message);try{Console.WriteLine(e.StackTrace);}catch{}}return 1;}
    }
    static void Verify(string[] args){
        string dir=args[0],archive=args[1];Directory.CreateDirectory(dir);
        OrderChecks.Run(dir);
        string demo=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data","UM-AMDUSDT");
        Console.WriteLine(Ingest.Import(archive,demo,s=>{}));
        var cache=Path.Combine(dir,"small");string csv=Path.Combine(dir,"small.csv");
        long t=Time.Us(new DateTime(2025,1,31,23,59,0));
        File.WriteAllLines(csv,new[]{"timestamp,price,qty",t+",100,1",t+",101,3",(t+Time.Minute)+",105,4",(t+Time.Minute)+",93,2",(t+Time.Minute+1)+",150,2"});
        Ingest.Import(csv,cache,s=>{});Ok(Ingest.Import(csv,cache,s=>{}).Contains("缓存"),"idempotent import");
        using(var tape=new Tape(cache)){
            Ok(tape.Count==5&&tape.Lower(t)==0&&tape.Lower(t+1)==2,"same stamp lookup");
            foreach(var tf in new[]{"1m","7m","4h","1w","1M"}){
                var incremental=new Series(tf);
                for(int i=0;i<5;i++){
                    var x=tape.At(i);incremental.Add(new Bar(x.T,i,x));var warm=Series.Build(tape,i,tf);
                    Ok(warm.B.Count==incremental.B.Count,"period alignment");
                    for(int j=0;j<warm.B.Count;j++){
                        var a=warm.B[j];var b=incremental.B[j];
                        Equal(a.H,b.H,"high");Equal(a.L,b.L,"low");Equal(a.C,b.C,"close");Equal(a.V,b.V,"volume");Equal(a.PV,b.PV,"pv");
                        Equal(warm.I[j].E20,incremental.I[j].E20,"ema");
                    }
                    Equal(warm.CumPV.Last()/warm.CumV.Last(),Enumerable.Range(0,i+1).Sum(k=>tape.At(k).P*tape.At(k).Q)/Enumerable.Range(0,i+1).Sum(k=>tape.At(k).Q),"avwap");
                }
            }
            Ok(Series.Build(tape,2,"1M").B.Count==2,"UTC calendar month");Ok(Series.Build(tape,2,"1M").B.Last().H==105,"no future high");
            Ok(Time.Date(Time.Bucket(t,"1w")).DayOfWeek==DayOfWeek.Monday,"UTC week");
            var bins=tape.Profile(0,4,93,105,4);Equal(bins[0],2,"profile low");Equal(bins[2],4,"profile mid");Equal(bins[3],4,"profile high");
        }
        string extra=Path.Combine(dir,"extra.csv");File.WriteAllLines(extra,new[]{"timestamp,price,qty",(t+Time.Minute+4)+",151,3",(t+Time.Minute+2)+",152,4"});
        bool failed=false;try{Ingest.Import(extra,cache,s=>{});}catch{failed=true;}Ok(failed&&Directory.GetFiles(cache,"*.tape").Length==1&&Directory.GetFiles(cache,"*.tmp").Length==0,"atomic invalid import");
        File.WriteAllLines(extra,new[]{"timestamp,price,qty",(t+Time.Minute+4)+",151,3"});Ingest.Import(extra,cache,s=>{});
        using(var full=new Tape(cache)){Ok(full.Count==6&&full.Minutes.Count==2,"multi-file minute");Equal(Series.Build(full,5,"1m").B.Last().V,11,"merged volume");}
        var r=new Indicator();for(int i=0;i<15;i++)r=r.Next(100+i);Equal(r.Rsi,100,"Wilder RSI");Ok(r.Dif>0&&r.Dif>r.Signal,"MACD trend");
        var bkr=new Broker{FeeBps=10};bkr.Order(1,2,98,110,100);bkr.OnTick(new Tick(t,101,1));Ok(bkr.Qty==2,"long next tick");
        bkr.OnTick(new Tick(t+1,95,1));Equal(bkr.Deals[0].Net,-12-.202-.19,"stop gap fees");Equal(bkr.Deals[0].R,(-12-.392)/6,"realized R");
        bkr.Order(-1,2,110,90,98);bkr.OnTick(new Tick(t+2,99,1));bkr.OnTick(new Tick(t+3,88,1));Equal(bkr.Deals[1].Net,22-.198-.176,"short target");
        Ok(bkr.MaxDD>0&&bkr.Qty==0,"tick drawdown");bkr.Order(1,100000,0,0,99);bkr.OnTick(new Tick(t,99,1));Ok(bkr.Qty==0,"margin reject");
        var market=CacheMarket.Read(dir).Single(m=>m.Key=="small");Ok(market.First==t&&market.Last==t+Time.Minute+4&&market.Count==6&&market.Segments.Count==2,"cache range coverage");
        Ok(Time.AxisStamp(t,true)=="01-31 周五 23:59"&&Time.AxisStamp(t+Time.Minute,false)=="25-02-01 周六","UTC weekday rollover");
        CheckDailySharpe();CheckCvd(dir);DownloadChecks.Run(dir,archive);Interactions.Run();Ui();if(args.Length>2)CheckLegacy(args[2]);CheckProjects();Console.WriteLine("PASS");
    }
}
