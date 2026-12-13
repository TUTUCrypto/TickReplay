using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TickReplay {
internal sealed class CvdWindow : Form {
    readonly string root,contract;
    readonly long[] dates;
    readonly TextBox symbol=new TextBox{Width=155};
    readonly Label status=new Label{AutoSize=true,MaximumSize=new Size(500,0)};
    readonly Button both=new Button{AutoSize=true},only=new Button{AutoSize=true},off=new Button{Text="关闭 CVD",AutoSize=true};
    readonly Button cancel=new Button{Text="取消",AutoSize=true};
    CancellationTokenSource transfer;
    public string Choice;
    public CvdWindow(string data,string key,Tape source,string current){
        root=data;
        contract=key.Substring(3);
        dates=source.Minutes.Select(m=>m.T/CvdFeed.Day).Distinct().ToArray();
        Text="CVD · "+contract;
        Font=new Font("Microsoft YaHei UI",9);
        StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MinimizeBox=MaximizeBox=false;
        ClientSize=new Size(538,245);
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,
            WrapContents=false,Padding=new Padding(12),AutoScroll=true};
        Controls.Add(panel);
        string range=Time.Date(dates.First()*CvdFeed.Day).ToString("yyyy-MM-dd")+" 至 "+
            Time.Date(dates.Last()*CvdFeed.Day).ToString("yyyy-MM-dd");
        panel.Controls.Add(new Label{Text="要同时显示现货 CVD 吗？   "+range+" UTC · "+dates.Length+" 天",AutoSize=true});
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
        row.Controls.Add(new Label{Text="币安现货交易对",AutoSize=true,Margin=new Padding(0,7,4,0)});
        symbol.Text=string.IsNullOrEmpty(current)?contract:current;
        row.Controls.Add(symbol);
        panel.Controls.Add(row);
        panel.Controls.Add(new Label{Text="双窗按各自成交数量累计。优先用本机缓存，缺少的日期从币安下载。",AutoSize=true});
        var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
        both.Text="双窗（缺少时下载现货）";
        only.Text="仅合约 CVD";
        off.Visible=current!=null;
        actions.Controls.AddRange(new Control[]{both,only,off,cancel});
        panel.Controls.Add(actions);
        panel.Controls.Add(status);
        status.Text=source.Files.Any(f=>!File.Exists(Path.ChangeExtension(f,".cvd")))?
            "旧合约缓存缺少方向，两种模式均需补下载原始成交。也可先重新导入原始 ZIP。":
            "选择仅合约时无需下载现货。若该品种没有对应现货，请选择仅合约。";
        both.Click+=async (s,e)=>await Prepare(true);
        only.Click+=async (s,e)=>await Prepare(false);
        off.Click+=(s,e)=>{Choice=null;DialogResult=DialogResult.OK;};
        CancelButton=cancel;
        cancel.DialogResult=DialogResult.None;
        cancel.Click+=(s,e)=>{if(transfer==null)DialogResult=DialogResult.Cancel;else transfer.Cancel();};
        FormClosing+=(s,e)=>{if(transfer!=null){transfer.Cancel();e.Cancel=true;}};
    }
    internal static bool Covers(string file,HashSet<long> days){
        var bounds=Path.GetFileNameWithoutExtension(file).Split('_');
        long start=long.Parse(bounds[0])/CvdFeed.Day,end=long.Parse(bounds[1])/CvdFeed.Day;
        for(long d=start;d<=end;d++)if(days.Contains(d))return true;
        return false;
    }
    internal static long[] Missing(string dir,long[] required){
        if(!Directory.Exists(dir))return required;
        var ready=new HashSet<long>();
        var incomplete=new HashSet<long>();
        foreach(var file in Directory.GetFiles(dir,"*.tape")){
            var set=File.Exists(Path.ChangeExtension(file,".cvd"))?ready:incomplete;
            using(var reader=new BinaryReader(File.OpenRead(file))){
                if(reader.ReadInt32()!=Ingest.Magic)throw new IOException("行情缓存格式错误。");
                long count=reader.ReadInt64();
                reader.BaseStream.Position=Ingest.Header+count*Ingest.Record;
                int minutes=reader.ReadInt32();
                for(int i=0;i<minutes;i++){
                    set.Add(reader.ReadInt64()/CvdFeed.Day);
                    reader.BaseStream.Seek(8*8,SeekOrigin.Current);
                }
            }
        }
        return required.Where(d=>!ready.Contains(d)||incomplete.Contains(d)).ToArray();
    }
    void EnsureDays(string market,string pair,CancellationToken token,Action<string> report){
        string dir=Path.Combine(root,market+"-"+pair);
        var missing=Missing(dir,dates);
        foreach(long day in missing){
            token.ThrowIfCancellationRequested();
            DataWindow.DownloadDay(dir,market,pair,Time.Date(day*CvdFeed.Day),token,report);
        }
        if(missing.Length>0&&Missing(dir,dates).Length>0)
            throw new IOException(pair+" 仍缺少主动方向，请重新导入含方向的原文件。");
    }
    async Task Prepare(bool withSpot){
        if(transfer!=null)return;
        bool done=false;
        try{
            string pair=withSpot?Ingest.Key(symbol.Text):"";
            transfer=new CancellationTokenSource();
            var token=transfer.Token;
            both.Enabled=only.Enabled=off.Enabled=symbol.Enabled=false;
            cancel.Text="暂停";
            status.Text="正在检查本机逐笔数据…";
            IProgress<string> progress=new Progress<string>(s=>{if(!IsDisposed&&transfer!=null&&!token.IsCancellationRequested)status.Text=s;});
            await Task.Run(()=>{
                EnsureDays("UM",contract,token,progress.Report);
                if(withSpot)EnsureDays("SPOT",pair,token,progress.Report);
                token.ThrowIfCancellationRequested();
            });
            Choice=pair;
            done=true;
        }catch(OperationCanceledException){status.Text="下载已暂停，重新选择原模式可继续。";}
        catch(Exception ex){
            status.Text=ex.Message+(withSpot?"\n可检查现货交易对、重新尝试或选择仅合约 CVD。":"\n可先导入含主动方向的原始成交文件。");
        }finally{
            if(transfer!=null){transfer.Dispose();transfer=null;}
            both.Enabled=only.Enabled=off.Enabled=symbol.Enabled=true;
            cancel.Text="取消";
        }
        if(done)DialogResult=DialogResult.OK;
    }
}

