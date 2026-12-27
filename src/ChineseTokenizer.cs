using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Shijing {
    // BERT WordPiece tokenization for the RN50/RBT3 checkpoint. The query
    // is never put in a URI, sent to another process or written to disk.
    internal sealed class ChineseTokenizer {
        private readonly Dictionary<string,int> vocabulary=new Dictionary<string,int>(StringComparer.Ordinal);
        internal const int Length=52;
        internal ChineseTokenizer(Stream vocab){
            using(var reader=new StreamReader(vocab,Encoding.UTF8)){
                int id=0;
                string line;
                while((line=reader.ReadLine())!=null)vocabulary[line.Trim()]=id++;
                if(id!=21128||vocabulary["[CLS]"]!=101||vocabulary["[SEP]"]!=102)
                    throw new InvalidDataException("离线模型的词表不匹配。");
            }
        }
        private static bool Separate(char c){
            return (c>=0x3400&&c<=0x4dbf)||(c>=0x4e00&&c<=0x9fff)||(c>=0xf900&&c<=0xfaff)||
                Char.IsPunctuation(c)||(c>=33&&c<=47)||(c>=58&&c<=64)||(c>=91&&c<=96)||(c>=123&&c<=126);
        }
        private static IEnumerable<string> Words(string query){
            var piece=new StringBuilder();
            foreach(char c in query.ToLowerInvariant().Normalize(NormalizationForm.FormD)){
                if(Char.GetUnicodeCategory(c)==UnicodeCategory.NonSpacingMark)continue;
                if(Char.IsWhiteSpace(c)||Separate(c)){
                    if(piece.Length>0){yield return piece.ToString();piece.Clear();}
                    if(!Char.IsWhiteSpace(c))yield return c.ToString();
                } else if(!Char.IsControl(c))piece.Append(c);
            }
            if(piece.Length>0)yield return piece.ToString();
        }
        private void AddPieces(string word,List<int> output){
            int original=output.Count;
            for(int start=0;start<word.Length;){
                int end=word.Length,id=-1;
                while(end>start){
                    string key=(start>0?"##":"")+word.Substring(start,end-start);
                    if(vocabulary.TryGetValue(key,out id))break;
                    end--;
                }
                if(end==start){
                    output.RemoveRange(original,output.Count-original);
                    output.Add(vocabulary["[UNK]"]);return;
                }
                output.Add(id);
                start=end;
            }
        }
        internal long[] Encode(string query){
            var ids=new List<int>();
            foreach(string word in Words(query)){
                AddPieces(word,ids);
                if(ids.Count>Length-2)throw new IOException("描述太长，请使用 50 个字以内的短语。");
            }
            if(!ids.Exists(i=>i!=vocabulary["[UNK]"]))throw new IOException("请输入能描述照片的文字。");
            var tokens=new long[Length];
            tokens[0]=vocabulary["[CLS]"];
            for(int i=0;i<ids.Count;i++)tokens[i+1]=ids[i];
            tokens[ids.Count+1]=vocabulary["[SEP]"];
            return tokens;
        }
    }
}
