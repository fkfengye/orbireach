using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace RemoteLink
{
    internal sealed class MediaPageProtocol
    {
        internal static readonly Uri PageUri = new Uri("https://remotehub-media.local/index.html");
        private const int MaxMessageCharacters = 100000;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 131072 };

        internal static bool IsLocalPage(string source)
        {
            return String.Equals(source, PageUri.AbsoluteUri, StringComparison.Ordinal);
        }

        internal Dictionary<string, object> Decode(string source, string raw, string sessionId, out string kind)
        {
            kind = null;
            if (!IsLocalPage(source) || raw == null || raw.Length > MaxMessageCharacters) return null;
            var message = serializer.Deserialize<Dictionary<string, object>>(raw);
            if (message == null || !message.ContainsKey("type")) return null;
            kind = Convert.ToString(message["type"]);
            if (kind == "ready") return message;
            if (!message.ContainsKey("sessionId") || Convert.ToString(message["sessionId"]) != sessionId) return null;
            return message;
        }

        internal string Encode(object message)
        {
            return serializer.Serialize(message);
        }
    }
}
