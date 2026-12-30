using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Globalization;
using System.Collections.Generic;

internal static class StlImport {
    // Streaming ASCII STL reader. Handles multiple named solids, CRLF, tabs
    // and scientific notation without holding a second copy of the text.
    static IEnumerable<string> Words(TextReader reader){
        string line;
        while((line=reader.ReadLine())!=null){
            var parts=line.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length==0)continue;
            string key=parts[0].ToLowerInvariant();
            if(key=="solid"||key=="endsolid")continue;
            foreach(var word in parts)yield return word;
        }
    }
    static void Expect(IEnumerator<string> words,string value){
        if(!words.MoveNext()||!words.Current.Equals(value,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("文本 STL 结构不完整，预期 "+value);
    }
    static float Number(IEnumerator<string> words){
        float v;
        if(!words.MoveNext()||!float.TryParse(words.Current,NumberStyles.Float,CultureInfo.InvariantCulture,out v)||
           float.IsNaN(v)||float.IsInfinity(v))throw new InvalidDataException("文本 STL 含无效坐标。");
        return v;
    }
    static void FromText(Stream source,string target,CancellationToken token){
        using(var reader=new StreamReader(source,Encoding.UTF8,true,65536,true))
        using(var words=Words(reader).GetEnumerator())
        using(var writer=new BinaryWriter(new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))){
            writer.Write(Encoding.ASCII.GetBytes("JCDtoSTL | ASCII source".PadRight(80)));
            writer.Write(0u);
            uint count=0;
            while(words.MoveNext()){
                if((count&4095)==0)token.ThrowIfCancellationRequested();
                if(!words.Current.Equals("facet",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("无法读取 STL。请检查文件长度和三角面格式。");
                Expect(words,"normal");for(int k=0;k<3;k++)writer.Write(Number(words));
                Expect(words,"outer");Expect(words,"loop");
                for(int j=0;j<3;j++){
                    Expect(words,"vertex");for(int k=0;k<3;k++)writer.Write(Number(words));
                }
                Expect(words,"endloop");Expect(words,"endfacet");
                writer.Write((ushort)0);count++;
            }
            if(count==0)throw new InvalidDataException("文本 STL 中没有三角面。");
            writer.Seek(80,SeekOrigin.Begin);writer.Write(count);
        }
    }
    public static void Load(Item it,CancellationToken token){
        using(var source=new FileStream(it.Source,FileMode.Open,FileAccess.Read,FileShare.Read)){
            byte[] head=new byte[84];
            if(source.Read(head,0,head.Length)!=84)throw new InvalidDataException("STL 文件过短。");
            bool binary=84L+50L*BitConverter.ToUInt32(head,80)==source.Length;
            source.Position=0;
            it.SourceHash=Batch.Digest(it.Source);it.RawHash=it.SourceHash;
            token.ThrowIfCancellationRequested();
            if(binary){
                using(var dst=new FileStream(it.Dest,FileMode.CreateNew,FileAccess.Write,FileShare.None))source.CopyTo(dst);
            }else{
                if(Array.IndexOf(head,(byte)0)>=0)throw new InvalidDataException("二进制 STL 长度与面数不符。");
                FromText(source,it.Dest,token);
            }
            it.Scan(it.Dest,token,false);
            it.Hash=Batch.Digest(it.Dest);
            if(binary && it.Hash!=it.SourceHash)throw new IOException("STL 副本校验失败。");
            it.Status="STL 原件";
            it.Note=binary?"二进制 STL。可直接预览，或设置保留比例后减面。":"文本 STL，已读取为二进制网格。导出使用二进制 STL。";
        }
    }
}
