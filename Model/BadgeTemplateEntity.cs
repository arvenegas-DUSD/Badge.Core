using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Badge.Core.Model
{
    public class BadgeTemplateEntity
    {
        [Key]
        public int BadgeTemplateId { get; set; }
        public string TemplateCode { get; set; } = "";
        public string DisplayName { get; set; } = "";

        public int WidthPx { get; set; } = 638;
        public int HeightPx { get; set; } = 1013;
        public int Dpi { get; set; } = 300;

        public string? FrontJson { get; set; }        // serialized BadgeTemplate.Front
        public string? BackJson { get; set; }         // serialized BadgeTemplate.Back
        public bool IsActive { get; set; } = true;

        public DateTime CreatedOn { get; set; } = DateTime.Now;
        public string? CreatedBy { get; set; }
    }
}
