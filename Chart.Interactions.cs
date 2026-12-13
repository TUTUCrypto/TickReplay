using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TickReplay {
public class PaneSettings {
    public int ContractHeight=80,SpotHeight=80;
    public bool ContractFolded,SpotFolded,CvdResized;
    public int RsiHeight=82,MacdHeight=82,VolumeHeight=64;
    public bool RsiFolded,MacdFolded,VolumeFolded;
    public double Spacing=8;
}
public partial class Chart {
    enum Gesture { None,Pan,Handle,Move,Protection,RsiSize,MacdSize,VolumeSize,ContractSize,SpotSize }
    Gesture gesture;
    public PaneSettings Panes=new PaneSettings();
    public Color NewColor=Accent;
    public Action<Chart> Activated;
    public Action Finished,PauseForProtection;
    public Action<double,double> ApplyProtection;
    public Action<Drawing> PlaceDrawing;
    public Drawing Selected{get{return selected;}}
    Drawing selected,preview;
    bool follow=true,firstHandle,stopHandle;
    int dragBar,initialHeight;
    double dragLeft,dragPrice,proposed;
    Rectangle rsiPane,macdPane,volumePane,stopTag,targetTag;
    Rectangle contractPane,spotPane;
    const int Header=21;
    public const string RiskTool="盈亏比";
    bool goalHandle;
    float RiskEdge(Drawing d){
        float a=X(S.Index(d.A)),b=X(S.Index(d.B));
        if(Math.Abs(b-a)>=50)return b;
        return a+((b<a||a+80>price.Right)&&a-80>=price.Left?-80:80);
    }
    PointF GoalPoint(Drawing d){return new PointF(RiskEdge(d),Y(d.Goal));}
    void PaintRisk(Graphics g,Drawing d){
        if(!d.ValidRisk())return;
        float a=X(S.Index(d.A)),b=RiskEdge(d),l=Math.Min(a,b),r=Math.Max(a,b);
        float entry=Y(d.P),stop=Y(d.Q),target=Y(d.Goal);
        Fill(g,Color.FromArgb(58,Down),l,Math.Min(entry,stop),r-l,Math.Abs(entry-stop));
        Fill(g,Color.FromArgb(62,Up),l,Math.Min(entry,target),r-l,Math.Abs(entry-target));
        Line(g,Ink(d),l,entry,r,entry,2);Line(g,Down,l,stop,r,stop);Line(g,Up,l,target,r,target);
        float x=Math.Max(price.Left+2,Math.Min(price.Right-125,l+3));
        Label(g,(d.Q<d.P?"多  ":"空  ")+d.RewardRisk().ToString("0.00")+"R   入 "+Num(d.P),x,entry-16,Ink(d),true);
        Label(g,"止损 "+Num(d.Q),x,stop+(stop>entry?0:-16),Down);
        Label(g,"目标 "+Num(d.Goal),x,target+(target>entry?0:-16),Up);
    }

    double LatestLeft(){return S.B.Count-1-Math.Max(0,price.Width/dx-4.5);}
    double ClampLeft(double value){double max=LatestLeft();return Math.Max(Math.Min(0,max),Math.Min(value,max));}
    void PlaceLeft(double value){left=ClampLeft(value);follow=left>=LatestLeft()-.000001;Invalidate();}
    bool HasBar(int x){double index=left+(x-price.Left)/dx;return index>=0&&index<S.B.Count;}
    double ValueAt(int y){return ymax-(y-price.Top)*(ymax-ymin)/price.Height;}
    void LayoutPanes(){
        dx=Math.Max(3,Math.Min(52,Panes.Spacing));
        int available=Math.Max(0,Height-47),budget=Math.Max(0,available-58);
        if(ContractCvd!=null&&!Panes.CvdResized)budget=Math.Min(budget,available*7/10);
        int rh=ShowRsi?(Panes.RsiFolded?Header:Math.Max(Header+16,Panes.RsiHeight)):0;
        int mh=ShowMacd?(Panes.MacdFolded?Header:Math.Max(Header+16,Panes.MacdHeight)):0;
        int vh=ShowVolume?(Panes.VolumeFolded?Header:Math.Max(Header+16,Panes.VolumeHeight)):0;
        int fh=ContractCvd==null?0:Panes.ContractFolded?Header:Math.Max(Header+16,Panes.ContractHeight);
        int sh=SpotCvd==null?0:Panes.SpotFolded?Header:Math.Max(Header+16,Panes.SpotHeight);
        int sum=rh+mh+vh+fh+sh;
        if(sum>budget){
            int headers=Math.Min(Header,rh)+Math.Min(Header,mh)+Math.Min(Header,vh)+Math.Min(Header,fh)+Math.Min(Header,sh);
            double scale=Math.Max(0,budget-headers)/(double)Math.Max(1,sum-headers);
            rh=ScaledPane(rh,scale);mh=ScaledPane(mh,scale);vh=ScaledPane(vh,scale);
            fh=ScaledPane(fh,scale);sh=ScaledPane(sh,scale);
        }
        price=new Rectangle(8,23,Width-91,Math.Max(20,available-rh-mh-vh-fh-sh));
        volumePane=new Rectangle(price.Left,price.Bottom,Width-price.Left-2,vh);
        rsiPane=new Rectangle(price.Left,volumePane.Bottom,Width-price.Left-2,rh);
        macdPane=new Rectangle(price.Left,rsiPane.Bottom,Width-price.Left-2,mh);
        contractPane=new Rectangle(price.Left,macdPane.Bottom,Width-price.Left-2,fh);
        spotPane=new Rectangle(price.Left,contractPane.Bottom,Width-price.Left-2,sh);
    }
    static int ScaledPane(int height,double scale){return height<=Header?height:Header+(int)((height-Header)*scale);}
    void PaintPane(Graphics g,Rectangle pane,bool rsi){
        bool folded=rsi?Panes.RsiFolded:Panes.MacdFolded;
        Fill(g,Color.FromArgb(24,33,43),pane.X,pane.Y,pane.Width,Header);
        Line(g,Muted,pane.Left,pane.Top,pane.Right,pane.Top);
        Label(g,(folded?"＋  ":"－  ")+(rsi?"RSI  14":"MACD  12 / 26 / 9"),pane.Left+5,pane.Top+2,Fg);
        if(!folded&&pane.Height>Header+4)Sub(g,pane.Top+Header,pane.Height-Header,rsi);
    }
    void PaintVolume(Graphics g){
        var pane=volumePane;
        Fill(g,Color.FromArgb(24,33,43),pane.Left,pane.Top,pane.Width,Header);
        Line(g,Muted,pane.Left,pane.Top,pane.Right,pane.Top);
        int j=hover.X>=price.Left&&hover.X<price.Right&&HasBar(hover.X)?BarAt(hover.X):end-1;
        Label(g,(Panes.VolumeFolded?"＋  ":"－  ")+"成交量   "+S.B[j].V.ToString("0.########"),pane.Left+5,pane.Top+2,Fg);
        if(Panes.VolumeFolded||pane.Height<=Header+2)return;
        double peak=0;for(int i=first;i<end;i++)peak=Math.Max(peak,S.B[i].V);
        if(peak<=0)return;float h=pane.Height-Header-2;var state=g.Save();
        g.SetClip(new Rectangle(price.Left,pane.Top+Header,price.Width,pane.Height-Header));
        for(int i=first;i<end;i++){var bar=S.B[i];float height=(float)(bar.V/peak*h);
            Fill(g,bar.C>=bar.O?Up:Down,X(i)-(float)dx*.32f,pane.Bottom-height,Math.Max(1,(float)dx*.64f),height);}
        g.Restore(state);
    }
    Color Ink(Drawing d){
        if(d.Argb!=0)return Color.FromArgb(d.Argb);
        return d.Kind=="锚定 VWAP"?Color.Gold:Accent;
    }
    double Vwap(int a,int i){
        double pv=a==0?0:S.CumPV[a-1],v=a==0?0:S.CumV[a-1];
        return (S.CumPV[i]-pv)/(S.CumV[i]-v);
    }
    PointF AnchorPoint(Drawing d,bool start){
        int i=S.Index(start?d.A:d.B);double p=start?d.P:d.Q;
        if(d.Kind=="锚定 VWAP")p=Vwap(i,i);
        if(d.Kind=="成交量分布")p=start?d.High:d.Low;
        return new PointF(!start&&d.Kind==RiskTool?RiskEdge(d):X(i),Y(p));
    }
    void PaintHandles(Graphics g,Drawing d){
        if(d.Kind==RiskTool){var h=GoalPoint(d);Fill(g,Fg,h.X-4,h.Y-4,9,9);Fill(g,Up,h.X-2,h.Y-2,5,5);}
        foreach(bool start in new[]{true,false}){
            if(!start&&d.Kind=="锚定 VWAP")break;var p=AnchorPoint(d,start);
            Fill(g,Fg,p.X-4,p.Y-4,9,9);Fill(g,Ink(d),p.X-2,p.Y-2,5,5);
        }
    }
    static double Distance(Point p,PointF a,PointF b,bool ray){
        double vx=b.X-a.X,vy=b.Y-a.Y,length=vx*vx+vy*vy;
        double u=length==0?0:Math.Max(0,((p.X-a.X)*vx+(p.Y-a.Y)*vy)/length);
        if(!ray)u=Math.Min(1,u);
        return Math.Sqrt(Math.Pow(p.X-a.X-u*vx,2)+Math.Pow(p.Y-a.Y-u*vy,2));
    }
    bool NearHandle(Point p,PointF h){return Math.Abs(p.X-h.X)<=7&&Math.Abs(p.Y-h.Y)<=7;}
    bool BodyHit(Drawing d,Point p){
        int a=S.Index(d.A),b=S.Index(d.B);
        if(d.Kind=="锚定 VWAP"){
            int i=BarAt(p.X);
            for(int j=Math.Max(a,i-1);j<=Math.Min(S.B.Count-2,i);j++)
                if(Distance(p,new PointF(X(j),Y(Vwap(a,j))),new PointF(X(j+1),Y(Vwap(a,j+1))),false)<=6)return true;
            return NearHandle(p,AnchorPoint(d,true));
        }
        var h=AnchorPoint(d,true);var q=AnchorPoint(d,false);
        if(d.Kind==RiskTool)return NearHandle(p,GoalPoint(d))||p.X>=Math.Min(h.X,q.X)-5&&p.X<=Math.Max(h.X,q.X)+5&&p.Y>=Math.Min(q.Y,Y(d.Goal))-5&&p.Y<=Math.Max(q.Y,Y(d.Goal))+5;
        if(d.Kind=="成交量分布")return p.X>=Math.Min(h.X,q.X)-dx/2&&p.X<=Math.Max(h.X,q.X)+dx/2&&p.Y>=Y(d.High)-4&&p.Y<=Y(d.Low)+4;
        if(d.Kind=="斐波那契"){
            if(p.X<Math.Min(h.X,q.X)-5||p.X>Math.Max(h.X,q.X)+5)return false;
            return new[]{0,.236,.382,.5,.618,.786,1,1.618}.Any(f=>Math.Abs(p.Y-Y(d.P+(d.Q-d.P)*f))<=5);
        }
        return Distance(p,h,q,d.Kind=="射线")<=6;
    }
    Drawing Hit(Point p){return Drawings.LastOrDefault(d=>d.Frame==S.Frame&&(NearHandle(p,AnchorPoint(d,true))||(d.Kind!="锚定 VWAP"&&NearHandle(p,AnchorPoint(d,false)))||BodyHit(d,p)));}
    public void DeleteSelection(){
        if(selected!=null){Drawings.Remove(selected);selected=null;Cancel();Notice("已删除选中画线");}
    }
    public void SetInk(Color c){NewColor=c;if(selected!=null){selected.Argb=c.ToArgb();Invalidate();}}
    public void ClearSelection(){selected=null;Invalidate();}
    public void ChooseTool(string kind){Cancel();Tool=kind;selected=null;Invalidate();}
    void Profile(Drawing d){
        int a=S.Index(d.A),b=S.Index(d.B),l=Math.Min(a,b),r=Math.Max(a,b);
        double low=S.B[l].L,high=S.B[l].H;
        for(int i=l+1;i<=r;i++){low=Math.Min(low,S.B[i].L);high=Math.Max(high,S.B[i].H);}
        d.Low=low;d.High=high==low?low+Math.Max(low*.000001,1e-9):high;
        Cursor=Cursors.WaitCursor;
        try{d.Bins=Tape.Profile(S.B[l].First,S.B[r].End,low,d.High,32);}finally{Cursor=Cursors.Default;}
    }
    void AddPoint(int i,double p){
        long t=S.B[i].T;
        if(anchor==null||anchor.Kind!=Tool){
            if(Tool==RiskTool&&p<=0){Notice("入场价须大于零");return;}
            anchor=new Drawing{Kind=Tool,Frame=S.Frame,A=t,B=t,P=p,Q=p,Argb=NewColor.ToArgb()};
            if(Tool!="锚定 VWAP"){Notice(Tool==RiskTool?"点击止损价，再点击目标价":"单击终点 · Esc 取消");Invalidate();return;}
        }else if(Tool==RiskTool){
            if(anchor.Q==anchor.P){if(p<=0||p==anchor.P){Notice("止损须异于入场价且大于零");return;}anchor.Q=p;anchor.B=t;Notice("在入场价的另一侧点击目标价");Invalidate();return;}
            anchor.Goal=p;if(!anchor.ValidRisk()){Notice("入场价应在止损与目标之间");return;}anchor.B=t;
        }else{anchor.B=t;anchor.Q=p;}
        if(anchor.Kind=="成交量分布")Profile(anchor);
        Drawing added=anchor;Drawings.Add(added);anchor=null;
        if(Finished!=null)Finished();selected=added;
        Notice(added.Kind==RiskTool?"右键盈亏比区域可按图下单 · 拖动端点调整":"已选中画线 · 拖动端点调整，Delete 删除");Invalidate();
    }
    void BeginEdit(Drawing d,Point p){
        selected=d;down=p;dragBar=BarAt(p.X);dragPrice=ValueAt(p.Y);preview=d.Copy();
        firstHandle=NearHandle(p,AnchorPoint(d,true));bool other=d.Kind!="锚定 VWAP"&&NearHandle(p,AnchorPoint(d,false));
        goalHandle=d.Kind==RiskTool&&NearHandle(p,GoalPoint(d));
        gesture=goalHandle||firstHandle||other?Gesture.Handle:Gesture.Move;Capture=true;Invalidate();
    }
    void MoveDrawing(Point p){
        int i=BarAt(p.X);double v=ValueAt(p.Y);var d=preview;
        if(gesture==Gesture.Handle){
            if(goalHandle){d.Goal=v;d.B=S.B[i].T;}
            else if(firstHandle){d.A=S.B[i].T;d.P=v;if(d.Kind=="锚定 VWAP")d.B=d.A;}
            else{d.B=S.B[i].T;d.Q=v;}
        }else{
            int a=S.Index(selected.A),b=S.Index(selected.B),shift=Math.Max(-Math.Min(a,b),Math.Min(i-dragBar,S.B.Count-1-Math.Max(a,b)));
            d.A=S.B[a+shift].T;d.B=S.B[b+shift].T;d.P=selected.P+v-dragPrice;d.Q=selected.Q+v-dragPrice;if(d.Kind==RiskTool)d.Goal=selected.Goal+v-dragPrice;
        }
    }
    void EndGesture(){
        gesture=Gesture.None;preview=null;if(Capture)Capture=false;Cursor=Cursors.Default;
    }
    double DragLevel(int y){
        int pixel=Math.Max(price.Top,Math.Min(price.Bottom,y));
        return Math.Max(1e-12,dragPrice+(down.Y-pixel)*(ymax-ymin)/price.Height);
    }
    void PaintProtection(Graphics g){
        stopTag=targetTag=Rectangle.Empty;
        if(Account!=null&&Account.PendingPlan!=null){
            var plan=Account.PendingPlan;
            if(plan.IsStop&&!Account.Triggered)PendingLine(g,plan.Trigger,"触发",Color.Gold);
            if(plan.IsLimit)PendingLine(g,plan.Limit,"限价",Accent);
            PendingLine(g,plan.Stop,"预设止损",Down);
            PendingLine(g,plan.Target,"预设止盈",Up);
        }
        if(Account==null||Account.Qty==0)return;
        double sl=gesture==Gesture.Protection&&stopHandle?proposed:Account.Stop;
        double tp=gesture==Gesture.Protection&&!stopHandle?proposed:Account.Target;
        var values=new[]{Account.Entry,sl,tp};var colors=new[]{Accent,Down,Up};var names=new[]{"均价","止损","止盈"};
        for(int i=0;i<3;i++){
            double v=values[i];if(v<=0||v<ymin||v>ymax)continue;
            float y=Y(v);Line(g,colors[i],price.Left,y,price.Right,y);
            string s=names[i]+" "+Num(v);
            int width=(int)Math.Ceiling(g.MeasureString(s,tiny).Width)+8;
            int x=i==0?price.Left+3:i==1?price.Right-width-3:price.Right-width-3;
            int ty=(int)y-(i==1?0:18);
            var box=new Rectangle(x,Math.Max(price.Top,Math.Min(price.Bottom-18,ty)),width,18);
            if(i==2&&box.IntersectsWith(stopTag))box.X-=stopTag.Width+5;
            Fill(g,Grid,box.X,box.Y,box.Width,box.Height);Label(g,s,box.X+3,box.Y,colors[i],true);
            if(i==1)stopTag=box;if(i==2)targetTag=box;
        }
    }
    void PendingLine(Graphics g,double value,string name,Color color){
        if(value<=0||value<ymin||value>ymax)return;
        float y=Y(value);
        using(var pen=new Pen(color){DashStyle=System.Drawing.Drawing2D.DashStyle.Dash})
            g.DrawLine(pen,price.Left,y,price.Right,y);
        Label(g,name+" "+Num(value),price.Left+5,Math.Max(price.Top,y-17),color,true);
    }
    int ProtectionHit(Point p){
        if(Account==null||Account.Qty==0||!price.Contains(p))return 0;
        if(stopTag.Contains(p))return 1;if(targetTag.Contains(p))return 2;
        double ds=Account.Stop>0?Math.Abs(Y(Account.Stop)-p.Y):double.MaxValue;
        double dt=Account.Target>0?Math.Abs(Y(Account.Target)-p.Y):double.MaxValue;
        return Math.Min(ds,dt)<=4?(ds<=dt?1:2):0;
    }
    void ProtectionMenu(Point p){
        var menu=new ContextMenuStrip();double v=ValueAt(p.Y);var d=Hit(p);
        if(Account!=null&&Account.Qty!=0&&v>0){
            bool isStop=(v-S.B.Last().C)*Math.Sign(Account.Qty)<0;
            menu.Items.Add((isStop?"设置持仓止损  ":"设置持仓止盈  ")+Num(v),null,(s,e)=>ApplyProtection(isStop?v:Account.Stop,isStop?Account.Target:v));
        }
        if(d!=null){
            selected=d;Invalidate();
            if(d.Kind==RiskTool&&PlaceDrawing!=null){
                menu.Items.Add("按盈亏比图下单…",null,(s,e)=>PlaceDrawing(d));
            }
            menu.Items.Add("画线颜色…",null,(s,e)=>{using(var dlg=new ColorDialog{Color=Ink(d),FullOpen=true})if(dlg.ShowDialog(this)==DialogResult.OK){d.Argb=dlg.Color.ToArgb();Invalidate();}});
            menu.Items.Add("删除这条画线",null,(s,e)=>DeleteSelection());
        }
        if(menu.Items.Count==0){menu.Dispose();return;}
        if(PauseForProtection!=null&&((Account!=null&&Account.Qty!=0)||(d!=null&&d.Kind==RiskTool)))PauseForProtection();
        menu.Closed+=(s,e)=>BeginInvoke((Action)menu.Dispose);menu.Show(this,p);
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        if(S==null||price.Width<=0||gesture!=Gesture.None)return;
        double x=Math.Max(0,Math.Min(price.Width,e.X-price.Left)),at=left+x/dx;
        Panes.Spacing=Math.Max(3,Math.Min(52,dx*Math.Pow(1.2,e.Delta/120.0)));
        dx=Panes.Spacing;if(follow){left=LatestLeft();Invalidate();}else PlaceLeft(at-x/dx);
    }
    protected override void OnMouseLeave(EventArgs e){hover=new Point(-1,-1);Invalidate();}
    bool AtSplit(Point p,Rectangle pane,bool folded){return !folded&&pane.Height>0&&Math.Abs(p.Y-pane.Top)<=3;}
    void CapturePaneHeights(){
        if(ContractCvd==null)return;
        Panes.CvdResized=true;
        if(rsiPane.Height>Header)Panes.RsiHeight=rsiPane.Height;
        if(macdPane.Height>Header)Panes.MacdHeight=macdPane.Height;
        if(volumePane.Height>Header)Panes.VolumeHeight=volumePane.Height;
        if(contractPane.Height>Header)Panes.ContractHeight=contractPane.Height;
        if(spotPane.Height>Header)Panes.SpotHeight=spotPane.Height;
    }
    bool PaneHeader(Point p,Rectangle pane){return pane.Height>0&&p.Y>=pane.Top&&p.Y<pane.Top+Header&&p.X<=pane.Left+160;}
    protected override void OnMouseDown(MouseEventArgs e){
        Focus();if(Activated!=null)Activated(this);
        if(S==null||end<=first)return;
        if(e.Button==MouseButtons.Right){if(anchor!=null||gesture!=Gesture.None)Cancel();else if(price.Contains(e.Location))ProtectionMenu(e.Location);return;}
        if(e.Button==MouseButtons.Middle&&price.Contains(e.Location)){down=e.Location;dragLeft=left;gesture=Gesture.Pan;Capture=true;return;}
        if(e.Button!=MouseButtons.Left)return;
        down=e.Location;
        if(AtSplit(down,contractPane,Panes.ContractFolded)||AtSplit(down,spotPane,Panes.SpotFolded)){
            CapturePaneHeights();
            bool spot=AtSplit(down,spotPane,Panes.SpotFolded);
            gesture=spot?Gesture.SpotSize:Gesture.ContractSize;
            initialHeight=spot?spotPane.Height:contractPane.Height;
            Capture=true;return;
        }
        if(PaneHeader(down,contractPane)){Panes.ContractFolded=!Panes.ContractFolded;Invalidate();return;}
        if(PaneHeader(down,spotPane)){Panes.SpotFolded=!Panes.SpotFolded;Invalidate();return;}
        if(contractPane.Contains(down)||spotPane.Contains(down)){
            dragLeft=left;gesture=Gesture.Pan;Capture=true;return;
        }
        bool rs=AtSplit(down,rsiPane,Panes.RsiFolded),ms=AtSplit(down,macdPane,Panes.MacdFolded);
        bool vs=AtSplit(down,volumePane,Panes.VolumeFolded);
        if(rs||ms||vs){CapturePaneHeights();gesture=rs?Gesture.RsiSize:ms?Gesture.MacdSize:Gesture.VolumeSize;initialHeight=rs?rsiPane.Height:ms?macdPane.Height:volumePane.Height;Capture=true;return;}
        if(PaneHeader(down,volumePane)){Panes.VolumeFolded=!Panes.VolumeFolded;Invalidate();return;}
        if(PaneHeader(down,rsiPane)){Panes.RsiFolded=!Panes.RsiFolded;Invalidate();return;}
        if(PaneHeader(down,macdPane)){Panes.MacdFolded=!Panes.MacdFolded;Invalidate();return;}
        if(!price.Contains(down))return;
        if(Tool!="浏览"){if(HasBar(e.X))AddPoint(BarAt(e.X),ValueAt(e.Y));return;}
        int ph=ProtectionHit(down);
        if(ph!=0){
            if(PauseForProtection!=null)PauseForProtection();stopHandle=ph==1;
            dragPrice=proposed=stopHandle?Account.Stop:Account.Target;gesture=Gesture.Protection;Capture=true;return;
        }
        var d=selected!=null&&(NearHandle(down,AnchorPoint(selected,true))||selected.Kind!="锚定 VWAP"&&NearHandle(down,AnchorPoint(selected,false)))?selected:Hit(down);
        if(d!=null){BeginEdit(d,down);return;}
        selected=null;dragLeft=left;gesture=Gesture.Pan;Capture=true;Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e){
        hover=e.Location;
        switch(gesture){
            case Gesture.Pan: PlaceLeft(dragLeft-(e.X-down.X)/dx);break;
            case Gesture.Handle:case Gesture.Move: MoveDrawing(hover);break;
            case Gesture.Protection: proposed=DragLevel(e.Y);break;
            case Gesture.RsiSize:case Gesture.MacdSize:case Gesture.VolumeSize:case Gesture.ContractSize:case Gesture.SpotSize:
                int other=(gesture==Gesture.RsiSize?0:rsiPane.Height)+(gesture==Gesture.MacdSize?0:macdPane.Height)+(gesture==Gesture.VolumeSize?0:volumePane.Height)
                    +(gesture==Gesture.ContractSize?0:contractPane.Height)+(gesture==Gesture.SpotSize?0:spotPane.Height);
                int size=Math.Max(Header+18,Math.Min(Math.Max(Header+18,Height-47-58-other),initialHeight+down.Y-e.Y));
                if(gesture==Gesture.RsiSize)Panes.RsiHeight=size;
                else if(gesture==Gesture.MacdSize)Panes.MacdHeight=size;
                else if(gesture==Gesture.ContractSize)Panes.ContractHeight=size;
                else if(gesture==Gesture.SpotSize)Panes.SpotHeight=size;
                else Panes.VolumeHeight=size;
                break;
        }
        bool split=AtSplit(hover,volumePane,Panes.VolumeFolded)||AtSplit(hover,rsiPane,Panes.RsiFolded)||AtSplit(hover,macdPane,Panes.MacdFolded);
        split=split||AtSplit(hover,contractPane,Panes.ContractFolded)||AtSplit(hover,spotPane,Panes.SpotFolded);
        Cursor=gesture==Gesture.Protection||gesture==Gesture.RsiSize||gesture==Gesture.MacdSize||gesture==Gesture.VolumeSize||gesture==Gesture.ContractSize||gesture==Gesture.SpotSize||split||ProtectionHit(hover)!=0?Cursors.SizeNS:
            gesture==Gesture.Pan||gesture==Gesture.Move?Cursors.Hand:Tool!="浏览"?Cursors.Cross:Cursors.Default;
        Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e){
        var action=gesture;var edited=preview;
        if((action==Gesture.Move||action==Gesture.Handle)&&selected!=null&&edited!=null&&e.Location!=down){
            MoveDrawing(e.Location);if(edited.Kind=="成交量分布")Profile(edited);
            int i=Drawings.IndexOf(selected);if(edited.Kind==RiskTool&&!edited.ValidRisk())Notice("调整未应用：入场价应在止损与目标之间");else if(i>=0){Drawings[i]=edited;selected=edited;}
        }
        bool change=action==Gesture.Protection&&e.Location!=down;
        double v=change?DragLevel(e.Y):0;
        EndGesture();Invalidate();
        if(change&&ApplyProtection!=null)ApplyProtection(stopHandle?v:Account.Stop,stopHandle?Account.Target:v);
    }
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture&&gesture!=Gesture.None){EndGesture();Invalidate();}}
}
}
