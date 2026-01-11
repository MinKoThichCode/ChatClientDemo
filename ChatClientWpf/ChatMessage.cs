using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ChatClientWpf
{
    public class ChatMessage
    {
        public string Sender { get; set; } = "";
        public string Type { get; set; } = "";   // "Text" / "Image" / "Gif"
        public string? Text { get; set; }
        public string? FilePath { get; set; }

        public bool IsMine { get; set; }         // for bubble align right

        public bool HasText => !string.IsNullOrWhiteSpace(Text);
        public bool HasFile => !string.IsNullOrWhiteSpace(FilePath);
    }
}
