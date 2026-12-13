using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace TickReplay {
public class Session {
    public string CvdSpot;
    public string Key,ProjectName,RunName;public long T,Ordinal,Started;public double MarkPrice;public Broker Broker;
    public PaneSettings View1,View2;
    public string Frame1="1m",Frame2="15m";public List<Drawing> Draw1,Draw2;
}
public partial class App:Form {
    static readonly string Base=AppDomain.CurrentDomain.BaseDirectory;
    readonly string data=Path.Combine(Base,"data"),sessions=Path.Combine(Base,"sessions");
    readonly Chart[] charts={new Chart(),new Chart()};
    readonly ComboBox[] frames={new ComboBox(),new ComboBox()};
    readonly Label title=new Label(),clock=new Label(),account=new Label(),status=new Label();
    readonly NumericUpDown qty=Num(.00000001m,100000000,0.01m,8),stop=Num(0,1000000000,0,8),target=Num(0,1000000000,0,8);
    static readonly double[] PlaybackRates={0.25,0.5,1,2,5,10,30,60,300,1000};
    readonly TrackBar speed=new TrackBar();
    readonly Label speedLabel=Lab("1×");
    Button play;
    Chart activeChart;
    readonly System.Collections.Generic.Dictionary<string,Button> drawButtons=new System.Collections.Generic.Dictionary<string,Button>();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=40};
    readonly Stopwatch watch=new Stopwatch();long simStart,idx;double rate=1;
    string key,runId,projectName,runName;long started;Tape tape;Broker broker=new Broker();Tick last;DateTime saved;long? nextBarFrom;
    TableLayoutPanel chartLayout;
    static NumericUpDown Num(decimal min,decimal max,decimal val,int places){return new NumericUpDown{Minimum=min,Maximum=max,Value=val,DecimalPlaces=places,Width=110,Increment=places==8?.01m:1};}
    static FlowLayoutPanel Row(){return new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Padding=new Padding(2),Margin=Padding.Empty,BackColor=Chart.Bg};}
    static Label Lab(string s){return new Label{Text=s,ForeColor=Chart.Muted,AutoSize=true,Margin=new Padding(6,7,3,3)};}
    static Button Btn(string s,Action go){var b=new Button{Text=s,AutoSize=true,FlatStyle=FlatStyle.Flat,BackColor=Chart.Grid,ForeColor=Chart.Fg,Height=28,Padding=new Padding(4,0,4,0)};b.FlatAppearance.BorderSize=0;b.Click+=(a,e)=>go();return b;}
    void Note(string s){status.Text=s;}
    void Guard(Action act){try{act();}catch(Exception ex){Pause(false);MessageBox.Show(this,ex.Message,"TickReplay");}}
    public App(){
        Text="TickReplay  |  逐笔复盘工作台";Width=1420;Height=950;MinimumSize=new Size(950,690);WindowState=FormWindowState.Maximized;
        Font=new Font("Microsoft YaHei UI",9);BackColor=Chart.Bg;ForeColor=Chart.Fg;AutoScaleMode=AutoScaleMode.Dpi;KeyPreview=true;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=7,ColumnCount=1,Padding=new Padding(10,5,10,4)};
        for(int i=0;i<7;i++)layout.RowStyles.Add(new RowStyle(i==3?SizeType.Percent:SizeType.AutoSize,i==3?100:0));Controls.Add(layout);
        var head=Row();title.Font=new Font(Font.FontFamily,13,FontStyle.Bold);title.AutoSize=true;title.ForeColor=Chart.Up;title.Margin=new Padding(3,4,12,0);
        head.Controls.AddRange(new Control[]{title,Btn("行情数据",()=>Guard(Data)),Btn("新建回测",()=>Guard(NewSession)),Btn("项目管理",()=>Guard(Projects)),
            Btn("交易记录 · 统计与曲线",()=>Guard(()=>{Require();Pause(true);using(var j=new Journal(broker,last,key,Save)){if(runId!=null)j.Text+=" · "+projectName+" / "+runName;j.ShowDialog(this);}})),
            Btn("操作说明",()=>Process.Start(Path.Combine(Base,"使用说明.txt")))});layout.Controls.Add(head,0,0);
        var replay=Row();play=Btn("播放",()=>Guard(Toggle));
        speed.Maximum=PlaybackRates.Length-1;speed.Value=Array.IndexOf(PlaybackRates,1.0);
        speed.AutoSize=false;speed.Width=134;speed.Height=30;speed.LargeChange=1;
        speed.AccessibleName="回放速度";speed.ValueChanged+=(s,e)=>ChangeSpeed();
        clock.AutoSize=true;clock.Margin=new Padding(10,6,0,0);
        replay.Controls.AddRange(new Control[]{play,Btn("下一笔",()=>Guard(Step)),Btn("下一根主图 K 线",()=>Guard(NextBar)),Lab("速度 ↑↓"),speed,speedLabel,clock});layout.Controls.Add(replay,0,1);
        activeChart=charts[0];
        var tools=Row();
        tools.Controls.Add(Lab("画线工具"));
        foreach(var kind in new[]{"浏览","线段","射线","斐波那契",Chart.RiskTool,"锚定 VWAP","成交量分布"}){
            string k=kind;var button=Btn(k,()=>SelectTool(k));drawButtons[k]=button;tools.Controls.Add(button);
        }
        tools.Controls.AddRange(new Control[]{Btn("颜色…",PickColor),Btn("删除选中",()=>activeChart.DeleteSelection()),Btn("撤回末笔",()=>activeChart.Undo())});
        SelectTool("浏览");
        replay.Controls.Add(Btn("回到最新",()=>{foreach(var c in charts)c.ResetView();}));
        foreach(var name in new[]{"EMA 20/50/100/200","RSI 14","MACD 12/26/9","成交量","双图"}){
            var ck=new CheckBox{Text=name,Checked=true,AutoSize=true,Margin=new Padding(10,6,2,2)};tools.Controls.Add(ck);
            ck.CheckedChanged+=(s,e)=>{foreach(var c in charts){if(name.StartsWith("EMA"))c.ShowEma=ck.Checked;if(name.StartsWith("RSI"))c.ShowRsi=ck.Checked;if(name.StartsWith("MACD"))c.ShowMacd=ck.Checked;if(name=="成交量")c.ShowVolume=ck.Checked;c.Invalidate();}
                if(name=="双图"){chartLayout.ColumnStyles[0].Width=ck.Checked?52:100;chartLayout.ColumnStyles[1].Width=ck.Checked?48:0;chartLayout.GetControlFromPosition(1,0).Visible=ck.Checked;}};
        }
        cvdButton=Btn("CVD…",()=>Guard(ConfigureCvd));
        tools.Controls.Add(cvdButton);
        layout.Controls.Add(tools,0,2);
        chartLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,BackColor=Chart.Grid,Padding=new Padding(1)};
        chartLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));chartLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));layout.Controls.Add(chartLayout,0,3);
        for(int k=0;k<2;k++){
            int id=k;var panel=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2,ColumnCount=1,Margin=new Padding(1),BackColor=Chart.Bg};
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));var row=Row();
            var f=frames[id];f.Width=77;f.Items.AddRange(new[]{"1m","3m","5m","15m","30m","1h","2h","4h","12h","1d","1w","1M"});f.Text=k==0?"1m":"15m";
            f.SelectionChangeCommitted+=(s,e)=>BeginInvoke((Action)(()=>Guard(()=>Frame(id))));
            f.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){Guard(()=>Frame(id));e.SuppressKeyPress=true;}};
            row.Controls.AddRange(new Control[]{Lab(id==0?"主图周期":"副图周期"),f,Btn("应用",()=>Guard(()=>Frame(id)))});
            string[] periods={"20","50","100","200"};Color[] colors={Color.Goldenrod,Color.MediumOrchid,Color.CornflowerBlue,Color.Coral};
            for(int j=0;j<4;j++){var legend=Lab(periods[j]);legend.ForeColor=colors[j];row.Controls.Add(legend);}
            panel.Controls.Add(row,0,0);
            charts[id].Dock=DockStyle.Fill;charts[id].Notice=Note;
            charts[id].Activated=c=>{if(activeChart!=c)activeChart.ClearSelection();activeChart=c;};
            charts[id].Finished=()=>SelectTool("浏览");
            charts[id].PauseForProtection=()=>Pause(false);
            charts[id].PlaceDrawing=d=>Guard(()=>ShowTicket(d));
            charts[id].ApplyProtection=(sl,tp)=>Guard(()=>ChangeProtection(sl,tp));panel.Controls.Add(charts[id],0,1);chartLayout.Controls.Add(panel,k,0);
        }
        var orders=Row();
        var ticket=Btn("以损定仓 / 挂单…",()=>Guard(()=>ShowTicket(null)));
        ticket.BackColor=Color.FromArgb(42,80,121);
        orders.Controls.AddRange(new Control[]{ticket,Lab("数量"),qty,Lab("止损价"),stop,Lab("止盈价"),target,
            Btn("买入开多",()=>Guard(()=>Order(1))),Btn("卖出开空",()=>Guard(()=>Order(-1))),
            Btn("持仓止盈止损…",()=>Guard(EditProtection)),Btn("市价平仓",()=>Guard(()=>Order(2))),
            Btn("撤待成交单",()=>Guard(()=>{Require();broker.CancelOrder();UpdateAll();Save();}))});
        layout.Controls.Add(orders,0,4);
        account.AutoSize=true;account.Margin=new Padding(8,6,0,3);layout.Controls.Add(account,0,5);status.AutoSize=true;status.ForeColor=Chart.Muted;status.Margin=new Padding(8,3,0,5);layout.Controls.Add(status,0,6);
        timer.Tick+=(s,e)=>Guard(PlayFrame);Shown+=(s,e)=>Guard(Startup);FormClosing+=(s,e)=>{timer.Stop();try{Save();}catch(Exception ex){if(MessageBox.Show("保存失败："+ex.Message+"\n仍要退出？","TickReplay",MessageBoxButtons.YesNo)!=DialogResult.Yes){e.Cancel=true;return;}}if(tape!=null)tape.Dispose();};
    }
    protected override void Dispose(bool disposing){
        if(disposing&&cvdButton!=null&&futuresFlow!=null)ReleaseCvd();
        base.Dispose(disposing);
    }
    void SelectTool(string k){
        foreach(var c in charts)c.ChooseTool(k);
        foreach(var pair in drawButtons)pair.Value.BackColor=pair.Key==k?Color.FromArgb(48,91,129):Chart.Grid;
        Note(k=="浏览"?"拖动空白处平移，点击画线可编辑":k==Chart.RiskTool?"依次点击入场价、止损价、目标价":k=="锚定 VWAP"?"点击起始 K 线":"在同一张图依次点击两个锚点");
    }
    void PickColor(){
        var d=activeChart.Selected;
        using(var dlg=new ColorDialog{FullOpen=true,Color=d!=null&&d.Argb!=0?Color.FromArgb(d.Argb):activeChart.NewColor}){
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            foreach(var c in charts)c.NewColor=dlg.Color;
            activeChart.SetInk(dlg.Color);Note(d==null?"已设置新画线颜色":"选中画线的颜色已更新");
        }
    }
    void ChangeProtection(double sl,double tp){
        Require();broker.SetProtection(sl,tp,last.P);UpdateAll();Save();
    }
    void EditProtection(){
        Require();if(broker.Qty==0)throw new InvalidOperationException("请先开仓。");Pause(true);
        using(var dlg=new Form{Text="调整持仓止盈止损",Font=Font,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(360,165),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
            var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(10)};dlg.Controls.Add(panel);
            panel.Controls.Add(new Label{AutoSize=true,Text=(broker.Qty>0?"多仓":"空头持仓")+"  ·  最新价 "+last.P+"  ·  填 0 移除该保护价"});
            var sl=Num(0,decimal.MaxValue,(decimal)broker.Stop,8);var tp=Num(0,decimal.MaxValue,(decimal)broker.Target,8);
            foreach(var input in new[]{sl,tp}){var row=new FlowLayoutPanel{AutoSize=true};row.Controls.Add(new Label{Width=85,Text=input==sl?"止损价格":"止盈价格"});row.Controls.Add(input);panel.Controls.Add(row);}
            var apply=new Button{Text="应用",AutoSize=true};panel.Controls.Add(apply);dlg.AcceptButton=apply;
            apply.Click+=(s,e)=>{try{ChangeProtection((double)sl.Value,(double)tp.Value);dlg.DialogResult=DialogResult.OK;}catch(Exception ex){MessageBox.Show(dlg,ex.Message,"保护价格");}};
            dlg.ShowDialog(this);
        }
    }
    void Require(){if(tape==null)throw new Exception("请先打开行情数据。");}
    void Startup(){
        Directory.CreateDirectory(data);Directory.CreateDirectory(sessions);
        string pref=Path.Combine(sessions,"last.txt");var lines=File.Exists(pref)?File.ReadAllLines(pref):new string[0];
        string initial=lines.Length>0?lines[0]:"UM-AMDUSDT";
        if(Directory.Exists(Path.Combine(data,initial)))OpenSession(initial,lines.Length>1?lines[1]:null);else{title.Text="TickReplay";Note("点击「行情数据」下载或导入");}
    }
    void Data(){Pause(true);using(var w=new DataWindow(data,key))if(w.ShowDialog(this)==DialogResult.OK)Open(w.Selected);}
    void Open(string selected){OpenSession(selected,null);}
    void OpenSession(string selected,string id){
        Save();var next=new Tape(Path.Combine(data,selected));var state=new Session{Broker=new Broker()};
        long cursor;Series[] built;
        try{
            string path=SessionPath(selected,id);
            if(id!=null&&!File.Exists(path))throw new IOException("此回测的存档不存在。");
            if(File.Exists(path)){
                using(var f=File.OpenRead(path))state=(Session)new XmlSerializer(typeof(Session)).Deserialize(f);
                if(state.Key!=selected)throw new IOException("存档与行情品种不匹配。");
                cursor=next.Lower(state.T)+state.Ordinal;
                if(cursor<0||cursor>=next.Count||next.At(cursor).T!=state.T||state.Broker==null)throw new Exception("存档对应的成交记录缺失。");
            }else{
                cursor=Math.Min(next.Count-1,next.Lower(next.At(0).T+4*60*Time.Minute));
                if(cursor==next.Count-1)cursor=next.Count/4;
                state.Broker.Mark(next.At(cursor),true);
            }
            built=new[]{Series.Build(next,cursor,state.Frame1),Series.Build(next,cursor,state.Frame2)};
        }catch{next.Dispose();throw;}
        ReleaseCvd();
        if(tape!=null)tape.Dispose();tape=next;idx=cursor;key=selected;broker=state.Broker;last=tape.At(idx);
        broker.MarkDay(last.T,broker.Equity(last.P));
        runId=id;projectName=state.ProjectName;runName=state.RunName;started=state.Started==0?last.T:state.Started;
        for(int i=0;i<2;i++){var c=charts[i];c.Tape=tape;c.Account=broker;c.S=built[i];frames[i].Text=built[i].Frame;
            c.Panes=(i==0?state.View1:state.View2)??new PaneSettings();
            c.Drawings=(i==0?state.Draw1:state.Draw2)??new List<Drawing>();c.ResetView();}
        string pref=Path.Combine(sessions,"last.txt");File.WriteAllLines(pref+".tmp",id==null?new[]{key}:new[]{key,id});Commit(pref);UpdateAll();Note("滚轮缩放 · 拖动平移 · 空格播放/暂停 · → 逐笔 · 时间均为 UTC");
        if(state.CvdSpot!=null&&key.StartsWith("UM-")){
            try{SetCvd(state.CvdSpot);}
            catch(Exception ex){
                if(state.CvdSpot.Length>0){
                    try{SetCvd("");}catch(IOException){ReleaseCvd();}
                }
                Note("CVD 未完整恢复："+ex.Message+" 可点击 CVD 重新选择。");
            }
        }
    }
    void Rebuild(){last=tape.At(idx);for(int i=0;i<2;i++){Frame(i);charts[i].Account=broker;}UpdateAll();}
    void Frame(int id){string tf=frames[id].Text.Trim();Time.Duration(tf);if(tape!=null){charts[id].S=Series.Build(tape,idx,tf);charts[id].ResetView();RebuildCvd();}frames[id].Text=tf;}
    void Save(){
        if(tape==null||charts[0].S==null||charts[1].S==null)return;
        var ob=new Session{Key=key,ProjectName=projectName,RunName=runName,Started=started,MarkPrice=last.P,T=last.T,Ordinal=idx-tape.Lower(last.T),Broker=broker,Frame1=charts[0].S.Frame,Frame2=charts[1].S.Frame,Draw1=charts[0].Drawings,Draw2=charts[1].Drawings,View1=charts[0].Panes,View2=charts[1].Panes};
        ob.CvdSpot=cvdSpot;
        WriteSession(SessionPath(key,runId),ob);saved=DateTime.UtcNow;
    }
    void UpdateAll(){
        if(futuresFlow!=null)futuresFlow.Advance(idx+1);
        if(spotFlow!=null)spotFlow.Advance(spotTape.Count,last.T);
        title.Text=key;Text=runId==null?"TickReplay · 自由回测":"TickReplay · "+projectName+" / "+runName;clock.Text=Time.Date(last.T).ToString("yyyy-MM-dd HH:mm:ss.ffffff")+" UTC     最新 "+last.P.ToString("0.########")+"     "+(idx+1).ToString("N0")+" / "+tape.Count.ToString("N0");
        account.Text=string.Format("权益 {0:N2}     余额 {1:N2}     {2}     均价 {3:0.########}     名义价值 {4:N2}     浮盈亏 {5:N2}     最大回撤 {6:P2}     {7}",broker.Equity(last.P),broker.Balance,broker.Qty==0?"空仓":(broker.Qty>0?"多仓 ":"空头 ")+Math.Abs(broker.Qty),broker.Entry,Math.Abs(broker.Qty)*last.P,broker.Floating(last.P),broker.MaxDD,broker.Message);
        foreach(var c in charts)c.Invalidate();
    }
    void Advance(){idx++;last=tape.At(idx);var b=new Bar(last.T,idx,last);foreach(var c in charts)c.S.Add(b);broker.OnTick(last);}
    void Pause(bool save){timer.Stop();watch.Stop();nextBarFrom=null;play.Text="播放";if(save)Save();}
    void Toggle(){Require();if(timer.Enabled){Pause(true);return;}if(idx==tape.Count-1){Note("已到数据末尾");return;}simStart=last.T;watch.Restart();timer.Start();play.Text="暂停";}
    void Step(){Require();Pause(false);if(idx+1<tape.Count)Advance();else Note("已到数据末尾");UpdateAll();Save();}
    void NextBar(){
        Require();Pause(false);if(idx+1>=tape.Count){Note("已到数据末尾");return;}
        nextBarFrom=charts[0].S.B.Last().T;timer.Start();play.Text="暂停";PlayFrame();
    }
    long PlaybackTime(){return simStart+(long)(watch.Elapsed.TotalMilliseconds*1000*rate);}
    void ChangeSpeed(){
        if(timer.Enabled&&!nextBarFrom.HasValue){
            simStart=PlaybackTime();
            watch.Restart();
        }
        rate=PlaybackRates[speed.Value];
        speedLabel.Text=rate.ToString("0.##",CultureInfo.InvariantCulture)+"×";
    }
    void PlayFrame(){
        long goal=PlaybackTime();int budget=20000;
        while(budget-->0&&idx+1<tape.Count&&(nextBarFrom.HasValue||tape.At(idx+1).T<=goal)){
            Advance();
            if(nextBarFrom.HasValue&&charts[0].S.B.Last().T!=nextBarFrom.Value){Pause(true);break;}
        }
        UpdateAll();if(idx+1==tape.Count){Pause(true);Note("已到数据末尾，持仓按最后一笔成交估值");}else if((DateTime.UtcNow-saved).TotalSeconds>30)Save();
    }
    void Order(int side){Require();if(idx>=tape.Count-1)throw new Exception("行情已结束，没有下一笔成交。");broker.Order(side,(double)qty.Value,(double)stop.Value,(double)target.Value,last.P);UpdateAll();Save();}
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
        if((ActiveControl is TextBoxBase)||(ActiveControl is NumericUpDown)||(ActiveControl is ComboBox))return base.ProcessCmdKey(ref msg,keyData);
        if(keyData==Keys.Up||keyData==Keys.Down){
            int step=keyData==Keys.Up?1:-1;
            speed.Value=Math.Max(speed.Minimum,Math.Min(speed.Maximum,speed.Value+step));
            return true;
        }
        if(keyData==Keys.Delete&&activeChart.Focused){activeChart.DeleteSelection();return true;}if(keyData==Keys.Space){Guard(Toggle);return true;}if(keyData==Keys.Right){Guard(Step);return true;}if(keyData==Keys.Escape){foreach(var c in charts)c.Cancel();return true;}return base.ProcessCmdKey(ref msg,keyData);
    }
    [STAThread] static void Main(){System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);using(var mutex=new System.Threading.Mutex(false,"Local\\TickReplay-"+AppDomain.CurrentDomain.BaseDirectory.GetHashCode())){if(!mutex.WaitOne(0)){MessageBox.Show("此目录的 TickReplay 已经打开。");return;}Application.Run(new App());}}
}}

