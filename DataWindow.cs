using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TickReplay {
public class DataWindow:Form {
    readonly string root;
    TextBox symbol=new TextBox{Text="BTCUSDT",Width=105};
    ComboBox market=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=135};
    ListView list=Table();
    Button pause;CancellationTokenSource transfer;
    bool resumable;
    DateTimePicker from=new DateTimePicker(),to=new DateTimePicker();
    Label info=new Label{AutoSize=true,MaximumSize=new Size(670,90)};
    Button get,import,open;
    bool busy;public string Selected;
    static ListView Table(){return new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=false,GridLines=true};}
    static void RangeColumns(ListView v,string first){
        v.Columns.Add(first,150);v.Columns.Add("开始 UTC",166);v.Columns.Add("结束 UTC",166);v.Columns.Add("成交笔数",108,HorizontalAlignment.Right);
    }
    static FlowLayoutPanel Row(){return new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(6),WrapContents=false,AutoSize=true};}
    static Label Lab(string s){return new Label{Text=s,AutoSize=true,Margin=new Padding(3,7,3,3)};}
    static Button Btn(string s,EventHandler act){var b=new Button{Text=s,AutoSize=true,Height=30};b.Click+=act;return b;}
    public DataWindow(string data,string active){
        root=data;Directory.CreateDirectory(root);Text="行情数据 · UTC";Width=875;Height=510;MinimumSize=new Size(825,460);StartPosition=FormStartPosition.CenterParent;Font=new Font("Microsoft YaHei UI",9);
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(12)};
        for(int i=0;i<5;i++)grid.RowStyles.Add(new RowStyle(i==3?SizeType.Percent:SizeType.AutoSize,i==3?100:0));
        Controls.Add(grid);market.Items.AddRange(new object[]{"Binance USD-M","Binance 现货","其他交易所"});market.SelectedIndex=0;
        var a=Row();a.Controls.AddRange(new Control[]{Lab("市场"),market,Lab("品种"),symbol});grid.Controls.Add(a,0,0);
        var b=Row();foreach(var d in new[]{from,to}){d.Format=DateTimePickerFormat.Custom;d.CustomFormat="yyyy-MM-dd";d.Width=110;d.Value=DateTime.UtcNow.Date.AddDays(-2);}
        get=Btn("下载并缓存",async (s,e)=>await Work(true));import=Btn("导入 CSV / ZIP",async (s,e)=>await Work(false));
        pause=Btn("暂停",(s,e)=>{if(transfer!=null){pause.Enabled=false;info.Text="正在暂停并保留进度…";transfer.Cancel();}});pause.Enabled=false;
        b.Controls.AddRange(new Control[]{Lab("起始"),from,Lab("结束"),to,get,pause,import});grid.Controls.Add(b,0,1);
        RangeColumns(list,"品种");list.Columns.Add("缓存段数",85,HorizontalAlignment.Right);
        grid.Controls.Add(Lab("本机行情缓存"),0,2);grid.Controls.Add(list,0,3);
        var f=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.TopDown};
        open=Btn("使用选中行情",(s,e)=>Use());var actions=Row();actions.Controls.Add(open);actions.Controls.Add(Btn("查看各段时间",(s,e)=>Details()));f.Controls.Add(actions);f.Controls.Add(info);grid.Controls.Add(f,0,4);list.DoubleClick+=(s,e)=>Use();
        info.Text="支持多选。CSV 需 timestamp,price,qty，计算 CVD 还需 side（主动方向）或 isBuyerMaker。";
        RefreshList(active);FormClosing+=(s,e)=>{if(busy)e.Cancel=true;};
    }
    void RefreshList(string key){
        list.BeginUpdate();list.Items.Clear();
        try{
            foreach(var m in CacheMarket.Read(root)){
                var row=new ListViewItem(new[]{m.Key,CacheMarket.Stamp(m.First),CacheMarket.Stamp(m.Last),m.Count.ToString("N0"),m.Segments.Count.ToString()}){Tag=m};
                list.Items.Add(row);if(m.Key==key)row.Selected=true;
            }
            if(list.SelectedItems.Count==0&&list.Items.Count>0)list.Items[0].Selected=true;
        }finally{list.EndUpdate();}
    }
    CacheMarket Picked(){return list.SelectedItems.Count==0?null:(CacheMarket)list.SelectedItems[0].Tag;}
    void Use(){var m=Picked();if(busy||m==null)return;Selected=m.Key;DialogResult=DialogResult.OK;}
    void Details(){
        var m=Picked();if(m==null)return;
        using(var f=new Form{Text=m.Key+" · 各段实际成交时间（UTC）",Width=735,Height=430,Font=Font,StartPosition=FormStartPosition.CenterParent}){
            var table=Table();RangeColumns(table,"缓存段");int i=0;
            foreach(var seg in m.Segments)table.Items.Add(new ListViewItem(new[]{(++i).ToString(),CacheMarket.Stamp(seg.First),CacheMarket.Stamp(seg.Last),seg.Count.ToString("N0")}));
            f.Controls.Add(table);f.ShowDialog(this);
        }
    }
    void Report(string s){if(!IsDisposed)BeginInvoke((Action)(()=>{if(busy&&(transfer==null||!transfer.IsCancellationRequested))info.Text=s;}));}
    internal static void DownloadDay(string dir,string prefix,string sym,DateTime day,CancellationToken token,Action<string> report){
        string date=day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        string name=sym+"-trades-"+date+".zip";
        string url="https://data.binance.vision/data/"+(prefix=="UM"?"futures/um":"spot")+"/daily/trades/"+sym+"/"+name;
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(dir);
        string marker=Path.Combine(dir,name+".ok");
        if(File.Exists(marker)){
            string id=File.ReadAllText(marker).Trim();
            if(System.Text.RegularExpressions.Regex.IsMatch(id,@"^\d+_\d+\.tape$")&&
               File.Exists(Path.Combine(dir,id))&&File.Exists(Path.Combine(dir,Path.ChangeExtension(id,".cvd"))))return;
        }
        try{
            report("正在下载 "+name);
            string zip=ArchiveDownload.Fetch(url,Path.Combine(dir,"downloads"),token,report);
            report("正在索引 "+name);
            Ingest.Import(zip,dir,report,token.ThrowIfCancellationRequested,path=>File.WriteAllText(marker,Path.GetFileName(path)));
            File.Delete(zip);
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){throw new IOException(sym+" "+date+" 下载或导入失败："+ex.Message,ex);}
    }
    async Task Work(bool download){
        if(busy)return;string key=null;
        try{
            string sym=Ingest.Key(symbol.Text),prefix=new[]{"UM","SPOT","CUSTOM"}[market.SelectedIndex];key=prefix+"-"+sym;
            string dir=Path.Combine(root,key);string[] files=null;
            DateTime start=from.Value.Date,last=to.Value.Date;
            if(download){if(prefix=="CUSTOM")throw new Exception("其他交易所请导入通用逐笔 CSV。");if(last<start||last>=DateTime.UtcNow.Date)throw new Exception("请选择已经结束的 UTC 日期区间。");}
            else{
                using(var dlg=new OpenFileDialog{Filter="逐笔行情|*.csv;*.zip",Multiselect=true}){
                    if(dlg.ShowDialog(this)!=DialogResult.OK)return;files=dlg.FileNames;
                }
                foreach(string file in files){
                    string stem=Path.GetFileName(file);int pos=stem.IndexOf("-trades-",StringComparison.OrdinalIgnoreCase);
                    if(pos>0&&!stem.Substring(0,pos).Equals(sym,StringComparison.OrdinalIgnoreCase))throw new Exception("文件名品种与所填品种不符："+stem);
                }
            }
            busy=true;resumable=false;get.Enabled=import.Enabled=open.Enabled=false;
            symbol.Enabled=market.Enabled=from.Enabled=to.Enabled=false;
            transfer=download?new CancellationTokenSource():null;var token=download?transfer.Token:CancellationToken.None;
            pause.Enabled=download;info.Text="正在处理…";
            await Task.Run(()=>{
                if(download)for(var d=start;d<=last;d=d.AddDays(1)){
                    DownloadDay(dir,prefix,sym,d,token,Report);
                }
                else foreach(var path in files){Report("正在导入 "+Path.GetFileName(path));Ingest.Import(path,dir,Report);}
            });
            info.Text="处理完成，可选择下方按钮打开行情。";
        }catch(OperationCanceledException){resumable=true;info.Text="下载已暂停。点击继续下载可恢复；关闭窗口后也可重选相同品种及日期继续。";}
        catch(Exception ex){info.Text=ex.Message;MessageBox.Show(this,ex.Message,"行情数据");}
        finally{busy=false;if(transfer!=null){transfer.Dispose();transfer=null;}pause.Enabled=false;get.Text=resumable?"继续下载":"下载并缓存";symbol.Enabled=market.Enabled=from.Enabled=to.Enabled=get.Enabled=import.Enabled=open.Enabled=true;RefreshList(key);}
    }
}
}
