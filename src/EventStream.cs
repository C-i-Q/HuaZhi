using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HuaZhi
{
    // SSE is UTF-8. Read bounded chunks: StreamReader.ReadLineAsync can keep allocating
    // indefinitely for a peer that never sends a newline, even for ignored comments.
    sealed class EventStream
    {
        public const int Limit = 1024 * 1024;
        readonly Stream stream;
        readonly byte[] bytes = new byte[4096];
        readonly char[] chars = new char[Encoding.UTF8.GetMaxCharCount(4096)];
        readonly Decoder decoder = Encoding.UTF8.GetDecoder();
        int cursor, count;
        bool first=true, afterReturn, ended;

        public EventStream(Stream source) { stream=source; }

        static ChatError TooLarge() { return new ChatError("单条响应过大，请缩小选区或检查接口。"); }

        public async Task<string> Next(CancellationToken ct)
        {
            StringBuilder line=null, data=null;
            for (;;)
            {
                ct.ThrowIfCancellationRequested();
                if (cursor==count && !ended)
                {
                    int read=await stream.ReadAsync(bytes,0,bytes.Length,ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    ended=read==0;
                    count=decoder.GetChars(bytes,0,read,chars,0,ended);
                    cursor=0;
                    if (count==0 && !ended) continue;
                    if (first && count>0 && chars[0]=='\uFEFF') cursor++;
                    first=false;
                }
                if (cursor==count && !ended) continue;
                // A CR is already a line ending; don't wait for a possible LF after a
                // terminal frame. Its optional LF may arrive in the next network read.
                if (afterReturn && cursor<count)
                {
                    afterReturn=false;
                    if (chars[cursor]=='\n') { cursor++; continue; }
                }
                int start=cursor;
                while (cursor<count && chars[cursor]!='\r' && chars[cursor]!='\n') cursor++;
                int n=cursor-start;
                if (n+(line==null ? 0 : line.Length)>Limit+6) throw TooLarge();
                if (cursor==count && !ended)
                {
                    if (line==null) line=new StringBuilder();
                    line.Append(chars,start,n);
                    continue;
                }
                if (cursor<count) afterReturn=chars[cursor++]=='\r';
                string field=line==null ? new string(chars,start,n) : line.Append(chars,start,n).ToString();
                line=null;
                if (field.Length==0)
                {
                    if (data!=null) return data.ToString().Trim();
                    if (ended) return null;
                    continue;
                }
                if (!field.StartsWith("data:",StringComparison.Ordinal)) continue;
                int offset=field.Length>5 && field[5]==' ' ? 6 : 5;
                if (data==null) data=new StringBuilder();
                else if (data.Length>0) data.Append('\n');
                if (field.Length-offset>Limit-data.Length) throw TooLarge();
                data.Append(field,offset,field.Length-offset);
                if (data.Length==6 && data.ToString()=="[DONE]") return "[DONE]";
            }
        }
    }
}
