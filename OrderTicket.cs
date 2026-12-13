using System;
using System.Drawing;
using System.Windows.Forms;

namespace TickReplay {
internal sealed class OrderTicket : Form {
    readonly Broker account;
    readonly double last;
    readonly ComboBox direction=Choice("买入开多","卖出开空");
    readonly ComboBox kind=Choice("市价","限价","突破市价","触发限价");
    readonly ComboBox mode=Choice("指定数量","权益比例 (%)","固定风险金额");
    readonly NumericUpDown limit=Number(),trigger=Number(),stop=Number(),target=Number(),size=Number();
    readonly Label sizeLabel=new Label{AutoSize=true,Anchor=AnchorStyles.Left};
    readonly TextBox note=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,Height=64};
    readonly Label preview=new Label{AutoSize=false,Dock=DockStyle.Fill,Padding=new Padding(9,7,3,0),BackColor=Chart.Bg};
    readonly Button confirm=new Button{Text="提交模拟订单",AutoSize=true,Height=32};
    readonly double[] amounts;
    int previousMode;
    public OrderPlan Result {get;private set;}
    static ComboBox Choice(params string[] items){
        var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        box.Items.AddRange(items);
        return box;
    }
    static NumericUpDown Number(){
        return new NumericUpDown{DecimalPlaces=8,Increment=.01m,Maximum=decimal.MaxValue};
    }
    static void AddField(TableLayoutPanel grid,int row,string title,Control field){
        field.Dock=DockStyle.Fill;
        field.AccessibleName=title;
        grid.Controls.Add(new Label{Text=title,AutoSize=true,Anchor=AnchorStyles.Left},0,row);
        grid.Controls.Add(field,1,row);
    }
    public OrderTicket(Broker broker,double price,OrderPlan initial,double manualQuantity){
        account=broker;last=price;
        Text="模拟下单 · 最新价 "+last.ToString("0.########");
        StartPosition=FormStartPosition.CenterParent;
        Font=new Font("Microsoft YaHei UI",9);
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(450,552);
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MinimizeBox=MaximizeBox=false;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=2,RowCount=11};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,125));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<8;i++)layout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,70));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
        Controls.Add(layout);
        AddField(layout,0,"方向",direction);
        AddField(layout,1,"订单类型",kind);
        AddField(layout,2,"触发价",trigger);
        AddField(layout,3,"限价",limit);
        AddField(layout,4,"止损价",stop);
        AddField(layout,5,"止盈价（0 关闭）",target);
        AddField(layout,6,"定仓方式",mode);
        layout.Controls.Add(sizeLabel,0,7);
        size.Dock=DockStyle.Fill;
        layout.Controls.Add(size,1,7);
        AddField(layout,8,"交易笔记",note);
        layout.Controls.Add(preview,0,9);
        layout.SetColumnSpan(preview,2);
        var buttons=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,Dock=DockStyle.Fill};
        var cancel=new Button{Text="取消",AutoSize=true,DialogResult=DialogResult.Cancel};
        buttons.Controls.AddRange(new Control[]{confirm,cancel});
        layout.Controls.Add(buttons,0,10);
        layout.SetColumnSpan(buttons,2);
        CancelButton=cancel;
        direction.SelectedIndex=initial.Side>0?0:1;
        kind.SelectedIndex=(int)initial.Kind;
        mode.SelectedIndex=previousMode=(int)initial.Mode;
        amounts=new[]{manualQuantity,broker.RiskPercent,broker.RiskCash};
        trigger.Value=(decimal)initial.Trigger;limit.Value=(decimal)initial.Limit;
        stop.Value=(decimal)initial.Stop;target.Value=(decimal)initial.Target;
        SetSizeMode();
        mode.SelectedIndexChanged+=(s,e)=>{
            amounts[previousMode]=(double)size.Value;
            previousMode=mode.SelectedIndex;
            SetSizeMode();
            RefreshEstimate();
        };
        direction.SelectedIndexChanged+=(s,e)=>RefreshEstimate();
        kind.SelectedIndexChanged+=(s,e)=>RefreshEstimate();
        foreach(var value in new[]{size,stop,target,limit,trigger})value.ValueChanged+=(s,e)=>RefreshEstimate();
        confirm.Click+=(s,e)=>{
            RefreshEstimate();
            if(!confirm.Enabled)return;
            Result=ReadPlan();
            DialogResult=DialogResult.OK;
        };
        RefreshEstimate();
    }
    void SetSizeMode(){
        bool percent=mode.SelectedIndex==(int)SizeMode.Percent;
        size.AccessibleName=sizeLabel.Text=percent?"风险比例 (%)":mode.SelectedIndex==0?"基础资产数量":"风险金额（报价币）";
        size.DecimalPlaces=percent?3:8;
        size.Increment=percent?.1m:mode.SelectedIndex==0?.01m:1m;
        size.Value=(decimal)amounts[mode.SelectedIndex];
    }
    OrderPlan ReadPlan(){
        return new OrderPlan{Kind=(EntryKind)kind.SelectedIndex,Side=direction.SelectedIndex==0?1:-1,
            Trigger=(double)trigger.Value,Limit=(double)limit.Value,Stop=(double)stop.Value,Target=(double)target.Value,
            Mode=(SizeMode)mode.SelectedIndex,Size=(double)size.Value,Note=note.Text};
    }
    void RefreshEstimate(){
        var plan=ReadPlan();
        trigger.Enabled=plan.IsStop;
        limit.Enabled=plan.IsLimit;
        confirm.Enabled=false;
        try{
            var estimate=account.Preview(plan,last);
            if(estimate.Margin+estimate.Entry*estimate.Quantity*account.FeeBps/10000>account.Balance+1e-10)
                throw new ArgumentException("可用模拟保证金不足，请减少数量。");
            string loss=plan.Stop>0?estimate.Loss.ToString("0.########"):"—";
            string profit=plan.Target>0?estimate.Profit.ToString("0.########"):"—";
            string ratio=estimate.Loss>0&&plan.Target>0?(estimate.Profit/estimate.Loss).ToString("0.00"):"—";
            preview.ForeColor=estimate.Capped?Color.Gold:Chart.Fg;
            preview.Text=string.Format("数量  {0:0.########}     预计入场  {1:0.########}\n保证金  {2:N2}     止损时双边手续费  {3}\n预计净亏  {4}      预计净利  {5}      盈亏比  {6}\n{7}",
                estimate.Quantity,estimate.Entry,estimate.Margin,plan.Stop>0?estimate.Fees.ToString("0.########"):"—",
                loss,profit,ratio,estimate.Capped?"已按可用保证金缩减数量。":"已计预计滑点和费用，跳价可能超出预算。");
            confirm.Enabled=true;
        }catch(ArgumentException ex){
            preview.ForeColor=Chart.Down;
            preview.Text=ex.Message;
        }
    }
}

public partial class App {
    void ShowTicket(Drawing drawing){
        Require();
        Pause(true);
        if(idx>=tape.Count-1)throw new InvalidOperationException("行情已结束，没有下一笔成交。");
        if(broker.Pending!=0||broker.Qty!=0)throw new InvalidOperationException("请先撤销待成交单或平掉当前持仓。");
        var plan=drawing!=null?OrderPlan.FromDrawing(drawing,last.P):
            new OrderPlan{Side=1,Mode=SizeMode.Percent,Limit=last.P,Trigger=last.P,
                Stop=(double)stop.Value,Target=(double)target.Value};
        using(var ticket=new OrderTicket(broker,last.P,plan,(double)qty.Value)){
            if(ticket.ShowDialog(this)!=DialogResult.OK)return;
            broker.Place(ticket.Result,last.P);
            UpdateAll();
            Save();
        }
    }
}
}
