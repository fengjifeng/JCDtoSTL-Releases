using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

internal static class Program {
    [STAThread]
    static int Main(string[] args){
        if(args.Length==2&&args[0]=="--apply-update")return OnlineUpdate.Apply(args[1]);
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
        var temp=Path.Combine(Batch.Home,"草稿");
        Directory.CreateDirectory(temp);
        Environment.SetEnvironmentVariable("TEMP",temp);
        Environment.SetEnvironmentVariable("TMP",temp);
        var b=new Batch();
        bool cli=args.Contains("--batch");
        bool prewarm=args.Contains("--prewarm");
        cli=cli||prewarm;
        b.Exe=JewelCadSettings.Load();
        b.IncludeStl=!cli;
        try{
            for(int i=0;i<args.Length;i++){
                switch(args[i]){
                    case "--batch":break;
                    case "--prewarm":break;
                    case "--out":b.Out=Path.GetFullPath(args[++i]);break;
                    case "--exe":
                        string pathArg=Path.GetFullPath(args[++i]);
                        if(cli)b.Exe=pathArg;
                        break;
                    case "--verify":b.Repeat=true;break;
                    case "--raw":if(cli)b.RingMode=0;break;
                    case "--csg":if(cli)b.RingMode=3;break;
                    case "--ring":if(cli)b.RingMode=2;break;
                    case "--list":foreach(string path in File.ReadLines(args[++i]))if(path.Trim().Length>0)b.Add(path.Trim());break;
                    default:b.Add(args[i]);break;
                }
            }
            if(cli&&!File.Exists(b.Exe))throw new IOException("请先打开主程序选择 JewelCAD，或使用 --exe 指定路径。");
            if(prewarm){
                int mode=b.RingMode;bool rep=b.Repeat;string exe=b.Exe;
                var log=new System.Text.StringBuilder();
                foreach(var it in b.Items){
                    string fp=Cache.Fingerprint(it.Source);
                    var sw=System.Diagnostics.Stopwatch.StartNew();
                    var hit=Cache.Load(fp,mode,rep,exe);
                    if(hit!=null){
                        sw.Stop();
                        log.AppendLine(string.Format("缓存  {0}  {1:N1}s  面{2}  状态{3}",
                            Path.GetFileName(it.Source),sw.Elapsed.TotalSeconds,hit.Item.Faces,hit.Item.Status));
                        continue;
                    }
                    it.Dest=Path.Combine(Batch.Scratch(),Guid.NewGuid().ToString("N")+".preview");
                    string previewDir=Path.GetDirectoryName(it.Dest);
                    try{
                        b.ConvertOne(it,CancellationToken.None,delegate{},true);
                        var review=new Review(it);
                        review.Check=Inspection.Analyze(System.IO.File.ReadAllBytes(it.Dest),CancellationToken.None);
                        sw.Stop();double first=sw.Elapsed.TotalSeconds;
                        Cache.Save(it,review.Check,fp,mode,rep,exe);
                        var back=Cache.Load(fp,mode,rep,exe);
                        bool ok=back!=null && back.Item.Hash==it.Hash && back.Item.Faces==it.Faces && back.Bytes.Length==84+50L*it.Faces;
                        log.AppendLine(string.Format("首算  {0}  {1:N1}s  面{2}  状态{3}  缓存校验{4}",
                            Path.GetFileName(it.Source),first,it.Faces,it.Status,ok?"一致":"失败"));
                        review.Discard();
                    }catch(Exception ex){
                        sw.Stop();
                        log.AppendLine(string.Format("失败  {0}  {1:N1}s  {2}",
                            Path.GetFileName(it.Source),sw.Elapsed.TotalSeconds,ex.Message));
                        Batch.DeleteFile(it.Dest);
                    }finally{
                        Recycle.Directory(previewDir);
                    }
                }
                string report=Path.Combine(Batch.Home,"预热记录.log");
                File.AppendAllText(report,DateTime.Now+"  预热 "+b.Items.Count+" 件"+Environment.NewLine+log.ToString()+Environment.NewLine);
                return b.Items.Any(x=>x.Status=="失败")?1:0;
            }
            if(cli){
                b.Run(CancellationToken.None);
                return b.Items.Any(x=>x.Status=="失败")?1:0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            QrHover.Install();
            Application.Run(new MainForm(b));
            return 0;
        }catch(Exception ex){
            Batch.Diag("Startup failed: "+ex);
            if(!cli)MessageBox.Show(ex.Message,"JCD 转 STL");
            return 2;
        }
    }
}


