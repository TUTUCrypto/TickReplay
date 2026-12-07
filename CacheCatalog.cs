using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TickReplay {
public class CacheSegment{
    public long First,Last,Count;
    public string Name;
}
public class CacheMarket {
    public string Key;
    public List<CacheSegment> Segments;
    public long Count{get{return Segments.Sum(s=>s.Count);}}
    public long First{get{return Segments[0].First;}}
    public long Last{get{return Segments[Segments.Count-1].Last;}}
    public static List<CacheMarket> Read(string root){
        var result=new List<CacheMarket>();
        foreach(string dir in Directory.GetDirectories(root).OrderBy(x=>x)){
            var items=new List<CacheSegment>();
            foreach(string path in Directory.GetFiles(dir,"*.tape")){
                using(var r=new BinaryReader(File.OpenRead(path))){
                    if(r.ReadInt32()!=Ingest.Magic)throw new IOException("缓存文件格式错误："+path);
                    items.Add(new CacheSegment{Name=Path.GetFileName(path),Count=r.ReadInt64(),First=r.ReadInt64(),Last=r.ReadInt64()});
                }
            }
            if(items.Count>0)result.Add(new CacheMarket{Key=Path.GetFileName(dir),Segments=items.OrderBy(s=>s.First).ToList()});
        }
        return result;
    }
    public static string Stamp(long t){return Time.Date(t).ToString("yyyy-MM-dd HH:mm:ss");}
}
}
