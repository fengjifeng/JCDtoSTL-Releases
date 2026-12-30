using System;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class BugLogDialog:Form {
    readonly TextBox preview,note;
    readonly Button send;
    readonly Label status;
    readonly TextBox steps;
    static string T(string zh,string en){return L10n.English?en:zh;}

    internal static string Report(string engine){
        var report=new StringBuilder();
        string build=Convert.ToString(Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","?"));
        report.AppendLine("JCDtoSTL "+OnlineUpdate.Current.ToString()+" | Windows build "+build+" | CLR "+Environment.Version);
        report.AppendLine("JewelCAD: "+(JewelCadSettings.Valid(engine)?"configured":T("未选择或路径失效","Missing or invalid")));
        var errors=new StringBuilder();int count=0,bad=0;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("runtime.sha256"))
        using(var reader=new StreamReader(stream)){
            string row;
            while((row=reader.ReadLine())!=null){
                string name=row.Substring(65),file=Path.Combine(Batch.Home,name);
                count++;
                string issue="";
                try{
                    if(!File.Exists(file))issue=T("缺失","Missing");
                    else if(Batch.Digest(file)!=row.Substring(0,64))issue=T("内容不一致","Modified");
                }catch(IOException){issue=T("无法读取","Unreadable");}
                catch(UnauthorizedAccessException){issue=T("没有权限","Access denied");}
                if(issue!=""&&++bad<=20)errors.AppendLine(issue+"  "+name);
            }
        }
        report.AppendLine(T("运行库和 Encrust 文件校验","Runtime and Encrust integrity")+"  "+(count-bad)+"/"+count);
        if(bad>0)report.AppendLine(T("请核对完整安装包，异常文件最多显示 20 项。","Check the full package. First 20 issues shown.")).Append(errors);
        string path=Batch.DiagPath;
        if(!File.Exists(path))path=Path.Combine(Batch.Home,"布尔诊断日志.log");
        if(!File.Exists(path))return report.AppendLine(T("尚无日志，仅显示自检结果。","No log. Diagnostics only.")).ToString();
        try{
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long start=Math.Max(0,file.Length-49152);file.Position=start;
                using(var reader=new StreamReader(file,Encoding.UTF8)){
                    if(start>0)reader.ReadLine();
                    string line;
                    report.AppendLine("---- buglog ----");
                    while(report.Length<62000&&(line=reader.ReadLine())!=null){
                        if(line.Contains("导出记录")||line.Contains("转换记录")||line.Contains("源文件:")||line.Contains("日志:"))continue;
                        line=Regex.Replace(line,@"(?:[a-zA-Z]:[\\/]|\\\\|//).*","[path]");
                        line=Regex.Replace(line,@"(?i)beta\d+:[a-f0-9]{32}","[code]");
                        line=Regex.Replace(line,@"(?i)\[[^\]]+\.(?:jcd|stl)\]","[model]");
                        if(line.Contains("=========="))line="==========";
                        report.AppendLine(line);
                    }
                }
            }
        }catch(IOException){report.AppendLine(T("日志读取失败","Unable to read log"));}
        return report.ToString();
    }
    const string Issues="https://github.com/fengjifeng/JCDtoSTL-Releases/issues";
    internal static string Clean(string text){
        text=Regex.Replace(text,@"(?im)(?:[a-z]:[\\/]|\\\\|/Users/|/home/)[^\r\n]*","[path]");
        text=Regex.Replace(text,@"(?i)[^\r\n]*\.(jcd|stl|3mf)\b","[model]");
        text=Regex.Replace(text,@"(?i)\b(?:gh[pousr]_|github_pat_)[\w]+|[\w.+-]+@[\w.-]+\.\w+|\b(?:\d{1,3}\.){3}\d{1,3}\b","[private]");
        return text;
    }
    internal static string Draft(string description,string reproduce){
        return "JCDtoSTL "+OnlineUpdate.Current+" | Windows build "+Convert.ToString(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","?"))+
            "\r\n\r\n"+T("实际与预期结果","Actual and expected results")+"\r\n"+Clean(description.Trim())+
            "\r\n\r\n"+T("复现步骤","Steps to reproduce")+"\r\n"+Clean(reproduce.Trim());
    }
    internal static string Link(string body){
        return Issues+"/new?title="+Uri.EscapeDataString("[Bug] JCDtoSTL "+OnlineUpdate.Current+" - ")+
            "&body="+Uri.EscapeDataString(body);
    }
    void Open(string url){
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
            status.Text=T("已打开 GitHub，请在网页上确认。","Review and submit on GitHub.");}
        catch(Exception){status.Text=T("无法打开浏览器，请在 GitHub 搜索 fengjifeng/JCDtoSTL-Releases。","Open fengjifeng/JCDtoSTL-Releases on GitHub.");}
    }
    void Submit(){
        if(string.IsNullOrWhiteSpace(note.Text)){note.Focus();status.Text=T("请填写问题描述。","Describe the problem first.");return;}
        string body=Draft(note.Text,steps.Text),url=Link(body);
        bool copy=url.Length>1800;
        string prompt=copy?T("内容较长，将复制到剪贴板，请在 GitHub 粘贴并确认发布。","Long report. Copy to clipboard and paste on GitHub?"):
            T("下列内容将通过网址传给 GitHub，可能保存在浏览器历史中。请在网页确认发布。","Send the following draft to GitHub in the URL? It may appear in browser history. Review before posting.");
        using(var f=new Form{Text="GitHub Issues",ClientSize=new Size(570,390),StartPosition=FormStartPosition.CenterParent,Font=UI.Detail}){
            f.Controls.Add(new Label{Text=prompt,Bounds=new Rectangle(15,12,540,62)});
            f.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Text=body,Bounds=new Rectangle(15,76,540,248)});
            f.Controls.Add(new Button{Text=T("返回修改","Back"),DialogResult=DialogResult.Cancel,Bounds=new Rectangle(260,336,120,38)});
            f.Controls.Add(new Button{Text=T("继续到 GitHub","Open GitHub"),DialogResult=DialogResult.OK,Bounds=new Rectangle(390,336,165,38)});
            if(f.ShowDialog(this)!=DialogResult.OK)return;
        }
        if(copy)try{Clipboard.SetText(body);url=Link("");}catch(Exception){status.Text=T("复制失败，请缩短内容。","Clipboard unavailable. Shorten the report.");return;}
        Open(url);
    }
    public BugLogDialog(string engine){
        Text=T("提交 Bug","Report bug");ClientSize=new Size(610,536);
        BackColor=Color.White;Font=UI.Detail;StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;
        MainForm.Caption(this,"GitHub Issues",22,10,560,30,UI.Ink,UI.Heading);
        MainForm.Caption(this,T("问题公开可见。请勿填写客户信息或上传模型。诊断日志仅在本机显示。","Issues are public. Omit private details and models. Logs stay local."),22,42,570,30,UI.Secondary,UI.Detail);
        MainForm.Caption(this,T("问题描述和预期结果","Actual and expected results"),22,76,560,24,UI.Ink,UI.Detail);
        note=MainForm.Put(this,new TextBox{Multiline=true,MaxLength=3000,ScrollBars=ScrollBars.Vertical},24,102,562,78);
        MainForm.Caption(this,T("复现步骤","Steps to reproduce"),22,187,560,24,UI.Ink,UI.Detail);
        steps=MainForm.Put(this,new TextBox{Multiline=true,MaxLength=3000,ScrollBars=ScrollBars.Vertical},24,214,562,65);
        MainForm.Caption(this,T("本机诊断（不自动提交，可编辑后复制）","Local diagnostics (edit before copying, never sent automatically)"),22,286,570,28,UI.Ink,UI.Detail);
        preview=MainForm.Put(this,new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,Text=T("正在校验…","Checking…")},24,316,562,101);
        status=MainForm.Caption(this,"",22,426,570,30,UI.Secondary,UI.Detail);
        MainForm.Btn(this,T("历史问题","Issues"),20,465,119,delegate{Open(Issues);});
        var clip=MainForm.Btn(this,T("复制诊断","Copy log"),145,465,119,delegate{
            try{Clipboard.SetText(Clean(preview.Text));status.Text=T("已复制，请再次核对隐私信息。","Copied. Check for private details.");}
            catch(Exception){status.Text=T("复制失败。","Copy failed.");}});
        clip.Enabled=false;
        MainForm.Btn(this,T("关闭","Close"),274,465,100,delegate{Close();});
        send=MainForm.Btn(this,T("预览并提交","Review issue"),386,465,200,delegate{Submit();},true);
        Shown+=async delegate{
            try{var result=await Task.Run(()=>Clean(Report(engine)));if(!IsDisposed){preview.Text=result;clip.Enabled=true;}}
            catch(Exception){if(!IsDisposed)preview.Text=T("无法读取诊断。","Diagnostics unavailable.");}
        };
    }
}
