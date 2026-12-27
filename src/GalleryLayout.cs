using System;
using System.Collections.Generic;
using System.Windows;

namespace Shijing {
    // Masonry slots use intrinsic image ratios once known. Only geometry and
    // file names are retained for off-screen items, never their controls.
    internal sealed class GalleryLayout {
        internal readonly List<Rect> Slots=new List<Rect>();
        internal readonly List<Rect> Headings=new List<Rect>();
        internal double Extent,MaxHeight;
        internal int Columns;
        internal const double Caption=34;

        internal void Build(double width,int target,IList<string> files,Dictionary<string,double> ratios,IList<int> groupStarts=null,double viewport=0){
            Slots.Clear();Headings.Clear();MaxHeight=0;Extent=0;
            const double gap=12,outer=15;
            Columns=Math.Max(1,Math.Min(12,(int)Math.Round((width-outer*2+gap)/(target+gap))));
            // For a short ranked list, avoid a lone fifth picture in a new
            // row. Keep the user's explicit thumbnail-size choices intact.
            bool ranked=groupStarts!=null;
            if(ranked&&groupStarts.Count==0&&target>=270&&files.Count<=6){
                int desired=files.Count<=2?2:files.Count==4?4:3;
                Columns=Math.Min(Columns,Math.Max(desired,(int)Math.Ceiling(width/600)));
            }
            var bottom=new double[Columns];
            for(int i=0;i<Columns;i++)bottom[i]=outer;
            double tileWidth=Math.Max(1,(width-outer*2-(Columns-1)*gap)/Columns);
            int rows=(files.Count+Columns-1)/Columns;
            double fitHeight=rows==0?0:Math.Floor((viewport-outer*2-(rows-1)*gap-1)/rows);
            double priorTop=outer;
            int group=0;
            foreach(string file in files){
                if(groupStarts!=null&&group<groupStarts.Count&&Slots.Count==groupStarts[group]){
                    double y=group==0?outer-6:Extent+4;
                    Headings.Add(new Rect(outer,y,Math.Max(1,width-2*outer),34));
                    for(int i=0;i<Columns;i++)bottom[i]=y+42;
                    priorTop=y+42;
                    group++;
                }
                int col=0;
                // Treat rounding differences between near-identical photos as
                // a tie so the last row still reads from left to right.
                for(int i=1;i<Columns;i++)if(bottom[i]+4<bottom[col])col=i;
                bottom[col]=Math.Max(priorTop,bottom[col]);
                priorTop=bottom[col];
                double ratio;
                if(!ratios.TryGetValue(file,out ratio)||ratio<=0)ratio=1.5;
                // Use aligned rows for ordered and grouped results. Images
                // retain their aspect ratio, including portrait/landscape pairs.
                if(ranked)ratio=groupStarts.Count>0?1.48:1.6;
                double height=Math.Round((tileWidth-4)/Math.Min(3,Math.Max(.55,ratio)))+Caption+4;
                // Avoid a scrollbar for a few spare pixels in a compact
                // result. Never shrink more than 8% or override manual sizing.
                if(ranked&&target==270&&files.Count<=6&&fitHeight>=height*.92&&fitHeight<height)height=fitHeight;
                Slots.Add(new Rect(outer+col*(tileWidth+gap),bottom[col],tileWidth,height));
                bottom[col]+=height+gap;
                Extent=Math.Max(Extent,bottom[col]+outer-gap);
                MaxHeight=Math.Max(MaxHeight,height);
            }
        }
        internal int FirstVisible(double y) {
            int lo=0,hi=Slots.Count;
            while(lo<hi){
                int mid=lo+(hi-lo)/2;
                if(Slots[mid].Top<y-MaxHeight)lo=mid+1;else hi=mid;
            }
            return lo;
        }
        internal int FirstHeading(double y){
            int lo=0,hi=Headings.Count;
            while(lo<hi){
                int mid=lo+(hi-lo)/2;
                if(Headings[mid].Bottom<y)lo=mid+1;else hi=mid;
            }
            return lo;
        }
        internal int ClosestInDirection(int at,int delta) {
            if(at<0||at>=Slots.Count)return 0;
            Rect start=Slots[at];
            int best=at;double distance=Double.PositiveInfinity;
            int begin=FirstVisible(start.Y-MaxHeight-24);
            for(int i=begin;i<Slots.Count&&Slots[i].Y<=start.Bottom+MaxHeight+24;i++){
                if(i==at)continue;
                var box=Slots[i];
                double x=box.X-start.X,y=(box.Y+box.Height/2)-(start.Y+start.Height/2);
                bool vertical=Math.Abs(delta)==2;
                if(vertical?(Math.Abs(x)>1||y*delta<=0):(x*delta<=0))continue;
                double score=vertical?Math.Abs(y):Math.Abs(x)*2+Math.Abs(y);
                if(score<distance){distance=score;best=i;}
            }
            return best;
        }
    }
}
