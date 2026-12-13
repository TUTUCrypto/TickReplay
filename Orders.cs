using System;

namespace TickReplay {
public enum EntryKind { Market, Limit, StopMarket, StopLimit }
public enum SizeMode { Units, Percent, Cash }

public sealed class OrderPlan {
    public int Side;
    public EntryKind Kind;
    public SizeMode Mode;
    public double Limit,Trigger,Stop,Target,Size;
    public string Note;
    public bool IsLimit {get{return Kind==EntryKind.Limit||Kind==EntryKind.StopLimit;}}
    public bool IsStop {get{return Kind==EntryKind.StopMarket||Kind==EntryKind.StopLimit;}}
    public static string KindName(EntryKind kind){
        switch(kind){
            case EntryKind.Limit:return "限价";
            case EntryKind.StopMarket:return "突破市价";
            case EntryKind.StopLimit:return "触发限价";
            default:return "市价";
        }
    }
    public static OrderPlan FromDrawing(Drawing drawing,double last){
        if(!drawing.ValidRisk())throw new ArgumentException("请检查盈亏比工具的三个价格。");
        int side=drawing.P>drawing.Q?1:-1;
        double distance=(drawing.P-last)*side;
        return new OrderPlan{Side=side,Stop=drawing.Q,Target=drawing.Goal,Trigger=drawing.P,Limit=drawing.P,
            Kind=distance>0?EntryKind.StopMarket:distance<0?EntryKind.Limit:EntryKind.Market,
            Mode=SizeMode.Percent,Size=1};
    }
}

public sealed class Estimate {
    public double Entry,Quantity,Loss,Profit,Margin,Fees,Budget;
    public bool Capped;
}

public partial class Broker {
    public double RiskPercent=1,RiskCash=100;
    public OrderPlan PendingPlan;
    public bool Triggered;
    public EntryKind EntryType;
    public string PositionNote;
    public double? Mfe,Mae;

    static bool Positive(double value){return value>0&&!double.IsInfinity(value);}
    static void CheckLevels(int side,double entry,double stop,double target){
        if(side!=1&&side!=-1)throw new ArgumentException("请选择多空方向。");
        if(stop!=0&&(!Positive(stop)||(stop-entry)*side>=0))
            throw new ArgumentException("多单止损应低于入场价，空单止损应高于入场价。");
        if(target!=0&&(!Positive(target)||(target-entry)*side<=0))
            throw new ArgumentException("止盈应位于入场价的盈利一侧。");
    }

    public Estimate Preview(OrderPlan plan,double last){
        int side=plan.Side;
        if(!Positive(last)||!Positive(plan.Size))throw new ArgumentException("请输入有效数量或风险预算。");
        if(plan.IsStop&&(!Positive(plan.Trigger)||(plan.Trigger-last)*side<=0))
            throw new ArgumentException("突破买入触发价须高于最新价，突破卖出触发价须低于最新价。");
        if(plan.IsLimit&&!Positive(plan.Limit))throw new ArgumentException("请填写限价。");
        if(plan.Kind==EntryKind.Limit&&(plan.Limit-last)*side>0)
            throw new ArgumentException("回调买入限价应不高于最新价，反弹卖出限价应不低于最新价。");
        double reference=plan.IsLimit?plan.Limit:plan.IsStop?plan.Trigger:last;
        CheckLevels(side,reference,plan.Stop,plan.Target);
        double entry=plan.IsLimit?reference:Fill(reference,side);
        double rate=FeeBps/10000;
        double exit=Fill(plan.Stop,-side);
        double unitLoss=plan.Stop==0?0:(entry-exit)*side+(entry+exit)*rate;
        double unitMargin=entry/Leverage+entry*rate;
        var result=new Estimate{Entry=entry,Quantity=plan.Size};
        if(plan.Mode!=SizeMode.Units){
            if(!Positive(unitLoss))throw new ArgumentException("请填写止损价来计算仓位。");
            if(plan.Mode==SizeMode.Percent&&plan.Size>100)throw new ArgumentException("风险比例不能超过 100%。");
            result.Budget=plan.Mode==SizeMode.Percent?Equity(last)*plan.Size/100:plan.Size;
            double desired=result.Budget/unitLoss;
            double maximum=Balance/unitMargin;
            result.Capped=desired>maximum;
            result.Quantity=Math.Floor(Math.Min(desired,maximum)*1e8)/1e8;
            if(!Positive(result.Quantity))throw new ArgumentException("当前预算或保证金不足，数量低于最小精度。");
        }
        result.Margin=result.Quantity*entry/Leverage;
        result.Loss=result.Quantity*unitLoss;
        result.Fees=result.Quantity*(entry+exit)*rate;
        if(plan.Target>0){
            double take=Fill(plan.Target,-side);
            result.Profit=result.Quantity*((take-entry)*side-(entry+take)*rate);
        }
        return result;
    }

