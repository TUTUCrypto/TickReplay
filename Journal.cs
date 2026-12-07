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
    public Journal(Broker b,Tick now,string key){
        Text="模拟交易统计 · "+key;Font=new Font("Microsoft YaHei UI",9);Width=990;Height=680;StartPosition=FormStartPosition.CenterParent;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=4,ColumnCount=1,Padding=new Padding(12)};
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,45));layout.RowStyles.Add(new RowStyle(SizeType.Percent,55));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));Controls.Add(layout);
        var wins=b.Deals.Where(d=>d.Net>0).ToList();var losses=b.Deals.Where(d=>d.Net<0).ToList();int n=b.Deals.Count;
        double gains=wins.Sum(d=>d.Net),loss=-losses.Sum(d=>d.Net);
        string payoff=wins.Count>0&&losses.Count>0?V((gains/wins.Count)/(loss/losses.Count)):"—";
        string pf=loss>0?V(gains/loss):gains>0?"∞":"—";
        var r=b.Deals.Where(d=>d.InitialRisk>0).ToList();
        layout.Controls.Add(new Label{AutoSize=true,Padding=new Padding(0,3,0,9),Text=string.Format("权益  {0:N2}     净收益  {1:N2}     已平仓  {2}     胜率  {3}     平均盈亏比  {4}     利润因子  {5}\n最大回撤  {6:P2}     最大回撤额  {7:N2}     平均 R  {8}（{9} 笔有初始止损）     权益曲线 · UTC",b.Equity(now.P),b.Equity(now.P)-b.Capital,n,n==0?"—":((double)wins.Count/n).ToString("P1"),payoff,pf,b.MaxDD,b.MaxDDCash,r.Count>0?V(r.Average(d=>d.R)):"—",r.Count)},0,0);
        var plot=new Plot();plot.Points.AddRange(b.Curve);plot.Points.Add(new Sample(now.T,b.Equity(now.P)));layout.Controls.Add(plot,0,1);
        var table=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=false,ReadOnly=true,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,BackgroundColor=Color.White};
        string[] headers={"开仓 UTC","平仓 UTC","方向","数量","入场","出场","手续费","净盈亏","R","平仓原因"};
        foreach(var h in headers)table.Columns.Add(h,h);
        foreach(var d in b.Deals.AsEnumerable().Reverse())table.Rows.Add(Time.Date(d.Start).ToString("MM-dd HH:mm:ss.fff"),Time.Date(d.End).ToString("MM-dd HH:mm:ss.fff"),d.Side>0?"多":"空",d.Qty,d.Entry,d.Exit,V(d.Fees),V(d.Net),V(d.R),d.Reason);
        layout.Controls.Add(table,0,2);var export=new Button{Text="导出交易 CSV",AutoSize=true};layout.Controls.Add(export,0,3);
        export.Click+=(s,e)=>{using(var dlg=new SaveFileDialog{Filter="CSV|*.csv",FileName=key+"-trades.csv"})if(dlg.ShowDialog(this)==DialogResult.OK){
            using(var f=new StreamWriter(dlg.FileName,false,new UTF8Encoding(true))){
                f.WriteLine(string.Join(",",headers));foreach(var d in b.Deals)f.WriteLine(string.Join(",",new[]{Time.Date(d.Start).ToString("o"),Time.Date(d.End).ToString("o"),d.Side>0?"多":"空",d.Qty.ToString("R",CultureInfo.InvariantCulture),d.Entry.ToString("R",CultureInfo.InvariantCulture),d.Exit.ToString("R",CultureInfo.InvariantCulture),d.Fees.ToString("R",CultureInfo.InvariantCulture),d.Net.ToString("R",CultureInfo.InvariantCulture),double.IsNaN(d.R)?"":d.R.ToString("R",CultureInfo.InvariantCulture),d.Reason}));
            }
        }};
    }
}
}
