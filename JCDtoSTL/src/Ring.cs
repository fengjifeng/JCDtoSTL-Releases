using System;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

internal static class Ring {
    static string Python(){
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] choices={
            Path.Combine(Batch.Home,"runtime","python.exe"),
            Path.Combine(local,@"Programs\Python\Python312\python.exe"),
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Python\PythonCore\3.12\InstallPath","ExecutablePath","") as string,
        };
        foreach(string path in choices)if(!string.IsNullOrEmpty(path)&&File.Exists(path))return path;
        throw new IOException("戒圈运算需要本机 Python 3.12、NumPy 和 manifold3d，请检查安装。");
    }
    // Read one compiled module before accepting any commands.
    const string KernelArgs="-I -X utf8 -c \"import sys,marshal;exec(marshal.load(sys.stdin.buffer))\" ";
    static void SendKernel(Process process){
        using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("conversion.bin")){
            data.CopyTo(process.StandardInput.BaseStream);
            process.StandardInput.BaseStream.Flush();
        }
    }
    static string Stage(string action){
        return action=="reduce"?"减面未应用 ":action=="ring"?"戒圈处理失败 ":action=="calc"?"布尔计算失败 ":"布尔准备失败 ";
    }
    static string Reason(string msg){
        if(msg.Contains("ModuleNotFoundError"))return "请检查 Python 3.12 的 numpy 和 manifold3d 组件";
        return msg;
    }

    // ---- 常驻 Python 进程 -------------------------------------------------
    // 一次转换最多要跑 5 次运算（plan/calc/ring/gem-plan/gem-fix）。
    // 每次重启 Python 都要重新加载 numpy（实测约 180 ms）+ 编译 50 KB 源码，
    // 累积约 1.2 s。这里改成启动一次、按行收发命令，省掉重复开销。
    // 并行批处理时每个 worker 是独立线程；用线程局部源路径取代进程级
    // 环境变量，避免多个文件的日志标记/一次性回退参数互相串味。
    [ThreadStatic] static string threadSrc;
    public static string CurrentSrc {
        get {return threadSrc ?? "";}
        set {threadSrc=value ?? "";}
    }
    static readonly object gate=new object();
    static Process server;
    static Ring(){AppDomain.CurrentDomain.ProcessExit+=delegate{Shutdown();};}

    // 大型阵列的重算时间较长。超时终止并报告，预算可由 JCD_CALC_BUDGET 设置。
    public static int CalcBudgetSeconds{
        get{
            string v=Environment.GetEnvironmentVariable("JCD_CALC_BUDGET");
            int n;
            if(!string.IsNullOrEmpty(v)&&int.TryParse(v,out n)&&n>=5&&n<=int.MaxValue/1000)return n;
            return 1200;
        }
    }

    static void KillServer(){
        var p=server;server=null;
        if(p==null)return;
        try{if(!p.HasExited){p.Kill();p.WaitForExit(2000);}}catch{}
        try{p.Dispose();}catch{}
    }
    static string CmdLine(string python,string rest){
        // Launch python through cmd.exe: on this host a direct .NET CreateProcess
        // of python.exe fails instantly (exit 5) while cmd -> python works.
        return "/c \"\""+python+"\" "+rest+"\"";
    }
    static void StartServer(){
        var psi=new ProcessStartInfo("cmd.exe",CmdLine(Python(),KernelArgs+"serve")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardError=true,RedirectStandardOutput=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,
            WorkingDirectory=Batch.Home
        };
        CleanEnv(psi);
        psi.EnvironmentVariables["JCD_DEBUG_LOG"]=Batch.DiagPath;
        psi.EnvironmentVariables["JCD_CALC_BUDGET"]=CalcBudgetSeconds.ToString();
        var p=Process.Start(psi);
        p.EnableRaisingEvents=true;
        p.ErrorDataReceived+=(s,e)=>{
            if(string.IsNullOrEmpty(e.Data))return;
            try{File.AppendAllText(Batch.DiagPath,
                DateTime.Now.ToString("HH:mm:ss")+" [stderr] "+e.Data+Environment.NewLine);}catch{}
        };
        p.BeginErrorReadLine();
        server=p;
        try{SendKernel(p);}catch{KillServer();throw;}
    }
    // The host may inject a very large environment (e.g. automation tooling
    // with multi-KB base64 variables). CreateProcess has a 32 KB environment
    // block limit; exceeding it makes the child fail instantly with no output.
    // Rebuild a minimal, known-good environment for the python child.
    internal static void CleanEnv(ProcessStartInfo psi){
        string[] keep={"PATH","SystemRoot","SystemDrive","windir","TEMP","TMP","COMSPEC",
            "USERPROFILE","NUMBER_OF_PROCESSORS","PROCESSOR_ARCHITECTURE","OS","PATHEXT",
            "ENCRUST_PROFILE_DIR"};
        psi.EnvironmentVariables.Clear();
        foreach(string k in keep){
            string value=Environment.GetEnvironmentVariable(k);
            if(value!=null)psi.EnvironmentVariables[k]=value;
        }
        psi.EnvironmentVariables["PYTHONIOENCODING"]="utf-8";
    }
    static string Serve(CancellationToken token,string action,string[] paths){
        if(server==null||server.HasExited)StartServer();
        string src=CurrentSrc;
        string tag=src.Length==0?"":"["+Path.GetFileName(src)+"] ";
        string line=action+"\t"+tag+"\t"+src+"\t"+string.Join("\t",paths)+"\n";
        if(server==null||server.HasExited)throw new IOException("内核进程未启动");
        // StandardInput 的 StreamWriter 默认走系统 ANSI 代码页；中文路径按 GBK 写出后，
        // Python 以 UTF-8 读会得到 surrogate 并在写日志时报编码错误。直接写 UTF-8 字节。
        var cmd=new UTF8Encoding(false).GetBytes(line);
        server.StandardInput.BaseStream.Write(cmd,0,cmd.Length);
        server.StandardInput.BaseStream.Flush();
        var read=server.StandardOutput.ReadLineAsync();
        // 布尔重算按单件预算等待；超时立刻结束内核，调用方退回原生网格。
        // 其余动作（准备/戒圈/宝石）本来就很快，保留 15 分钟兜底。
        bool calc=action=="calc";
        int waitMs=calc?CalcBudgetSeconds*1000:(int)TimeSpan.FromMinutes(15).TotalMilliseconds;
        if(!read.Wait(waitMs,token)){
            if(calc){
                // 内核还卡在这次运算里，后续命令会错位，必须连同进程一起结束。
                KillServer();
                throw new TimeoutException("布尔重算超过 "+CalcBudgetSeconds+" 秒");
            }
            throw new TimeoutException("布尔计算超过 15 分钟");
        }
        string resp=read.Result;
        if(resp==null)throw new InvalidOperationException("布尔模块意外退出");
        if(resp.StartsWith("OK\t",StringComparison.Ordinal)){
            string msg=resp.Substring(3).Trim();
            if(msg.Length==0)throw new IOException("布尔模块没有返回结果");
            return msg;
        }
        if(calc&&resp.StartsWith("ERR\t布尔重算超过 ",StringComparison.Ordinal))
            throw new TimeoutException(resp.Substring(4).Trim());
        if(resp.StartsWith("ERR\t",StringComparison.Ordinal))
            throw new IOException(Stage(action)+Reason(resp.Substring(4).Trim()));
        throw new IOException("布尔模块返回了无法识别的结果");
    }
    public static void Shutdown(){lock(gate)KillServer();}

    public static string Execute(CancellationToken token,string action,params string[] paths){
        lock(gate){
            try{return Serve(token,action,paths);}
            catch(Exception ex){
                // 运算本身报错（如布尔失败）或超时不应触发重试，直接抛给调用方。
                if(ex is IOException||ex is TimeoutException||ex is OperationCanceledException)throw;
                // 常驻进程异常时退回一次性调用，保证转换不被内核问题阻断。
                KillServer();
                return ExecuteOnce(token,action,paths);
            }
        }
    }
    static string ExecuteOnce(CancellationToken token,string action,params string[] paths){
        var args=KernelArgs+action;
        foreach(string path in paths)args+=" \""+path+"\"";
        var psi=new ProcessStartInfo("cmd.exe",CmdLine(Python(),args)){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,
            WorkingDirectory=Path.GetDirectoryName(paths[0])
        };
        CleanEnv(psi);
        psi.EnvironmentVariables["JCD_DEBUG_LOG"]=Batch.DiagPath;
        psi.EnvironmentVariables["JCD_CALC_BUDGET"]=CalcBudgetSeconds.ToString();
        string src=CurrentSrc;
        if(src.Length!=0)psi.EnvironmentVariables["JCD_DEBUG_TAG"]="["+Path.GetFileName(src)+"] ";
        else psi.EnvironmentVariables["JCD_DEBUG_TAG"]="";
        using(var p=Process.Start(psi)){
            try{
                var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
                SendKernel(p);p.StandardInput.Close();
                var watch=Stopwatch.StartNew();
                double limit=action=="calc"?CalcBudgetSeconds:900;
                while(!p.WaitForExit(120)){
                    token.ThrowIfCancellationRequested();
                    if(watch.Elapsed.TotalSeconds>limit)
                        throw new TimeoutException(action=="calc"?"布尔重算超过 "+CalcBudgetSeconds+" 秒":"布尔计算超过 15 分钟");
                }
                string msg=stdout.Result.Trim();
                string err=stderr.Result.Trim();
                if(err.Length!=0){
                    try{File.AppendAllText(Batch.DiagPath,
                        DateTime.Now.ToString("HH:mm:ss")+" [stderr] "+action+" "+err+Environment.NewLine);}catch{}
                }
                if(p.ExitCode!=0&&action=="calc"&&msg.StartsWith("布尔重算超过 ",StringComparison.Ordinal))
                    throw new TimeoutException(msg);
                if(p.ExitCode!=0)throw new IOException(Stage(action)+Reason(msg.Length!=0?msg:err));
                if(msg.Length==0)throw new IOException("布尔模块没有返回结果");
                return msg;
            }finally{
                if(!p.HasExited){try{p.Kill();p.WaitForExit(3000);}catch(InvalidOperationException){}}
            }
        }
    }
}
