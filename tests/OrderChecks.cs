using System;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using TickReplay;

class OrderChecks {
    static void Check(bool ok,string test){if(!ok)throw new Exception(test);}
    static void Equal(double actual,double expected,string test){Check(Math.Abs(actual-expected)<1e-7,test);}
    static Broker RoundTrip(Broker broker){
        var xml=new XmlSerializer(typeof(Broker));
        using(var stream=new MemoryStream()){
            xml.Serialize(stream,broker);
            stream.Position=0;
            return (Broker)xml.Deserialize(stream);
        }
    }
    static void Risk(int side){
        var broker=new Broker{FeeBps=5,SlipBps=10,Leverage=20};
        var plan=new OrderPlan{Side=side,Mode=SizeMode.Percent,Size=1,Stop=100-side*2,Target=100+side*4};
        var preview=broker.Preview(plan,100);
        Check(preview.Loss<=100.00000001&&preview.Loss>99.99999,"1 percent risk");
        broker.Place(plan,100);
        broker.OnTick(new Tick(1,100,1));
        broker.OnTick(new Tick(2,plan.Stop,1));
        Equal(broker.Deals.Single().Net,-preview.Loss,"fees and slippage at stop");
        plan.Mode=SizeMode.Cash;plan.Size=35;
        preview=broker.Preview(plan,100);
        broker.Place(plan,100);
        broker.OnTick(new Tick(3,100,1));
        broker.OnTick(new Tick(4,plan.Target,1));
        Equal(broker.Deals.Last().Net,preview.Profit,"net target estimate");
        Equal(preview.Loss,35,"cash amount");
        plan.Stop=0;
        bool rejected=false;
        try{broker.Place(plan,100);}catch(ArgumentException){rejected=true;}
        Check(rejected&&broker.Pending==0,"no stop rejects risk sizing");
        broker.Leverage=1;plan.Stop=100-side*.01;plan.Size=1000;
        Check(broker.Preview(plan,100).Capped,"margin cap");
    }
    public static void Run(string dir){
        Risk(1);Risk(-1);
        var b=new Broker{FeeBps=0};
        var d=new Drawing{P=99,Q=95,Goal=107};
        var plan=OrderPlan.FromDrawing(d,100);
        Check(plan.Side==1&&plan.Kind==EntryKind.Limit,"drawing long pullback");
        plan.Mode=SizeMode.Units;plan.Size=2;plan.Note="回踩,\"多\"\n复盘";
        b.Place(plan,100);b.OnTick(new Tick(1,100,1));
        Check(b.Pending==1&&b.Qty==0,"wait for buy limit");
        b=RoundTrip(b);
        b.OnTick(new Tick(2,98,1));Equal(b.Entry,98,"limit improved at gap");
        b.OnTick(new Tick(3,97,1));b.OnTick(new Tick(4,105,1));
        b=RoundTrip(b);
        b.Order(2,0,0,0,104);b.OnTick(new Tick(5,103,1));
        var closed=b.Deals.Single();
        Equal(closed.Mfe.Value,14,"long MFE");
        Equal(closed.Mae.Value,-2,"long MAE");
        Check(closed.Note==plan.Note,"note persisted");
        string csv=Path.Combine(dir,"orders.csv");
        Journal.Export(csv,b.Deals);
        Check(File.ReadAllText(csv).Contains("\"回踩,\"\"多\"\"\n复盘\""),"CSV multiline quoting");
        plan=OrderPlan.FromDrawing(new Drawing{P=98,Q=102,Goal=92},100);
        Check(plan.Side==-1&&plan.Kind==EntryKind.StopMarket,"drawing short breakout");
        plan.Mode=SizeMode.Units;plan.Size=2;
        b.Place(plan,100);b.OnTick(new Tick(6,99,2));Check(b.Pending==-1,"short pre-trigger");
        b.OnTick(new Tick(7,97,2));Equal(b.Entry,97,"gap at breakout");
        b.OnTick(new Tick(8,94,1));b.OnTick(new Tick(9,103,1));
        closed=b.Deals.Last();
        Equal(closed.Mfe.Value,6,"short MFE");
        Equal(closed.Mae.Value,-12,"include stop tick");
        Check(string.IsNullOrEmpty(closed.Note),"no note leakage");
        var stopLimit=new OrderPlan{Side=1,Kind=EntryKind.StopLimit,Trigger=105,Limit=106,Stop=100,Target=112,Size=1};
        b.Place(stopLimit,102);
        b.OnTick(new Tick(10,103,1));Check(!b.Triggered&&b.Qty==0,"inactive stop limit");
        b.OnTick(new Tick(11,110,1));Check(b.Triggered&&b.Qty==0,"gap past limit waits");
        b=RoundTrip(b);
        b.OnTick(new Tick(12,104,1));Equal(b.Entry,104,"trigger persists");
        b.OnTick(new Tick(13,112,1));Check(b.Deals.Last().Reason=="止盈","bracket");
        b.Place(stopLimit,102);b.CancelOrder();b.OnTick(new Tick(14,105,1));
        Check(b.Qty==0&&b.PendingPlan==null,"cancel");
        b.SlipBps=20;
        b.Place(new OrderPlan{Side=-1,Kind=EntryKind.Limit,Limit=105,Size=1},100);
        b.OnTick(new Tick(15,105,1));Equal(b.Entry,105,"sell limit price bound");
        Console.WriteLine("PASS: risk sizing, order types, notes, CSV, MFE/MAE, trigger persistence and cancellation.");
    }
}
