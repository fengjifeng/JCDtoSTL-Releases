using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Threading;

internal sealed class Inspection {
    public int Open,Multiple,Winding;
    public bool Checked;
    public int[] Marks;
    public bool Issue {get{return !Checked || Open+Multiple+Winding>0;}}
    public string Description {
        get{
            if(!Checked)return L10n.T("超大网格，未统计边");
            return string.Format(L10n.T("开边 {0:N0}   ·   非流形边 {1:N0}   ·   方向冲突 {2:N0}"),Open,Multiple,Winding);
        }
    }
    struct Vertex : IEquatable<Vertex>{
        int x,y,z;
        static int Bits(byte[] data,int pos){
            int n=BitConverter.ToInt32(data,pos);
            return n==int.MinValue?0:n;
        }
        public Vertex(byte[] data,int p){x=Bits(data,p);y=Bits(data,p+4);z=Bits(data,p+8);}
        public bool Equals(Vertex o){return x==o.x && y==o.y && z==o.z;}
        public override bool Equals(object o){return o is Vertex && Equals((Vertex)o);}
        public override int GetHashCode(){unchecked{return (x*73856093)^(y*19349663)^(z*83492791);}}
    }
    public static Inspection Analyze(byte[] data,CancellationToken token){
        int count=(data.Length-84)/50;
        var result=new Inspection{Marks=new int[0]};
        if(count>2500000)return result;
        // Exact float coordinates only. Never weld or edit the preview mesh for inspection.
        var ids=new Dictionary<Vertex,int>(count*2/3);
        var edges=new ulong[count*3];
        int[] tri=new int[3];
        for(int i=0;i<count;i++){
            if((i&4095)==0)token.ThrowIfCancellationRequested();
            for(int j=0;j<3;j++){
                int offset=96+i*50+j*12;
                Vertex v=new Vertex(data,offset);
                if(!ids.TryGetValue(v,out tri[j])){tri[j]=offset;ids.Add(v,offset);}
            }
            for(int j=0;j<3;j++){
                int a=tri[j],b=tri[(j+1)%3];
                edges[3*i+j]=((ulong)Math.Min(a,b)<<32)|((ulong)(uint)Math.Max(a,b)<<1)|(a<b?0UL:1UL);
            }
        }
        token.ThrowIfCancellationRequested();
        Array.Sort(edges);
        var marks=new List<int>();
        for(int i=0;i<edges.Length;){
            if((i&65535)==0)token.ThrowIfCancellationRequested();
            ulong edge=edges[i];int j=i+1;
            while(j<edges.Length && (edges[j]>>1)==(edge>>1))j++;
            if(j-i==1)result.Open++;
            else if(j-i>2)result.Multiple++;
            else if(edges[i]==edges[i+1])result.Winding++;
            else{i=j;continue;}
            if(marks.Count<24000){
                marks.Add((int)(edge>>32));marks.Add((int)((uint)edge>>1));
            }
            i=j;
        }
        result.Marks=marks.ToArray();result.Checked=true;
        return result;
    }
}

