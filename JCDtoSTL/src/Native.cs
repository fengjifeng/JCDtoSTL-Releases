using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.ComponentModel;
using H = System.IntPtr;

// A private Windows desktop per export. All commands are scoped to the new process tree.
internal sealed class Native {
    const string U="user32.dll", K="kernel32.dll";
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Startup {
        public int cb;
        public string reserved, desktop, title;
        public int x,y,cx,cy,xc,yc,fill,flags;
        public short show,pad;
        public H data,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)] struct Proc {public H process,thread; public int pid,tid;}
    [StructLayout(LayoutKind.Sequential)] struct Limits {
        public long pTime,jobTime;
        public uint flags;
        public UIntPtr min,max;
        public uint procs;
        public UIntPtr affinity;
        public uint priority,sched;
        public ulong a,b,c,d,e,f;
        public UIntPtr g,h,i,j;
    }
    delegate bool Callback(H hwnd,H data);
    [DllImport(U,CharSet=CharSet.Unicode,SetLastError=true)] static extern H CreateDesktop(string name,H device,H mode,int flags,int access,H security);
    [DllImport(U,SetLastError=true)] static extern bool SetThreadDesktop(H desk);
    [DllImport(U)] static extern H GetThreadDesktop(uint tid);
    [DllImport(K)] static extern uint GetCurrentThreadId();
    [DllImport(U)] static extern bool CloseDesktop(H h);
    [DllImport(K,CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcess(string exe, StringBuilder args,H pa,H ta,bool inherit,uint flags,H env,string dir,ref Startup si,out Proc pi);
    [DllImport(K,SetLastError=true)] static extern H CreateJobObject(H attr,H name);
    [DllImport(K,SetLastError=true)] static extern bool SetInformationJobObject(H job,int cl,ref Limits lim,int size);
    [DllImport(K,SetLastError=true)] static extern bool AssignProcessToJobObject(H job,H proc);
    [DllImport(K,SetLastError=true)] static extern uint ResumeThread(H thread);
    [DllImport(K)] static extern bool TerminateProcess(H p,int code);
    [DllImport(K)] static extern bool CloseHandle(H h);
    [DllImport(U)] static extern bool EnumDesktopWindows(H desktop,Callback cb,H p);
    [DllImport(U)] static extern bool EnumChildWindows(H parent,Callback cb,H p);
    [DllImport(U)] static extern bool IsWindowVisible(H h);
    [DllImport(U)] static extern bool IsWindowEnabled(H h);
    [DllImport(U)] static extern bool IsWindow(H h);
    [DllImport(U)] static extern H GetDlgItem(H h,int id);
    [DllImport(U)] static extern int GetDlgCtrlID(H h);
    [DllImport(U,CharSet=CharSet.Unicode)] static extern int GetWindowText(H h,StringBuilder s,int cap);
    [DllImport(U,CharSet=CharSet.Unicode)] static extern int GetClassName(H h,StringBuilder s,int cap);
    [DllImport(U,SetLastError=true)] static extern bool PostMessageW(H h,int msg,H w,H l);
    [DllImport(U,CharSet=CharSet.Unicode,SetLastError=true)] static extern H SendMessageTimeoutW(H h,int msg,H w,H l,int flags,int ms,out H value);
    static void Check(bool ok){if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error());}
    static string Class(H h){var s=new StringBuilder(256);GetClassName(h,s,s.Capacity);return s.ToString();}
    static string Caption(H h){var s=new StringBuilder(1024);GetWindowText(h,s,s.Capacity);return s.ToString();}
    internal sealed class WriteFailed : IOException {
        public WriteFailed(Exception ex):base(ex.Message+"（重新启动后仍失败）",ex){}
    }
    sealed class ExportInterrupted : IOException {
        public readonly bool DuringWrite;
        public ExportInterrupted(string message,bool writing):base(message){DuringWrite=writing;}
        public ExportInterrupted(string message):base(message){}
    }
    static int Send(H h,int msg,int w,H l){
        H result;
        if(h==H.Zero || SendMessageTimeoutW(h,msg,(H)w,l,2,4000,out result)==H.Zero)
            throw new ExportInterrupted("JewelCAD 窗口无响应");
        return (int)result;
    }
    static string Read(H h,int index=-1){
        H buf=Marshal.AllocHGlobal(8192);
        try{
            Marshal.WriteInt16(buf,0);
            int n=index<0 ? Send(h,13,4095,buf) : Send(h,328,index,buf);
            return n<=0 ? "" : Marshal.PtrToStringUni(buf,n);
        }finally{Marshal.FreeHGlobal(buf);}
    }
    static List<H> Children(H h){
        var list=new List<H>();
        EnumChildWindows(h,delegate(H x,H p){list.Add(x);return true;},H.Zero);
        return list;
    }
    H desk,job;
    readonly CancellationToken cancel;
    readonly Action<string> report;
    readonly Stopwatch clock = new Stopwatch();
    string stage;
    Native(CancellationToken token,Action<string> progress){cancel=token;report=progress;}
    void Stage(string s){
        if(stage!=null && Environment.GetEnvironmentVariable("JCD_PROFILE")=="1")
            Batch.Diag("[PROFILE][Native] "+stage+" "+clock.Elapsed.TotalMilliseconds.ToString("0",System.Globalization.CultureInfo.InvariantCulture)+" ms");
        stage=s;clock.Restart();report(s);
    }
    void Wait(int ms=20){
        if(cancel.WaitHandle.WaitOne(ms))cancel.ThrowIfCancellationRequested();
        if(clock.Elapsed.TotalSeconds>300)throw new TimeoutException(stage+" 超过 5 分钟");
    }
    List<H> Windows(){
        var list=new List<H>();
        EnumDesktopWindows(desk,delegate(H h,H p){if(IsWindowVisible(h))list.Add(h);return true;},H.Zero);
        return list;
    }
    static Exception DialogError(H h){
        var msg=Caption(h);
        foreach(H x in Children(h))if(Class(x)=="Static" && IsWindowVisible(x))msg+=" "+Read(x);
        return new IOException("JewelCAD 提示 "+msg.Trim());
    }
    void Launch(string exe,string file,string id){
        desk=CreateDesktop(id,H.Zero,H.Zero,0,0x1ff,H.Zero);
        Check(desk!=H.Zero);Check(SetThreadDesktop(desk));
        job=CreateJobObject(H.Zero,H.Zero);Check(job!=H.Zero);
        var limits=new Limits{flags=0x2000}; // KILL_ON_JOB_CLOSE, includes JewelCAD.exe launched by 5.19a
        Check(SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(limits)));
        var si=new Startup{cb=Marshal.SizeOf(typeof(Startup)),desktop=id};
        Proc pi;
        Check(CreateProcess(exe,new StringBuilder("\""+exe+"\" \""+file+"\""),H.Zero,H.Zero,false,4,H.Zero,Path.GetDirectoryName(exe),ref si,out pi));
        try{
            if(!AssignProcessToJobObject(job,pi.process)){
                var e=new Win32Exception();TerminateProcess(pi.process,1);throw e;
            }
            Check(ResumeThread(pi.thread)!=0xffffffff);
        }finally{CloseHandle(pi.thread);CloseHandle(pi.process);}
    }
    static bool MatchesDocument(string title,string name){
        const string prefix="JewelCAD - ";
        if(!title.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
        string document=title.Substring(prefix.Length).TrimEnd();
        // MFC appends the active viewport, e.g. " - [正视图 X/Z]".
        int view=document.LastIndexOf(" - [",StringComparison.Ordinal);
        if(view>=0 && document.EndsWith("]",StringComparison.Ordinal))
            document=document.Substring(0,view);
        document=document.TrimEnd('*',' ');
        string stem=Path.GetFileNameWithoutExtension(name);
        return document.Length>0 && (document.Equals(name,StringComparison.OrdinalIgnoreCase)
            || document.Equals(stem,StringComparison.OrdinalIgnoreCase));
    }
    static string ReadyTimeout(string name,string seen,bool matched){
        if(matched)return "JewelCAD 已匹配模型窗口，但等待窗口响应超时（5 分钟）";
        return "JewelCAD 窗口标题匹配超时（5 分钟），等待 “"+name+"” 或 “"+
            Path.GetFileNameWithoutExtension(name)+"”，实际标题："+(seen.Length==0?"未检测到主窗口":seen);
    }
    H Ready(string name){
        string seen="";
        bool matched=false;
        try{
            return WaitForDocument(name,ref seen,ref matched);
        }catch(TimeoutException ex){
            string message=ReadyTimeout(name,seen,matched);
            Batch.Diag(message);
            throw new TimeoutException(message,ex);
        }
    }
    H WaitForDocument(string name,ref string seen,ref bool matched){
        for(;;){
            Wait();
            foreach(H h in Windows()){
                string cl=Class(h);
                if(cl=="#32770"){Wait(200);if(IsWindowVisible(h))throw DialogError(h);}
                if(!cl.StartsWith("Afx:",StringComparison.Ordinal))continue;
                string title=Caption(h);
                if(title.Length>0)seen=title;
                if(!MatchesDocument(title,name))continue;
                matched=true;
                if(IsWindowEnabled(h)){
                    Wait(60);
                    H reply;
                    if(SendMessageTimeoutW(h,0,H.Zero,H.Zero,2,600,out reply)!=H.Zero &&
                        IsWindowEnabled(h) && MatchesDocument(Caption(h),name))return h;
                }
            }
            if(clock.Elapsed.TotalSeconds>18 && Windows().Count==0)throw new ExportInterrupted("未能启动 JewelCAD 或程序已退出");
        }
    }
    H FileDialog(H main){
        Check(PostMessageW(main,273,(H)1004,H.Zero));
        bool retried=false;
        for(;;){
            Wait();
            if(!IsWindow(main))throw new ExportInterrupted("JewelCAD 在准备输出时退出");
            foreach(H h in Windows()){
                if(Class(h)!="#32770")continue;
                Wait(60);
                if(!IsWindowVisible(h))continue;
                if(GetDlgItem(h,1136)!=H.Zero)return h;
                throw DialogError(h);
            }
            // A large document may still be processing its initial view when it first responds.
            H idle;
            if(!retried && clock.Elapsed.TotalSeconds>10 && IsWindowEnabled(main)
               && SendMessageTimeoutW(main,0,H.Zero,H.Zero,2,250,out idle)!=H.Zero && IsWindowEnabled(main)){
                retried=true;Check(PostMessageW(main,273,(H)1004,H.Zero));
            }
        }
    }
    void Save(H h,string dest){
        H cb=GetDlgItem(h,1136);
        int count=Send(cb,326,0,H.Zero), idx=-1;
        for(int i=0;i<count;i++){
            string item=Read(cb,i).ToLowerInvariant();
            if(item.Contains("*.stl") && item.Contains("binary")){idx=i;break;}
        }
        if(idx<0)throw new ExportInterrupted("未找到二进制 STL 输出选项");
        Send(cb,334,idx,H.Zero);
        // Common dialogs need CBN_SELENDOK as well as SELCHANGE or they can still write DXF.
        Send(h,273,(9<<16)|1136,cb);Send(h,273,(1<<16)|1136,cb);
        Wait(30);
        if(Send(cb,327,0,H.Zero)!=idx)throw new ExportInterrupted("STL 格式选择失败");
        H edit=Children(h).Find(x=>Class(x)=="Edit" && GetDlgCtrlID(x)==1148 && IsWindowVisible(x));
        H s=Marshal.StringToHGlobalUni(dest);
        try{Send(edit,12,0,s);}finally{Marshal.FreeHGlobal(s);}
        // 偶发的对话框状态不同步（大文档首次响应慢）会让路径没写进去。
        // 归类为可重试中断，由 Export 重启 JewelCAD 复试一次，而不是整件失败。
        if(Read(edit)!=dest)throw new ExportInterrupted("输出路径设置失败");
        Check(PostMessageW(GetDlgItem(h,1),245,H.Zero,H.Zero));
    }
    void Finish(H main,H dialog,string dest){
        for(;;){
            Wait(40);
            if(!IsWindow(main))throw new ExportInterrupted("JewelCAD 在写出 STL 时退出",true);
            foreach(H h in Windows())if(h!=dialog && Class(h)=="#32770" && IsWindowEnabled(h)){
                Wait(60);if(IsWindowVisible(h))throw DialogError(h);
            }
            if(IsWindowVisible(dialog)||!IsWindowEnabled(main)){
                if(clock.Elapsed.TotalSeconds>25 && IsWindowVisible(dialog)) throw new ExportInterrupted("保存对话框未关闭");
                continue;
            }
            H reply;
            if(SendMessageTimeoutW(main,0,H.Zero,H.Zero,2,300,out reply)==H.Zero)continue;
            if(File.Exists(dest)){
                try{using(File.Open(dest,FileMode.Open,FileAccess.Read,FileShare.None))return;}
                catch(IOException){continue;}
            }
            if(clock.Elapsed.TotalSeconds>6)throw new ExportInterrupted("没有输出 STL，请检查模型是否有可输出曲面");
        }
    }
    void Run(string exe,string file,string dest,bool retry){
        H previous=GetThreadDesktop(GetCurrentThreadId());
        try{
            Stage("加载模型");
            Launch(exe,file,"JcdSTL"+Guid.NewGuid().ToString("N"));
            H main=Ready(Path.GetFileName(file));
            if(retry){
                Wait(900);
                main=Ready(Path.GetFileName(file));
            }
            Stage("生成网格");
            H dlg=FileDialog(main);
            Stage("写出 STL");
            Save(dlg,dest);
            Finish(main,dlg,dest);
            if(Environment.GetEnvironmentVariable("JCD_PROFILE")=="1")
                Batch.Diag("[PROFILE][Native] 写出STL "+clock.Elapsed.TotalMilliseconds.ToString("0",System.Globalization.CultureInfo.InvariantCulture)+" ms");
        }finally{
            if(job!=H.Zero)CloseHandle(job);
            if(desk!=H.Zero){SetThreadDesktop(previous);CloseDesktop(desk);}
        }
    }
    public static void Export(string exe,string file,string dest,CancellationToken token,Action<string> progress){
        // Window messages are isolated, but JewelCAD shares session settings
        // and temporary resources even when batch workers run in parallel.
        using(var gate=new Mutex(false,@"Local\ZehongJcdtoStlNativeExport")){
            bool owns=false;
            try{
                try{
                    owns=gate.WaitOne(0);
                    if(!owns)progress("等待 JewelCAD");
                    while(!owns){
                        token.ThrowIfCancellationRequested();
                        owns=gate.WaitOne(100);
                    }
                }catch(AbandonedMutexException){owns=true;}
                token.ThrowIfCancellationRequested();
                if(File.Exists(dest))throw new IOException("原生导出目标已存在");
                for(int attempt=1;;attempt++){
                    try{
                        ExportOnce(exe,file,dest,token,progress,attempt>1);
                        if(attempt>1)Batch.Diag("JewelCAD 重试写出成功 "+Path.GetFileName(file));
                        return;
                    }catch(ExportInterrupted ex){
                        Batch.Diag("JewelCAD "+Path.GetFileName(file)+" 第 "+attempt+" 次中断 "+ex.Message);
                        token.ThrowIfCancellationRequested();
                        if(attempt>=2 && ex.DuringWrite)throw new WriteFailed(ex);
                        if(attempt>=2)throw new IOException(ex.Message+"（重新启动后仍失败）",ex);
                        progress("JewelCAD 中断，重新启动后复试");
                        if(token.WaitHandle.WaitOne(800))token.ThrowIfCancellationRequested();
                        // Never let an interrupted write satisfy the next attempt.
                        if(File.Exists(dest))File.Move(dest,dest+".interrupted");
                    }
                }
            }finally{if(owns)gate.ReleaseMutex();}
        }
    }
    static void ExportOnce(string exe,string file,string dest,CancellationToken token,Action<string> progress,bool retry){
        Exception error=null;
        var t=new Thread(new ThreadStart(delegate{
            try{new Native(token,progress).Run(exe,file,dest,retry);}
            catch(Exception ex){error=ex;}
        }));
        t.IsBackground=true;t.Start();t.Join();
        if(error!=null)throw error;
    }
}
