using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TickReplay {
public struct DeltaBar {
    public double O,H,L,C;

    // A block's high and low are excursions relative to its opening value.
    public void Append(double high,double low,double change){
        H=Math.Max(H,C+high);
        L=Math.Min(L,C+low);
        C+=change;
    }
}

internal sealed class DirectionWriter : IDisposable {
    internal const int Magic=0x31445643, Header=12;
    readonly string path;
    BinaryWriter writer;
    readonly List<Minute> minutes=new List<Minute>();
    class Minute {
        public long Time,End;
        public DeltaBar Delta;
    }
    Minute current;
    public DirectionWriter(string file){path=file;}

    public static int Parse(string field,bool maker){
        string value=field.Trim().Trim('"');
        if(maker){
            // When the buyer is the maker, the seller took liquidity.
            if(value=="1"||value.Equals("true",StringComparison.OrdinalIgnoreCase))return -1;
            if(value=="0"||value.Equals("false",StringComparison.OrdinalIgnoreCase))return 1;
        }else{
            if(value.Equals("buy",StringComparison.OrdinalIgnoreCase))return 1;
            if(value.Equals("sell",StringComparison.OrdinalIgnoreCase))return -1;
        }
        return 0;
    }
    public void Add(long index,Tick tick,int side){
        if(writer==null){
            writer=new BinaryWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536));
            writer.Write(Magic);
            writer.Write(0L);
        }
        writer.Write((sbyte)side);
        long time=tick.T/Time.Minute*Time.Minute;
        if(current==null||current.Time!=time){
            current=new Minute{Time=time};
            minutes.Add(current);
        }
        current.End=index+1;
        double delta=tick.Q*side;
        current.Delta.Append(delta,delta,delta);
    }
    public void Finish(long count){
        if(writer==null)return;
        writer.Write(minutes.Count);
        foreach(var m in minutes){
            writer.Write(m.Time);
            writer.Write(m.End);
            writer.Write(m.Delta.H);
            writer.Write(m.Delta.L);
            writer.Write(m.Delta.C);
        }
        writer.Seek(4,SeekOrigin.Begin);
        writer.Write(count);
    }
    public static void Install(string tmp,string tape){
        if(!File.Exists(tmp))return;
        string dst=Path.ChangeExtension(tape,".cvd");
        if(File.Exists(dst)){
            using(var sha=System.Security.Cryptography.SHA256.Create())
            using(var original=File.OpenRead(dst))
            using(var incoming=File.OpenRead(tmp)){
                if(!sha.ComputeHash(original).SequenceEqual(sha.ComputeHash(incoming)))
                    throw new IOException("相同成交的主动方向与缓存冲突，请核对数据来源。");
            }
        }else File.Move(tmp,dst);
    }
    public void Dispose(){if(writer!=null)writer.Dispose();}
}

public sealed class CvdSeries {
    readonly long width;
    readonly string frame;
    readonly Dictionary<long,DeltaBar> bars=new Dictionary<long,DeltaBar>();
    double total;
    public CvdSeries(string period){
        frame=period;
        width=Time.Duration(period)*Time.Minute;
    }
    public bool TryGet(long time,out DeltaBar bar){return bars.TryGetValue(time,out bar);}
    internal void Add(long time,double high,double low,double change){
        long bucket=frame=="1M"||frame=="1w"?Time.Bucket(time,frame):time/width*width;
        DeltaBar bar;
        if(!bars.TryGetValue(bucket,out bar))bar=new DeltaBar{O=total,H=total,L=total,C=total};
        bar.Append(high,low,change);
        total=bar.C;
        bars[bucket]=bar;
    }
}

internal sealed class CvdFeed : IDisposable {
    struct Block {
        public long Time,Start,End,FileStart;
        public BinaryReader Reader;
        public double High,Low,Change;
    }
    readonly List<BinaryReader> readers=new List<BinaryReader>();
    readonly List<Block> blocks=new List<Block>();
    readonly Tape tape;
    readonly long begin;
    readonly HashSet<long> dates;
    int blockIndex;
    long cursor;
    public CvdSeries[] Views {get;private set;}
    public const long Day=1440*Time.Minute;
    public CvdFeed(Tape source,long start,HashSet<long> allowedDates=null){
        tape=source;
        begin=start;
        dates=allowedDates;
        try{
            long offset=0;
            foreach(string file in tape.Files){
                string index=Path.ChangeExtension(file,".cvd");
                if(!File.Exists(index))throw new IOException("缺少逐笔方向，请重新导入原始成交或下载数据。");
                var reader=new BinaryReader(File.OpenRead(index));
                readers.Add(reader);
                if(reader.ReadInt32()!=DirectionWriter.Magic)throw new IOException("CVD 缓存格式错误。");
                long count=reader.ReadInt64();
                using(var original=new BinaryReader(File.OpenRead(file))){
                    if(original.ReadInt32()!=Ingest.Magic||original.ReadInt64()!=count||count<=0)
                        throw new IOException("CVD 笔数与行情不符。");
                }
                reader.BaseStream.Position=DirectionWriter.Header+count;
                int length=reader.ReadInt32();
                long first=offset;
                for(int i=0;i<length;i++){
                    var b=new Block{Time=reader.ReadInt64(),Start=first,End=offset+reader.ReadInt64(),
                        FileStart=offset,Reader=reader,High=reader.ReadDouble(),Low=reader.ReadDouble(),Change=reader.ReadDouble()};
                    if(b.End<=first||b.End>offset+count)throw new IOException("CVD 分钟索引错误。");
                    blocks.Add(b);
                    first=b.End;
                }
                if(first!=offset+count)throw new IOException("CVD 索引不完整。");
                offset+=count;
            }
        }catch{Dispose();throw;}
    }
    public void Build(string first,string second,long end){
        Views=new[]{new CvdSeries(first),new CvdSeries(second)};
        cursor=begin;
        blockIndex=0;
        while(blockIndex<blocks.Count&&blocks[blockIndex].End<=cursor)blockIndex++;
        Advance(end);
    }
    public void Advance(long end,long through=long.MaxValue){
        // 'end' is exclusive. Never consume a full minute ahead of the replay cursor.
        while(cursor<end){
            var b=blocks[blockIndex];
            if(b.Time>through)return;
            long limit=Math.Min(end,b.End);
            if(dates!=null&&!dates.Contains(b.Time/Day)){
                cursor=limit;
            }else if(cursor==b.Start&&limit==b.End&&b.Time+Time.Minute<=through){
                foreach(var view in Views)view.Add(b.Time,b.High,b.Low,b.Change);
                cursor=limit;
            }else{
                long position=DirectionWriter.Header+cursor-b.FileStart;
                if(b.Reader.BaseStream.Position!=position)b.Reader.BaseStream.Position=position;
                while(cursor<limit){
                    Tick tick=tape.At(cursor);
                    if(tick.T>through)return;
                    int side=b.Reader.ReadSByte();
                    if(side!=1&&side!=-1)throw new IOException("逐笔方向索引错误。");
                    double delta=side*tick.Q;
                    foreach(var view in Views)view.Add(b.Time,delta,delta,delta);
                    cursor++;
                }
            }
            if(cursor==b.End)blockIndex++;
        }
    }
    public void Dispose(){foreach(var r in readers)r.Dispose();}
}
}
