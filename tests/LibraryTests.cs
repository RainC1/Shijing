using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;

namespace Shijing {
    internal static partial class LibraryTests {
        private static void Expect(bool test,string info){
            if(!test)throw new Exception(info);
            Console.WriteLine("PASS "+info);
        }
        [STAThread] private static void Main(){
            string dir=Path.Combine(Path.GetTempPath(),"拾景 收藏 "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string db=Path.Combine(dir,"照片.library.sqlite3");
            string a=Path.Combine(dir,"图 你好'A.jpg"),b=Path.Combine(dir,"照片 🏔.png");
            try{
                var one=new PhotoMarks(db);
                Expect(!PhotoCatalog.ValidSavedImage(@"\\server\share\pic.jpg")&&!PhotoCatalog.ValidSavedImage("malformed")&&
                    !PhotoCatalog.ValidSavedImage(Path.Combine(dir,"a.exe")),"saved paths restricted to local images");
                Expect(!File.Exists(db)&&one.Favorites().Count==0,"read without creating database");
                Expect(one.Change(a,MarkField.Favorite,0)&&File.Exists(db),"system SQLite persistence");
                var two=new PhotoMarks(db);
                Expect(two.Get(a.ToUpperInvariant()).Favorite,"mixed-case path, apostrophe and Unicode");
                Expect(two.Change(a,MarkField.Flag,1)&&one.Change(a,MarkField.Stars,4),"two windows change separate fields");
                Expect(two.Change(b,MarkField.Favorite,0),"non-BMP filename");
                var three=new PhotoMarks(db);
                Expect(three.Get(a).Stars==4&&three.Get(a).Flag==1&&three.Get(a).Favorite,"two writers preserve marks");
                Expect(three.Get(b).Favorite&&three.Favorites().Count==2,"restart and cross-directory favorites");
                three.Change(a,MarkField.Stars,0);three.Change(a,MarkField.Flag,0);three.Change(a,MarkField.Favorite,0);
                var four=new PhotoMarks(db);
                Expect(four.Get(a).Empty&&four.Favorites().Count==1,"clear all marks and persist removal");
                var unsupported=new PhotoMarks(Path.Combine(dir,"not-found","library.db"));
                Expect(!unsupported.Change(b,MarkField.Stars,3)&&unsupported.Get(b).Stars==3,"in-memory fallback");
            } finally {
                File.Delete(db);Directory.Delete(dir);
            }
            TestCollections();
            var files=Enumerable.Range(1,10000).Select(n=>n.ToString()).ToList();
            var ratios=files.ToDictionary(p=>p,p=>(Int32.Parse(p)%8+1)*.42);
            int checkedLayouts=0;
            foreach(double width in new[]{660,1078,1900,3840})
                foreach(int target in new[]{150,250,450}){
                    var layout=new GalleryLayout();
                    layout.Build(width,target,files,ratios);
                    double last=0;
                    var bottoms=new Dictionary<double,double>();
                    foreach(Rect rect in layout.Slots){
                        if(rect.Width<=0||rect.Top<last||rect.Right>width+.001)throw new Exception("slot bounds");
                        if(bottoms.ContainsKey(rect.Left)&&bottoms[rect.Left]>=rect.Top)throw new Exception("overlap");
                        bottoms[rect.Left]=rect.Bottom;last=rect.Top;
                    }
                    int visible=layout.FirstVisible(layout.Extent*.65);
                    if(visible<100||visible>9999||layout.Slots[visible-1].Bottom>=layout.Extent*.65)throw new Exception("culling");
                    checkedLayouts++;
                }
            Expect(checkedLayouts==12,"12 virtual layouts including 10,000 varying aspect ratios");
            var groups=Enumerable.Range(0,5000).Select(i=>i*2).ToList();
            var grouped=new GalleryLayout();
            grouped.Build(1190,270,files,ratios,groups);
            for(int i=0;i<groups.Count;i++){
                Rect h=grouped.Headings[i],left=grouped.Slots[2*i],right=grouped.Slots[2*i+1];
                if(left.Top!=right.Top||left.Top<=h.Bottom||left.Right>=right.Left||i>0&&grouped.Slots[2*i-1].Bottom>=h.Top)
                    throw new Exception("group overlap");
                if(grouped.FirstHeading(h.Top+1)!=i)throw new Exception("header culling");
            }
            Expect(grouped.Headings.Count==5000,"5,000 sections have aligned cards, distinct headers and binary-search scrolling");
        }
    }
}
