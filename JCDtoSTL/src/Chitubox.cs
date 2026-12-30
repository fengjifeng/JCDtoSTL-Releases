using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

// Locates the CHITUBOX executable on this machine.
// Order: remembered user choice -> installed programs (registry) -> shortcuts -> common folders.
internal static class Chitubox {
    static string SettingFile {
        get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"JCDtoSTL","chitubox.txt");}
    }
    public static bool Valid(string path){
        try{return !string.IsNullOrEmpty(path) && File.Exists(path) && path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase);}
        catch{return false;}
    }
    static string Load(){
        try{return File.Exists(SettingFile)?File.ReadAllText(SettingFile).Trim().Trim('"'):null;}catch{return null;}
    }
    static void Save(string exe){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(SettingFile));
            File.WriteAllText(SettingFile,exe.Trim());
        }catch{}
    }
    public static void Forget(){try{if(File.Exists(SettingFile))File.Delete(SettingFile);}catch{}}

    public static string Find(){
        string saved=Load();
        if(Valid(saved))return saved;
        foreach(string p in Candidates())if(Valid(p))return p;
        return null;
    }
    // Ask the user once; the choice is remembered for next time.
    public static bool Pick(IWin32Window owner,out string exe){
        exe=null;
        using(var dlg=new OpenFileDialog{Title="选择 CHITUBOX 程序（只需选一次）",Filter="CHITUBOX 程序|CHITUBOX*.exe;*hitu*.exe|程序|*.exe",CheckFileExists=true}){
            string cur=Find();
            if(cur!=null)dlg.FileName=cur;
            if(dlg.ShowDialog(owner)!=DialogResult.OK)return false;
            exe=dlg.FileName;
            Save(exe);
            return true;
        }
    }
    static IEnumerable<string> Candidates(){
        var list=new List<string>();
        // 1) installed programs: Uninstall keys (64/32-bit, machine/user)
        foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser}){
            foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
                try{
                    using(var root=RegistryKey.OpenBaseKey(hive,view))
                    using(var un=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")){
                        if(un==null)continue;
                        foreach(string name in un.GetSubKeyNames()){
                            try{
                                using(var k=un.OpenSubKey(name)){
                                    if(k==null)continue;
                                    string dn=k.GetValue("DisplayName") as string;
                                    if(dn==null||dn.IndexOf("CHITUBOX",StringComparison.OrdinalIgnoreCase)<0)continue;
                                    string loc=k.GetValue("InstallLocation") as string;
                                    if(!string.IsNullOrEmpty(loc))AddExes(list,loc.Trim().Trim('"'));
                                    foreach(string field in new[]{"DisplayIcon","UninstallString"}){
                                        string s=k.GetValue(field) as string;
                                        if(string.IsNullOrEmpty(s))continue;
                                        s=s.Trim();
                                        if(s.StartsWith("\"")){
                                            int q=s.IndexOf('"',1);
                                            if(q>1)s=s.Substring(1,q-1);
                                        }else{
                                            int comma=s.IndexOf(',');
                                            if(comma>0)s=s.Substring(0,comma);
                                        }
                                        try{AddExes(list,Path.GetDirectoryName(s));}catch{}
                                    }
                                }
                            }catch{}
                        }
                    }
                }catch{}
            }
        }
        // 2) shortcuts on desktop / start menu
        var dirs=new List<string>();
        AddDir(dirs,Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
        AddDir(dirs,Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
        AddDir(dirs,Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
        AddDir(dirs,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        foreach(string dir in dirs){
            try{
                foreach(string lnk in Directory.GetFiles(dir,"*CHITUBOX*.lnk",SearchOption.AllDirectories)){
                    string target=ResolveLink(lnk);
                    if(!string.IsNullOrEmpty(target) && target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))list.Add(target);
                }
            }catch{}
        }
        // 3) usual install folders on every fixed drive
        var roots=new List<string>();
        try{foreach(var d in DriveInfo.GetDrives())if(d.DriveType==DriveType.Fixed)roots.Add(d.RootDirectory.FullName);}catch{}
        foreach(string env in new[]{"ProgramW6432","ProgramFiles","ProgramFiles(x86)"}){
            string v=Environment.GetEnvironmentVariable(env);
            if(!string.IsNullOrEmpty(v))roots.Add(v);
        }
        string local=Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if(!string.IsNullOrEmpty(local))roots.Add(Path.Combine(local,"Programs"));
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string root in roots){
            if(!seen.Add(root))continue;
            foreach(string sub in new[]{"CHITUBOX","CHITUBOX Basic","CHITUBOX Pro","CHITUBOX_Basic","CHITUBOX_Pro"})
                AddExes(list,Path.Combine(root,sub));
        }
        return list;
    }
    static void AddDir(List<string> dirs,string d){if(!string.IsNullOrEmpty(d)&&Directory.Exists(d))dirs.Add(d);}
    static void AddExes(List<string> list,string dir){
        if(string.IsNullOrEmpty(dir))return;
        list.Add(Path.Combine(dir,"CHITUBOX.exe"));
        list.Add(Path.Combine(dir,"CHITUBOX Pro.exe"));
        list.Add(Path.Combine(dir,"CHITUBOX_Basic.exe"));
    }
    static string ResolveLink(string lnk){
        try{
            Type shell=Type.GetTypeFromProgID("WScript.Shell");
            if(shell==null)return null;
            object sh=Activator.CreateInstance(shell);
            object sc=shell.InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,sh,new object[]{lnk});
            return shell.InvokeMember("TargetPath",BindingFlags.GetProperty,null,sc,null) as string;
        }catch{return null;}
    }
}
