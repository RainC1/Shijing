using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Windows.AI.MachineLearning;

namespace Shijing {
    internal enum WordMode { Quick, Mobile, Accurate }

    // Optional local packs, deliberately independent of the image-search weights.
    // Only the two published model revisions may be passed to Windows ML.
    internal sealed class OcrPack {
        private const string KeysHash="D1979E9F794C464C0D2E0B70A7FE14DD978E9DC644C0E71F14158CDF8342AF1B";
        private static readonly string[] Names={"detect.onnx","read.onnx","keys.txt"};
        private static readonly string[] Mobile={
            "A431985659DC921974177A95ADCFBB90FD9E51989A5E04D70D0B75F597B6E61D",
            "DF52E43378D178630A353FEA6F6CC5BEA2A13A744D43EF5CE63EADD4626247A5",KeysHash};
        private static readonly string[] Server={
            "10803475A591F7DC623E24670FB5752EC94D39A1F8CF069AAC1B6F0CE19CFC85",
            "2A20B1694262022F97AA2F489220E35922AFB850DB3338E6D4AF45B31AFD795A",KeysHash};
        private readonly string[] hashes;
        internal readonly WordMode Mode;
        internal readonly string Folder;
        internal OcrPack(string root,WordMode mode){
            if(mode!=WordMode.Mobile&&mode!=WordMode.Accurate)throw new ArgumentOutOfRangeException("mode");
            Mode=mode;
            Folder=Path.Combine(root,mode==WordMode.Mobile?"mobile":"server");
            hashes=mode==WordMode.Mobile?Mobile:Server;
        }
#if SELFTEST
        internal static string TestRoot;
#endif
        internal static string Root{
            get{
#if SELFTEST
                if(TestRoot!=null)return TestRoot;
#endif
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Shijing.OCR");
            }
        }
        internal static string Label(WordMode mode){
            return mode==WordMode.Mobile?"轻量增强":mode==WordMode.Accurate?"高精度":"系统快速";
        }
        internal bool Available {
            get{
                try{
                    if(!PhotoCatalog.LocalTree(Folder))return false;
                    foreach(string name in Names){
                        var f=new FileInfo(Path.Combine(Folder,name));
                        if(!PhotoCatalog.IsLocalContent(f)||!PhotoCatalog.CanIndex(f.Attributes)||f.Length==0)return false;
                    }
                    return true;
                }catch(Exception){return false;}
            }
        }
        internal FileStream Open(int index,CancellationToken token){
            token.ThrowIfCancellationRequested();
            if(!Available)throw new IOException("未找到"+Label(Mode)+"模型。请将对应模型包解压到拾景所在目录。");
            var stream=new FileStream(Path.Combine(Folder,Names[index]),FileMode.Open,FileAccess.Read,FileShare.Read);
            try {
                if(stream.Length>100L*1024*1024)throw new IOException("文字识别模型大小异常，请重新解压模型包。");
                using(var sha=SHA256.Create()){
                    byte[] buffer=new byte[131072];
                    for(;;){
                        token.ThrowIfCancellationRequested();
                        int size=stream.Read(buffer,0,buffer.Length);
                        if(size==0)break;
                        sha.TransformBlock(buffer,0,size,buffer,0);
                    }
                    sha.TransformFinalBlock(buffer,0,0);
                    if(BitConverter.ToString(sha.Hash).Replace("-","")!=hashes[index])
                        throw new IOException("文字识别模型校验失败，请重新解压拾景配套的模型包。");
                }
                stream.Position=0;
                return stream;
            }catch{stream.Dispose();throw;}
        }
        internal string[] Vocabulary(CancellationToken token){
            var words=new string[18385]; // 0 = CTC blank. Last class = ASCII space.
            using(var stream=Open(2,token))
            using(var reader=new StreamReader(stream,new UTF8Encoding(false,true))){
                words[0]="";
                for(int i=1;i<words.Length-1;i++)words[i]=reader.ReadLine();
                if(words[words.Length-2]==null||reader.ReadLine()!=null)throw new InvalidDataException("识别字典不完整。");
                words[words.Length-1]=" ";
            }
            return words;
        }
    }

    // One session of each kind per request. Neither model is resident during
    // ordinary viewing. The recognition graph returns two small CTC vectors.
    internal sealed class OcrNetwork : IDisposable {
        private readonly LearningModel model;
        private readonly LearningModelSession session;
        private readonly LearningModelBinding binding;
        internal OcrNetwork(OcrPack pack,bool recognition,CancellationToken token){
            try{
                using(var file=pack.Open(recognition?1:0,token))model=LearningModel.LoadFromFilePath(file.Name);
                token.ThrowIfCancellationRequested();
                var device=new LearningModelDevice(LearningModelDeviceKind.Cpu);
                session=new LearningModelSession(model,device);
                binding=new LearningModelBinding(session);
            }catch{Dispose();throw;}
        }
        internal float[] Detect(float[] pixels,int w,int h,CancellationToken token){
            token.ThrowIfCancellationRequested();
            using(var input=TensorFloat.CreateFromArray(new long[]{1,3,h,w},pixels)){
                try{
                    binding.Bind("x",input);
                    var r=session.Evaluate(binding,"");
                    using(var mask=(TensorFloat)r.Outputs["fetch_name_0"]){
                        token.ThrowIfCancellationRequested();
                        var values=mask.GetAsVectorView().ToArray();
                        if(values.Length!=w*h)throw new InvalidDataException("文字定位结果异常。");
                        return values;
                    }
                }finally{binding.Clear();}
            }
        }
        internal string Recognize(float[] pixels,int w,string[] labels,CancellationToken token,out double score){
            token.ThrowIfCancellationRequested();
            using(var input=TensorFloat.CreateFromArray(new long[]{1,3,48,w},pixels)){
                try{
                    binding.Bind("x",input);
                    var r=session.Evaluate(binding,"");
                    using(var ids=(TensorInt64Bit)r.Outputs["best"])
                    using(var prob=(TensorFloat)r.Outputs["prob"]){
                        token.ThrowIfCancellationRequested();
                        return Decode(ids.GetAsVectorView().ToArray(),prob.GetAsVectorView().ToArray(),labels,out score);
                    }
                }finally{binding.Clear();}
            }
        }
        internal static string Decode(long[] ids,float[] prob,string[] labels,out double score){
            var result=new StringBuilder();
            int count=0;
            score=0;
            if(ids.Length!=prob.Length)throw new InvalidDataException("文字识别结果长度不匹配。");
            for(int t=0;t<ids.Length;t++){
                long id=ids[t];
                if(id<0||id>=labels.Length)throw new InvalidDataException("文字识别结果不在字典内。");
                if(id==0||(t>0&&id==ids[t-1]))continue;
                result.Append(labels[id]);
                score+=prob[t];count++;
            }
            if(count>0)score/=count;
            return result.ToString().Trim();
        }
        public void Dispose(){
            if(binding!=null)binding.Clear();
            if(session!=null)session.Dispose();
            if(model!=null)model.Dispose();
        }
    }
}
