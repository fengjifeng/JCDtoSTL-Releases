using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;

// Recent-conversion thumbnails. Stored in .preview_cache/thumbs as a small PNG plus
// a plain-text sidecar, so the picture wall survives a normal cache clear (which
// only removes the huge cached .stl/.txt files in the cache root).
internal static class History {
    const int Max=24;
    const string Version="v1";

    internal sealed class Shot {
        public string Key,Name,Source,Time,Status,Faces,Png,Meta,Export;
    }

    static string Root {
        get {
            string d=Path.Combine(Batch.Home,".preview_cache","thumbs");
            Directory.CreateDirectory(d);
            return d;
        }
    }
    static string Key(string source){
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(source??""))).Replace("-","").Substring(0,24);
    }
    static string PngPath(string key){return Path.Combine(Root,key+".png");}
    static string MetaPath(string key){return Path.Combine(Root,key+".txt");}
    static string Encode(string s){return Convert.ToBase64String(Encoding.UTF8.GetBytes(s??""));}
    static string Decode(string s){try{return Encoding.UTF8.GetString(Convert.FromBase64String(s));}catch{return "";}}

    // Scale the rendered frame into a small dark tile, keeping the aspect ratio.
    static Bitmap Thumb(Image source,int w,int h){
        var bmp=new Bitmap(w,h,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(bmp)){
            g.Clear(UI.Stage);
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.SmoothingMode=SmoothingMode.HighQuality;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            double r=Math.Min((double)w/source.Width,(double)h/source.Height);
            int tw=Math.Max(1,(int)Math.Round(source.Width*r)),th=Math.Max(1,(int)Math.Round(source.Height*r));
            g.DrawImage(source,new Rectangle((w-tw)/2,(h-th)/2,tw,th));
        }
        return bmp;
    }

    public static void Save(Image frame,Item it){
        if(frame==null||it==null||string.IsNullOrEmpty(it.Source))return;
        try{
            string key=Key(it.Source),png=PngPath(key),meta=MetaPath(key);
            string tmpPng=png+"."+Guid.NewGuid().ToString("N")+".part";
            using(var thumb=Thumb(frame,176,116))thumb.Save(tmpPng,ImageFormat.Png);
            var sb=new StringBuilder();
            sb.AppendLine(Version);
            sb.AppendLine("NAME "+Encode(Path.GetFileName(it.Source)));
            sb.AppendLine("SOURCE "+Encode(it.Source));
            sb.AppendLine("TIME "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("FACES "+(it.Faces==0?"":it.Faces.ToString("N0")));
            sb.AppendLine("STATUS "+Encode(it.Status??""));
            string tmpMeta=meta+"."+Guid.NewGuid().ToString("N")+".part";
            File.WriteAllText(tmpMeta,sb.ToString(),Encoding.UTF8);
            if(File.Exists(png))Batch.DeleteFile(png);
            if(File.Exists(meta))Batch.DeleteFile(meta);
            File.Move(tmpPng,png);
            File.Move(tmpMeta,meta);
            Trim();
        }catch{
            // Thumbnails are decorative; never let them break a conversion.
        }
    }

    static Dictionary<string,string> Fields(string[] lines){
        var d=new Dictionary<string,string>();
        for(int i=1;i<lines.Length;i++){
            int p=lines[i].IndexOf(' ');
            if(p>0)d[lines[i].Substring(0,p)]=lines[i].Substring(p+1);
        }
        return d;
    }
    static Shot Read(FileInfo f){
        if(!f.Name.EndsWith(".txt",StringComparison.OrdinalIgnoreCase))return null;
        try{
            string[] lines=File.ReadAllLines(f.FullName,Encoding.UTF8);
            if(lines.Length==0||lines[0]!=Version)return null;
            var d=Fields(lines);
            string key=Path.GetFileNameWithoutExtension(f.Name);
            string png=PngPath(key);
            if(!File.Exists(png))return null;
            return new Shot{Key=key,Png=png,Meta=f.FullName,
                Name=Decode(d.ContainsKey("NAME")?d["NAME"]:""),
                Source=Decode(d.ContainsKey("SOURCE")?d["SOURCE"]:""),
                Time=d.ContainsKey("TIME")?d["TIME"]:"",
                Faces=d.ContainsKey("FACES")?d["FACES"]:"",
                Status=Decode(d.ContainsKey("STATUS")?d["STATUS"]:""),
                Export=Decode(d.ContainsKey("EXPORT")?d["EXPORT"]:"")};
        }catch{return null;}
    }

    public static List<Shot> Recent(){
        try{
            return new DirectoryInfo(Root).GetFiles("*.txt")
                .Select(Read).Where(s=>s!=null)
                .OrderByDescending(s=>s.Time,StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(s=>File.GetLastWriteTimeUtc(s.Png))
                .Take(Max).ToList();
        }catch{return new List<Shot>();}
    }

    static void Trim(){
        try{
            var all=new DirectoryInfo(Root).GetFiles("*.txt")
                .Select(Read).Where(s=>s!=null)
                .OrderByDescending(s=>s.Time,StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(s=>File.GetLastWriteTimeUtc(s.Png)).ToList();
            foreach(var s in all.Skip(Max)){Batch.DeleteFile(s.Png);Batch.DeleteFile(s.Meta);}
        }catch{}
    }

    // 导出成功后记下成品 STL 的完整路径，缩略图点击时直接定位它（而不是 JCD 源文件）。
    public static void SetExport(string source,string export){
        if(string.IsNullOrEmpty(source)||string.IsNullOrEmpty(export))return;
        try{
            string meta=MetaPath(Key(source));
            if(!File.Exists(meta))return;
            var lines=new List<string>(File.ReadAllLines(meta,Encoding.UTF8));
            int hit=lines.FindIndex(l=>l.StartsWith("EXPORT ",StringComparison.Ordinal));
            string line="EXPORT "+Encode(export);
            if(hit>=0)lines[hit]=line;else lines.Add(line);
            string tmp=meta+"."+Guid.NewGuid().ToString("N")+".part";
            File.WriteAllText(tmp,string.Join("\r\n",lines)+"\r\n",Encoding.UTF8);
            Batch.DeleteFile(meta);
            File.Move(tmp,meta);
        }catch{
            // Thumbnail metadata is decorative; never let it break an export.
        }
    }

    public static void Clear(){
        try{foreach(var f in new DirectoryInfo(Root).GetFiles())Batch.DeleteFile(f.FullName);}catch{}
    }

    // Removes the thumbnail records whose exported STL is in `exports`. Used when the user
    // clears exported STLs, so a record that can no longer be read back does not linger.
    public static int RemoveExported(ISet<string> exports){
        int removed=0;
        if(exports==null||exports.Count==0)return removed;
        try{
            foreach(var s in Recent()){
                if(!string.IsNullOrEmpty(s.Export)&&exports.Contains(s.Export)){
                    Batch.DeleteFile(s.Png);Batch.DeleteFile(s.Meta);removed++;
                }
            }
        }catch{}
        return removed;
    }

    // Load without locking the file, so the wall can be refreshed while saving.
    public static Image LoadImage(Shot s){
        try{return new Bitmap(new MemoryStream(File.ReadAllBytes(s.Png)));}catch{return null;}
    }
}
