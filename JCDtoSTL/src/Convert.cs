using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Linq;

internal sealed class Item {
    public bool Done {get{return Status=="已做布尔"||Status=="需要复核"||Status=="部分布尔"||Status=="原样导出"||Status=="STL 原件";}}
    public bool IsStl {get{return string.Equals(Path.GetExtension(Source),".stl",StringComparison.OrdinalIgnoreCase);}}
    public string Source,Relative,Dest,Status="等待",Note="",Hash="",SourceHash="",RawHash="";
    public uint Faces,Flat;
    public double[] Min={double.MaxValue,double.MaxValue,double.MaxValue};
    public double[] Max={double.MinValue,double.MinValue,double.MinValue};
    public string Size {
        get {return Faces==0 ? "" : string.Join(" × ",Enumerable.Range(0,3).Select(i=>(Max[i]-Min[i]).ToString("0.####",CultureInfo.InvariantCulture)));}
    }
    public string Coordinates(double[] v){
        return Faces==0 ? "" : string.Join(" / ",v.Select(f=>f.ToString("0.######",CultureInfo.InvariantCulture)));
    }
    public void Reset(){
        Status="等待";Note=Hash=SourceHash=RawHash="";Faces=Flat=0;
        for(int i=0;i<3;i++){Min[i]=double.MaxValue;Max[i]=double.MinValue;}
    }
    public void Scan(string path,CancellationToken token,bool requireNative=true) {
        using(var f=File.OpenRead(path)){
            var buf=new byte[500000];
            if(f.Read(buf,0,84)!=84 || (requireNative && Encoding.ASCII.GetString(buf,0,8)!="JewelCAD"))
                throw new InvalidDataException("STL 文件头不完整或格式不匹配");
            uint n=BitConverter.ToUInt32(buf,80);
            if(n==0)throw new InvalidDataException("没有三角面，请检查可见曲面或实体");
            if(f.Length!=84+50L*n)throw new InvalidDataException("STL 文件长度和面数不符");
            var a=new double[9];
            while(f.Position<f.Length){
                token.ThrowIfCancellationRequested();
                int len=(int)Math.Min(buf.Length,f.Length-f.Position),read=0;
                while(read<len){
                    int k=f.Read(buf,read,len-read);
                    if(k==0)throw new EndOfStreamException();
                    read+=k;
                }
                for(int off=0;off<len;off+=50){
                    for(int j=0;j<12;j++){
                        float v=BitConverter.ToSingle(buf,off+j*4);
                        if(float.IsNaN(v)||float.IsInfinity(v))throw new InvalidDataException("网格含无效坐标或法向量");
                        if(j<3)continue;
                        a[j-3]=v;
                        int axis=j%3;
                        if(v<Min[axis])Min[axis]=v;
                        if(v>Max[axis])Max[axis]=v;
                    }
                    double x=a[3]-a[0],y=a[4]-a[1],z=a[5]-a[2],u=a[6]-a[0],v2=a[7]-a[1],w=a[8]-a[2];
                    if(y*w==z*v2 && z*u==x*w && x*v2==y*u)Flat++;
                }
            }
            if(Flat==n)throw new InvalidDataException("所有三角面面积均为零");
            Faces=n;
        }
    }
}
// 临时目录用完送回收站（可恢复），不直接永久删除。用 SHFileOperationW + FOF_ALLOWUNDO，
// 而不是 Directory.Delete：后者遇到目录里残留的 .preview / 中间文件就删不掉，目录越积越多。
internal static class Recycle {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct SHFILEOPSTRUCT {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }
    const uint FO_DELETE=3;
    const ushort FOF_ALLOWUNDO=0x0040, FOF_NOCONFIRMATION=0x0010, FOF_SILENT=0x0004, FOF_NOERRORUI=0x0400;
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

