using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TickReplay {
public class Plot:Control {
    public List<Sample> Points=new List<Sample>();
    public Plot(){DoubleBuffered=true;Dock=DockStyle.Fill;BackColor=Chart.Bg;}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(Chart.Bg);if(Points.Count==0)return;
        double low=Points.Min(x=>x.E),high=Points.Max(x=>x.E),span=Math.Max(high-low,Math.Max(high*.0001,1e-9));low-=span*.12;high+=span*.12;
        long start=Points[0].T,elapsed=Math.Max(1,Points.Last().T-start);
        int w=Math.Max(1,Width-100),h=Math.Max(1,Height-42);
        using(var pen=new Pen(Chart.Up,2))using(var txt=new SolidBrush(Chart.Muted))using(var grid=new Pen(Chart.Grid)){
            for(int i=0;i<4;i++){float y=10+i*h/3f;g.DrawLine(grid,8,y,8+w,y);g.DrawString((high-i*(high-low)/3).ToString("N2"),Font,txt,w+12,y-6);}
            PointF? prev=null;foreach(var s in Points){var p=new PointF(8+(float)((s.T-start)/(double)elapsed*w),10+(float)((high-s.E)/(high-low)*h));if(prev.HasValue)g.DrawLine(pen,prev.Value,p);prev=p;}
            g.DrawString(Time.Date(start).ToString("MM-dd HH:mm"),Font,txt,8,h+14);
            g.DrawString(Time.Date(Points.Last().T).ToString("MM-dd HH:mm"),Font,txt,Math.Max(8,w-75),h+14);
        }
    }
}
public class Journal:Form {
    static string V(double x){return double.IsNaN(x)?"—":x.ToString("0.##");}
    public Journal(Broker b,Tick now,string key,Action save=null){
        Text="交易记录与统计 · "+key;Font=new Font("Microsoft YaHei UI",9);Width=1180;Height=740;MinimumSize=new Size(800,520);StartPosition=FormStartPosition.CenterParent;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=4,ColumnCount=1,Padding=new Padding(12)};
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,45));layout.RowStyles.Add(new RowStyle(SizeType.Percent,55));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));Controls.Add(layout);
        var wins=b.Deals.Where(d=>d.Net>0).ToList();var losses=b.Deals.Where(d=>d.Net<0).ToList();int n=b.Deals.Count;
        double gains=wins.Sum(d=>d.Net),loss=-losses.Sum(d=>d.Net);
        string payoff=wins.Count>0&&losses.Count>0?V((gains/wins.Count)/(loss/losses.Count)):"—";
        string pf=loss>0?V(gains/loss):gains>0?"∞":"—";
        var r=b.Deals.Where(d=>d.InitialRisk>0).ToList();
        int streak=0,longestLossStreak=0,days;
        foreach(var deal in b.Deals){
            streak=deal.Net<0?streak+1:0;
            longestLossStreak=Math.Max(longestLossStreak,streak);
        }
        double sharpe=b.DailySharpe(out days);
        string extra=string.Format("每笔净期望  {0}     最长连亏  {1}     日夏普（未年化）  {2}（{3} 个有效日收益）",
            n==0?"—":((gains-loss)/n).ToString("N2"),n==0?"—":longestLossStreak+" 笔",V(sharpe),days);
        layout.Controls.Add(new Label{AutoSize=true,Padding=new Padding(0,3,0,9),Text=string.Format("权益  {0:N2}     净收益  {1:N2}     已平仓  {2}     胜率  {3}     平均盈亏比  {4}     利润因子  {5}\n最大回撤  {6:P2}     最大回撤额  {7:N2}     平均 R  {8}（{9} 笔有初始止损）     权益曲线 · UTC",b.Equity(now.P),b.Equity(now.P)-b.Capital,n,n==0?"—":((double)wins.Count/n).ToString("P1"),payoff,pf,b.MaxDD,b.MaxDDCash,r.Count>0?V(r.Average(d=>d.R)):"—",r.Count)+"\n"+extra},0,0);
        var plot=new Plot();plot.Points.AddRange(b.Curve);plot.Points.Add(new Sample(now.T,b.Equity(now.P)));layout.Controls.Add(plot,0,1);
        var table=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=false,ReadOnly=true,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,BackgroundColor=Color.White};
        table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;table.MultiSelect=false;
        table.AllowUserToDeleteRows=false;
        foreach(var h in new[]{"状态","方向","开仓 UTC","净盈亏","R","MFE","MAE","MFE / R","MAE / R","交易笔记","订单","数量","入场","出场","手续费","平仓 UTC"}){
            table.Columns.Add(h,h);
            table.Columns[h].SortMode=DataGridViewColumnSortMode.NotSortable;
        }
        table.Columns["状态"].MinimumWidth=78;
        table.Columns["方向"].MinimumWidth=46;
        table.Columns["交易笔记"].AutoSizeMode=DataGridViewAutoSizeColumnMode.None;
        table.Columns["交易笔记"].Width=150;
        table.Columns["MFE"].ToolTipText="持仓期间最大浮盈，按逐笔价格计算";
        table.Columns["MAE"].ToolTipText="持仓期间最大浮亏，负值表示不利波动";
        if(b.PendingPlan!=null){
            var order=b.PendingPlan;
            var row=table.Rows[table.Rows.Add(b.Triggered?"已触发待成交":"待成交",order.Side>0?"多":"空","—","—","—","—","—","—","—",
                Summary(order.Note),OrderPlan.KindName(order.Kind),b.WantQty,order.IsLimit?order.Limit:order.IsStop?order.Trigger:now.P)];
            row.Tag=order;
        }
        if(b.Qty!=0){
            var row=table.Rows[table.Rows.Add("持仓中",b.Qty>0?"多":"空",Stamp(b.EntryTime),"—","—",Amount(b.Mfe),Amount(b.Mae),
                Multiple(b.Mfe,b.InitialRisk),Multiple(b.Mae,b.InitialRisk),Summary(b.PositionNote),OrderPlan.KindName(b.EntryType),
                Math.Abs(b.Qty),b.Entry,"—",V(b.EntryFee))];
            row.Tag=b;
        }
        foreach(var d in b.Deals.AsEnumerable().Reverse()){
            var row=table.Rows[table.Rows.Add(d.Reason,d.Side>0?"多":"空",Stamp(d.Start),Amount(d.Net),V(d.R),
                Amount(d.Mfe),Amount(d.Mae),Multiple(d.Mfe,d.InitialRisk),Multiple(d.Mae,d.InitialRisk),Summary(d.Note),
                OrderPlan.KindName(d.EntryType),d.Qty,d.Entry,d.Exit,V(d.Fees),Stamp(d.End))];
            row.Tag=d;
        }
        layout.Controls.Add(table,0,2);
        var actions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
        var edit=new Button{Text="打开交易笔记",AutoSize=true,Enabled=table.Rows.Count>0};
        var export=new Button{Text="导出已平仓 CSV",AutoSize=true};
        actions.Controls.AddRange(new Control[]{edit,export,new Label{AutoSize=true,Margin=new Padding(10,8,0,0),
            Text="双击记录可编辑笔记。MFE / MAE 按逐笔浮盈亏计算，R 以初始止损为准。"}});
        layout.Controls.Add(actions,0,3);
        edit.Click+=(s,e)=>EditNote(table.CurrentRow,save);
        table.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)EditNote(table.Rows[e.RowIndex],save);};
        export.Click+=(s,e)=>{using(var dlg=new SaveFileDialog{Filter="CSV|*.csv",FileName=key+"-trades.csv"})if(dlg.ShowDialog(this)==DialogResult.OK){
            try{Export(dlg.FileName,b.Deals);}catch(Exception ex){MessageBox.Show(this,ex.Message,"导出失败");}
        }};
    }
    static string Stamp(long time){return Time.Date(time).ToString("MM-dd HH:mm:ss.fff");}
    static string Amount(double? value){return value.HasValue?value.Value.ToString("0.########"):"—";}
    static string Multiple(double? value,double risk){return value.HasValue&&risk>0?V(value.Value/risk):"—";}
    static string Summary(string note){
        if(string.IsNullOrWhiteSpace(note))return "—";
        return note.Replace("\r","").Replace("\n"," · ");
    }
    void EditNote(DataGridViewRow row,Action save){
        if(row==null)return;
        var deal=row.Tag as Deal;
        var order=row.Tag as OrderPlan;
        var position=row.Tag as Broker;
        string original=deal!=null?deal.Note:order!=null?order.Note:position.PositionNote;
        Action<string> assign=text=>{
            if(deal!=null)deal.Note=text;
            else if(order!=null)order.Note=text;
            else position.PositionNote=text;
        };
        using(var dialog=new Form{Text="交易笔记 · "+row.Cells["方向"].Value+" · "+row.Cells["状态"].Value,
            Font=Font,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(580,350),MinimumSize=new Size(440,280),Padding=new Padding(12)}){
            var details=new Label{Dock=DockStyle.Top,Height=48,Text=string.Format(
                "入场  {0}      出场  {1}      净盈亏  {2}      R  {3}\n最大浮盈  {4}      最大浮亏  {5}",
                row.Cells["入场"].Value,row.Cells["出场"].Value,row.Cells["净盈亏"].Value,row.Cells["R"].Value,
                row.Cells["MFE"].Value,row.Cells["MAE"].Value)};
            var input=new TextBox{Multiline=true,AcceptsReturn=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Text=original??""};
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=37,FlowDirection=FlowDirection.RightToLeft};
            var apply=new Button{Text="保存笔记",AutoSize=true};
            var cancel=new Button{Text="取消",AutoSize=true,DialogResult=DialogResult.Cancel};
            buttons.Controls.AddRange(new Control[]{apply,cancel});
            dialog.Controls.AddRange(new Control[]{input,details,buttons});
            dialog.CancelButton=cancel;
            apply.Click+=(sender,args)=>{
                assign(input.Text);
                try{if(save!=null)save();}
                catch(Exception ex){assign(original);MessageBox.Show(dialog,ex.Message,"笔记保存失败");return;}
                row.Cells["交易笔记"].Value=Summary(input.Text);
                dialog.DialogResult=DialogResult.OK;
            };
            dialog.ShowDialog(this);
        }
    }
    static string Raw(double? value){
        return value.HasValue&&!double.IsNaN(value.Value)?value.Value.ToString("R",CultureInfo.InvariantCulture):"";
    }
    internal static void Export(string path,IEnumerable<Deal> deals){
        using(var file=new StreamWriter(path,false,new UTF8Encoding(true))){
            file.WriteLine("开仓 UTC,平仓 UTC,方向,数量,入场,出场,手续费,净盈亏,R,平仓原因,订单,MFE,MAE,MFE/R,MAE/R,交易笔记");
            foreach(var d in deals){
                string note=d.Note??"";
                if(note.TrimStart().Length>0&&"=+-@".IndexOf(note.TrimStart()[0])>=0)note="'"+note;
                file.WriteLine(string.Join(",",new[]{Time.Date(d.Start).ToString("o"),Time.Date(d.End).ToString("o"),
                    d.Side>0?"多":"空",Raw(d.Qty),Raw(d.Entry),Raw(d.Exit),Raw(d.Fees),Raw(d.Net),Raw(d.R),d.Reason,
                    OrderPlan.KindName(d.EntryType),Raw(d.Mfe),Raw(d.Mae),d.InitialRisk>0?Raw(d.Mfe/d.InitialRisk):"",
                    d.InitialRisk>0?Raw(d.Mae/d.InitialRisk):"","\""+note.Replace("\"","\"\"")+"\""}));
            }
        }
    }
}
}
