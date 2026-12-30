using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class BugLogDialog:Form {
    readonly TextBox preview,note;
    readonly Button send;
    readonly Label status;
    bool sending;
    static string T(string zh,string en){return L10n.English?en:zh;}

    internal static string Report(string engine){
        var report=new StringBuilder();
        string build=Convert.ToString(Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","?"));
        report.AppendLine("JCDtoSTL "+OnlineUpdate.Current.ToString()+" | Windows build "+build+" | CLR "+Environment.Version);
        report.AppendLine("JewelCAD: "+(JewelCadSettings.Valid(engine)?Path.GetFileName(engine):T("未选择或路径失效","Missing or invalid")));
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
        if(!File.Exists(path))return report.AppendLine(T("尚无日志，仅提交自检结果。","No log. Diagnostics only.")).ToString();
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
    internal static string Upload(string text){
        var body=Encoding.UTF8.GetBytes(text);
        if(body.Length>256*1024)throw new InvalidDataException();
        var req=(HttpWebRequest)WebRequest.Create("https://www.d2o.cn/jcd/feedback/buglog");
        req.AllowAutoRedirect=false;req.Method="POST";req.Timeout=20000;req.ReadWriteTimeout=20000;
        req.ContentType="text/plain; charset=utf-8";req.ContentLength=body.Length;
        using(var output=req.GetRequestStream())output.Write(body,0,body.Length);
        using(var response=(HttpWebResponse)req.GetResponse())
        using(var reader=new StreamReader(response.GetResponseStream())){
            string id=reader.ReadLine();
            if(response.StatusCode!=HttpStatusCode.Created||id==null||!Regex.IsMatch(id,@"^\d{8}-[a-f0-9]{12}$"))
                throw new InvalidDataException();
            return id;
        }
    }
    public BugLogDialog(string engine){
        Text=T("提交日志","Send log");ClientSize=new Size(610,510);
        BackColor=Color.White;Font=UI.Detail;StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;
        MainForm.Caption(this,T("已选中  buglog","Selected  buglog"),22,12,560,30,UI.Ink,UI.Heading);
        MainForm.Caption(this,T("仅向 d2o.cn 提交下方文本和问题描述。可删改敏感信息，不上传模型。","Only the text and description below go to d2o.cn. Edit to remove private data."),22,44,570,28,UI.Secondary,UI.Detail);
        preview=MainForm.Put(this,new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,MaxLength=63000,ReadOnly=true,Text=T("正在校验运行库…","Checking files…")},24,79,562,212);
        MainForm.Caption(this,T("问题描述（可选）","Description (optional)"),22,297,560,24,UI.Ink,UI.Detail);
        note=MainForm.Put(this,new TextBox{Multiline=true,MaxLength=1500,ScrollBars=ScrollBars.Vertical},24,325,562,65);
        status=MainForm.Caption(this,"",22,397,560,28,UI.Secondary,UI.Detail);
        CancelButton=MainForm.Btn(this,T("关闭","Close"),334,448,100,delegate{Close();});
        send=MainForm.Btn(this,T("确认上传","Send log"),446,448,140,async delegate{await Submit();},true);
        send.Enabled=false;
        FormClosing+=(s,e)=>{if(sending)e.Cancel=true;};
        Shown+=async delegate{
            try{
                var content=await Task.Run(()=>Report(engine));
                if(IsDisposed)return;
                preview.Text=content;preview.ReadOnly=false;send.Enabled=true;
                status.Text=T("请核对内容，确认后才会发送。","Review before sending.");
            }catch(Exception ex){if(!IsDisposed)status.Text=ex.Message;}
        };
    }
    async Task Submit(){
        string text=preview.Text;
        if(!text.StartsWith("JCDtoSTL ")){status.Text=T("请保留第一行的程序版本。","Keep the version line.");return;}
        if(note.Text.Trim().Length>0)text+="\r\nDescription: "+note.Text.Trim();
        if(MessageBox.Show(this,T("确认将预览文本和问题描述上传给泽弘珠宝？","Send the preview and description to Zehong?"),Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        sending=true;send.Enabled=false;note.ReadOnly=preview.ReadOnly=true;
        status.Text=T("正在上传…","Sending…");
        try{
            var receipt=await Task.Run(()=>Upload(text));
            status.Text=T("已收到，反馈编号 ","Received. Reference ")+receipt;
            status.ForeColor=Color.SeaGreen;
            try {
                var path=Path.Combine(Batch.Home,"反馈回执.txt");
                File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+receipt+Environment.NewLine,Encoding.UTF8);
                MessageBox.Show(this,T("服务器已接收，编号已保存在软件目录的反馈回执.txt。","Server received the report. Receipt saved in the program folder.")+Environment.NewLine+receipt,Text);
            } catch(IOException) {MessageBox.Show(this,status.Text,Text);}
              catch(UnauthorizedAccessException) {MessageBox.Show(this,status.Text,Text);}
        }catch(Exception ex){
            var web=ex as WebException;
            using(var r=web==null?null:web.Response as HttpWebResponse){
                status.Text=r!=null&&(int)r.StatusCode==429?T("提交次数过多，请稍后重试。","Too many requests. Try later."):
                    T("未收到有效回执，请核对收件箱再重试。","No receipt. Verify inbox first.")+(r==null?"":" HTTP "+(int)r.StatusCode);
            }
            send.Enabled=true;note.ReadOnly=preview.ReadOnly=false;
        }finally{sending=false;}
    }
}

