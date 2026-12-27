using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.AI.MachineLearning;

namespace Shijing {
    // Use only the local, pinned model pack. Do not load arbitrary ONNX files
    // alongside pictures, resolve model URLs, or fetch anything on demand.
    internal sealed class ModelPack {
        internal readonly string DirectoryPath;
        private static readonly string[] Names={"image.onnx","text.onnx","vocab.txt"};
        private static readonly string[] Hashes={
            "D076F1A9B6ED8399C0558941EB046380A9AF8B253754D401B8E7B2444F5CD636",
            "6DDF409213F152769DF5F17ADD66220CCF162550C83CCE00D819B96BB2AF9B10",
            "45BBAC6B341C319ADC98A532532882E91A9CEFC0329AA57BAC9AE761C27B291C"
        };
        internal ModelPack(string directory){
            DirectoryPath=Path.GetFullPath(directory);
        }
        // Change the revision too if input preprocessing or packing changes.
        internal static string FeatureTag{get{return "sq224-q16-1-"+Hashes[0];}}
        internal static ModelPack BesideViewer(){
            return new ModelPack(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Shijing.Model"));
        }
        internal bool Available {
            get{
                try{
                    if(DirectoryPath.StartsWith(@"\\",StringComparison.Ordinal)||
                       new DriveInfo(Path.GetPathRoot(DirectoryPath)).DriveType==DriveType.Network)return false;
                    return Names.All(n=>PhotoCatalog.IsLocalContent(new FileInfo(Path.Combine(DirectoryPath,n))));
                }catch(Exception){return false;}
            }
        }
        internal FileStream Open(int index,CancellationToken token){
            if(!Available)throw new IOException("未找到完整的离线模型包，请检查程序旁的 Shijing.Model 文件夹。");
            var file=new FileStream(Path.Combine(DirectoryPath,Names[index]),FileMode.Open,FileAccess.Read,FileShare.Read);
            try{
                using(var sha=SHA256.Create()){
                    var buffer=new byte[65536];
                    for(;;){
                        token.ThrowIfCancellationRequested();
                        int n=file.Read(buffer,0,buffer.Length);
                        if(n==0)break;
                        sha.TransformBlock(buffer,0,n,buffer,0);
                    }
                    sha.TransformFinalBlock(buffer,0,0);
                    if(BitConverter.ToString(sha.Hash).Replace("-","")!=Hashes[index])
                        throw new IOException("离线模型文件不完整或版本不符，请重新解压模型包。");
                }
                file.Position=0;return file;
            }catch{file.Dispose();throw;}
        }
    }

    // Instantiated only on an explicit content query. No Windows ML calls
    // during normal viewing, folder enumeration, visual similarity or dedup.
    internal sealed class WindowsClip : IDisposable {
        private const int Edge=224;
        private static readonly float[] Mean={.48145466f,.4578275f,.40821073f};
        private static readonly float[] Std={.26862954f,.26130258f,.27577711f};
        private readonly LearningModel model;
        private readonly LearningModelSession session;
        private readonly LearningModelBinding binding;
        private readonly byte[] bytes;
        private readonly float[] input;
        internal WindowsClip(ModelPack pack,bool image,CancellationToken token){
            using(var stream=pack.Open(image?0:1,token)){
                model=LearningModel.LoadFromFilePath(stream.Name);
            }
            try{
                token.ThrowIfCancellationRequested();
                var device=new LearningModelDevice(LearningModelDeviceKind.Cpu);
                session=new LearningModelSession(model,device);
                binding=new LearningModelBinding(session);
                if(image){bytes=new byte[Edge*Edge*4];input=new float[Edge*Edge*3];}
            }catch{Dispose();throw;}
        }
        internal float[] Describe(string text,ChineseTokenizer tokenizer){
            var ids=tokenizer.Encode(text);
            using(var tensor=TensorInt64Bit.CreateFromArray(new long[]{ids.Length},ids))
                return Predict("tokens",tensor);
        }
        internal float[] Embed(Picture image){
            BitmapSource picture=image.Bitmap;
            if(picture.Format!=PixelFormats.Bgra32)picture=new FormatConvertedBitmap(picture,PixelFormats.Bgra32,null,0);
            if(picture.PixelWidth!=Edge||picture.PixelHeight!=Edge)
                picture=new TransformedBitmap(picture,new ScaleTransform(Edge/(double)picture.PixelWidth,Edge/(double)picture.PixelHeight));
            if(picture.PixelWidth!=Edge||picture.PixelHeight!=Edge)throw new InvalidDataException("无法转换图片尺寸。");
            picture.CopyPixels(bytes,4*Edge,0);
            for(int i=0;i<Edge*Edge;i++){
                int alpha=bytes[i*4+3];
                for(int c=0;c<3;c++){
                    int component=bytes[i*4+2-c];
                    float value=(component*alpha+128*(255-alpha))/(255f*255f);
                    input[c*Edge*Edge+i]=(value-Mean[c])/Std[c];
                }
            }
            using(var tensor=TensorFloat.CreateFromArray(new long[]{1,3,Edge,Edge},input))
                return Predict("pixels",tensor);
        }
        private float[] Predict(string name,object tensor){
            binding.Bind(name,tensor);
            try{
                var prediction=session.Evaluate(binding,"");
                using(var output=(TensorFloat)prediction.Outputs["vector"]){
                    var values=output.GetAsVectorView().ToArray();
                    double norm=Math.Sqrt(values.Sum(x=>(double)x*x));
                    if(values.Length!=1024||!(norm>1e-10)||Double.IsInfinity(norm))throw new IOException("模型输出异常。");
                    for(int i=0;i<values.Length;i++)values[i]/=(float)norm;
                    return values;
                }
            }finally{binding.Clear();}
        }
        public void Dispose(){
            if(binding!=null)binding.Clear();
            if(session!=null)session.Dispose();
            if(model!=null)model.Dispose();
        }
    }
}
