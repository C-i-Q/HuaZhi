using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;

namespace HuaZhi
{
    // Responses can report the same text three ways: deltas, a part's done event, and
    // the completed response. Only a successful response may supply missing characters.
    sealed class ResponseText
    {
        sealed class Part
        {
            public readonly StringBuilder Streamed = new StringBuilder();
            public string Done, Final;
            public bool Refusal;
        }

        readonly SortedDictionary<long,Part> parts = new SortedDictionary<long,Part>();
        string unindexedDone;
        int saved;

        static ChatError Conflict()
        {
            return new ChatError("收到的正文与最终回答不一致，已保留收到的片段。请重试。");
        }

        Part At(int output, int content, bool refusal)
        {
            if (output<0 || content<0) throw Conflict();
            long id=((long)output<<32) | (uint)content;
            Part part;
            if (!parts.TryGetValue(id,out part)) parts.Add(id,part=new Part { Refusal=refusal });
            else if (part.Refusal!=refusal) throw Conflict();
            return part;
        }

        public void Delta(int? output, int? content, string text, bool refusal)
        {
            // An omitted index isn't necessarily zero: output[0] may be a reasoning item.
            // Such providers still have to match the full visible prefix at completion.
            if (string.IsNullOrEmpty(text) || !output.HasValue || !content.HasValue) return;
            At(output.Value,content.Value,refusal).Streamed.Append(text);
        }

        public void Done(int? output, int? content, string text, bool refusal)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!output.HasValue || !content.HasValue)
            {
                if (unindexedDone!=null && unindexedDone!=text) throw Conflict();
                unindexedDone=text;
                return;
            }
            var part=At(output.Value,content.Value,refusal);
            if (part.Done!=null && part.Done!=text) throw Conflict();
            if (part.Done==null) saved+=text.Length;
            if (saved>EventStream.Limit) throw new ChatError("最终回答过大，请分段提问。");
            part.Done=text;
        }

        static object Field(object obj, string name)
        {
            var fields=obj as IDictionary<string,object>;
            object value;
            return fields!=null && fields.TryGetValue(name,out value) ? value : null;
        }

        void ReadMessages(object[] items)
        {
            // Preserve original indexes even when there are reasoning or tool items.
            for (int i=0; i<items.Length; i++)
            {
                object message=items[i];
                if ((Field(message,"type") as string)!="message" || (Field(message,"role") as string)!="assistant") continue;
                string status=Field(message,"status") as string;
                if (status!=null && status!="completed") throw Conflict();
                var content=Field(message,"content") as IList;
                if (content==null) continue;
                for (int j=0; j<content.Count; j++)
                {
                    string type=Field(content[j],"type") as string;
                    if (type!="output_text" && type!="refusal") continue;
                    var text=Field(content[j],type=="refusal" ? "refusal" : "text") as string;
                    if (text!=null) At(i,j,type=="refusal").Final=text;
                }
            }
        }

        public string Suffix(object[] items, StringBuilder visible)
        {
            // Omitting output is common in streaming gateways; an explicit empty list
            // instead contradicts any text that has already arrived.
            bool snapshot=items!=null;
            if (!snapshot && saved==0)
                return unindexedDone==null ? null : Missing(unindexedDone,visible);
            if (snapshot) ReadMessages(items);
            var full=new StringBuilder();
            foreach (var part in parts.Values)
            {
                string shown=part.Streamed.ToString();
                string last=snapshot ? part.Final : part.Done ?? shown;
                if (last==null || (part.Done!=null && part.Done!=last) || !last.StartsWith(shown,StringComparison.Ordinal))
                    throw Conflict();
                full.Append(last);
            }
            string result=full.ToString();
            if (unindexedDone!=null && unindexedDone!=result) throw Conflict();
            return Missing(result,visible);
        }

        // A missing middle segment cannot be repaired by appending to the last one.
        static string Missing(string result, StringBuilder visible)
        {
            if (!result.StartsWith(visible.ToString(),StringComparison.Ordinal)) throw Conflict();
            return result.Substring(visible.Length);
        }
    }
}
