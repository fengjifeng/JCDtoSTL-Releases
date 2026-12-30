using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

internal static class OnlineUpdate {
    const string Endpoint="https://github.com/fengjifeng/JCDtoSTL-Releases/releases/latest/download/";
    const string PublicKey="<RSAKeyValue><Modulus>5cBOdgKvA6EEg5ygchjUuHJP9WSXCDH4TBueLrmQCDpX/RYvbuM6WcsTLwVE8mfrNpo5pMo/W4Ngy1bNBDx28A7lirBZrAdmO4yRcx0r9P6PKnPvlJ/wXJh/sE0tkL5t7hpbs7FSYCsLWU3nEWUlUHyrgCsgh06bLX39SoDG3OkoXu1yWclDLQKLHsOH4rsE9y/kFBGWNXpihgYpwK3VBZiAqwEk5KU8CO4RQgqww1XWQCdNssf97vVOfNjTTcQXtEUZ29jqmkGc6ij1CjceZut8TFRIwI8r/BfP4WNrOXxF0g24fEIB/g2rOG4LZWVYmdGkVJnfbdc/E2rWWRgYLe35ePn8guR2KD+gttDAuUE1tUE6g7+N4kwm0Kx6zKwxzLssDQwDnsjyDw5avGMunTjcM3MN5mQe7TcTLuD0FOXLEPl1OJWqKaMLRGgOMh3bc2oTIR9S/jujOzx/SI/oZqrPhVKz88KJF0rLHYXpO9fFLs6+L1noU63MRAA1QaOl</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
    static readonly string Home=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Store=Path.Combine(Home,".updates");
    public static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
    internal sealed class Release {
        public Version Version;
        public int Size;
        public string Hash,Notes;
        public byte[] Manifest;
    }
    static byte[] Download(string file,int limit){
        var url=new Uri(Endpoint+file);
        for(int hop=0;hop<5;hop++){
        if(url.Scheme!="https" || !url.IsDefaultPort || url.UserInfo!="" ||
            (url.Host!="github.com" && url.Host!="release-assets.githubusercontent.com" &&
             url.Host!="objects.githubusercontent.com" && url.Host!="github-releases.githubusercontent.com"))
            throw new InvalidDataException("更新地址不受信任。");
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.UserAgent="JCDtoSTL/"+Current;
        req.AllowAutoRedirect=false;
        req.Timeout=15000;req.ReadWriteTimeout=20000;
        req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        using(var response=(HttpWebResponse)req.GetResponse()){
            int code=(int)response.StatusCode;
            if(code==301||code==302||code==303||code==307||code==308){
                string location=response.Headers["Location"];
                if(string.IsNullOrEmpty(location))throw new InvalidDataException();
                url=new Uri(url,location);
                continue;
            }
            if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>limit)throw new InvalidDataException();
            using(var input=response.GetResponseStream())
            using(var data=new MemoryStream()){
                byte[] buf=new byte[16384];int n;
                while((n=input.Read(buf,0,buf.Length))>0){
                    if(data.Length+n>limit)throw new InvalidDataException();
                    data.Write(buf,0,n);
                }
                return data.ToArray();
            }
        }
    }
        throw new InvalidDataException("GitHub 更新重定向次数过多。");
    }
    internal static Release Verify(byte[] manifest){
        string[] lines=Encoding.ASCII.GetString(manifest).Trim().Split('.');
        if(lines.Length!=2)throw new InvalidDataException();
        var body=Convert.FromBase64String(lines[0]);
        using(var rsa=new RSACryptoServiceProvider(new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
            rsa.FromXmlString(PublicKey);
            if(!rsa.VerifyData(body,"SHA256",Convert.FromBase64String(lines[1])))throw new InvalidDataException();
        }
        var fields=Encoding.UTF8.GetString(body).Split(new[]{'\n'},5);
        if(fields.Length!=5||fields[0]!="JCD-x64-main-v1")throw new InvalidDataException();
        var rel=new Release{Version=Version.Parse(fields[1]),Size=int.Parse(fields[2]),Hash=fields[3],Notes=fields[4],Manifest=manifest};
        if(rel.Size<1||rel.Size>16777216||rel.Version.Revision<0||rel.Hash.Length!=64)throw new InvalidDataException();
        return rel;
    }
    internal static Release Check(){return Verify(Download("latest.txt",16384));}
    static void Validate(Release rel,byte[] data){
        using(var sha=SHA256.Create()){
            if(data.Length!=rel.Size||BitConverter.ToString(sha.ComputeHash(data)).Replace("-","")!=rel.Hash)
                throw new InvalidDataException();
        }
    }
    static string Failure(Release rel){
        return Path.Combine(Store,"failed-"+rel.Version+".txt");
    }
    internal static bool FailedBefore(Release rel){
        return File.Exists(Failure(rel)) && File.ReadAllText(Failure(rel))==rel.Hash;
    }
    internal static string Stage(Release rel){
        if(rel.Version<=Current)throw new InvalidOperationException();
        var data=Download("JCDtoSTL-"+rel.Version+".bin",rel.Size);
        Validate(rel,data);
        if(File.Exists(Path.Combine(Home,"tools","encrust",EncrustBridge.Version,"encrust-gui.exe"))
           && Array.IndexOf(Assembly.ReflectionOnlyLoad(data).GetManifestResourceNames(),"JCD.Encrust.zh."+EncrustBridge.Version)<0)
            throw new InvalidOperationException("该更新未声明兼容内置中文工作台，已保留当前版本。请使用完整中文版升级包。");
        string dir=Path.Combine(Store,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string helper=Path.Combine(dir,"update.exe");
        File.WriteAllBytes(Path.Combine(dir,"release.txt"),rel.Manifest);
        File.WriteAllBytes(helper,data);
        if(AssemblyName.GetAssemblyName(helper).Version!=rel.Version)throw new InvalidDataException();
        return helper;
    }
    internal static void Begin(string helper){
        Process.Start(new ProcessStartInfo(helper,"--apply-update "+Process.GetCurrentProcess().Id){
            UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(helper)}).Dispose();
    }
    internal static int Apply(string pid){
        try{
            var dir=new DirectoryInfo(Home.TrimEnd(Path.DirectorySeparatorChar));
            if(dir.Name.Length!=32||dir.Parent.Name!=".updates")throw new InvalidDataException();
            string target=Path.Combine(dir.Parent.Parent.FullName,"JCDtoSTL.exe");
            var rel=Verify(File.ReadAllBytes(Path.Combine(Home,"release.txt")));
            var data=File.ReadAllBytes(Application.ExecutablePath);
            Validate(rel,data);
            if(rel.Version!=Current)throw new InvalidDataException();
            int id=int.Parse(pid);
            Process owner=null;
            try{owner=Process.GetProcessById(id);}catch(ArgumentException){}
            if(owner!=null)using(owner){
                if(!owner.WaitForExit(45000))throw new TimeoutException();
            }
            if(AssemblyName.GetAssemblyName(target).Version>=Current)throw new InvalidOperationException();
            string next=Path.Combine(Home,"next.bin"),backup=Path.Combine(Home,"previous.exe");
            File.WriteAllBytes(next,data);
            Validate(rel,File.ReadAllBytes(next));
            File.Replace(next,target,backup);
            try{
                using(var child=Process.Start(new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target)})){
                    if(child.WaitForExit(5000)&&child.ExitCode!=0)throw new IOException("新版启动失败，已尝试恢复上一版本。");
                }
            }catch{
                File.Replace(backup,target,Path.Combine(Home,"failed.exe"));
                File.WriteAllText(Path.Combine(dir.Parent.FullName,"failed-"+rel.Version+".txt"),rel.Hash);
                Process.Start(new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target)}).Dispose();
                return 1;

            }
            return 0;
        }catch(Exception ex){
            MessageBox.Show("更新未完成，请重新打开主程序。\n"+ex.Message,"JCD → STL");
            return 1;
        }
    }
}