public partial class App {
    // null disables the indicator, an empty string means futures only.
    string cvdSpot;
    Tape spotTape;
    CvdFeed futuresFlow,spotFlow;
    readonly Button cvdButton;
    void ConfigureCvd(){
        Require();
        Pause(true);
        if(!key.StartsWith("UM-"))throw new InvalidOperationException("请先在行情数据中打开 Binance USD-M 合约。");
        using(var dialog=new CvdWindow(data,key,tape,cvdSpot)){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            SetCvd(dialog.Choice);
            Save();
        }
    }
    void ReleaseCvd(){
        if(futuresFlow!=null)futuresFlow.Dispose();
        if(spotFlow!=null)spotFlow.Dispose();
        if(spotTape!=null)spotTape.Dispose();
        futuresFlow=spotFlow=null;
        spotTape=null;
        cvdSpot=null;
        cvdButton.Text="CVD…";
        foreach(var chart in charts){
            chart.ContractCvd=chart.SpotCvd=null;
            chart.Invalidate();
        }
    }
    void SetCvd(string pair){
        if(pair==null){ReleaseCvd();return;}
        CvdFeed next=null,other=null;
        Tape spot=null;
        try{
            next=new CvdFeed(tape,0);
            if(pair.Length>0){
                pair=Ingest.Key(pair);
                var days=new HashSet<long>(tape.Minutes.Select(m=>m.T/CvdFeed.Day));
                string dir=Path.Combine(data,"SPOT-"+pair);
                if(CvdWindow.Missing(dir,days.ToArray()).Length>0)throw new IOException("现货数据不齐，请打开 CVD 补下载。");
                spot=new Tape(dir,file=>CvdWindow.Covers(file,days));
                long start=spot.Lower(tape.At(0).T);
                if(start>=spot.Count||spot.At(start).T>tape.At(tape.Count-1).T)throw new IOException("现货与合约没有重叠的成交时间。");
                other=new CvdFeed(spot,start,days);
            }
            string a=charts[0].S.Frame,b=charts[1].S.Frame;
            next.Build(a,b,idx+1);
            if(other!=null)other.Build(a,b,spot.Lower(last.T+1));
        }catch{
            if(other!=null)other.Dispose();
            if(spot!=null)spot.Dispose();
            if(next!=null)next.Dispose();
            throw;
        }
        ReleaseCvd();
        futuresFlow=next;spotFlow=other;spotTape=spot;cvdSpot=pair;
        cvdButton.Text=other==null?"CVD · 合约":"CVD · 双窗";
        BindCvd();
    }
    void BindCvd(){
        for(int i=0;i<charts.Length;i++){
            charts[i].ContractCvd=futuresFlow.Views[i];
            charts[i].SpotCvd=spotFlow==null?null:spotFlow.Views[i];
            charts[i].SpotSymbol=cvdSpot;
            charts[i].Invalidate();
        }
    }
    void RebuildCvd(){
        if(futuresFlow==null)return;
        string a=charts[0].S.Frame,b=charts[1].S.Frame;
        futuresFlow.Build(a,b,idx+1);
        if(spotFlow!=null)spotFlow.Build(a,b,spotTape.Lower(last.T+1));
        BindCvd();
    }
}
}
