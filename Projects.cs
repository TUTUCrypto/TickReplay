using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace TickReplay {
public class RunSummary {
    public string Id,Project,Name,Key;
    public long Start,Cursor;
    public int Trades,Wins,Losses;
    public double Capital,Equity,Drawdown,Gain,Loss;
    public static RunSummary From(string id,Session s){
        var b=s.Broker;var win=b.Deals.Where(d=>d.Net>0).ToList();var loss=b.Deals.Where(d=>d.Net<0).ToList();
        return new RunSummary{Id=id,Project=s.ProjectName,Name=s.RunName,Key=s.Key,Start=s.Started,Cursor=s.T,
            Capital=b.Capital,Equity=b.Equity(s.MarkPrice),Drawdown=b.MaxDD,Trades=b.Deals.Count,Wins=win.Count,Losses=loss.Count,Gain=win.Sum(d=>d.Net),Loss=-loss.Sum(d=>d.Net)};
    }
    public string Payoff(){return Wins>0&&Losses>0?((Gain/Wins)/(Loss/Losses)).ToString("0.00"):"—";}
}
public partial class App {
    string SessionPath(string symbol,string id){
        if(id==null)return Path.Combine(sessions,symbol+".xml");
        Guid guid;if(!Guid.TryParseExact(id,"N",out guid))throw new IOException("回测编号无效。");
        return Path.Combine(sessions,"projects",guid.ToString("N")+".xml");
    }
    static void Commit(string dst){if(File.Exists(dst))File.Replace(dst+".tmp",dst,null);else File.Move(dst+".tmp",dst);}
    static readonly XmlSerializer Serializer=new XmlSerializer(typeof(Session));
    static void WriteSession(string dst,Session s){
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        using(var f=File.Create(dst+".tmp"))Serializer.Serialize(f,s);Commit(dst);
    }
    List<RunSummary> Runs(){
        string dir=Path.Combine(sessions,"projects");var rows=new List<RunSummary>();if(!Directory.Exists(dir))return rows;
        foreach(string p in Directory.GetFiles(dir,"*.xml").OrderByDescending(File.GetLastWriteTimeUtc)){
            using(var f=File.OpenRead(p))rows.Add(RunSummary.From(Path.GetFileNameWithoutExtension(p),(Session)Serializer.Deserialize(f)));
        }
        return rows;
    }
    void CreateRun(string project,string name,string symbol,long start,Broker fresh){
        project=project.Trim();name=name.Trim();
        if(project.Length==0||name.Length==0)throw new ArgumentException("请填写项目名称和本次回测名称。");
        var same=Runs().Where(r=>string.Equals(r.Project,project,StringComparison.OrdinalIgnoreCase)).ToList();
        if(same.Any(r=>string.Equals(r.Name,name,StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("该项目已有同名回测，请换一个场次名。");
        if(same.Count>0)project=same[0].Project;
        Session state;
        using(var source=new Tape(Path.Combine(data,symbol))){
            if(start/1000000<source.At(0).T/1000000||start>source.At(source.Count-1).T)throw new ArgumentException("起点超出缓存范围。");
            var i=source.Lower(start);var tick=source.At(i);fresh.Mark(tick,true);
            state=new Session{Key=symbol,ProjectName=project,RunName=name,Started=tick.T,T=tick.T,Ordinal=i-source.Lower(tick.T),
                MarkPrice=tick.P,Broker=fresh,Frame1=charts[0].S==null?"1m":charts[0].S.Frame,Frame2=charts[1].S==null?"15m":charts[1].S.Frame};
        }
        Save();string id=Guid.NewGuid().ToString("N");WriteSession(SessionPath(symbol,id),state);OpenSession(symbol,id);
    }
    void NewSession(){NewRun(projectName);}
    void NewRun(string chosenProject){
        Pause(true);var markets=CacheMarket.Read(data);
        if(markets.Count==0)throw new InvalidOperationException("请先下载或导入行情。");
        var runs=Runs();using(var f=new Form{Text="新建项目回测",Width=590,Height=490,StartPosition=FormStartPosition.CenterParent,Font=Font}){
            var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};f.Controls.Add(panel);
            var project=new ComboBox{Width=255,MaxLength=80};project.Items.AddRange(runs.Select(r=>r.Project).Distinct().OrderBy(v=>v).ToArray());
            project.Text=chosenProject??"";var name=new TextBox{Width=255,MaxLength=80,Text="复盘 "+DateTime.Now.ToString("yyyy-MM-dd HHmmss")};
            var symbol=new ComboBox{Width=255,DropDownStyle=ComboBoxStyle.DropDownList};symbol.Items.AddRange(markets.Select(m=>m.Key).ToArray());
            var start=new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="yyyy-MM-dd HH:mm:ss",Width=190};
            var range=new Label{AutoSize=true};symbol.SelectedIndexChanged+=(s,e)=>{
                var m=markets[symbol.SelectedIndex];range.Text="可用 UTC    "+CacheMarket.Stamp(m.First)+" 至 "+CacheMarket.Stamp(m.Last);
                start.Value=Time.Date(m.Key==key?last.T:m.First);
            };symbol.SelectedIndex=Math.Max(0,markets.FindIndex(m=>m.Key==key));
            var cash=Num(1,1000000000,(decimal)broker.Capital,2);var fee=Num(0,1000,(decimal)broker.FeeBps,2);
            var slip=Num(0,1000,(decimal)broker.SlipBps,2);var lev=Num(1,200,(decimal)broker.Leverage,0);
            var labels=new[]{"项目（可输入新名称）","本次回测名称","缓存行情","开始时间 UTC","初始资金（报价币）","单边手续费（bp）","单边滑点（bp）","模拟杠杆上限"};
            Control[] items={project,name,symbol,start,cash,fee,slip,lev};
            for(int i=0;i<items.Length;i++){var row=new FlowLayoutPanel{AutoSize=true};row.Controls.Add(new Label{Width=148,Text=labels[i]});row.Controls.Add(items[i]);panel.Controls.Add(row);}
            panel.Controls.Add(range);var ok=new Button{AutoSize=true,Text="创建并开始回测"};panel.Controls.Add(ok);
            ok.Click+=(s,e)=>{try{
                CreateRun(project.Text,name.Text,symbol.Text,Time.Us(start.Value),new Broker{Capital=(double)cash.Value,Balance=(double)cash.Value,Peak=(double)cash.Value,FeeBps=(double)fee.Value,SlipBps=(double)slip.Value,Leverage=(double)lev.Value});
                f.DialogResult=DialogResult.OK;
            }catch(Exception ex){MessageBox.Show(f,ex.Message,"新建回测");}};f.AcceptButton=ok;f.ShowDialog(this);
        }
    }
    void Projects(){
        Pause(true);var runs=Runs();
        using(var f=new Form{Text="项目管理 · 回测对比",Width=1120,Height=520,MinimumSize=new Size(820,380),StartPosition=FormStartPosition.CenterParent,Font=Font}){
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1,Padding=new Padding(10)};
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));f.Controls.Add(layout);
            var top=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true};var filter=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=220};
            filter.Items.Add("全部项目");filter.Items.AddRange(runs.Select(r=>r.Project).Distinct().OrderBy(v=>v).ToArray());
            var create=new Button{Text="新建项目 / 回测",AutoSize=true};var open=new Button{Text="继续选中回测",AutoSize=true};top.Controls.AddRange(new Control[]{filter,create,open});layout.Controls.Add(top,0,0);
            var grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,BackgroundColor=Color.White};
            foreach(string label in new[]{"项目","回测","品种","起点 UTC","进度 UTC","已平仓","胜率","收益率¹","平均盈亏比","最大回撤"})grid.Columns.Add(label,label);
            layout.Controls.Add(grid,0,1);var sum=new Label{AutoSize=true,Padding=new Padding(0,7,0,3)};layout.Controls.Add(sum,0,2);
            filter.SelectedIndexChanged+=(s,e)=>{
                var view=runs.Where(r=>filter.SelectedIndex==0||r.Project==filter.Text).ToList();grid.Rows.Clear();
                foreach(var r in view){
                    int i=grid.Rows.Add(r.Project,r.Name,r.Key,CacheMarket.Stamp(r.Start),CacheMarket.Stamp(r.Cursor),r.Trades,r.Trades==0?"—":((double)r.Wins/r.Trades).ToString("P1"),(r.Equity/r.Capital-1).ToString("P2"),r.Payoff(),r.Drawdown.ToString("P2"));
                    grid.Rows[i].Tag=r;if(r.Id==runId)grid.CurrentCell=grid.Rows[i].Cells[0];
                }
                int n=view.Sum(r=>r.Trades),wins=view.Sum(r=>r.Wins),losses=view.Sum(r=>r.Losses);
                var keys=view.Select(r=>r.Key).Distinct().Count();double gain=view.Sum(r=>r.Gain),loss=view.Sum(r=>r.Loss);
                string ratio=keys==1&&wins>0&&losses>0?((gain/wins)/(loss/losses)).ToString("0.00"):"—";
                sum.Text=string.Format("{0} 场   ·   已平仓 {1} 笔   ·   合计胜率 {2}   ·   同品种合计平均盈亏比 {3}      ¹ 收益率按当前权益计算，包含浮盈亏。",view.Count,n,n==0?"—":((double)wins/n).ToString("P1"),ratio);
                open.Enabled=view.Count>0;
            };
            int sel=projectName==null?0:filter.Items.IndexOf(projectName);filter.SelectedIndex=Math.Max(0,sel);
            RunSummary chosen=null;bool newRun=false;
            Action pick=()=>{if(grid.CurrentRow!=null){chosen=(RunSummary)grid.CurrentRow.Tag;f.DialogResult=DialogResult.OK;}};
            open.Click+=(s,e)=>pick();grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)pick();};
            create.Click+=(s,e)=>{newRun=true;f.DialogResult=DialogResult.OK;};
            f.ShowDialog(this);if(newRun)NewRun(filter.SelectedIndex==0?null:filter.Text);else if(chosen!=null)OpenSession(chosen.Key,chosen.Id);
        }
    }
}
}