internal sealed class Review {
    public readonly Item File;
    public readonly Review Original;
    public readonly int Percent;
    public Inspection Check;
    public bool Seen,Published;
    public string LastExport;
    public Review(Item item){File=item;Original=this;Percent=100;}
    Review(Item item,Review original,int pct){File=item;Original=original;Percent=pct;}
    public static string Weight(uint faces){
        long n=84+50L*faces;
        return n<1024*1024?(n/1024d).ToString("0.##")+" KB":(n/1048576d).ToString("0.##")+" MB";
    }
    public string Comparison {
        get{
            if(Percent==100)return "当前 "+Weight(File.Faces);
            var raw=Original.File;
            double diff=0;
            for(int i=0;i<3;i++)diff=Math.Max(diff,Math.Abs((raw.Max[i]-raw.Min[i])-(File.Max[i]-File.Min[i])));
            return string.Format("{0} → {1}   ·   实留 {2:0.#}%   ·   尺寸最大变化 {3:0.######}",
                Weight(raw.Faces),Weight(File.Faces),File.Faces*100d/raw.Faces,diff);
        }
    }
    public Review Reduce(int percent,CancellationToken token){
        if(percent==100)return Original;
        Item basis=Original.File;
        string target=Path.Combine(Path.GetDirectoryName(basis.Dest),Guid.NewGuid().ToString("N")+".preview");
        try{
            if(Batch.Digest(basis.Dest)!=basis.Hash)throw new IOException("原始缓存发生变化，请重新计算。");
            string details=Ring.Execute(token,"reduce",basis.Dest,target,percent.ToString());
            token.ThrowIfCancellationRequested();
            var item=new Item{Source=basis.Source,Dest=target,Relative=Path.ChangeExtension(basis.Relative,null)+"_保留"+percent+"%.stl",
                Status=basis.Status,SourceHash=basis.SourceHash,RawHash=basis.RawHash};
            item.Scan(target,token,false);
            if(item.Faces>=basis.Faces)throw new IOException("未减少三角面，原预览保持不变。");
            item.Hash=Batch.Digest(target);
            var next=new Review(item,Original,percent);
            item.Note=string.Format("面数 {0:N0} → {1:N0}，{2}。{3}",basis.Faces,item.Faces,details,basis.Note);
            return next;
        }catch{Batch.DeleteFile(target);throw;}
    }
    public bool Boolean {get{return File.Status=="已做布尔";}}
    public bool Native {get{return File.Status=="需要复核";}}
    public bool Partial {get{return File.Status=="部分布尔";}}
    public string State {get{return Published?"已导出":!Seen?"绘制中":Percent!=100?"已减面":Boolean?"已做布尔":Native?"需要复核":Partial?"部分布尔":File.IsStl?"STL 原件":"原样网格";}}
    public byte[] Read(CancellationToken token){
        token.ThrowIfCancellationRequested();
        byte[] bytes=System.IO.File.ReadAllBytes(File.Dest);
        using(var sha=SHA256.Create()){
            string hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
            if(hash!=File.Hash || bytes.Length!=84+50L*File.Faces)throw new IOException("预览网格已变化，请重新计算。");
        }
        if(Check==null)Check=Inspection.Analyze(bytes,token);
        token.ThrowIfCancellationRequested();
        return bytes;
    }
    public void Discard(){
        Batch.DeleteFile(File.Dest);
        if(Original!=this)Batch.DeleteFile(Original.File.Dest);
    }
}

// The only GUI operation allowed to write into the selected output directory.
// Publish the checked candidate only after the independent slicer accepts it.
internal sealed class PublishResult {
    public int Written,Skipped,Failed;
    public string Message="";
    static bool SameMesh(string path,Item item,string expected){
        try{return Batch.Digest(path)==expected;}
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }

