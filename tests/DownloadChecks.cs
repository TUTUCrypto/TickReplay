using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using TickReplay;

class DownloadChecks {
    public static void Run(string folder,string archive){
        byte[] content=File.ReadAllBytes(archive);string hash;
        using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(content)).Replace("-","").ToLowerInvariant();
        string url="https://example.invalid/day.zip";
        for(int scenario=0;scenario<3;scenario++){
            string dir=Path.Combine(folder,"response"+scenario);long requested=-1;
            ArchiveDownload.OpenArchive open=(address,offset,token)=>{
                if(address.EndsWith(".CHECKSUM"))return new ArchiveResponse{Status=200,Body=new MemoryStream(Encoding.ASCII.GetBytes(hash+"  day.zip\n"))};
                requested=offset;
                if(offset==content.Length)return new ArchiveResponse{Status=416,Body=Stream.Null};
                int from=scenario==1?0:(int)offset;
                return new ArchiveResponse{Status=from>0?206:200,Length=content.Length-from,Range="bytes "+from+"-"+(content.Length-1)+"/"+content.Length,
                    Body=new MemoryStream(content,from,content.Length-from,false)};
            };
            bool paused=false;
            using(var cancel=new CancellationTokenSource())try{ArchiveDownload.FetchUsing(url,dir,cancel.Token,s=>cancel.Cancel(),open);}
            catch(OperationCanceledException){paused=true;}
            string file=Directory.GetFiles(dir,"*.part").Single();long partial=new FileInfo(file).Length;
            if(!paused||partial<=0||partial>=content.Length)throw new Exception("download pause checkpoint");
            if(scenario==2){File.WriteAllBytes(file,content);partial=content.Length;}
            var zip=ArchiveDownload.FetchUsing(url,dir,CancellationToken.None,s=>{},open);
            if(requested!=partial||!content.SequenceEqual(File.ReadAllBytes(zip)))throw new Exception("download resume mismatch");
        }
        Console.WriteLine("PASS: recorded-response download pause, 206 resume, 200 fallback, 416 complete, checksum.");
    }
}
