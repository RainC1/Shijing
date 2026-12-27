using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Shijing {
    // Coordinates are in the detector's sampling grid. The two unit vectors
    // are (Cos,Sin) along a text line and (-Sin,Cos) across it.
    internal sealed class OcrBox {
        internal double X,Y,Width,Height,Cos,Sin;
        internal bool UprightColumn{get{return Math.Abs(Sin)>.8;}}
        private static double Cross(Point a,Point b,Point c){
            return (b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
        }
        private static void Append(List<Point> list,int start,Point p){
            while(list.Count>start+1&&Cross(list[list.Count-2],list[list.Count-1],p)<=0)
                list.RemoveAt(list.Count-1);
            list.Add(p);
        }
        // Only the two endpoints in each scanline can be convex hull vertices.
        // Sorting by Y first makes the scanlines an already sorted input.
        private static OcrBox Fit(int[] first,int[] last,int top,int bottom){
            var hull=new List<Point>();
            for(int y=top;y<=bottom;y++){
                Append(hull,0,new Point(first[y]+.5,y+.5));
                if(first[y]<last[y])Append(hull,0,new Point(last[y]+.5,y+.5));
            }
            int start=hull.Count-1;
            for(int y=bottom;y>=top;y--){
                if(y<bottom)Append(hull,start,new Point(last[y]+.5,y+.5));
                if(first[y]<last[y])Append(hull,start,new Point(first[y]+.5,y+.5));
            }
            if(hull.Count<4)return null;
            // The minimum-area enclosing rectangle has an edge parallel to
            // one edge of the convex hull. This preserves slanted text lines.
            var box=new OcrBox();
            double best=Double.MaxValue;
            for(int i=1;i<hull.Count;i++){
                Vector v=hull[i]-hull[i-1];
                if(v.LengthSquared<1e-6)continue;
                v.Normalize();
                double c=v.X,s=v.Y;
                double left=Double.MaxValue,right=Double.MinValue,up=Double.MaxValue,down=Double.MinValue;
                foreach(Point p in hull){
                    double a=p.X*c+p.Y*s,b=p.Y*c-p.X*s;
                    if(a<left)left=a;if(a>right)right=a;
                    if(b<up)up=b;if(b>down)down=b;
                }
                double w=right-left+1,h=down-up+1;
                if(w*h>=best)continue;
                best=w*h;
                box.X=((left+right)*c-(up+down)*s)*.5;
                box.Y=((left+right)*s+(up+down)*c)*.5;
                if(h>w*1.25){
                    double backup=w;w=h;h=backup;
                    backup=c;c=-s;s=backup;
                }
                if(Math.Abs(s)>.8?s<0:c<0){c=-c;s=-s;}
                box.Cos=c;box.Sin=s;
                box.Width=w;box.Height=h;
            }
            if(box.Height<3||box.Width<4)return null;
            // Expand the shrunken text kernel as in DB postprocessing.
            double margin=1.5*box.Width*box.Height/(2*(box.Width+box.Height));
            box.Width+=2*margin;box.Height+=2*margin;
            return box;
        }
        internal static List<OcrBox> Locate(float[] mask,int width,int height,CancellationToken token){
            const float threshold=.30f;
            var result=new List<OcrBox>();
            var first=new int[height];var last=new int[height];
            var queue=new int[mask.Length];
            for(int y=0;y<height;y++){first[y]=width;last[y]=-1;}
            // Consume each pixel once. Negative values mark an enqueued pixel.
            for(int at=0;at<mask.Length;at++){
                if((at&0x7fff)==0)token.ThrowIfCancellationRequested();
                if(mask[at]<threshold)continue;
                int count=1,top=height,bottom=-1;
                double score=0;
                queue[0]=at;mask[at]=-mask[at];
                for(int n=0;n<count;n++){
                    int p=queue[n],y=p/width,x=p-y*width;
                    score-=mask[p];
                    if(y<top)top=y;if(y>bottom)bottom=y;
                    if(x<first[y])first[y]=x;if(x>last[y])last[y]=x;
                    int x0=Math.Max(0,x-1),x1=Math.Min(width-1,x+1),y1=Math.Min(height-1,y+1);
                    for(int j=Math.Max(0,y-1);j<=y1;j++){
                        int end=j*width+x1;
                        for(int k=j*width+x0;k<=end;k++){
                            if(mask[k]>=threshold){queue[count++]=k;mask[k]=-mask[k];}
                        }
                    }
                }
                if(count>=14&&bottom-top>=2&&score/count>=.60){
                    var region=Fit(first,last,top,bottom);
                    if(region!=null&&count>=.030*region.Width*region.Height)result.Add(region);
                }
                for(int y=top;y<=bottom;y++){first[y]=width;last[y]=-1;}
                if(result.Count>=1000)break;
            }
            JoinOverlaps(result);
            return result;
        }
        private static void JoinOverlaps(List<OcrBox> boxes){
            // A wide space may split a label and its value. When the expanded
            // crops overlap, either crop can include a partial adjacent glyph.
            // Join those on the same baseline before decoding, never columns
            // separated by a gap, different sizes, or neighbouring rows.
            boxes.Sort((a,b)=>b.Width.CompareTo(a.Width));
            for(int i=0;i<boxes.Count;i++){
                var a=boxes[i];
                for(int j=boxes.Count-1;j>i;j--){
                    var b=boxes[j];
                    if(Math.Abs(a.Sin*b.Cos-a.Cos*b.Sin)>.12)continue;
                    double along=(b.X-a.X)*a.Cos+(b.Y-a.Y)*a.Sin;
                    double across=(b.Y-a.Y)*a.Cos-(b.X-a.X)*a.Sin;
                    if(Math.Abs(along)>(a.Width+b.Width)*.5-.5)continue;
                    double small=Math.Min(a.Height,b.Height),big=Math.Max(a.Height,b.Height);
                    if(Math.Abs(across)>.29*small||small<.54*big)continue;
                    double left=Math.Min(-a.Width*.5,along-b.Width*.5),right=Math.Max(a.Width*.5,along+b.Width*.5);
                    if(right-left>big*32)continue;
                    double shift=(right+left)*.5;
                    a.X+=shift*a.Cos;a.Y+=shift*a.Sin;a.Width=right-left;
                    a.Height=Math.Max(big,Math.Min(1.12*big,b.Height+Math.Abs(across)*2));
                    boxes.RemoveAt(j);
                }
            }
        }
    }

    internal sealed class WordLine {
        internal double X,Y,Width,Height,Cos,Sin,Confidence;
        internal string Text;
        // Text baselines on tilted pages may intersect the next row in image
        // coordinates. Order by the robust median tilt before grouping rows.
        internal static string Compose(List<WordLine> lines){
            if(lines.Count==0)return "";
            var angles=lines.Where(l=>Math.Abs(l.Sin)<.65).Select(l=>l.Sin).OrderBy(a=>a).ToArray();
            double s=angles.Length==0?0:angles[angles.Length/2],c=Math.Sqrt(1-s*s);
            var rows=new List<List<WordLine>>();
            List<WordLine> row=null;
            double baseline=0,thickness=0;
            foreach(var line in lines.OrderBy(l=>c*l.Y-s*l.X)){
                double y=c*line.Y-s*line.X;
                if(row==null||y-baseline>.45*Math.Min(thickness,line.Height)){
                    row=new List<WordLine>();rows.Add(row);baseline=y;thickness=line.Height;
                }
                row.Add(line);
            }
            return String.Join("\n",rows.Select(r=>String.Join("  ",r.OrderBy(l=>c*l.X+s*l.Y).Select(l=>l.Text))));
        }
    }
}