    public static PublishResult Publish(Review[] items,string output,CancellationToken token,Action<string> progress){
        string root=Path.GetFullPath(output);
        Directory.CreateDirectory(root);
        var summary=new PublishResult();
        // 导出追溯只写进程序目录的「buglog」，输出目录保持干净：
        // 普通用户只需要 STL，那 19 列的校验/哈希数据是内部排错用的。
        Batch.Diag("导出记录字段: 源文件,输出文件,状态,处理方式,说明,三角面数,尺寸 XYZ,最小坐标 XYZ,最大坐标 XYZ,零面积面数,边检查,源文件 SHA256,预览 SHA256,导出 SHA256,原始网格 SHA256,减面前面数,目标保留百分比,减面前边检查,大小与尺寸变化");
        for(int n=0;n<items.Length;n++){
            if(token.IsCancellationRequested)break;
                var review=items[n];var it=review.File;
                var dest=Path.Combine(root,it.Relative);
                string compatDir=null;string tmp=null,status="失败",note=it.Note,hash="";
                progress(string.Format("导出 {0} / {1}    {2}",n+1,items.Length,it.Relative));
                try{
                    if(!review.Seen || !it.Done)throw new IOException("请先查看当前预览。");
                    if(review.Partial)throw new IOException("布尔未完成，禁止导出诊断预览。");
                    if(Batch.Digest(it.Source)!=it.SourceHash)throw new IOException("源文件已经变化，请重新计算。");
                    string exportMesh=it.Dest;
                    hash=it.Hash;
                    if(Batch.Digest(it.Dest)!=hash)throw new IOException("预览文件已变化");
                    string notice="Encrust 未检查";
                    string cli=Path.Combine(EncrustBridge.EngineDirectory,"encrust.exe");
                    if(File.Exists(cli)){
                        compatDir=Path.Combine(Batch.Home,"草稿","compat",Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(compatDir);
                        string candidate=Path.Combine(compatDir,"candidate.stl");
                        progress("正在检查 Encrust 兼容性 · "+it.Relative);
                        try{
                            string inputStl=Path.Combine(compatDir,"input.stl");
                            File.Copy(it.Dest,inputStl,false);
                            if(Batch.Digest(inputStl)!=it.Hash)throw new IOException("检查副本不一致");
                            notice=Ring.Execute(token,"compat",cli,inputStl,candidate);
                            if(notice.StartsWith("已修复")){
                                hash=Batch.Digest(candidate);
                                exportMesh=candidate;
                            }
                        }catch(OperationCanceledException){throw;}
                        catch(Exception err){notice="Encrust 检查失败，保留原网格";Batch.Diag(err.Message);}
                    }
                    note+="，"+notice;
                    string preferred=dest;
                    for(int number=1;;number++){
                        token.ThrowIfCancellationRequested();
                        dest=number==1?preferred:Path.Combine(Path.GetDirectoryName(preferred),
                            Path.GetFileNameWithoutExtension(preferred)+" ("+number+")"+Path.GetExtension(preferred));
                        if(File.Exists(dest)){
                            if(!SameMesh(dest,it,hash))continue;
                            token.ThrowIfCancellationRequested();
                            status="已存在";
                            note+="，已有相同内容，使用现有 STL";
                            summary.Skipped++;
                            summary.Message="已有相同 STL · "+Path.GetFileName(dest);
                            break;
                        }
                        if(tmp==null){
                            string directory=Path.GetDirectoryName(dest);
                            Directory.CreateDirectory(directory);
                            tmp=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".part");
                            File.Copy(exportMesh,tmp,false);
                            if(Batch.Digest(tmp)!=hash)
                                throw new IOException("预览和写入文件不一致，未导出。");
                        }
                        token.ThrowIfCancellationRequested();
                        try{File.Move(tmp,dest);}
                        catch(IOException){if(!File.Exists(dest))throw;number--;continue;}
                        tmp=null;
                        status="已导出";
                        summary.Written++;
                        summary.Message=(number==1?"已保存 · ":"同名已另存 · ")+Path.GetFileName(dest);
                        note+="，导出校验通过";
                        break;
                    }
                    summary.Message+=" · "+notice;
                    review.LastExport=dest;
                    review.Published=true;
                }catch(OperationCanceledException){status="已停止";note="用户停止";}
                catch(Exception ex){note=ex.Message;summary.Message=note;summary.Failed++;}
                finally{Batch.DeleteFile(tmp);if(compatDir!=null && Directory.Exists(compatDir))Recycle.Directory(compatDir);}
                Batch.Diag("导出记录: "+Batch.Csv(it.Source,dest,status,it.Status,note,it.Faces,it.Size,it.Coordinates(it.Min),it.Coordinates(it.Max),it.Flat,review.Check.Description,it.SourceHash,it.Hash,hash,it.RawHash,review.Original.File.Faces,review.Percent,review.Original.Check.Description,review.Comparison));
            }
        return summary;
    }
}