    // 把已存在的目录/文件送进回收站。path 必须以两个 \0 结尾；空目录不影响结果。
    public static void Directory(string path){
        if(string.IsNullOrEmpty(path))return;
        try{
            if(!System.IO.Directory.Exists(path)&&!File.Exists(path))return;
            var op=new SHFILEOPSTRUCT{
                hwnd=IntPtr.Zero,wFunc=FO_DELETE,
                pFrom=path.TrimEnd('\\')+"\0\0",pTo=null,
                fFlags=FOF_ALLOWUNDO|FOF_NOCONFIRMATION|FOF_SILENT|FOF_NOERRORUI
            };
            SHFileOperationW(ref op);
            // 回收站失败时退回直接删除，保证临时目录不残留。
            if(System.IO.Directory.Exists(path)){
                try{System.IO.Directory.Delete(path,true);}catch{}
            }
        }catch{}
    }
}

internal sealed class Batch {
    public static string Home=AppDomain.CurrentDomain.BaseDirectory;
    public string Out=Path.Combine(Home,"viewdown"),Exe="";
    public bool Repeat,IncludeStl;
    public int RingMode=1;
    public List<Item> Items=new List<Item>();
    readonly HashSet<string> paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public Action<int,string> Notify=delegate{};
    void AddOne(string path,string rel) {
        if(!paths.Add(path))return;
        string stem=Path.ChangeExtension(rel,null);
        string result=stem+".stl";
        for(int i=2;!names.Add(result);i++)result=stem+" ("+i+").stl";
        Items.Add(new Item{Source=path,Relative=result});
    }
    void Walk(string root,string dir){
        foreach(var f in Directory.GetFiles(dir).OrderBy(x=>x))
            if(Path.GetExtension(f).Equals(".jcd",StringComparison.OrdinalIgnoreCase) ||
               (IncludeStl && Path.GetExtension(f).Equals(".stl",StringComparison.OrdinalIgnoreCase)))AddOne(f,f.Substring(root.Length));
        foreach(var sub in Directory.GetDirectories(dir).OrderBy(x=>x))
            if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0)Walk(root,sub);
    }
    public void Add(string path){
        path=Path.GetFullPath(path);
        if(Directory.Exists(path)){
            string root=path.TrimEnd('\\')+"\\";
            Walk(root,root);
        }else if(Path.GetExtension(path).Equals(".jcd",StringComparison.OrdinalIgnoreCase) ||
                 (IncludeStl && Path.GetExtension(path).Equals(".stl",StringComparison.OrdinalIgnoreCase)))AddOne(path,Path.GetFileName(path));
        else throw new ArgumentException(IncludeStl?"请选择 JCD、STL 文件或文件夹":"请选择 JCD 文件或文件夹");
    }
    internal static string Digest(string path){
        using(var sha=SHA256.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(f)).Replace("-","");
    }
    internal static string Scratch(){
        // JewelCAD requires a short ASCII path. On the development machine
        // Temp425 is a junction to the disposable project scratch directory.
        var local=Path.Combine(Home,"scratch");
        var alias=@"F:\JCDtoSTL\Temp425";
        if(Home.StartsWith(@"F:\JCDtoSTL\",StringComparison.OrdinalIgnoreCase))
            Directory.CreateDirectory(@"F:\JCDtoSTL\草稿");
        foreach(string root in new[]{alias,local}){
            if(root==alias && (!Home.StartsWith(@"F:\JCDtoSTL\",StringComparison.OrdinalIgnoreCase)||!Directory.Exists(alias)))continue;
            if(root.Length>125 || root.Any(c=>c>127))continue;
            string dir=Path.Combine(root,"jst_"+Guid.NewGuid().ToString("N"));
            try{Directory.CreateDirectory(dir);return dir;}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        throw new IOException("找不到可写的短英文临时路径");
    }
    internal static void DeleteFile(string p){
        if(p==null)return;
        for(int i=0;i<12;i++){
            try{File.Delete(p);return;}catch(IOException){}catch(UnauthorizedAccessException){}
            Thread.Sleep(60);
        }
    }
    // 启动时把程序目录里过旧的 jst_ 残留目录送回收站。只碰 1 小时以上没写过的，
    // 避免误清其它正在运行的实例正在使用的临时目录；送回收站可随时还原。
    public static void CleanupStaleScratch(){
        try{
            var cutoff=DateTime.Now.AddHours(-1);
            foreach(string dir in Directory.GetDirectories(Home,"jst_*")){
                try{
                    if(new DirectoryInfo(dir).LastWriteTime<cutoff)Recycle.Directory(dir);
                }catch{}
            }
        }catch{}
    }
    internal static string DiagPath{get{return Path.Combine(Home,"buglog");}}
    static readonly object diagGate=new object();
    internal static void Diag(string line){
        // 并行批处理时多个 worker 会同时写诊断日志，必须串行化追加。
        lock(diagGate){
            try{File.AppendAllText(DiagPath,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+line+Environment.NewLine);}catch{}
        }
    }
    // 并行度由 JCD_PARALLEL 控制（默认 1，行为与旧版完全一致）。
    // 多路计算可重叠，但 JewelCAD 导出始终使用跨进程互斥锁。
    // Python 内核仍由 Ring 的 gate 串行，避免 manifold 计算爆内存。
    internal static int Workers {
        get {
            string s=Environment.GetEnvironmentVariable("JCD_PARALLEL");
            int n;
            if(!int.TryParse(s,out n))return 1;
            if(n<1)n=1;
            if(n>4)n=4;
            return n;
        }
    }
    internal void ConvertOne(Item it,CancellationToken token,Action<string> report,bool staging=false){
        // 性能埋点：设 JCD_PROFILE=1 时把各阶段耗时写进诊断日志，默认关闭、不影响正常转换。
        var prof=Environment.GetEnvironmentVariable("JCD_PROFILE")=="1"?Stopwatch.StartNew():null;
        var profTotal=prof==null?null:Stopwatch.StartNew();
        Action<string> P=label=>{
            if(prof==null)return;
            Diag("[PROFILE] "+label+" "+prof.Elapsed.TotalMilliseconds.ToString("0",CultureInfo.InvariantCulture)+" ms");
            prof.Restart();
        };
        // 供 Python 布尔模块在每行诊断前标注源文件名。并行时改用线程局部值，
        // 进程级环境变量会被其它 worker 覆盖。
        Ring.CurrentSrc=Path.GetFullPath(it.Source);
        Diag("========== "+(staging?"预览 ":"导出 ")+Path.GetFileName(it.Source)+" ==========");
        Diag("源文件: "+Path.GetFullPath(it.Source));
        Diag("日志: "+DiagPath);
        string dir=Scratch(),input=Path.Combine(dir,"model.jcd"),stl=Path.Combine(dir,"mesh.stl"),check=Path.Combine(dir,"check.stl");
        string cut=Path.Combine(dir,"ring.stl"),ops=Path.Combine(dir,"parts.jcd"),parts=Path.Combine(dir,"parts.stl"),csg=Path.Combine(dir,"boolean.stl");
        string filtered=Path.Combine(dir,"visible.jcd"),filteredStl=Path.Combine(dir,"visible.stl");
        string gemsJcd=Path.Combine(dir,"gems.jcd"),gemsStl=Path.Combine(dir,"gems.stl"),oriented=Path.Combine(dir,"oriented.stl");
        string tmp=null;
        try{
            using(var f=File.Open(it.Source,FileMode.Open,FileAccess.Read,FileShare.Read)){
                byte[] magic=new byte[16];
                if(f.Read(magic,0,16)!=16 || !Encoding.ASCII.GetString(magic).StartsWith("SILKIDEASIGN") || f.Length<128)
                    throw new InvalidDataException("JCD 文件头异常或文件已损坏");
                f.Position=0;
                using(var dst=File.Create(input))f.CopyTo(dst);
            }
            it.SourceHash=Digest(input);
            P("复制JCD+源哈希");
            token.ThrowIfCancellationRequested();
            string nativeInput=input,curveNote="";
            try{Native.Export(Exe,input,stl,token,report);}
            catch(Native.WriteFailed){
                token.ThrowIfCancellationRequested();
                nativeInput=Path.Combine(dir,"surfaces.jcd");
                string count=Ring.Execute(token,"curve-retry",input,nativeInput);
                if(count=="NONE")throw;
                curveNote="原生写出中断，排除 "+count+" 条独立单排辅助曲线后复试";
                Diag(curveNote);
                report(curveNote);
                stl=Path.Combine(dir,"surfaces.stl");
                Native.Export(Exe,nativeInput,stl,token,report);
            }
            P("原生导出STL");
            report("检查原始网格");
            it.Scan(stl,token);
            P("扫描原始网格");
            it.RawHash=Digest(stl);
            P("原始网格SHA256");
            if(Repeat){
                token.ThrowIfCancellationRequested();
                Native.Export(Exe,nativeInput,check,token,s=>report("复核 · "+s));
                if(Digest(check)!=it.RawHash)throw new IOException("两次原生输出不一致，未发布结果");
                P("二次原生复核");
            }
            token.ThrowIfCancellationRequested();
            string info="",result=stl;
            bool needsReview=false;

            int detachedGroups=0;
            if(RingMode!=0){
                report("读取布尔组");
                string modelForBoolean=input;
                string plan=Ring.Execute(token,"plan",input,ops,filtered);
                P("Python plan");
                if(plan.StartsWith("FILTER ",StringComparison.Ordinal)){
                    int suggested=int.Parse(plan.Substring(7),CultureInfo.InvariantCulture);
                    report("复核可见几何");
                    try{
                        Native.Export(Exe,filtered,filteredStl,token,s=>report("可见几何 · "+s));
                        P("可见几何原生导出");
                        if(Digest(filteredStl)==it.RawHash){
                            modelForBoolean=filtered;
                            detachedGroups=suggested;
                        }
                    }catch(IOException){
                        // Failed comparison proves nothing. Keep the original model.
                    }catch(TimeoutException){
                        // Retain the original if JewelCAD cannot export the candidate.
                    }
                    plan=Ring.Execute(token,"plan",modelForBoolean,ops);
                    P("Python plan(过滤后)");
                }
                if(plan=="READY"){
                    Native.Export(Exe,ops,parts,token,s=>report("部件 · "+s));
                    P("部件原生导出");
                    report("实体布尔");
                    info=Ring.Execute(token,"calc",modelForBoolean,stl,parts,csg);
                    P("Python calc 布尔");
                    if(info.StartsWith("相减 ")){
                        if(!File.Exists(csg)||info.Contains("降级 "))throw new IOException("布尔组不完整，停止自动输出 "+info);
                        result=csg;
                    }else if(!info.StartsWith("未做布尔 "))throw new IOException("布尔结果异常 "+info);
                }else if(plan!="NONE")throw new IOException("无法完整读取布尔记录，请复核原图");
                if(RingMode!=3){
                    report("检查戒圈圆棒");
                    string msg=Ring.Execute(token,"ring",result,cut);
                    P("Python ring 戒圈");
                    if(msg!="NONE"){
                        if(!msg.StartsWith("已去除")||!File.Exists(cut))throw new IOException("戒圈输出不完整");
                        info+=(info.Length>0?"，":"")+msg;
                        result=cut;
                    }else if(RingMode==2)throw new IOException("没有识别到标准戒圈圆棒，已停止输出");
                }
                if(RingMode==3 && result==stl)throw new IOException("没有识别到可执行的 JCD 差集或交集组");
            }
            if(result==stl && info.Length==0)info=RingMode==0?"未做布尔（原样模式）":"未检测到需要执行的可见布尔或戒圈圆棒，保留原生网格";
            if(detachedGroups>0)info+="，原生网格复核一致，跳过 "+detachedGroups+" 个未参与导出的组";
            bool ranBoolean=result!=stl;
            if(RingMode!=0){
                string diamonds=Ring.Execute(token,"gem-plan",input,gemsJcd);
                P("Python gem-plan");
                if(diamonds.StartsWith("DIAMONDS ",StringComparison.Ordinal)){
                    report("检查镜像宝石的面朝向");
                    Native.Export(Exe,gemsJcd,gemsStl,token,s=>report("宝石 · "+s));
                    P("宝石原生导出");
                    string repair=Ring.Execute(token,"gem-fix",result,gemsStl,oriented,diamonds.Substring(9));
                    P("Python gem-fix");
                    if(repair!="NONE"){
                        if(!repair.StartsWith("已校正")||!File.Exists(oriented))
                            throw new IOException("宝石朝向校正结果不完整");
                        result=oriented;
                        info+="，"+repair;
                    }
                }else if(diamonds!="NONE")throw new IOException("宝石朝向检查结果不完整");
            }
            if(RingMode!=0){
                report("核对独立部件与镶口");
                string checkedMesh=Path.Combine(dir,"checked.stl");
                string status=Ring.Execute(token,"finish",input,result,checkedMesh,RingMode==3?"strict":"reference");
                if(status!="NONE"){
                    if(!status.StartsWith("通过 ")&&!status.StartsWith("复核 ")) throw new IOException("网格检查异常 "+status);
                    if(File.Exists(checkedMesh)){result=checkedMesh;ranBoolean=true;}
                    needsReview=status.StartsWith("复核 ");
                    info+="，"+status;
                }
            }
            if(result!=stl){
                report("校验最终网格");
                var scan=new Item();
                scan.Scan(result,token);
                it.Faces=scan.Faces;it.Flat=scan.Flat;it.Min=scan.Min;it.Max=scan.Max;
                it.Hash=Digest(result);
                P("最终网格扫描+SHA256");
            }else it.Hash=it.RawHash;
            // 原生布尔保留可导出并提示人工复核；其余部分布尔仍作为诊断预览拦截。

            report(staging?"校验预览网格":"校验写入");
            string target=Path.GetDirectoryName(it.Dest);
            Directory.CreateDirectory(target);
            tmp=Path.Combine(target,"."+Guid.NewGuid().ToString("N")+".part");
            File.Copy(result,tmp,false);
            P("复制到输出目录");
            if(Digest(tmp)!=it.Hash)throw new IOException("写入校验失败");
            P("写入后SHA256校验");
            token.ThrowIfCancellationRequested();
            File.Move(tmp,it.Dest);tmp=null;
            it.Status=needsReview?"需要复核":!ranBoolean?"原样导出":info.Contains("降级 ")?"部分布尔":"已做布尔";
            it.Note=info+(curveNote.Length==0?"":"，"+curveNote)+(Repeat?"，原生复核通过":"")+(staging?"":"，写入校验通过");
            if(it.Flat!=0)it.Note+="，保留 "+it.Flat+" 个零面积面";
        }finally{
            P("进入收尾清理");
            // tmp 在输出目录里，不在临时目录，必须先单独清掉，避免残留 .part 文件。
            DeleteFile(tmp);
            // 整个临时目录送回收站（可恢复），不再逐个永久删除中间文件。
            // 万一转换中途失败，用户还能从回收站找回中间产物排查。
            Recycle.Directory(dir);
            if(profTotal!=null)Diag("[PROFILE] 总耗时 "+profTotal.Elapsed.TotalMilliseconds.ToString("0",CultureInfo.InvariantCulture)+" ms");
        }
    }
    internal static string Csv(params object[] fields){
        return string.Join(",",fields.Select(x=>"\""+(x??"").ToString().Replace("\"","\"\"")+"\""));
    }
    // 预览阶段已经把「源 JCD + 转换参数」对应的成品网格（字节级与导出一致）
    // 存进了缓存。重复转换时直接复用，跳过 JewelCAD/布尔/边检查整条链路。
    bool TryCache(Item it,CancellationToken token){
        try{
            string fp=Cache.Fingerprint(it.Source);
            var hit=Cache.Load(fp,RingMode,Repeat,Exe);
            if(hit==null||hit.Bytes==null||hit.Bytes.Length==0)return false;
            string dir=Path.GetDirectoryName(it.Dest);
            Directory.CreateDirectory(dir);
            string tmp=Path.Combine(dir,"."+Guid.NewGuid().ToString("N")+".part");
            File.WriteAllBytes(tmp,hit.Bytes);
            if(Digest(tmp)!=hit.Item.Hash){DeleteFile(tmp);return false;}
            token.ThrowIfCancellationRequested();
            File.Move(tmp,it.Dest);
            it.Faces=hit.Item.Faces;it.Flat=hit.Item.Flat;
            it.Min=hit.Item.Min;it.Max=hit.Item.Max;
            it.Hash=hit.Item.Hash;it.SourceHash=fp;it.RawHash=hit.Item.RawHash;
            it.Status=hit.Item.Status;
            it.Note="命中预览缓存，跳过重复转换"+(string.IsNullOrEmpty(hit.Item.Note)?"":"；"+hit.Item.Note);
            return true;
        }catch{return false;}
    }
    void ProcessOne(int i,CancellationToken token){
        Item it=Items[i];it.Reset();it.Dest=Path.Combine(Out,it.Relative);
        var watch=Stopwatch.StartNew();
        try{
                if(File.Exists(it.Dest)){it.Status="跳过";it.Note="已有同名文件，未覆盖或复核";}
                else if(!TryCache(it,token))ConvertOne(it,token,s=>Notify(i,s));
        }catch(OperationCanceledException){it.Status="停止";it.Note="用户停止";}
        catch(Exception ex){it.Status="失败";it.Note=ex.Message;}
        Diag("转换记录: "+Csv(it.Source,it.Dest,it.Status,it.Faces,it.Size,it.Coordinates(it.Min),it.Coordinates(it.Max),it.Flat,it.Note,it.SourceHash,it.Hash,watch.Elapsed.TotalSeconds.ToString("0.00",CultureInfo.InvariantCulture),it.RawHash));
        Notify(i,null);
    }
    public void Run(CancellationToken token){
        if(!File.Exists(Exe))throw new FileNotFoundException("找不到 JewelCAD 5.19a，请检查软件路径。");
        if(Items.Count==0)throw new IOException("没有找到 JCD 文件。");
        Out=Path.GetFullPath(Out);
        Directory.CreateDirectory(Out);
        // 输出目录只放成品 STL；批处理追溯数据写进程序目录的诊断日志，普通用户无需看见 CSV。
        Diag("========== 批处理转换 ==========");
        Diag("输出目录: "+Out);
        Diag("转换记录字段: 源文件,输出文件,状态,三角面数,尺寸 XYZ,最小坐标 XYZ,最大坐标 XYZ,零面积面数,说明,JCD SHA256,STL SHA256,耗时秒,原始网格 SHA256");
        int workers=Workers;
        if(workers<=1){
            for(int i=0;i<Items.Count;i++){
                if(token.IsCancellationRequested)break;
                ProcessOne(i,token);
            }
            return;
        }
        Diag("并行批处理: "+workers+" 路");
        int next=-1;
        var tasks=new Task[workers];
        for(int w=0;w<workers;w++)
            tasks[w]=Task.Factory.StartNew(delegate{
                int i;
                while(!token.IsCancellationRequested && (i=Interlocked.Increment(ref next))<Items.Count)
                    ProcessOne(i,token);
            },TaskCreationOptions.LongRunning);
        Task.WaitAll(tasks);
    }
}
