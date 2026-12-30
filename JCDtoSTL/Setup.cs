using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Drawing;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
[assembly:AssemblyTitle("JCDtoSTL 安装程序")]
[assembly:AssemblyCompany("泽弘珠宝")]
[assembly:AssemblyVersion("4.2.5.2")]
[assembly:AssemblyFileVersion("4.2.5.2")]
class Setup:Form{
 TextBox dest=new TextBox();
 Button pick=new Button(),run=new Button();
 Label note=new Label();
 ProgressBar bar=new ProgressBar();
 bool busy;
 static string DefaultDir(){
  foreach(var d in DriveInfo.GetDrives().OrderByDescending(x=>x.Name=="F:\\"))
   if(d.DriveType==DriveType.Fixed&&d.IsReady&&d.Name!="C:\\"&&d.AvailableFreeSpace>400000000)
    return Path.Combine(d.Name,"JCDtoSTL","Apps","4252");
  return "";
 }
 public Setup(){
  Text="泽弘珠宝   |   JCDtoSTL 安装程序";
  Font=new Font("Microsoft YaHei UI",10);BackColor=Color.White;Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
  AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(588,336);StartPosition=FormStartPosition.CenterScreen;
  FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
  var title=new Label{Text="JCD → STL   4.2.5.2",Font=new Font(Font.FontFamily,19,FontStyle.Bold),ForeColor=Color.FromArgb(23,48,76)};
  title.SetBounds(26,22,525,45);
  var sub=new Label{Text="免费版    ·    Encrust 0.12 中文工作台    ·    自动更新"};
  sub.SetBounds(29,76,530,30);
  var path=new Label{Text="安装位置    请选择非 C 盘的空文件夹，路径使用英文和数字。"};
  path.SetBounds(29,123,534,27);
  dest.Text=DefaultDir();dest.SetBounds(32,156,424,32);
  pick.Text="浏览…";pick.SetBounds(465,153,90,32);
  pick.Click+=delegate{using(var f=new FolderBrowserDialog()){f.Description="选择安装位置的上级目录";if(f.ShowDialog(this)==DialogResult.OK)dest.Text=Path.Combine(f.SelectedPath,"JCD4252");}};
  note.Text="首次打开时如有提示，请选择本机的 JewelCAD 程序。";note.SetBounds(29,199,530,42);
  bar.SetBounds(32,242,523,7);
  run.Text="安装";run.BackColor=Color.FromArgb(230,99,27);run.ForeColor=Color.White;run.FlatStyle=FlatStyle.Flat;
  run.SetBounds(390,270,166,44);AcceptButton=run;
  run.Click+=async delegate{
    if(run.Tag!=null){Process.Start(new ProcessStartInfo(Path.Combine((string)run.Tag,"JCDtoSTL.exe")){WorkingDirectory=(string)run.Tag,UseShellExecute=false});Close();return;}
    busy=true;pick.Enabled=dest.Enabled=run.Enabled=false;note.Text="正在安装并校验文件…";
    var folder=dest.Text.Trim();IProgress<int> progress=new Progress<int>(n=>bar.Value=n);
    try{
     await Task.Run(()=>Install(folder,progress));
     run.Tag=folder;run.Text="启动软件";note.Text="安装完成。可在安装目录中双击 JCDtoSTL.exe。";
    }catch(Exception ex){MessageBox.Show(this,ex.Message,"安装未完成");pick.Enabled=dest.Enabled=true;note.Text="请检查安装目录后重试。";}
    finally{busy=false;run.Enabled=true;}
  };
  FormClosing+=delegate(object sender,FormClosingEventArgs e){e.Cancel=busy;};
  Controls.AddRange(new Control[]{title,sub,path,dest,pick,bar,note,run});
 }
 static string Hash(Stream stream){
  using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
 }
 static Stream Res(string n){return Assembly.GetExecutingAssembly().GetManifestResourceStream(n);}
 static void Install(string dir,IProgress<int> progress){
  if(dir.Length<4||dir[1]!=':'||dir[2]!='\\'||dir.Length>85||dir.Any(c=>c>127)||dir.Contains("..")||dir.Contains(":\\\\"))throw new IOException("请选择较短的英文绝对路径。");
  dir=Path.GetFullPath(dir);
  var drive=new DriveInfo(Path.GetPathRoot(dir));
  if(drive.Name.StartsWith("C:",StringComparison.OrdinalIgnoreCase)||drive.DriveType!=DriveType.Fixed)throw new IOException("请使用非 C 盘的本地磁盘。");
  for(var parent=new DirectoryInfo(dir);parent!=null;parent=parent.Parent)
   if(parent.Exists && (parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("请选择实际文件夹，不使用目录联接。");
  if(Directory.Exists(dir)&&Directory.EnumerateFileSystemEntries(dir).Any())throw new IOException("目录已有文件。请选择空目录，旧版和用户数据将保留。");
  var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  using(var sr=new StreamReader(Res("files.sha256"))){
   string line;while((line=sr.ReadLine())!=null)map.Add(line.Substring(65),line.Substring(0,64));
  }
  using(var zip=new ZipArchive(Res("payload.zip"),ZipArchiveMode.Read)){
   if(zip.Entries.Count!=map.Count||drive.AvailableFreeSpace<zip.Entries.Sum(e=>e.Length)+67108864)throw new IOException("请检查安装包和磁盘剩余空间。");
   Directory.CreateDirectory(dir);int count=0;
   foreach(var entry in zip.Entries.OrderBy(e=>e.FullName=="JCDtoSTL.exe"?1:0)){
    string path=Path.GetFullPath(Path.Combine(dir,entry.FullName));
    if(!path.StartsWith(dir.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)||!map.ContainsKey(entry.FullName))throw new InvalidDataException();
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    using(var input=entry.Open())using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
    using(var file=File.OpenRead(path))if(Hash(file)!=map[entry.FullName])throw new InvalidDataException("安装文件校验失败 "+entry.FullName);
    map.Remove(entry.FullName);
    if(progress!=null)progress.Report(++count*100/zip.Entries.Count);
   }
  }
 }
 [STAThread]static int Main(string[] args){
  if(args.Length==2&&args[0]=="--install"){try{Install(args[1],null);return 0;}catch{return 1;}}
  Application.EnableVisualStyles();Application.Run(new Setup());return 0;
 }
}


