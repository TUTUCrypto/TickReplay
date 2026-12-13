using System;
using System.Collections.Generic;
using System.Linq;

namespace TickReplay {
public struct Indicator {
    public int N,Deltas,Signals;
    public double Prev,E20,E50,E100,E200,E12,E26,Gain,Loss,Rsi,Dif,Signal;
    static double Ema(double last,double price,int n,int count){return count==1?price:last+(price-last)*2/(n+1);}
    public Indicator Next(double price){
        var a=this;a.N++;a.E20=Ema(E20,price,20,a.N);a.E50=Ema(E50,price,50,a.N);
        a.E100=Ema(E100,price,100,a.N);a.E200=Ema(E200,price,200,a.N);
        a.E12=Ema(E12,price,12,a.N);a.E26=Ema(E26,price,26,a.N);
        a.Dif=a.E12-a.E26;a.Signals++;a.Signal=Ema(Signal,a.Dif,9,a.Signals);
        if(N>0){
            double delta=price-Prev,up=Math.Max(delta,0),dn=Math.Max(-delta,0);a.Deltas++;
            int k=Math.Min(a.Deltas,14);a.Gain=Gain+(up-Gain)/k;a.Loss=Loss+(dn-Loss)/k;
        }
        a.Rsi=a.Deltas<14?double.NaN:a.Loss==0?(a.Gain==0?50:100):100-100/(1+a.Gain/a.Loss);
        a.Prev=price;return a;
    }
}
public class Series {
    public readonly string Frame;
    public readonly List<Bar> B=new List<Bar>();
    public readonly List<Indicator> I=new List<Indicator>();
    public readonly List<double> CumV=new List<double>(),CumPV=new List<double>();
    readonly long width;
    public Series(string frame){width=Time.Duration(frame)*Time.Minute;Frame=frame;}
    public void Add(Bar b){
        b.T=Frame=="1M"||Frame=="1w"?Time.Bucket(b.T,Frame):b.T/width*width;int j=B.Count-1;
        if(j>=0&&B[j].T==b.T){var prev=B[j];prev.Add(b);B[j]=prev;}
        else{B.Add(b);I.Add(new Indicator());CumV.Add(0);CumPV.Add(0);j++;}
        I[j]=(j==0?new Indicator():I[j-1]).Next(B[j].C);
        CumV[j]=(j==0?0:CumV[j-1])+B[j].V;CumPV[j]=(j==0?0:CumPV[j-1])+B[j].PV;
    }
    public static Series Build(Tape tape,long cursor,string frame){
        var s=new Series(frame);
        foreach(var b in tape.Minutes){
            if(b.First>cursor)break;
            if(b.End<=cursor+1)s.Add(b);
            else{for(long i=b.First;i<=cursor;i++){var x=tape.At(i);s.Add(new Bar(x.T,i,x));}break;}
        }
        return s;
    }
    public int Index(long t){
        int l=0,h=B.Count;while(l<h){int m=l+(h-l)/2;if(B[m].T<t)l=m+1;else h=m;}return l;
    }
}
public class Deal{
    public double? Mfe,Mae;
    public string Note;
    public EntryKind EntryType;
    public long Start,End;
    public double Entry,Exit,Qty,Fees,Net,InitialRisk;
    public int Side;
    public string Reason;
    public double R{get{return InitialRisk>0?Net/InitialRisk:double.NaN;}}
}
public class Sample{public long T;public double E; public Sample(){} public Sample(long t,double e){T=t;E=e;}}
public partial class Broker{
    public double Capital=10000, FeeBps=5,SlipBps=0,Leverage=1, Balance=10000,Peak=10000,MaxDD,MaxDDCash;
    public double Qty,Entry,Stop,Target,EntryFee,InitialRisk;
    public long EntryTime;
    public int Pending; // 1 long, -1 short, 2 flatten
    public double WantQty,WantStop,WantTarget;
    public List<Deal> Deals=new List<Deal>();
    public List<Sample> Curve=new List<Sample>();
    const long UtcDay=1440*Time.Minute;
    public List<Sample> DailyMarks=new List<Sample>();
    public void MarkDay(long time,double equity){
        long day=time-time%UtcDay;
        Sample latest=DailyMarks.Count==0?null:DailyMarks[DailyMarks.Count-1];
        if(latest!=null&&latest.T==day)latest.E=equity;
        else DailyMarks.Add(new Sample(day,equity));
    }
    public double DailySharpe(out int count){
        count=0;
        double mean=0,sumSquares=0;
        // The final mark belongs to the current, unfinished replay day.
        for(int i=1;i<DailyMarks.Count-1;i++){
            Sample before=DailyMarks[i-1],close=DailyMarks[i];
            if(close.T-before.T!=UtcDay||before.E<=0)continue;
            double dailyReturn=close.E/before.E-1;
            double delta=dailyReturn-mean;
            mean+=delta/++count;
            sumSquares+=delta*(dailyReturn-mean);
        }
        if(count<2||sumSquares<=0)return double.NaN;
        double volatility=Math.Sqrt(sumSquares/(count-1));
        return volatility<1e-14?double.NaN:mean/volatility;
    }
    public string Message="";
    public double Floating(double p){return Qty*(p-Entry);}
    public double Equity(double p){return Balance+Floating(p);}
    public void Order(int side,double qty,double stop,double target,double last){
        if(side==2){
            if(Pending!=0)throw new Exception("已有待成交单。");
            if(Qty==0)throw new Exception("当前为空仓。");
            Pending=side;Message="已提交平仓，等待下一笔成交";
            return;
        }
        Place(new OrderPlan{Side=side,Size=qty,Stop=stop,Target=target},last);
    }
    public void SetProtection(double stop,double target,double last){
        if(Qty==0)throw new InvalidOperationException("当前没有持仓。");
        if(Pending==2)throw new InvalidOperationException("平仓单已提交，请先撤单。");
        if(double.IsNaN(stop)||double.IsInfinity(stop)||double.IsNaN(target)||double.IsInfinity(target)||stop<0||target<0)
            throw new ArgumentException("保护价必须为非负有限数值。");
        int side=Math.Sign(Qty);
        if(stop>0&&(stop-last)*side>=0||target>0&&(target-last)*side<=0)
            throw new ArgumentException(side>0?"多仓止损须低于最新价，止盈须高于最新价。":"空仓止损须高于最新价，止盈须低于最新价。");
        Stop=stop;Target=target;Message="持仓止盈止损已更新";
    }
    double Fill(double p,int side){return p*(1+side*SlipBps/10000);}
    void Close(Tick x,string reason){
        int side=Math.Sign(Qty);double p=Fill(x.P,-side),fee=Math.Abs(Qty)*p*FeeBps/10000,pl=Floating(p);
        Balance+=pl-fee;
        Deals.Add(new Deal{Start=EntryTime,End=x.T,Qty=Math.Abs(Qty),Side=side,Entry=Entry,Exit=p,
            Fees=EntryFee+fee,Net=pl-fee-EntryFee,InitialRisk=InitialRisk,Reason=reason,
            Mfe=Mfe,Mae=Mae,Note=PositionNote,EntryType=EntryType});
        PositionNote=null;Mfe=Mae=null;
        Qty=Entry=EntryFee=Stop=Target=InitialRisk=0;Message=reason+"已成交";
    }
    public void Mark(Tick x,bool force){
        double e=Equity(x.P);Peak=Math.Max(Peak,e);double loss=Peak-e;MaxDDCash=Math.Max(MaxDDCash,loss);
        if(Peak>0)MaxDD=Math.Max(MaxDD,loss/Peak);
        MarkDay(x.T,e);
        if(force||Curve.Count==0||x.T-Curve[Curve.Count-1].T>=Time.Minute)Curve.Add(new Sample(x.T,e));
    }
    public void OnTick(Tick x){
        if(Qty!=0)TrackExcursion(x.P);
        bool filled=Pending!=0&&Match(x);
        if(Qty!=0){
            if(filled)TrackExcursion(x.P);
            int side=Math.Sign(Qty);
            if(Stop>0&&(x.P-Stop)*side<=0){Close(x,"止损");filled=true;}
            else if(Target>0&&(x.P-Target)*side>=0){Close(x,"止盈");filled=true;}
        }
        Mark(x,filled);
    }
}
}
