using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class TextTranslation
{
    internal static readonly string[] Languages={"简体中文","英语","日语","韩语"};
    static readonly string[] Codes={"zh-CN","en","ja","ko"};
    static readonly HttpClient client=new HttpClient {Timeout=TimeSpan.FromSeconds(20)};

    internal static int Detect(string text)
    {
        int han=0,latin=0,kana=0,hangul=0;
        foreach(char c in text){
            if((c>='\u3041' && c<='\u30fa')||(c>='\uff66' && c<='\uff9f'))kana++;
            else if((c>='\uac00' && c<='\ud7a3')||(c>='\u1100' && c<='\u11ff')||(c>='\u3131' && c<='\u318e'))hangul++;
            else if((c>='\u3400' && c<='\u9fff')||(c>='\uf900' && c<='\ufaff'))han++;
            else if((c>='a' && c<='z')||(c>='A' && c<='Z')||(c>='\u00c0' && c<='\u024f' && char.IsLetter(c)))latin++;
        }
        if(hangul>kana && hangul*2>=latin)return 3;
        if(kana>0 && (kana+han)*2>=latin)return 2;
        if(han>0 && han*2>=latin)return 0;
        return latin>0?1:-1;
    }

    internal static async Task<string> TranslateAsync(string input,int from,int to,CancellationToken cancellation)
    {
        if(from==to)return input;
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var results=new List<string>();
        var json=new JavaScriptSerializer();
        foreach(string part in Segments(input)){
            cancellation.ThrowIfCancellationRequested();
            string url="https://api.mymemory.translated.net/get?q="+Uri.EscapeDataString(part)+"&langpair="+Uri.EscapeDataString(Codes[from]+"|"+Codes[to]);
            using(var response=await client.GetAsync(url,cancellation).ConfigureAwait(false)){
                response.EnsureSuccessStatusCode();
                string body=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var result=json.Deserialize<Dictionary<string,object>>(body);
                if(Convert.ToString(result["responseStatus"])!="200")throw new InvalidOperationException("翻译服务返回："+Convert.ToString(result["responseDetails"]));
                var data=(Dictionary<string,object>)result["responseData"];
                results.Add(WebUtility.HtmlDecode(Convert.ToString(data["translatedText"])));
            }
        }
        return string.Join(Environment.NewLine,results);
    }

    static IEnumerable<string> Segments(string text)
    {
        // Keep text elements intact and prefer breaking at sentence or word boundaries.
        var elements=StringInfo.GetTextElementEnumerator(text);
        var chunk=new StringBuilder();
        int bytes=0,breakAt=0,breakBytes=0;
        while(elements.MoveNext()){
            string element=elements.GetTextElement();
            int size=Encoding.UTF8.GetByteCount(element);
            if(size>480)throw new InvalidOperationException("文字包含过长的组合字符。");
            if(bytes+size>480){
                int count=breakAt>0 && breakBytes>=120 && bytes-breakBytes+size<=480?breakAt:chunk.Length;
                yield return chunk.ToString(0,count).Trim();
                bytes-=count==chunk.Length?bytes:breakBytes;
                chunk.Remove(0,count);breakAt=breakBytes=0;
            }
            chunk.Append(element);bytes+=size;
            if(char.IsWhiteSpace(element[0]) || "。！？；.!?;".IndexOf(element[0])>=0){
                breakAt=chunk.Length;breakBytes=bytes;
            }
        }
        if(chunk.Length>0){
            string remaining=chunk.ToString().Trim();
            if(remaining.Length>0)yield return remaining;
        }
    }
}
