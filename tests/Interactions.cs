using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using TickReplay;

class Interactions {
    static BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static T Get<T>(Chart c,string name){return (T)typeof(Chart).GetField(name,flags).GetValue(c);}
    static void Check(bool v,string name){if(!v)throw new Exception(name);}
    static void Mouse(Chart c,string evt,int x,int y,int delta=0){typeof(Chart).GetMethod("OnMouse"+evt,flags).Invoke(c,new object[]{new MouseEventArgs(MouseButtons.Left,1,x,y,delta)});}
    static void Paint(Chart c,Bitmap bmp){c.DrawToBitmap(bmp,c.ClientRectangle);}
    static void Drag(Chart c,int x,int y,int xx,int yy){Mouse(c,"Down",x,y);Mouse(c,"Move",xx,yy);Mouse(c,"Up",xx,yy);}
    static void Add(Series s,int i){long t=i*Time.Minute;var tick=new Tick(t,100+(i%12)*.2,1);s.Add(new Bar(t,i,tick));}
    public static void Run(){
        using(var host=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-30000,-30000)})
        using(var c=new Chart{Size=new Size(700,460),Notice=s=>{}})
        using(var bmp=new Bitmap(700,460)){
            host.Controls.Add(c);host.Show();c.S=new Series("1m");for(int i=0;i<10;i++)Add(c.S,i);
            Paint(c,bmp);double spacing=Get<double>(c,"dx"),origin=Get<double>(c,"left");
            for(int i=10;i<25;i++)Add(c.S,i);
            Paint(c,bmp);Check(Get<double>(c,"dx")==spacing&&Get<double>(c,"left")==origin+15,"stable young-series spacing/follow");
            for(int i=25;i<160;i++)Add(c.S,i);
            Paint(c,bmp);Drag(c,160,100,240,100);Paint(c,bmp);double frozen=Get<double>(c,"left");
            Check(!Get<bool>(c,"follow"),"pan detaches");Add(c.S,160);Paint(c,bmp);Check(Get<double>(c,"left")==frozen,"history holds during replay");
            var price=Get<Rectangle>(c,"price");double before=frozen+(240-price.Left)/spacing;
            Mouse(c,"Wheel",240,100,120);Paint(c,bmp);
            double after=Get<double>(c,"left")+(240-price.Left)/Get<double>(c,"dx");Check(Math.Abs(before-after)<1e-8,"pointer anchored zoom");
            c.ResetView();Paint(c,bmp);Mouse(c,"Wheel",240,100,-120);Paint(c,bmp);Check(Get<bool>(c,"follow"),"live zoom keeps following");
            var pane=Get<Rectangle>(c,"rsiPane");Drag(c,100,pane.Y,100,pane.Y-32);Paint(c,bmp);
            Check(Get<Rectangle>(c,"rsiPane").Height==pane.Height+32,"resize RSI");
            int headerY=Get<Rectangle>(c,"rsiPane").Y+10;Mouse(c,"Down",30,headerY);Paint(c,bmp);
            Check(c.Panes.RsiFolded&&Get<Rectangle>(c,"rsiPane").Height==21&&!c.Panes.MacdFolded,"collapse independently");
            Mouse(c,"Down",30,Get<Rectangle>(c,"rsiPane").Y+10);Paint(c,bmp);Check(Get<Rectangle>(c,"rsiPane").Height==pane.Height+32,"restore RSI height");
            pane=Get<Rectangle>(c,"macdPane");Drag(c,100,pane.Y,100,pane.Y-15);Paint(c,bmp);Check(Get<Rectangle>(c,"macdPane").Height==pane.Height+15,"resize MACD");
            c.ChooseTool("线段");Mouse(c,"Down",150,91);Mouse(c,"Down",310,143);c.ChooseTool("浏览");Paint(c,bmp);
            var orig=c.Drawings[0];Drag(c,230,117,246,124);Paint(c,bmp);
            Check(c.Selected!=null&&c.Selected.A>orig.A&&c.Selected.B>orig.B&&c.Selected.Q<orig.Q,"move selected drawing");
            var moved=c.Selected;var point=(PointF)typeof(Chart).GetMethod("AnchorPoint",flags).Invoke(c,new object[]{moved,false});
            Drag(c,(int)point.X,(int)point.Y,(int)point.X+32,(int)point.Y+9);Paint(c,bmp);
            Check(c.Selected.A==moved.A&&c.Selected.B>moved.B,"edit one endpoint");c.SetInk(Color.OrangeRed);
            Check(c.Selected.Argb==Color.OrangeRed.ToArgb(),"line color");c.DeleteSelection();Check(c.Drawings.Count==0,"delete chosen object");
            var broker=new Broker();double last=c.S.B[c.S.B.Count-1].C;broker.Order(1,1,last-1,last+2,last);broker.OnTick(new Tick(0,last,1));
            double initial=broker.InitialRisk;int edits=0;c.Account=broker;c.ApplyProtection=(sl,tp)=>{broker.SetProtection(sl,tp,last);edits++;};Paint(c,bmp);
            var tag=Get<Rectangle>(c,"stopTag");int x=tag.X+5,y=tag.Y+5;double originalStop=broker.Stop;
            Mouse(c,"Down",x,y);Mouse(c,"Move",x,y-12);Check(broker.Stop==originalStop,"no intradrag commit");Mouse(c,"Up",x,y-12);
            Check(edits==1&&broker.Stop>originalStop&&broker.InitialRisk==initial,"stop drag commit");Paint(c,bmp);
            tag=Get<Rectangle>(c,"targetTag");x=tag.X+5;y=tag.Y+5;double originalTarget=broker.Target;
            Mouse(c,"Down",x,y);Mouse(c,"Move",x,y+12);c.Cancel();Mouse(c,"Up",x,y+12);Check(broker.Target==originalTarget&&edits==1,"cancel protection");
            Drag(c,x,y,x,y+12);Check(edits==2&&broker.Target<originalTarget,"target drag");
            bool rejected=false;double keep=broker.Stop;try{broker.SetProtection(last+1,last+3,last);}catch(ArgumentException){rejected=true;}
            Check(rejected&&broker.Stop==keep,"invalid edit atomic");broker.OnTick(new Tick(1,broker.Stop,1));Check(broker.Deals[0].Reason=="止损","new stop triggers");
            broker.Order(-1,1,0,0,last);broker.OnTick(new Tick(2,last,1));broker.SetProtection(last+2,last-1,last);broker.SetProtection(0,last-.5,last);
            Check(broker.Stop==0&&broker.InitialRisk==0,"add/remove protection after short fill");broker.OnTick(new Tick(3,last-.5,1));Check(broker.Deals[1].Reason=="止盈","short amended target triggers");
            c.Account=null;c.ChooseTool(Chart.RiskTool);Paint(c,bmp);
            Mouse(c,"Down",140,101);Mouse(c,"Down",250,125);Mouse(c,"Down",350,53);
            var rr=c.Selected;Check(rr!=null&&rr.Kind==Chart.RiskTool&&Math.Abs(rr.RewardRisk()-2)<1e-9&&rr.Q<rr.P,"long planned 2R");
            c.ChooseTool("浏览");Paint(c,bmp);var goal=(PointF)typeof(Chart).GetMethod("GoalPoint",flags).Invoke(c,new object[]{rr});
            Drag(c,(int)Math.Round(goal.X),(int)Math.Round(goal.Y),(int)Math.Round(goal.X),77);
            Check(c.Selected!=null&&Math.Abs(c.Selected.RewardRisk()-1)<1e-8,"drag planned target to 1R");
            c.DeleteSelection();c.ChooseTool(Chart.RiskTool);Mouse(c,"Down",140,101);Mouse(c,"Down",250,77);Mouse(c,"Down",340,55);
            Check(c.Drawings.Count==0,"invalid target rejected");Mouse(c,"Down",340,149);Check(c.Selected!=null&&Math.Abs(c.Selected.RewardRisk()-2)<1e-9&&c.Selected.Q>c.Selected.P,"short planned 2R");
            var vol=Get<Rectangle>(c,"volumePane");Mouse(c,"Down",30,vol.Y+10);Paint(c,bmp);Check(c.Panes.VolumeFolded&&Get<Rectangle>(c,"volumePane").Height==21,"fold volume");
            Mouse(c,"Down",30,Get<Rectangle>(c,"volumePane").Y+10);Paint(c,bmp);vol=Get<Rectangle>(c,"volumePane");Drag(c,50,vol.Y,50,vol.Y-12);Paint(c,bmp);Check(Get<Rectangle>(c,"volumePane").Height==vol.Height+12,"resize volume");
            var current=c.S.B[c.S.B.Count-1];c.S.Add(new Bar(current.T,current.End,new Tick(current.T,current.C,4)));Paint(c,bmp);
            Check(c.S.B[c.S.B.Count-1].V==current.V+4,"partial volume advances on tick");
            c.ContractCvd=new CvdSeries("1m");c.SpotCvd=new CvdSeries("1m");Paint(c,bmp);
            var spot=Get<Rectangle>(c,"spotPane");
            Drag(c,45,spot.Y,45,spot.Y-12);Paint(c,bmp);
            Check(Get<Rectangle>(c,"spotPane").Height==spot.Height+12,"resize spot CVD");
            Mouse(c,"Down",30,Get<Rectangle>(c,"contractPane").Y+10);Paint(c,bmp);
            Check(Get<Rectangle>(c,"contractPane").Height==21&&!c.Panes.SpotFolded,"independent CVD folding");
            Console.WriteLine("PASS: editable long/short risk/reward, volume aggregation and pane.");
            Console.WriteLine("PASS: mouse navigation, editable drawings, independent panes, long/short protection.");
        }
    }
}
