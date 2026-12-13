using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace TickReplay {
public class Drawing {
    public int Argb;
    public double Goal;
    public double RewardRisk(){return Math.Abs((Goal-P)/(Q-P));}
    public bool ValidRisk(){return P>0&&Q>0&&Goal>0&&(P-Q)*(Goal-P)>0;}
    public Drawing Copy(){return (Drawing)MemberwiseClone();}
    public string Kind,Frame;public long A,B;public double P,Q,Low,High;public double[] Bins;
}
public partial class Chart : Control {
    public static readonly Color Bg=Color.FromArgb(17,23,31), Fg=Color.FromArgb(218,228,236),Muted=Color.FromArgb(147,166,184),
        Grid=Color.FromArgb(43,55,69),Up=Color.FromArgb(66,209,174),Down=Color.FromArgb(255,116,124),Accent=Color.FromArgb(117,179,254);
    static readonly Color[] emas={Color.Goldenrod,Color.MediumOrchid,Color.CornflowerBlue,Color.Coral};
    public Series S;public Tape Tape;public Broker Account;
    public CvdSeries ContractCvd,SpotCvd;
    public string SpotSymbol;
    public string Tool="浏览";public Action<string> Notice;
    public bool ShowVolume=true,ShowEma=true,ShowRsi=true,ShowMacd=true;
    public List<Drawing> Drawings=new List<Drawing>();
    int first,end;double ymin,ymax,dx=8,left;Rectangle price;
    Point hover=new Point(-1,-1),down;
    Drawing anchor;
    readonly Font tiny=new Font("Microsoft YaHei UI",8f),bold=new Font("Microsoft YaHei UI",9f,FontStyle.Bold);
    public Chart(){SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);BackColor=Bg;ForeColor=Fg;TabStop=true;}
    protected override void Dispose(bool disposing){if(disposing){tiny.Dispose();bold.Dispose();}base.Dispose(disposing);}
    public void Cancel(){anchor=null;EndGesture();Invalidate();}
    public void ResetView(){follow=true;selected=null;Cancel();}
    public void Undo(){if(anchor!=null)Cancel();else if(S!=null){int n=Drawings.FindLastIndex(d=>d.Frame==S.Frame);if(n>=0){if(selected==Drawings[n])selected=null;Drawings.RemoveAt(n);}}Invalidate();}
    static void Line(Graphics g,Color c,float x,float y,float xx,float yy,float width=1){
        using(var p=new Pen(c,width))g.DrawLine(p,x,y,xx,yy);
    }
    static void Fill(Graphics g,Color c,float x,float y,float w,float h){if(w<=0||h<=0)return;using(var b=new SolidBrush(c))g.FillRectangle(b,x,y,w,h);}
    void Label(Graphics g,string s,float x,float y,Color c,bool strong=false){using(var b=new SolidBrush(c))g.DrawString(s,strong?bold:tiny,b,x,y);}
    float X(int i){return (float)(price.Left+(i-left+.5)*dx);}
    float Y(double p){return (float)(price.Bottom-(p-ymin)/(ymax-ymin)*price.Height);}
    int BarAt(int x){return Math.Max(first,Math.Min(end-1,(int)Math.Floor(left+(x-price.Left)/dx)));}
    static string Num(double x){
        int digits=x==0?2:Math.Max(0,Math.Min(10,6-(int)Math.Floor(Math.Log10(Math.Abs(x)))));
        return x.ToString(digits==0?"0":"0."+new string('#',digits),CultureInfo.InvariantCulture);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(Bg);
        if(S==null||S.B.Count==0){Label(g,"请导入逐笔数据",16,20,Muted);return;}
        if(Width<180||Height<120)return;
        LayoutPanes();
        if(follow)left=LatestLeft();else left=ClampLeft(left);
        first=Math.Max(0,(int)Math.Floor(left));end=Math.Min(S.B.Count,(int)Math.Ceiling(left+price.Width/dx));
        int slots=(int)(price.Width/dx);
        if(end<=first)return;
        if(gesture!=Gesture.Protection&&gesture!=Gesture.Handle&&gesture!=Gesture.Move){
        ymin=double.MaxValue;ymax=double.MinValue;
        for(int i=first;i<end;i++){var b=S.B[i];ymin=Math.Min(ymin,b.L);ymax=Math.Max(ymax,b.H);
            if(ShowEma){var a=S.I[i];ymin=Math.Min(ymin,Math.Min(Math.Min(a.E20,a.E50),Math.Min(a.E100,a.E200)));ymax=Math.Max(ymax,Math.Max(Math.Max(a.E20,a.E50),Math.Max(a.E100,a.E200)));}}
        if(follow&&Account!=null&&Account.Qty!=0){
            foreach(double level in new[]{Account.Entry,Account.Stop,Account.Target})if(level>0){ymin=Math.Min(ymin,level);ymax=Math.Max(ymax,level);}
        }
        if(follow&&Account!=null&&Account.PendingPlan!=null){
            var plan=Account.PendingPlan;
            foreach(double level in new[]{plan.IsStop?plan.Trigger:0,plan.IsLimit?plan.Limit:0,plan.Stop,plan.Target})
                if(level>0){ymin=Math.Min(ymin,level);ymax=Math.Max(ymax,level);}
        }
        double pad=Math.Max((ymax-ymin)*.08,Math.Max(ymax*.00002,1e-10));ymin-=pad;ymax+=pad;
        }
        for(int i=0;i<5;i++){double v=ymin+(ymax-ymin)*i/4;float y=Y(v);Line(g,Grid,price.Left,y,price.Right,y);Label(g,Num(v),price.Right+3,y-8,Muted);}
        bool intraday=Time.Duration(S.Frame)<1440;
        float labelWidth=g.MeasureString(intraday?"12-30 周四 23:59":"26-12-30 周四",tiny).Width+4;
        int stride=Math.Max(1,Math.Max(slots/5,(int)Math.Ceiling((labelWidth+10)/dx)));
        float previousRight=-1000;
        for(int i=first;i<end;i+=stride){
            float x=X(i);Line(g,Grid,x,price.Top,x,Height-21);
            string stamp=Time.AxisStamp(S.B[i].T,intraday);
            float labelX=Math.Max(price.Left,Math.Min(price.Right-labelWidth,x-labelWidth/2));
            if(labelX>=previousRight+4){Label(g,stamp,labelX,Height-20,Muted);previousRight=labelX+labelWidth;}
        }
        var save=g.Save();g.SetClip(price);
        for(int i=first;i<end;i++){
            var b=S.B[i];var color=b.C>=b.O?Up:Down;float x=X(i);Line(g,color,x,Y(b.H),x,Y(b.L));
            Fill(g,color,x-(float)dx*.32f,Math.Min(Y(b.O),Y(b.C)),Math.Max(1,(float)dx*.64f),Math.Max(1,Math.Abs(Y(b.O)-Y(b.C))));
        }
        if(ShowEma){
            for(int i=first+1;i<end;i++){var a=S.I[i-1];var b=S.I[i];
                Line(g,emas[0],X(i-1),Y(a.E20),X(i),Y(b.E20));Line(g,emas[1],X(i-1),Y(a.E50),X(i),Y(b.E50));
                Line(g,emas[2],X(i-1),Y(a.E100),X(i),Y(b.E100));Line(g,emas[3],X(i-1),Y(a.E200),X(i),Y(b.E200));}
        }
        foreach(var d in Drawings.Where(d=>d.Frame==S.Frame))PaintDrawing(g,d==selected&&preview!=null?preview:d);
        if(selected!=null&&selected.Frame==S.Frame)PaintHandles(g,preview??selected);
        if(anchor!=null&&anchor.Kind==RiskTool&&anchor.Q!=anchor.P&&price.Contains(hover)){var draft=anchor.Copy();draft.Goal=ValueAt(hover.Y);draft.B=S.B[BarAt(hover.X)].T;if(draft.ValidRisk())PaintRisk(g,draft);}
        else if(anchor!=null&&anchor.Frame==S.Frame){float x=X(S.Index(anchor.A)),y=Y(anchor.P);Line(g,Accent,x,y,hover.X,hover.Y);}
        g.Restore(save);
        PaintProtection(g);
        if(ShowVolume)PaintVolume(g);
        if(ShowRsi)PaintPane(g,rsiPane,true);
        if(ShowMacd)PaintPane(g,macdPane,false);
        bool pointed=(price.Contains(hover)||contractPane.Contains(hover)||spotPane.Contains(hover))&&
            hover.X<price.Right&&HasBar(hover.X);
        int j=pointed?BarAt(hover.X):end-1;var bar=S.B[j];
        if(ContractCvd!=null)PaintCvd(g,contractPane,ContractCvd,"合约 CVD",Panes.ContractFolded,j);
        if(SpotCvd!=null)PaintCvd(g,spotPane,SpotCvd,"现货 CVD  "+SpotSymbol,Panes.SpotFolded,j);
        Label(g,S.Frame+"   "+Time.AxisStamp(bar.T,true)+"    O "+Num(bar.O)+"    H "+Num(bar.H)+"    L "+Num(bar.L)+"    C "+Num(bar.C),7,1,Fg);
        Label(g,follow?"跟随最新":"历史浏览",price.Right+3,2,follow?Up:Muted);
        if(pointed)Line(g,Muted,X(j),price.Top,X(j),Height-21);
        if(pointed&&price.Contains(hover)){Line(g,Muted,price.Left,hover.Y,price.Right,hover.Y);
            Fill(g,Grid,price.Right,hover.Y-8,81,18);Label(g,Num(ymax-(hover.Y-price.Top)*(ymax-ymin)/price.Height),price.Right+2,hover.Y-9,Fg);}
    }
    void PaintCvd(Graphics g,Rectangle pane,CvdSeries series,string name,bool folded,int index){
        Fill(g,Color.FromArgb(24,33,43),pane.Left,pane.Top,pane.Width,Header);
        Line(g,Muted,pane.Left,pane.Top,pane.Right,pane.Top);
        DeltaBar bar;
        string caption=(folded?"＋  ":"－  ")+name;
        if(series.TryGet(S.B[index].T,out bar)){
            caption+="   C "+Num(bar.C)+"    O "+Num(bar.O)+"    H "+Num(bar.H)+"    L "+Num(bar.L);
        }else caption+="   该周期暂无成交";
        Label(g,caption,pane.Left+5,pane.Top+2,Fg);
        int top=pane.Top+Header,height=pane.Bottom-top;
        if(folded||height<4)return;
        double high=double.MinValue,low=double.MaxValue;
        for(int i=first;i<end;i++){
            if(!series.TryGet(S.B[i].T,out bar))continue;
            low=Math.Min(low,bar.L);
            high=Math.Max(high,bar.H);
        }
        if(high<low)return;
        double pad=Math.Max((high-low)*.08,1e-10);
        high+=pad;low-=pad;
        Func<double,float> y=value=>top+(float)((high-value)/(high-low)*(height-1));
        if(low<0&&high>0)Line(g,Grid,price.Left,y(0),price.Right,y(0));
        var saved=g.Save();
        g.SetClip(new Rectangle(price.Left,top,price.Width,height));
        for(int i=first;i<end;i++){
            if(!series.TryGet(S.B[i].T,out bar))continue;
            Color ink=bar.C>=bar.O?Up:Down;
            float x=X(i);
            Line(g,ink,x,y(bar.H),x,y(bar.L));
            Fill(g,ink,x-(float)dx*.32f,Math.Min(y(bar.O),y(bar.C)),
                Math.Max(1,(float)dx*.64f),Math.Max(1,Math.Abs(y(bar.O)-y(bar.C))));
        }
        g.Restore(saved);
        if(height>=33){
            Label(g,Num(high-pad),price.Right+3,top,Muted);
            Label(g,Num(low+pad),price.Right+3,pane.Bottom-17,Muted);
        }
        if(pane.Contains(hover)&&hover.Y>=top&&hover.X<price.Right){
            Line(g,Muted,price.Left,hover.Y,price.Right,hover.Y);
            int yText=Math.Max(top,Math.Min(pane.Bottom-17,hover.Y-8));
            Fill(g,Grid,price.Right,yText,81,17);
            Label(g,Num(high-(hover.Y-top)*(high-low)/(height-1)),price.Right+2,yText,Fg);
        }
    }
    void Sub(Graphics g,int top,int height,bool rsi){
        Line(g,Grid,price.Left,top,price.Right,top);
        double bound=1e-12;
        if(!rsi)for(int i=first;i<end;i++){var a=S.I[i];bound=Math.Max(bound,Math.Max(Math.Abs(a.Dif-a.Signal),Math.Max(Math.Abs(a.Dif),Math.Abs(a.Signal))));}
        Func<double,float> y=v=>(float)(top+3+(rsi?(100-v)/100:(1-v/bound)/2)*(height-7));
        if(rsi){Line(g,Grid,price.Left,y(30),price.Right,y(30));Line(g,Grid,price.Left,y(70),price.Right,y(70));}
        else Line(g,Grid,price.Left,y(0),price.Right,y(0));
        for(int i=first;i<end;i++){var a=S.I[i];if(!rsi){double h=a.Dif-a.Signal;Fill(g,h>=0?Up:Down,X(i)-(float)dx*.28f,Math.Min(y(h),y(0)),Math.Max(1,(float)dx*.56f),Math.Max(1,Math.Abs(y(h)-y(0))));}
            if(i==first)continue;var b=S.I[i-1];
            if(rsi){if(!double.IsNaN(b.Rsi)&&!double.IsNaN(a.Rsi))Line(g,Color.Plum,X(i-1),y(b.Rsi),X(i),y(a.Rsi));}
            else{Line(g,Accent,X(i-1),y(b.Dif),X(i),y(a.Dif));Line(g,Color.Goldenrod,X(i-1),y(b.Signal),X(i),y(a.Signal));}
        }

        Label(g,rsi?(double.IsNaN(S.I[end-1].Rsi)?"预热":S.I[end-1].Rsi.ToString("0.0")):S.I[end-1].Dif.ToString("0.####"),price.Right+3,top+16,Fg);
    }
    void PaintDrawing(Graphics g,Drawing d){
        if(d.Kind==RiskTool){PaintRisk(g,d);return;}
        Color ink=Ink(d);
        int a=S.Index(d.A),b=S.Index(d.B);float x=X(a),x2=X(b),y=Y(d.P),y2=Y(d.Q);
        if(d.Kind=="锚定 VWAP"){
            double v=a==0?0:S.CumV[a-1],pv=a==0?0:S.CumPV[a-1];int start=Math.Max(first,a);
            for(int i=start+1;i<end;i++)Line(g,ink,X(i-1),Y((S.CumPV[i-1]-pv)/(S.CumV[i-1]-v)),X(i),Y((S.CumPV[i]-pv)/(S.CumV[i]-v)),2);
            if(start<end)Label(g,"VWAP "+Num((S.CumPV[end-1]-pv)/(S.CumV[end-1]-v)),Math.Max(8,X(end-1)-130),Y((S.CumPV[end-1]-pv)/(S.CumV[end-1]-v))-16,ink);return;
        }
        if(d.Kind=="成交量分布"&&d.Bins!=null){
            float l=Math.Min(x,x2)-(float)dx/2,r=Math.Max(x,x2)+(float)dx/2;double max=d.Bins.Max();
            int poc=Array.IndexOf(d.Bins,max);for(int i=0;i<d.Bins.Length;i++){
                double p=d.Low+(d.High-d.Low)*i/d.Bins.Length;float ya=Y(p),yb=Y(p+(d.High-d.Low)/d.Bins.Length);
                Fill(g,Color.FromArgb(i==poc?210:100,ink),l,yb,(float)((r-l)*.85*d.Bins[i]/max),Math.Max(1,ya-yb-1));}
            double level=d.Low+(poc+.5)*(d.High-d.Low)/d.Bins.Length;
            Line(g,ink,l,Y(level),r,Y(level));Label(g,"POC "+Num(level),l,Y(level)-16,ink);return;
        }
        if(d.Kind=="斐波那契"){
            foreach(double f in new[]{0,.236,.382,.5,.618,.786,1,1.618}){float yy=Y(d.P+(d.Q-d.P)*f);Line(g,ink,Math.Min(x,x2),yy,Math.Max(x,x2),yy);Label(g,f.ToString("0.###"),Math.Min(x,x2)+2,yy-14,ink);}return;
        }
        if(d.Kind=="射线"){
            if(x!=x2){float edge=x2>x?price.Right:price.Left;y2=y+(y2-y)*(edge-x)/(x2-x);x2=edge;}
            else y2=y2<y?price.Top:price.Bottom;
        }
        Line(g,ink,x,y,x2,y2,2);
    }
}
}
