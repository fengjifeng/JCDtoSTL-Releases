using System;
using System.Drawing;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class UpdateDialog:Form {
    readonly TextBox details;
    readonly Button action;
    readonly Func<bool> idle;
    OnlineUpdate.Release release;
    bool working;
    public string Helper;
    static string T(string zh,string en){return L10n.English?en:zh;}
    public UpdateDialog(Func<bool> canRestart){
        idle=canRestart;
        Text=T("在线更新","Software update");
        ClientSize=new Size(486,342);Font=UI.Detail;BackColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;
        StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        MainForm.Caption(this,"JCD → STL    "+OnlineUpdate.Current.ToString(),24,14,430,34,UI.Ink,UI.Heading);
        details=MainForm.Put(this,new TextBox{Multiline=true,ReadOnly=true,BackColor=UI.Slate,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical},24,70,438,182);
        CancelButton=MainForm.Btn(this,T("关闭","Close"),210,278,92,delegate{Close();});
        action=MainForm.Btn(this,T("检查更新","Check now"),312,278,150,async delegate{await Run();},true);
        AcceptButton=action;
        FormClosing+=(s,e)=>{if(working)e.Cancel=true;};
        Shown+=async delegate{await Run();};
    }
    async Task Run(){
        if(working)return;
        working=true;action.Enabled=false;
        try{
            if(release==null){
                details.Text=T("正在检查版本…","Checking…");
                var found=await Task.Run(()=>OnlineUpdate.Check());
                if(found.Version<=OnlineUpdate.Current){
                    details.Text=T("已是最新版本。","You are up to date.");return;
                }
                release=found;
                details.Text=T("发现新版本 ","New version ")+found.Version.ToString()+"    "+((found.Size+1023)/1024)+" KB\r\n\r\n"+found.Notes;
                action.Text=T("更新并重启","Update & restart");return;
            }
            if(!idle()){details.Text=T("请等待当前任务完成后再更新。","Wait for the current task to finish.");return;}
            if(MessageBox.Show(this,T("将关闭当前预览并重启，请先保存需要的结果。继续吗？","Close previews and restart? Save your results first."),Text,MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            details.Text=T("正在下载并校验主程序…","Downloading and verifying…");
            Helper=await Task.Run(()=>OnlineUpdate.Stage(release));
            working=false;DialogResult=DialogResult.OK;
        }catch(WebException ex){
            using(var response=ex.Response as HttpWebResponse){
                details.Text=
                    T("无法连接更新服务，请稍后重试。","Update service unavailable. Try again later.");
            }
        }catch(Exception ex){
            details.Text=T("更新未完成，原程序未改动。","Update stopped. No changes made.")+"\r\n"+ex.Message;
        }finally{working=false;action.Enabled=true;}
    }
}

