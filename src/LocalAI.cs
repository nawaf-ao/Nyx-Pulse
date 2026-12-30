using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

public static partial class Health
{
    const int ModelReplyLimit=65536;

    public static string LocalAI()
    {
        return "NVIDIA compute: " + Optional(Nvidia) + Environment.NewLine + "Ollama: " + Optional(Ollama);
    }

    static string Ollama() { return Models(ModelJson()); }
    static string Models(string json)
    {
        var items=LoadedModels(json);
        return items.Count==0 ? "none loaded" : string.Join(", ",items);
    }
    internal static List<string> LoadedModels(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length>ModelReplyLimit) throw new InvalidDataException();
        var parser=new JavaScriptSerializer { MaxJsonLength=ModelReplyLimit, RecursionLimit=24 };
        var root=parser.DeserializeObject(json) as Dictionary<string,object>;
        object rows;
        if (root==null || !root.TryGetValue("models",out rows)) throw new InvalidDataException();
        var items=rows as object[];
        if (items==null || items.Length>128) throw new InvalidDataException();
        var names=new List<string>();
        foreach (object row in items)
        {
            var item=row as Dictionary<string,object>;
            object label,amount;
            if (item==null || (!item.TryGetValue("name",out label) && !item.TryGetValue("model",out label)))
                throw new InvalidDataException();
            var name=label as string;
            if (name==null || name.Length>256) throw new InvalidDataException();
            name=Regex.Replace(name,@"[\p{C}\p{Z}]+"," ").Trim();
            if (name.Length==0) throw new InvalidDataException();
            long bytes;
            if (item.TryGetValue("size_vram",out amount) &&
                long.TryParse(Convert.ToString(amount,CultureInfo.InvariantCulture), NumberStyles.None, CultureInfo.InvariantCulture,out bytes))
                name+="   ·   "+(bytes/1073741824d).ToString("0.0")+" GiB VRAM";
            names.Add(name);
        }
        return names;
    }

    // Use the fixed loopback endpoint. No DNS resolution, proxy, redirects,
    // authentication or request payload. Bound the whole read even for slow replies.
    internal static string ModelJson(CancellationToken token=default(CancellationToken))
    {
        var request=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/ps");
        request.Proxy=null;
        request.AllowAutoRedirect=false;
        request.UseDefaultCredentials=false;
        request.Timeout=request.ReadWriteTimeout=1200;
        request.MaximumResponseHeadersLength=16;
        token.ThrowIfCancellationRequested();
        using (token.Register(request.Abort))
        using (var deadline=new Timer(_=>request.Abort(),null,2500,Timeout.Infinite))
        using (var response=(HttpWebResponse)request.GetResponse())
        {
            if (response.StatusCode!=HttpStatusCode.OK || response.ContentLength>ModelReplyLimit)
                throw new InvalidDataException();
            using (var stream=response.GetResponseStream())
            {
                var bytes=new byte[ModelReplyLimit+1];
                int read,count=0;
                while ((read=stream.Read(bytes,count,bytes.Length-count))>0)
                {
                    count+=read;
                    if (count>ModelReplyLimit) throw new InvalidDataException();
                }
                return new UTF8Encoding(false,true).GetString(bytes,0,count);
            }
        }
    }
}
