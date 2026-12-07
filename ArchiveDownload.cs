using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace TickReplay {
internal sealed class ArchiveResponse:IDisposable {
    public int Status;public long Length;public string Range;
    public Stream Body;public IDisposable Connection,AbortRegistration;
    public void Dispose(){try{if(Body!=null)Body.Dispose();}finally{try{if(Connection!=null)Connection.Dispose();}finally{if(AbortRegistration!=null)AbortRegistration.Dispose();}}}
}
public static class ArchiveDownload {
    internal delegate ArchiveResponse OpenArchive(string url,long offset,CancellationToken token);
    static HttpWebRequest Request(string url){
        var r=(HttpWebRequest)WebRequest.Create(url);
        r.Timeout=30000;r.ReadWriteTimeout=30000;r.Proxy=WebRequest.DefaultWebProxy;return r;
    }
    static ArchiveResponse Http(string url,long offset,CancellationToken token){
        var req=Request(url);if(offset>0)req.AddRange(offset);
        var registration=token.Register(req.Abort);
        try{
            HttpWebResponse response;
            try{response=(HttpWebResponse)req.GetResponse();}catch(WebException ex){response=ex.Response as HttpWebResponse;if(response==null)throw;}
            return new ArchiveResponse{Status=(int)response.StatusCode,Length=response.ContentLength,Range=response.Headers["Content-Range"],
                Body=response.GetResponseStream(),Connection=response,AbortRegistration=registration};
        }catch{registration.Dispose();throw;}
    }
    static string Checksum(string url,CancellationToken token,OpenArchive open){
        using(var response=open(url+".CHECKSUM",0,token)){
            if(response.Status!=200)throw new IOException("校验文件 HTTP "+response.Status);
            using(var s=new StreamReader(response.Body)){
                string line=s.ReadLine()??"";var m=Regex.Match(line,@"^\s*([a-fA-F0-9]{64})(?:\s|$)");
                if(!m.Success)throw new IOException("校验文件格式无效。");return m.Groups[1].Value.ToLowerInvariant();
            }
        }
    }
    static bool Matches(string path,string expected,CancellationToken token){
        using(var f=File.OpenRead(path))using(var h=SHA256.Create()){
            byte[] buf=new byte[131072];int n;
            while((n=f.Read(buf,0,buf.Length))>0){token.ThrowIfCancellationRequested();h.TransformBlock(buf,0,n,buf,0);}
            h.TransformFinalBlock(buf,0,0);return BitConverter.ToString(h.Hash).Replace("-","").Equals(expected,StringComparison.OrdinalIgnoreCase);
        }
    }
    static bool Receive(string url,string part,long offset,CancellationToken token,Action<string> report,OpenArchive open){
        using(var response=open(url,offset,token)){
            if(response.Status==416&&offset>0)return false;
            long total=response.Length;bool append=response.Status==206;
            if(append){
                var range=Regex.Match(response.Range??"",@"^bytes (\d+)-(\d+)/(\d+)$");
                if(!range.Success||long.Parse(range.Groups[1].Value)!=offset)throw new IOException("服务器返回的续传偏移不一致。");
                total=long.Parse(range.Groups[3].Value);
            }else if(response.Status!=200)throw new IOException("下载响应异常：HTTP "+response.Status);
            var input=response.Body;
            using(var file=new FileStream(part,append?FileMode.Append:FileMode.Create,FileAccess.Write,FileShare.Read)){
                byte[] buf=new byte[65536];int n;long next=0;
                while((n=input.Read(buf,0,buf.Length))>0){
                    token.ThrowIfCancellationRequested();file.Write(buf,0,n);
                    if(file.Position>=next){report(Path.GetFileName(url)+"   "+(file.Position/1048576.0).ToString("0.0")+" MiB"+(total>0?"   "+(file.Position/(double)total).ToString("P0"):""));next=file.Position+1048576;}
                }
                token.ThrowIfCancellationRequested();if(total>=0&&file.Position!=total)throw new EndOfStreamException("下载中断，可继续下载。");return true;
            }
        }
    }
    public static string Fetch(string url,string folder,CancellationToken token,Action<string> report){return FetchUsing(url,folder,token,report,Http);}
    internal static string FetchUsing(string url,string folder,CancellationToken token,Action<string> report,OpenArchive open){
        Directory.CreateDirectory(folder);token.ThrowIfCancellationRequested();
        try{
            string hash=Checksum(url,token,open),name=Path.GetFileName(new Uri(url).AbsolutePath);
            string zip=Path.Combine(folder,hash+"-"+name),part=zip+".part";
            if(File.Exists(zip)&&Matches(zip,hash,token))return zip;
            if(File.Exists(zip))File.Delete(zip);
            long offset=File.Exists(part)?new FileInfo(part).Length:0;
            if(!Receive(url,part,offset,token,report,open)&&!Matches(part,hash,token))
                Receive(url,part,0,token,report,open);
            token.ThrowIfCancellationRequested();report("正在校验 "+name);
            if(!Matches(part,hash,token)){File.Delete(part);throw new IOException("SHA-256 校验失败，已清理该日的损坏分片。");}
            File.Move(part,zip);return zip;
        }catch{token.ThrowIfCancellationRequested();throw;}
    }
}
}
