using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Shijing {
    // A vantage-point tree avoids comparing full feature grids for every pair.
    // The coarse metric uses a minimum over rotations and reflections, which
    // are isometries. The triangle inequality lets us skip distant subtrees.
    internal sealed class VersionIndex {
        private sealed class Node {
            internal int Pivot;
            internal double Split;
            internal Node Inside,Outside;
        }
        private readonly CancellationToken token;
        private readonly VisualFeatures[] features;
        private readonly Node root;
        internal VersionIndex(VisualFeatures[] photos,CancellationToken cancellation){
            token=cancellation;features=photos;
            var order=Enumerable.Range(0,features.Length).ToArray();
            root=Build(order,new double[order.Length],0,order.Length);
        }
        private Node Build(int[] order,double[] distances,int begin,int end){
            if(end<=begin)return null;
            token.ThrowIfCancellationRequested();
            var pivot=new Node{Pivot=order[begin++]};
            if(begin==end)return pivot;
            var here=features[pivot.Pivot];
            for(int i=begin;i<end;i++){
                if((i&255)==0)token.ThrowIfCancellationRequested();
                distances[i]=here.CoarseDistance(features[order[i]]);
            }
            Array.Sort(distances,order,begin,end-begin);
            int mid=begin+(end-begin)/2;
            pivot.Split=distances[mid];
            pivot.Inside=Build(order,distances,begin,mid);
            pivot.Outside=Build(order,distances,mid,end);
            return pivot;
        }
        private void Visit(Node node,int source,bool[] taken,List<int> hits){
            if(node==null)return;
            token.ThrowIfCancellationRequested();
            var reference=features[source];
            int id=node.Pivot;
            double distance=reference.CoarseDistance(features[id]);
            const double radius=VisualFeatures.VersionRadius;
            if(id>source&&!taken[id]&&distance<=radius&&reference.IsVersion(features[id])){
                taken[id]=true;hits.Add(id);
            }
            if(distance-radius<=node.Split+1e-8)Visit(node.Inside,source,taken,hits);
            if(distance+radius>=node.Split-1e-8)Visit(node.Outside,source,taken,hits);
        }
        // Every member must match the highest-resolution representative.
        // Do not chain A~B and B~C into a group if A and C differ significantly.
        internal IEnumerable<List<int>> Groups(Action<int> report){
            var taken=new bool[features.Length];
            for(int i=0;i<features.Length;i++){
                token.ThrowIfCancellationRequested();
                if(!taken[i]){
                    var group=new List<int>{i};
                    Visit(root,i,taken,group);
                    if(group.Count>1){group.Sort();yield return group;}
                }
                if(report!=null)report(i+1);
            }
        }
    }
}
