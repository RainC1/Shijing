using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Shijing {
    internal sealed partial class PhotoMarks {
        internal sealed partial class Storage {
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_reset(IntPtr stmt);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_clear_bindings(IntPtr stmt);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_bind_blob(IntPtr stmt,int index,byte[] data,int bytes,IntPtr release);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_column_bytes(IntPtr stmt,int column);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern IntPtr sqlite3_column_blob(IntPtr stmt,int column);

            // Keep one prepared statement per batch, never interpolate a path,
            // OCR text or a binary vector into SQL.
            internal sealed class Statement:IDisposable {
                private IntPtr stmt;
                internal Statement(IntPtr handle){stmt=handle;}
                internal void Set(params object[] values){
                    Reset();
                    for(int n=0;n<values.Length;n++){
                        object value=values[n];
                        if(value==null)continue;
                        var bytes=value as byte[];
                        if(value is string)Bind(stmt,n+1,(string)value);
                        else if(bytes!=null)Ok(sqlite3_bind_blob(stmt,n+1,bytes,bytes.Length,new IntPtr(-1)));
                        else Ok(sqlite3_bind_int64(stmt,n+1,Convert.ToInt64(value)));
                    }
                }
                internal bool Next(){
                    int status=sqlite3_step(stmt);
                    if(status==Row)return true;
                    if(status!=Done)Ok(status);
                    return false;
                }
                internal void Execute(params object[] values){
                    Set(values);
                    while(Next()){}
                }
                internal void Reset(){
                    Ok(sqlite3_reset(stmt));Ok(sqlite3_clear_bindings(stmt));
                }
                internal long Number(int col){return sqlite3_column_int64(stmt,col);}
                internal string Text(int col){
                    if(sqlite3_column_bytes(stmt,col)>256*1024)throw new IOException("本地索引中的文字过长。");
                    return Marshal.PtrToStringUni(sqlite3_column_text16(stmt,col));
                }
                internal byte[] Bytes(int col,int length){
                    if(sqlite3_column_bytes(stmt,col)!=length)return null;
                    IntPtr source=sqlite3_column_blob(stmt,col);
                    if(source==IntPtr.Zero)return null;
                    var data=new byte[length];Marshal.Copy(source,data,0,length);return data;
                }
                public void Dispose(){
                    if(stmt!=IntPtr.Zero){sqlite3_finalize(stmt);stmt=IntPtr.Zero;}
                }
            }
            internal Statement SQL(string sql){return new Statement(Prepare(sql));}
            internal void Execute(string sql,params object[] values){
                using(var cmd=SQL(sql))cmd.Execute(values);
            }
        }
    }
}
