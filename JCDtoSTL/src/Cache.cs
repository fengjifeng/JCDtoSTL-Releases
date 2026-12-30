using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// Persistent preview cache. Keyed by source fingerprint + conversion settings,
// so reopening an unchanged model skips JewelCAD export, boolean calc and the
// expensive edge inspection and shows the mesh in a fraction of a second.
internal static class Cache {
    const string Version="v13-general";
    static string Root {
        get {
            string dir=Path.Combine(Batch.Home,".preview_cache");
            Directory.CreateDirectory(dir);
            // 点开头的目录名在 Windows 上不会自动隐藏，必须显式设 Hidden。
            // 缓存是内部数据（网格 + 索引 txt + 缩略图），不该摆在用户眼前。
            try{
                var di=new DirectoryInfo(dir);
                if((di.Attributes&FileAttributes.Hidden)==0)di.Attributes|=FileAttributes.Hidden;
            }catch{}
            return dir;
        }
    }
    internal sealed class Entry {
        public Item Item;
        public Inspection Check;
        public byte[] Bytes;
    }
    static string Key(string sourceHash,int mode,bool repeat,string engine){
        using(var sha=SHA256.Create()){
            string seed=Version+"|"+sourceHash+"|"+mode+"|"+(repeat?"1":"0")+"|"+(engine??"");
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(seed))).Replace("-","").Substring(0,32);
        }
    }
    public static string Fingerprint(string path){
        using(var sha=SHA256.Create())using(var f=File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(f)).Replace("-","");
    }
    static string MetaPath(string key){return Path.Combine(Root,key+".txt");}
    static string StlPath(string key){return Path.Combine(Root,key+".stl");}

    public static Entry Load(string sourceHash,int mode,bool repeat,string engine){
        string key=Key(sourceHash,mode,repeat,engine),meta=MetaPath(key),stl=StlPath(key);
        if(!File.Exists(meta)||!File.Exists(stl))return null;
        try{
            string[] lines=File.ReadAllLines(meta);
            if(lines.Length==0||lines[0]!=Version)return null;
            var fields=new System.Collections.Generic.Dictionary<string,string>();
            for(int i=1;i<lines.Length;i++){
                int p=lines[i].IndexOf(' ');
                if(p<0)continue;
                fields[lines[i].Substring(0,p)]=lines[i].Substring(p+1);
            }
            string hash=fields["HASH"];
            byte[] bytes=File.ReadAllBytes(stl);
            using(var sha=SHA256.Create()){
                string actual=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
                if(actual!=hash)return null;
            }
            var it=new Item{
                Source=fields["SOURCE"],Relative=fields["REL"],Dest=stl,Status=fields["STATUS"],
                Note=Decode(fields["NOTE"]),Hash=hash,SourceHash=sourceHash,RawHash=fields["RAWHASH"],
                Faces=uint.Parse(fields["FACES"]),Flat=uint.Parse(fields["FLAT"]),
                Min=Vec(fields["MIN"]),Max=Vec(fields["MAX"])
            };
            var check=new Inspection{Checked=fields["CHECK"].StartsWith("1")};
            var parts=fields["CHECK"].Split(' ');
            if(parts.Length==4){
                check.Open=int.Parse(parts[1]);check.Multiple=int.Parse(parts[2]);check.Winding=int.Parse(parts[3]);
            }
            string marks=fields.ContainsKey("MARKS")?fields["MARKS"]:"";
            check.Marks=marks.Length==0?new int[0]:Array.ConvertAll(marks.Split(','),int.Parse);
            return new Entry{Item=it,Check=check,Bytes=bytes};
        }catch{return null;}
    }
    public static void Save(Item it,Inspection check,string sourceHash,int mode,bool repeat,string engine){
        if(it==null||check==null||!it.Done||it.Status=="部分布尔"||sourceHash!=it.SourceHash)return;
        string key=Key(sourceHash,mode,repeat,engine),meta=MetaPath(key),stl=StlPath(key);
        string tmpStl=null,tmpMeta=null;
        try{
            tmpStl=stl+"."+Guid.NewGuid().ToString("N")+".part";
            File.Copy(it.Dest,tmpStl,true);
            if(Fingerprint(tmpStl)!=it.Hash)return;
            var sb=new StringBuilder();
            sb.AppendLine(Version);
            sb.AppendLine("SOURCE "+it.Source);
            sb.AppendLine("REL "+it.Relative);
            sb.AppendLine("STATUS "+it.Status);
            sb.AppendLine("NOTE "+Encode(it.Note));
            sb.AppendLine("HASH "+it.Hash);
            sb.AppendLine("RAWHASH "+it.RawHash);
            sb.AppendLine("FACES "+it.Faces);
            sb.AppendLine("FLAT "+it.Flat);
            sb.AppendLine("MIN "+Vec(it.Min));
            sb.AppendLine("MAX "+Vec(it.Max));
            sb.AppendLine("CHECK "+Vec(new[]{check.Checked?1:0,check.Open,check.Multiple,check.Winding}));
            sb.AppendLine("MARKS "+string.Join(",",check.Marks));
            tmpMeta=meta+"."+Guid.NewGuid().ToString("N")+".part";
            File.WriteAllText(tmpMeta,sb.ToString());
            if(File.Exists(stl))Batch.DeleteFile(stl);
            if(File.Exists(meta))Batch.DeleteFile(meta);
            File.Move(tmpStl,stl);tmpStl=null;
            File.Move(tmpMeta,meta);tmpMeta=null;
            Trim();
        }catch{
            // Cache is best-effort; never let it break a conversion.
        }finally{
            if(tmpStl!=null)Batch.DeleteFile(tmpStl);
            if(tmpMeta!=null)Batch.DeleteFile(tmpMeta);
        }
    }
    static string Vec(double[] v){return string.Join(" ",v.Select(x=>x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)));}
    static string Vec(int[] v){return string.Join(" ",v);}
    static double[] Vec(string s){return s.Split(' ').Select(x=>double.Parse(x,System.Globalization.CultureInfo.InvariantCulture)).ToArray();}
    static string Encode(string s){return Convert.ToBase64String(Encoding.UTF8.GetBytes(s??""));}
    static string Decode(string s){try{return Encoding.UTF8.GetString(Convert.FromBase64String(s));}catch{return "";}}
    static void Trim(){
        try{
            var files=new DirectoryInfo(Root).GetFiles().OrderBy(f=>f.LastWriteTimeUtc).ToList();
            long total=files.Sum(f=>f.Length);
            const long limit=4L*1024*1024*1024;
            foreach(var f in files){
                if(total<=limit)break;
                total-=f.Length;
                Batch.DeleteFile(f.FullName);
            }
        }catch{}
    }
    public static void Delete(string sourceHash,int mode,bool repeat,string engine){
        string key=Key(sourceHash,mode,repeat,engine);
        Batch.DeleteFile(MetaPath(key));Batch.DeleteFile(StlPath(key));
    }
    public static void Clear(){
        try{foreach(var f in new DirectoryInfo(Root).GetFiles())Batch.DeleteFile(f.FullName);}catch{}
    }
}

