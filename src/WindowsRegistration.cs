using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Shijing {
    // Entries for a candidate in Default Apps. No writes to UserChoice,
    // extension defaults, machine-wide settings or other handlers.
    internal sealed class WindowsRegistration {
        internal const string AppName="拾景";
        internal const string Registered=@"Software\RegisteredApplications";
        internal const string Capabilities=@"Software\Shijing\Viewer\Capabilities";
        internal const string ProgId="Shijing.Viewer.Image";
        internal const string Handler=@"Software\Classes\"+ProgId;
        internal const string Verb=Handler+@"\shell\open\command";
        internal const string Types=Capabilities+@"\FileAssociations";
        private const string Owner="ViewerExecutable";
        private readonly RegistryKey user;
        private readonly string exe;
        internal static readonly string[] Extensions=ImageDecoder.Patterns.Split(';').Select(p=>p.Substring(1)).ToArray();
        internal enum State {Missing,Ready,Incomplete,Moved,Conflict}
        internal WindowsRegistration(RegistryKey root,string executable){
            user=root;exe=Path.GetFullPath(executable);
            if(!String.Equals(Path.GetExtension(exe),".exe",StringComparison.OrdinalIgnoreCase)||
                exe.StartsWith(@"\\",StringComparison.Ordinal)||exe.Contains("\"")||exe.Contains("%"))
                throw new ArgumentException("请先把拾景放在不含百分号的本地目录。");
        }
        private static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        internal static string OpenWith(string ext){return @"Software\Classes\"+ext+@"\OpenWithProgids";}
        internal static string SettingsUri(bool registered,int build){
            return registered&&build>=22000?"ms-settings:defaultapps?registeredAppUser="+Uri.EscapeDataString(AppName):
                "ms-settings:defaultapps";
        }
        internal static void Notify(){
            SHChangeNotify(0x08000000,0x00002000,IntPtr.Zero,IntPtr.Zero);
        }
        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint change,uint flags,IntPtr first,IntPtr second);
        private sealed class Entry {
            internal string Path,Name,Value;
            internal Entry(string path,string name,string value){Path=path;Name=name;Value=value;}
        }
        private static IEnumerable<Entry> Entries(string location){
            string quoted="\""+location+"\"";
            yield return new Entry(Capabilities,Owner,location);
            yield return new Entry(Capabilities,"ApplicationName",AppName);
            yield return new Entry(Capabilities,"ApplicationDescription","本地图片查看器，支持看图、对比和漫画阅读");
            yield return new Entry(Capabilities,"ApplicationIcon",quoted+",0");
            yield return new Entry(Handler,"","拾景图片");
            yield return new Entry(Handler+@"\DefaultIcon","",quoted+",0");
            yield return new Entry(Handler+@"\Application","ApplicationName",AppName);
            yield return new Entry(Handler+@"\Application","ApplicationIcon",quoted+",0");
            yield return new Entry(Verb,"",quoted+" \"%1\"");
            foreach(string ext in Extensions){
                yield return new Entry(Types,ext,ProgId);
                yield return new Entry(OpenWith(ext),ProgId,"");
            }
            yield return new Entry(Registered,AppName,Capabilities);
        }
        private object Read(string path,string name){
            using(var key=user.OpenSubKey(path,false))
                return key==null?null:key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        private static bool EqualsEntry(object existing,string expected){
            return existing is string&&Same((string)existing,expected);
        }
        internal State Inspect(out string previous){
            var marker=Read(Capabilities,Owner);
            previous=marker as string;
            bool owned=previous!=null&&previous.Length>3&&previous[1]==':'&&previous[2]=='\\'&&
                previous.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&!previous.Contains("\"");
            if(marker!=null&&!owned)return State.Conflict;
            bool missing=false;
            foreach(var entry in Entries(owned?previous:exe)){
                object found=Read(entry.Path,entry.Name);
                if(found==null){missing=true;continue;}
                if(!owned||!EqualsEntry(found,entry.Value))return State.Conflict;
            }
            if(!owned)return State.Missing;
            if(!Same(previous,exe))return State.Moved;
            return missing?State.Incomplete:State.Ready;
        }
        private void Write(Entry item,string value){
            if(value==null){
                using(var key=user.OpenSubKey(item.Path,true)){
                    if(key!=null)key.DeleteValue(item.Name,false);
                }
            } else {
                using(var key=user.CreateSubKey(item.Path)){
                    if(key==null)throw new IOException("无法创建当前用户的打开方式。");
                    key.SetValue(item.Name,value,RegistryValueKind.String);
                }
            }
        }
        internal void Change(bool add,string confirmedLocation){
            string previous;State before=Inspect(out previous);
            if(before==State.Conflict||!Same(previous,confirmedLocation)||!add&&before==State.Moved)
                throw new InvalidOperationException("已有其他位置的注册信息，请重新检查。");
            if(!add&&before==State.Missing||add&&before==State.Ready)return;
            var undo=new Stack<Action>();
            var previousEntries=Entries(previous??exe).ToArray();
            var nextEntries=Entries(exe).ToArray();
            try{
                // Commit the advertised app last, remove it first. Only touch
                // known value names, even when another program shares a key.
                for(int n=0;n<nextEntries.Length;n++){
                    int i=add?n:nextEntries.Length-1-n;
                    Entry entry=nextEntries[i];
                    object old=Read(entry.Path,entry.Name);
                    string next=add?entry.Value:null;
                    if(old!=null&&!EqualsEntry(old,previousEntries[i].Value))
                        throw new IOException("打开方式已发生变化，请重试。");
                    if(next==null&&old==null||EqualsEntry(old,next))continue;
                    Write(entry,next);
                    undo.Push(delegate{
                        object now=Read(entry.Path,entry.Name);
                        if(next==null?now==null:EqualsEntry(now,next))Write(entry,(string)old);
                    });
                }
            }catch{
                while(undo.Count!=0){try{undo.Pop()();}catch(Exception){}}
                CleanEmptyKeys();throw;
            }
            if(!add)CleanEmptyKeys();
        }
        private void CleanEmptyKeys(){
            // Never delete shared extension nodes or recursively delete trees.
            foreach(string path in new[]{Verb,Handler+@"\shell\open",Handler+@"\shell",Handler+@"\DefaultIcon",
                Handler+@"\Application",Handler,Types,Capabilities,@"Software\Shijing\Viewer",@"Software\Shijing"}){
                try{
                    using(var key=user.OpenSubKey(path)){
                        if(key==null||key.ValueCount!=0||key.SubKeyCount!=0)continue;
                    }
                    user.DeleteSubKey(path,false);
                }catch(Exception){}
            }
        }
    }
}
