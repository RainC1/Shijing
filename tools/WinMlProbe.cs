using System;
using System.Linq;
using Windows.AI.MachineLearning;

internal sealed class WinMlProbe {
    private static int Main(string[] files){
        try{
            var device=new LearningModelDevice(LearningModelDeviceKind.Cpu);
            Console.WriteLine("CPU: "+device.GetType().Name);
            foreach(string file in files){
                using(var model=LearningModel.LoadFromFilePath(System.IO.Path.GetFullPath(file)))
                using(var session=new LearningModelSession(model,device)){
                    var binding=new LearningModelBinding(session);
                    foreach(TensorFeatureDescriptor input in model.InputFeatures){
                        var shape=input.Shape.ToArray();
                        Console.WriteLine(input.Name+" "+input.TensorKind+" "+String.Join("x",shape));
                        if(input.TensorKind==TensorKind.Float)
                            binding.Bind(input.Name,TensorFloat.CreateFromArray(shape,new float[shape.Aggregate(1L,(a,b)=>a*b)]));
                        else binding.Bind(input.Name,TensorInt64Bit.CreateFromArray(shape,new long[shape.Aggregate(1L,(a,b)=>a*b)]));
                    }
                    var prediction=session.Evaluate(binding,"");
                    foreach(var entry in prediction.Outputs){
                        var values=((TensorFloat)entry.Value).GetAsVectorView();
                        Console.WriteLine(entry.Key+" "+values.Count+" "+String.Join(", ",values.Take(5)));
                    }
                    binding.Clear();
                }
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