    public void Place(OrderPlan plan,double last){
        if(Pending!=0)throw new InvalidOperationException("已有待成交单，请先撤单。");
        if(Qty!=0)throw new InvalidOperationException("已有持仓，请先平仓。");
        var estimate=Preview(plan,last);
        if(plan.Mode==SizeMode.Percent)RiskPercent=plan.Size;
        if(plan.Mode==SizeMode.Cash)RiskCash=plan.Size;
        Pending=plan.Side;
        WantQty=estimate.Quantity;WantStop=plan.Stop;WantTarget=plan.Target;
        PendingPlan=plan;
        Triggered=false;
        Message=PendingStatus();
    }
    public string PendingStatus(){
        if(PendingPlan==null)return Message;
        var plan=PendingPlan;
        string text=OrderPlan.KindName(plan.Kind)+(Pending==1?"买入 ":"卖出 ")+WantQty.ToString("0.########");
        if(plan.IsStop)text+=Triggered?" 已触发":" 触发 "+plan.Trigger;
        if(plan.IsLimit)text+=" 限价 "+plan.Limit;
        return text+" · 待成交";
    }
    public void CancelOrder(){
        if(Pending==0)throw new InvalidOperationException("当前没有待成交单。");
        ClearOrder();
        Message="待成交单已撤销";
    }
    void ClearOrder(){
        Pending=0;PendingPlan=null;Triggered=false;
        WantQty=WantStop=WantTarget=0;
    }

    bool Match(Tick tick){
        if(Pending==2){
            ClearOrder();
            Close(tick,"手动平仓");
            return true;
        }
        // Old sessions saved the side and quantities of pending market orders only.
        var plan=PendingPlan??new OrderPlan{Side=Pending};
        int side=Pending;
        if(plan.IsStop&&!Triggered){
            if((tick.P-plan.Trigger)*side<0)return false;
            Triggered=true;
            Message=PendingStatus();
        }
        if(plan.IsLimit&&(tick.P-plan.Limit)*side>0)return false;
        double price=Fill(tick.P,side);
        if(plan.IsLimit)price=side>0?Math.Min(price,plan.Limit):Math.Max(price,plan.Limit);
        double cost=WantQty*price,fee=cost*FeeBps/10000;
        if(cost/Leverage+fee>Balance+1e-10){
            ClearOrder();
            Message="下单失败：可用模拟保证金不足";
            return false;
        }
        Qty=side*WantQty;
        Entry=price;EntryTime=tick.T;EntryFee=fee;Balance-=fee;
        Stop=WantStop;Target=WantTarget;
        InitialRisk=Stop==0?0:Math.Abs(Entry-Stop)*WantQty;
        EntryType=plan.Kind;
        PositionNote=plan.Note;
        Mfe=Mae=0;
        ClearOrder();
        Message="开仓已成交";
        return true;
    }

    void TrackExcursion(double price){
        if(!Mfe.HasValue)return;
        double floating=Floating(price);
        Mfe=Math.Max(Mfe.Value,floating);
        Mae=Math.Min(Mae.Value,floating);
    }
}
}
