using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal static class ReaderFixtures {
        internal static BitmapSource Card(int w,int h,int seed){
            byte[] data=new byte[w*h*3];
            for(int y=0;y<h;y++){
                for(int x=0;x<w;x++){
                    int p=3*(y*w+x);
                    data[p]=(byte)(43+seed*21);data[p+1]=(byte)(90+(y/48)%110);
                    data[p+2]=(byte)(151+(x/20)%98);
                }
            }
            var bmp=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr24,null,data,w*3);
            bmp.Freeze();
            return bmp;
        }
        internal static byte[] Png(BitmapSource page){
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(page));
            using(var output=new MemoryStream()){encoder.Save(output);return output.ToArray();}
        }
        // The Windows PNG encoder refuses some heights above 65535. Create
        // the test strip directly so the reader is tested independently of it.
        private static void BigEndian(Stream file,uint n){
            for(int i=3;i>=0;i--)file.WriteByte((byte)(n>>(8*i)));
        }
        private static void Chunk(Stream file,string kind,byte[] data){
            BigEndian(file,(uint)data.Length);
            uint crc=0xffffffff;
            foreach(var part in new[]{Encoding.ASCII.GetBytes(kind),data}){
                file.Write(part,0,part.Length);
                foreach(byte b in part){
                    crc^=b;
                    for(int i=0;i<8;i++)crc=(crc>>1)^((crc&1)==1?0xedb88320u:0u);
                }
            }
            BigEndian(file,~crc);
        }
        internal static void LongStrip(string path,int width,int height){
            using(var file=File.Create(path))
            using(var header=new MemoryStream())
            using(var image=new MemoryStream()){
                file.Write(new byte[]{137,80,78,71,13,10,26,10},0,8);
                BigEndian(header,(uint)width);BigEndian(header,(uint)height);
                header.Write(new byte[]{8,0,0,0,0},0,5);
                Chunk(file,"IHDR",header.ToArray());
                image.WriteByte(0x78);image.WriteByte(0x9c);
                uint a=1,b=0;
                using(var deflate=new DeflateStream(image,CompressionLevel.Fastest,true)){
                    var row=new byte[width+1];
                    for(int y=0;y<height;y++){
                        byte shade=(byte)(96+(y/50)%125);
                        for(int x=1;x<=width;x++)row[x]=shade;
                        a%=65521;b%=65521;
                        b=(uint)((b+row.Length*a+(long)shade*width*(width+1)/2)%65521);
                        a=(uint)((a+(long)shade*width)%65521);
                        deflate.Write(row,0,row.Length);
                    }
                }
                BigEndian(image,(b<<16)+a);
                Chunk(file,"IDAT",image.ToArray());Chunk(file,"IEND",new byte[0]);
            }
        }
        internal static void Add(ZipArchive zip,string path,byte[] bytes){
            var entry=zip.CreateEntry(path,CompressionLevel.Fastest);
            using(var file=entry.Open())file.Write(bytes,0,bytes.Length);
        }
        internal static void Zip(string path,bool empty){
            using(var file=File.Create(path))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Create,false,Encoding.UTF8)){
                Add(zip,"__MACOSX/9.png",new byte[]{0});
                Add(zip,"../outside.png",new byte[]{1});
                Add(zip,"/abs.png",new byte[]{1});
                Add(zip,"._x.png",new byte[]{2});
                Add(zip,"ComicInfo.xml",new byte[]{0});
                Add(zip,"第1卷/",new byte[0]);
                if(empty)return;
                Add(zip,"第1卷/10.png",Png(Card(360,230,3)));
                Add(zip,"第1卷/2.png",Png(Card(151,233,2)));
                Add(zip,"第1卷/1.PNG",Png(Card(150,230,1)));
                Add(zip,"第2卷/损坏.png",new byte[]{1,2,3});
                Add(zip,"第3卷/1.png",Png(Card(158,230,5)));
            }
        }
        internal static void Tiff(string path){
            var encoder=new TiffBitmapEncoder{Compression=TiffCompressOption.Lzw};
            for(int i=1;i<=3;i++)encoder.Frames.Add(BitmapFrame.Create(Card(152+i*3,250+i*2,i)));
            using(var file=File.Create(path))encoder.Save(file);
        }
    }
}
