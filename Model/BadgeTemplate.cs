using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json.Serialization;

namespace Badge.Core.Model
{
    public class BadgeTemplate
    {
        public string TemplateCode { get; set; } = "DefaultPortrait";

        // Portrait CR80 by default (3.375" x 2.125" @ 300dpi => 638 x 1013), flip for landscape.
        public int WidthPx { get; set; } = 638;
        public int HeightPx { get; set; } = 1013;
        public int Dpi { get; set; } = 300;

        public CanvasDefinition Front { get; set; } = new();
        public CanvasDefinition? Back { get; set; }
    }
}
