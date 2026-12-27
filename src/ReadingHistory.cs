using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace Shijing {
    // Keys identify a book and its pages without storing the original paths,
    // archive entry names, thumbnails or image contents in the history.
    internal sealed class ReadingHistory {
        private const string Position="position";
        private readonly string database;
        internal ReadingPoint? Resume;
        internal ReadingOptions Options=new ReadingOptions();
        internal readonly SortedDictionary<int,ReadingPoint> Bookmarks=new SortedDictionary<int,ReadingPoint>();
        internal bool ReadError;
        internal ReadingHistory(string path){database=path;}

        private static int Unit(double n){
            return (int)Math.Round(Math.Max(0,Math.Min(1,n))*1000000);
        }
        private static string Encode(ReaderBook book,ReadingPoint point,ReadingOptions options){
            return String.Join("|",book.PageKey(point.Page),point.Page,Unit(point.X),Unit(point.Y),
                point.Bottom?1:0,(int)options.Mode,(int)options.Fit,options.RightToLeft?1:0,
                options.Cover?1:0,options.Wide?1:0,(int)Math.Round(options.Zoom*10000),options.Gap,
                options.Mode==ReadingMode.Spread?point.Spread:0,options.Smooth?1:0);
        }
        private static bool Decode(ReaderBook book,string value,out ReadingPoint point,out ReadingOptions options){
            point=default(ReadingPoint);options=new ReadingOptions();
            if(value==null||value.Length>256)return false;
            var parts=value.Split('|');
            if(parts.Length!=14||parts[0].Length!=64)return false;
            var n=new int[14];
            for(int i=1;i<14;i++){
                if(!Int32.TryParse(parts[i],NumberStyles.None,CultureInfo.InvariantCulture,out n[i]))return false;
            }
            if(n[1]>=ReaderBook.MaxPages||n[2]>1000000||n[3]>1000000||n[4]>1||n[5]>2||n[6]>2||
               n[7]>1||n[8]>1||n[9]>1||n[10]<1000||n[10]>80000||n[11]>48||n[12]>3||n[13]>1)return false;
            int index=book.Locate(n[1],parts[0]);
            if(index<0)return false;
            point=new ReadingPoint(index,n[2]*.000001,n[3]*.000001,n[4]==1);
            point.Spread=n[12];
            options=new ReadingOptions{Mode=(ReadingMode)n[5],Fit=(ReadingFit)n[6],
                RightToLeft=n[7]==1,Cover=n[8]==1,Wide=n[9]==1,Zoom=n[10]*.0001,Gap=n[11],Smooth=n[13]==1};
            return true;
        }
        internal void Load(ReaderBook book,CancellationToken token){
            Options=new ReadingOptions();Resume=null;Bookmarks.Clear();ReadError=false;
            if(!File.Exists(database))return;
            try{
                using(var db=new PhotoMarks.Storage(database,false)){
                    db.ReadPairs("SELECT slot,data FROM reading WHERE book=?1 LIMIT 50001",book.Key,
                        delegate(string slot,string value){
                            token.ThrowIfCancellationRequested();
                            ReadingPoint point;
                            ReadingOptions options;
                            if(!Decode(book,value,out point,out options))return;
                            if(slot==Position){Resume=point;Options=options;}
                            else if(slot==book.PageKey(point.Page))Bookmarks[point.Page]=point;
                        });
                }
            }catch(OperationCanceledException){throw;}
             catch(Exception){ReadError=true;}
        }
        private bool Store(string key,string slot,string value){
            try {
                using(var db=new PhotoMarks.Storage(database,false)){
                    db.Command("CREATE TABLE IF NOT EXISTS reading ("+
                        "book TEXT NOT NULL, slot TEXT NOT NULL, data TEXT NOT NULL, PRIMARY KEY(book,slot))");
                    if(value==null)db.Command("DELETE FROM reading WHERE book=?1 AND slot=?2",key,slot);
                    else db.Command("INSERT OR REPLACE INTO reading(book,slot,data) VALUES(?1,?2,?3)",key,slot,value);
                }
                return true;
            }catch(Exception){return false;}
        }
        internal bool Save(ReaderBook book,ReadingPoint point,ReadingOptions options){
            return Store(book.Key,Position,Encode(book,point,options));
        }
        internal bool Toggle(ReaderBook book,ReadingPoint point,ReadingOptions options){
            bool adding=!Bookmarks.Remove(point.Page);
            if(adding)Bookmarks.Add(point.Page,point);
            return Store(book.Key,book.PageKey(point.Page),adding?Encode(book,point,options):null);
        }
    }
}
