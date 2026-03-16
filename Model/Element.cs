using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json.Serialization;

namespace Badge.Core.Model
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum ElementType { Text, Image }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum TextAlign { Left, Center, Right }

    public class Element
    {
        public ElementType Type { get; set; } = ElementType.Text;

        // Data binding
        public string? Field { get; set; }              // e.g., "FullName", "PhotoBytes", "PhotoHex"
        public string? StaticValue { get; set; }        // use this if Field is null

        // Placement/size (px)
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }                  // for text box width or image width
        public int Height { get; set; }                 // for text box height or image height

        // Text styling
        public string? Font { get; set; }               // e.g., "Segoe UI"
        public float? Size { get; set; }                // points
        public bool? Bold { get; set; }
        public string? Color { get; set; }              // "#000000"

        public TextAlign? Align { get; set; }           // Left/Center/Right
        public bool? ShrinkToFit { get; set; }          // reduce font size to fit Width
        public float? MinSize { get; set; }
        public int? MaxLines { get; set; }
        public string? Transform { get; set; }

        // Image styling
        public int? BorderRadius { get; set; }          // px for rounded corners

        public bool? AutoRotateToFit { get; set; }      // rotate 90° if image orientation mismatches the destinatio
        public float? RotationDeg { get; set; }         // optional per-image rotation (e.g., 90)
        public string? ObjectFit { get; set; }          // "cover" (default) or "contain"

        public bool? RemoveBackground { get; set; }
        public string? RemoveBackgroundMode { get; set; } // "ml" | "fast" | null
    }
}
