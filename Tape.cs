using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace TickReplay {
public struct Tick {
    public long T;
    public double P,Q;
    public Tick(long t,double p,double q){T=t;P=p;Q=q;}
}
public struct Bar {
    public long T, First, End;
    public double O,H,L,C,V,PV;
    public Bar(long t,long i,Tick x){T=t;First=i;End=i+1;O=H=L=C=x.P;V=x.Q;PV=x.Q*x.P;}
    public void Add(Bar b){H=Math.Max(H,b.H);L=Math.Min(L,b.L);C=b.C;End=b.End;V+=b.V;PV+=b.PV;}
}
public static class Time {
    public const long Minute=60000000;
    public static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
    public static DateTime Date(long t){return Epoch.AddTicks(t*10);}
    public static string AxisStamp(long t,bool intraday){
        DateTime d=Date(t);string weekday="周"+"日一二三四五六"[(int)d.DayOfWeek];
        return intraday?d.ToString("MM-dd")+" "+weekday+" "+d.ToString("HH:mm"):d.ToString("yy-MM-dd")+" "+weekday;
    }
    public static long Us(DateTime t){return (t.Ticks-Epoch.Ticks)/10;}
    public static long Bucket(long t,string tf){
        if(tf=="1M"){var d=Date(t);return Us(new DateTime(d.Year,d.Month,1));}
        if(tf=="1w"){long day=t/(1440*Minute);return (day-(day+3)%7)*1440*Minute;}
        long m=Duration(tf);return t/(m*Minute)*(m*Minute);
    }
    public static long Duration(string tf){
        if(tf=="1M")return 44640;
        var m=Regex.Match(tf??"",@"^([1-9][0-9]{0,4})([mhdw])$");
        if(!m.Success)throw new Exception("周期示例：7m、2h、3d、1w 或自然月 1M。");
        long n=long.Parse(m.Groups[1].Value)*(m.Groups[2].Value=="m"?1:m.Groups[2].Value=="h"?60:m.Groups[2].Value=="d"?1440:10080);
        if(n>44640)throw new Exception("请使用 1 分钟至 31 天，或 1M。");return n;
    }
}
public static class Ingest {
    public const int Magic=0x54525031, Header=28, Record=24;
    public static string Key(string s){
        s=(s??"").Trim().ToUpperInvariant();
        if(!Regex.IsMatch(s,@"^[A-Z0-9][A-Z0-9_-]{0,39}$"))throw new Exception("品种只能使用字母、数字、下划线或短横线。");return s;
    }
    static double Number(string x){double v=double.Parse(x,NumberStyles.Float,CultureInfo.InvariantCulture);if(!(v>0)||double.IsInfinity(v))throw new FormatException();return v;}
    static long Stamp(string s){
        long t;
        if(long.TryParse(s,out t)){
            if(t>100000000000000000L)t/=1000;
            else if(t<100000000000L)t*=1000000;
            else if(t<100000000000000L)t*=1000;
        }else t=Time.Us(DateTimeOffset.Parse(s,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal).UtcDateTime);
        if(t<0||t>4102444800000000L)throw new FormatException();return t;
    }
    static void WriteBar(BinaryWriter w,Bar b){
        w.Write(b.T);w.Write(b.First);w.Write(b.End);w.Write(b.O);w.Write(b.H);w.Write(b.L);w.Write(b.C);w.Write(b.V);w.Write(b.PV);
    }
    public static string Import(string file,string dir,Action<string> progress,Action checkpoint=null,Action<string> installed=null){
        Directory.CreateDirectory(dir);
        string tmp=Path.Combine(dir,Guid.NewGuid()+".tmp");
        string directionFile=tmp+".cvd.tmp";
        try {
            long first=0,last=-1,count=0;
            var minutes=new List<Bar>(); Bar bar=new Bar();
            using(var raw=File.OpenRead(file))
            using(var zip=file.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)?new ZipArchive(raw,ZipArchiveMode.Read,true):null){
                var entries=zip==null?null:zip.Entries.Where(e=>e.Name.EndsWith(".csv",StringComparison.OrdinalIgnoreCase)).ToArray();
                if(entries!=null&&entries.Length!=1)throw new Exception("每个 ZIP 应包含一个逐笔 CSV。");
                using(var reader=new StreamReader(zip==null?(Stream)raw:entries[0].Open()))
                using(var directions=new DirectionWriter(directionFile))
                using(var w=new BinaryWriter(new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072))){
                    w.Write(Magic);w.Write(0L);w.Write(0L);w.Write(0L);
                    int ti=4,pi=1,qi=2,line=0,sideColumn=5;bool schema=false,makerColumn=true;
                    string row;
                    while((row=reader.ReadLine())!=null){
                        line++;if(checkpoint!=null&&(line&4095)==1)checkpoint();if(string.IsNullOrWhiteSpace(row))continue;
                        var a=row.Split(',');
                        if(!schema){
                            schema=true;
                            var cols=a.Select(c=>c.Trim().Trim('"').ToLowerInvariant()).ToArray();
                            if(cols.Contains("price")){
                                if(cols.Any(c=>c.Contains("agg")||c=="first_trade_id"))throw new Exception("请选择 trades 原始成交文件。");
                                ti=Array.FindIndex(cols,c=>c=="timestamp"||c=="time");
                                sideColumn=Array.FindIndex(cols,c=>c.Replace("_","")=="isbuyermaker");
                                makerColumn=sideColumn>=0;
                                if(!makerColumn)sideColumn=Array.FindIndex(cols,c=>c=="side"||c=="taker_side");
                                qi=Array.FindIndex(cols,c=>c=="qty"||c=="quantity"||c=="size"||c=="volume");pi=Array.IndexOf(cols,"price");
                                if(ti<0||qi<0)throw new Exception("CSV 表头需要 timestamp/time、price、qty。");continue;
                            }
                            if(a.Length!=6&&a.Length!=7)throw new Exception("无表头文件必须是 Binance trades 格式。");
                            if(DirectionWriter.Parse(a[5],true)==0)throw new Exception("无表头文件的列与 Binance trades 不符。");
                        }
                        Tick x;
                        try{x=new Tick(Stamp(a[ti].Trim('"')),Number(a[pi].Trim('"')),Number(a[qi].Trim('"')));}catch{throw new Exception("CSV 第 "+line+" 行的时间、价格或数量无效。");}
                        if(x.T<last)throw new Exception("CSV 第 "+line+" 行时间倒序，请先按时间和成交顺序排序。");
                        if(count==0)first=x.T;last=x.T;
                        if(sideColumn>=0){
                            int side=sideColumn<a.Length?DirectionWriter.Parse(a[sideColumn],makerColumn):0;
                            if(side==0)throw new FormatException("CSV 第 "+line+" 行的主动方向无效，请检查 isBuyerMaker 或 side 列。");
                            directions.Add(count,x,side);
                        }
                        w.Write(x.T);w.Write(x.P);w.Write(x.Q);
                        var b=new Bar(x.T/Time.Minute*Time.Minute,count,x);
                        if(count==0||bar.T!=b.T){if(count>0)minutes.Add(bar);bar=b;}else bar.Add(b);
                        count++;if(count%500000==0)progress("已解析 "+count.ToString("N0")+" 笔");
                    }
                    if(count==0)throw new Exception("文件没有成交。");
                    minutes.Add(bar);w.Write(minutes.Count);foreach(var b in minutes)WriteBar(w,b);
                    directions.Finish(count);
                    w.Seek(4,SeekOrigin.Begin);w.Write(count);w.Write(first);w.Write(last);
                }
            }
            string dst=Path.Combine(dir,first+"_"+last+".tape");
            foreach(string f in Directory.GetFiles(dir,"*.tape")){
                var meta=Path.GetFileNameWithoutExtension(f).Split('_');long a=long.Parse(meta[0]),b=long.Parse(meta[1]);
                if(a<=last&&first<=b){
                    if(a==first&&b==last&&new FileInfo(f).Length==new FileInfo(tmp).Length){
                        using(var h=System.Security.Cryptography.SHA256.Create())
                        using(var oldFile=File.OpenRead(f))using(var newFile=File.OpenRead(tmp))
                        if(h.ComputeHash(oldFile).SequenceEqual(h.ComputeHash(newFile))){
                            DirectionWriter.Install(directionFile,f);
                            if(installed!=null)installed(f);return "相同数据已缓存";
                        }
                    }
                    throw new Exception("此时间范围与已缓存数据重叠，请选择不重叠的文件。");
                }
            }
            if(checkpoint!=null)checkpoint();
            File.Move(tmp,dst);
            try{DirectionWriter.Install(directionFile,dst);}
            catch{File.Delete(dst);throw;}
            if(installed!=null)installed(dst);return count.ToString("N0")+" 笔";
        } finally {if(File.Exists(tmp))File.Delete(tmp);if(File.Exists(directionFile))File.Delete(directionFile);}
    }
}
public class Tape:IDisposable {
    class Part {public BinaryReader R;public long Start,End;}
    readonly List<Part> parts=new List<Part>();
    internal readonly List<string> Files=new List<string>();
    public readonly List<Bar> Minutes=new List<Bar>();
    public long Count;
    long cachedIndex=-1;Tick cached;
    public Tape(string dir,Func<string,bool> include=null){
        try{
            foreach(var f in Directory.GetFiles(dir,"*.tape").OrderBy(f=>long.Parse(Path.GetFileNameWithoutExtension(f).Split('_')[0]))){
                if(include!=null&&!include(f))continue;
                Files.Add(f);
                var r=new BinaryReader(new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.Read,131072));
                var part=new Part{R=r,Start=Count};parts.Add(part);
                if(r.ReadInt32()!=Ingest.Magic)throw new IOException("缓存格式错误。");
                long n=r.ReadInt64();r.BaseStream.Position=Ingest.Header+n*Ingest.Record;
                int k=r.ReadInt32();
                for(int i=0;i<k;i++){
                    var b=new Bar{T=r.ReadInt64(),First=r.ReadInt64()+Count,End=r.ReadInt64()+Count,O=r.ReadDouble(),H=r.ReadDouble(),L=r.ReadDouble(),C=r.ReadDouble(),V=r.ReadDouble(),PV=r.ReadDouble()};
                    int j=Minutes.Count-1;if(j>=0&&Minutes[j].T==b.T){var m=Minutes[j];m.Add(b);Minutes[j]=m;}else Minutes.Add(b);
                }
                Count+=n;part.End=Count;
            }
            if(Count==0)throw new Exception("此品种没有行情。");
        }catch{Dispose();throw;}
    }
    public Tick At(long i){
        if(i<0||i>=Count)throw new ArgumentOutOfRangeException("i");
        if(i==cachedIndex)return cached;
        int lo=0,hi=parts.Count-1;while(lo<hi){int m=(lo+hi)/2;if(parts[m].End<=i)lo=m+1;else hi=m;}
        var part=parts[lo];var r=part.R;long pos=Ingest.Header+(i-part.Start)*Ingest.Record;
        if(r.BaseStream.Position!=pos)r.BaseStream.Position=pos;
        cached=new Tick(r.ReadInt64(),r.ReadDouble(),r.ReadDouble());cachedIndex=i;return cached;
    }
    public double[] Profile(long first,long end,double low,double high,int bins){
        var result=new double[bins];Func<double,int> bin=p=>Math.Max(0,Math.Min(bins-1,(int)((p-low)/(high-low)*bins)));
        int l=0,h=Minutes.Count;while(l<h){int m=l+(h-l)/2;if(Minutes[m].End<=first)l=m+1;else h=m;}
        for(int j=l;j<Minutes.Count&&Minutes[j].First<end;j++){
            var b=Minutes[j];
            if(b.First>=first&&b.End<=end&&bin(b.L)==bin(b.H))result[bin(b.L)]+=b.V;
            else for(long k=Math.Max(first,b.First);k<Math.Min(end,b.End);k++){var v=At(k);result[bin(v.P)]+=v.Q;}
        }
        return result;
    }
    public long Lower(long t){long l=0,h=Count;while(l<h){long m=l+(h-l)/2;if(At(m).T<t)l=m+1;else h=m;}return l;}
    public void Dispose(){foreach(var p in parts)p.R.Dispose();}
}
}
