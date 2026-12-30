using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

// Use the upstream desktop workbench so every interactive Encrust tool remains
// available. The converter only hands over the exact STL the user exported.
internal static class EncrustBridge {
    public const string Version="0.12.0";
    public static string EngineDirectory {
        get {
            return Path.Combine(Batch.Home,"tools","encrust",Version);
        }
    }
    public static bool Ready {get{return File.Exists(Path.Combine(EngineDirectory,"encrust-gui.exe"));}}
    // Windows CommandLineToArgvW escaping, including quotes and trailing slashes.
    internal static string Quote(string value) {
        var result=new System.Text.StringBuilder("\"");int slashes=0;
        foreach(char ch in value){
            if(ch=='\\'){slashes++;continue;}
            if(ch=='\"'){result.Append('\\',slashes*2+1);result.Append(ch);slashes=0;continue;}
            result.Append('\\',slashes);slashes=0;result.Append(ch);
        }
        result.Append('\\',slashes*2);return result.Append('"').ToString();
    }
    public static string Exe {get{return Path.Combine(EngineDirectory,"encrust-gui.exe");}}
    static string Prepare(string stl) {
        if(!Ready)throw new FileNotFoundException("未找到 Encrust "+Version+"，请运行安装_Encrust.ps1。");
        stl=Path.GetFullPath(stl);
        if(!File.Exists(stl))throw new FileNotFoundException("STL 不存在，请重新导出。",stl);
        return stl;
    }
    public static string Language {get{return L10n.English?"en":"zh";}}
    public static void Open(string stl) {
        Open(new[]{stl});
    }
    // One process for several STLs so they land on the same workbench plate.
    public static void Open(string[] stls) {
        if(stls==null||stls.Length==0)throw new FileNotFoundException("没有可送入 Encrust 的 STL。");
        var checkedPaths=new string[stls.Length];
        for(int i=0;i<stls.Length;i++)checkedPaths[i]=Prepare(stls[i]);
        var info=new ProcessStartInfo(Exe,string.Join(" ",checkedPaths.Select(Quote))){
            WorkingDirectory=EngineDirectory,UseShellExecute=false,CreateNoWindow=true
        };
        Ring.CleanEnv(info);
        info.EnvironmentVariables["JCD_UI_LANGUAGE"]=Language;
        using(var process=Process.Start(info)){
            if(process==null)throw new IOException("Encrust 启动失败。");
            if(process.WaitForExit(400))throw new IOException("Encrust 提前退出，退出码："+process.ExitCode);
        }
    }
    public static string[] CheckAll(string[] stls) {
        if(stls==null||stls.Length==0)throw new FileNotFoundException("没有可送入 Encrust 的 STL。");
        return stls.Select(Prepare).ToArray();
    }
    // Path validation shared with the embedded host, without starting a process.
    public static string Check(string stl){return Prepare(stl);}
}
