using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Badge.Core.Model
{
    public class EmployeeBadgeData
    {
        public int EmployeeId { get; set; }

        public string FullName { get; set; } = "";
        public string Title { get; set; } = "";
        public string Office { get; set; } = "";

        // Photo: provide ONE (or more—first non-empty wins)
        public byte[]? PhotoBytes { get; set; }       // EF VARBINARY(MAX) -> byte[]
        public string? PhotoHex { get; set; }         // "0x..." hex text (optional)
        public string? PhotoBase64 { get; set; }      // base64 or data:image/...;base64,....
        public string? PhotoPath { get; set; }        // local file path (optional)
    }
}
