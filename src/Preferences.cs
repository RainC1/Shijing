using System;
using System.IO;

namespace Shijing {
    internal enum InterfaceFace { Sans, Round, Serif, Classic }
    internal sealed class Preferences {
        public bool Browse, Full, Hover, Compact, Descending, NoPreviews, Mosaic;
        public InterfaceFace Face;
        public WordMode CopyMode;
        public int Background, GallerySort, Alpha, WheelStep=20, LensPower=2;
        private static string Location {
            get {return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Shijing.settings");}
        }
        public static Preferences Load(){
            var p=new Preferences();
            try {
                var file=new FileInfo(Location);
                if(!file.Exists || file.Length>4096) return p;
                foreach(var s in File.ReadAllLines(Location)){
                    if(s=="wheel=browse") p.Browse=true;
                    if(s=="double=full") p.Full=true;
                    if(s=="thumbnails=hover") p.Hover=true;
                    if(s=="canvas=black") p.Background=1;
                    if(s=="canvas=light") p.Background=2;
                    if(s=="alpha=checker")p.Alpha=1;
                    if(s=="alpha=white")p.Alpha=2;
                    if(s=="alpha=black")p.Alpha=3;
                    if(s=="step=10")p.WheelStep=10;
                    if(s=="step=40")p.WheelStep=40;
                    if(s=="lens=4")p.LensPower=4;
                    if(s=="lens=8")p.LensPower=8;
                    if(s=="sidebar=icons") p.Compact=true;
                    if(s=="covers=mosaic") p.Mosaic=true;
                    if(s=="face=round")p.Face=InterfaceFace.Round;
                    if(s=="face=serif")p.Face=InterfaceFace.Serif;
                    if(s=="face=classic")p.Face=InterfaceFace.Classic;
                    if(s=="copytext=mobile")p.CopyMode=WordMode.Mobile;
                    if(s=="copytext=accurate")p.CopyMode=WordMode.Accurate;
                    if(s=="order=desc") p.Descending=true;
                    if(s=="previews=off") p.NoPreviews=true;
                    int key;
                    if(s.StartsWith("sort=",StringComparison.Ordinal)&&Int32.TryParse(s.Substring(5),out key)&&key>=0&&key<=4)p.GallerySort=key;
                }
            } catch (IOException) {} catch(UnauthorizedAccessException) {}
            return p;
        }
        public bool Save(){
            try {
                File.WriteAllLines(Location,new [] {
                    "wheel="+(Browse?"browse":"zoom"),
                    "double="+(Full?"full":"size"),
                    "thumbnails="+(Hover?"hover":"show"),
                    "canvas="+(Background==2?"light":Background==1?"black":"dark"),
                    "alpha="+(Alpha==1?"checker":Alpha==2?"white":Alpha==3?"black":"canvas"),
                    "step="+WheelStep,
                    "lens="+LensPower,
                    "sidebar="+(Compact?"icons":"expanded"),
                    "covers="+(Mosaic?"mosaic":"large"),
                    "face="+Face.ToString().ToLowerInvariant(),
                    "copytext="+CopyMode.ToString().ToLowerInvariant(),
                    "sort="+GallerySort,
                    "order="+(Descending?"desc":"asc"),
                    "previews="+(NoPreviews?"off":"on")
                });
                return true;
            } catch(IOException) {return false;} catch(UnauthorizedAccessException) {return false;}
        }
    }
}
