using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Badge.Core.Model
{
    public class CanvasDefinition
    {
        public string? BackgroundColor { get; set; }   // e.g., "#FFFFFF"
        public string? BackgroundImage { get; set; }   // path or relative path (optional)
        public List<Element> Elements { get; set; } = new();
    }
}
