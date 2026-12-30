using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class JewelCadSettings {
    static readonly string Setting=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "JCDtoSTL","jewelcad.txt");

    internal static bool Valid(string path){
        try{
            if(!File.Exists(path)||!Path.IsPathRooted(path)||!String.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase))return false;
            var info=FileVersionInfo.GetVersionInfo(path);
            // Some 5.19a launchers ship without version metadata.
            if(!String.Equals(info.ProductName,"JewelCAD",StringComparison.OrdinalIgnoreCase)
                &&!String.Equals(info.OriginalFilename,"JewelCAD.exe",StringComparison.OrdinalIgnoreCase)
                &&!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(path),
                    @"^jewelcad(?:[ _.-]*v?\d[\w .()-]*)?$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return false;
            using(var file=new BinaryReader(File.OpenRead(path))){
                if(file.ReadUInt16()!=0x5a4d)return false;
                file.BaseStream.Position=0x3c;
                file.BaseStream.Position=file.ReadUInt32();
                if(file.ReadUInt32()!=0x4550)return false;
                file.BaseStream.Seek(18,SeekOrigin.Current);
                return (file.ReadUInt16()&0x2002)==2;
            }
        }catch(Exception){return false;}
    }
    internal static string Load(){
        try{
            string path=File.ReadAllText(Setting).Trim();
            if(Valid(path))return path;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return "";
    }
    internal static void Save(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(Setting));
        File.WriteAllText(Setting,path);
    }
    internal static string Choose(IWin32Window owner,string current){
        bool en=L10n.English;
        using(var dlg=new OpenFileDialog{
            Title=String.IsNullOrEmpty(current)?(en?"Select your JewelCAD executable to continue (Cancel exits)":"请选择本机 JewelCAD 启动程序（取消将退出软件）")
                :(en?"Select JewelCAD":"选择 JewelCAD 启动程序"),
            Filter="JewelCAD (*.exe)|*.exe",FileName=current,CheckFileExists=true,RestoreDirectory=true
        }){
            while(dlg.ShowDialog(owner)==DialogResult.OK){
                if(!Valid(dlg.FileName)){
                    MessageBox.Show(owner,en?"Select JewelCAD.exe or a JewelCAD launcher such as jewelcad5.19a.exe.":
                        "请选择已安装的 JewelCAD.exe 或 jewelcad5.19a.exe 等 JewelCAD 启动程序。","JewelCAD");
                    continue;
                }
                try{Save(dlg.FileName);return dlg.FileName;}
                catch(Exception e){MessageBox.Show(owner,(en?"Cannot save the path. ":"无法保存路径。")+e.Message,"JewelCAD");}
            }
            return null;
        }
    }
}
