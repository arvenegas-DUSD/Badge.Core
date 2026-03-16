using Badge.Core.Imaging;
using Badge.Core.Model;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static System.Net.Mime.MediaTypeNames;
using Font = System.Drawing.Font;
using Image = System.Drawing.Image;

namespace Badge.Core.Rendering
{
    public static class BadgeRenderer
    {
        public static BadgeTemplate LoadTemplateFromJson(string json) =>
        JsonSerializer.Deserialize<BadgeTemplate>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        ?? new BadgeTemplate();

        public static Bitmap RenderFront(BadgeTemplate tpl, EmployeeBadgeData data, string assetsBasePath = "") =>
            RenderCanvas(tpl, tpl.Front, data, assetsBasePath, tpl);

        public static Bitmap? RenderBack(BadgeTemplate tpl, EmployeeBadgeData data, string assetsBasePath = "") =>
            tpl.Back is null ? null : RenderCanvas(tpl, tpl.Back, data, assetsBasePath, tpl);

        // ---- internal ----
        private static Bitmap RenderCanvas(BadgeTemplate tpl, CanvasDefinition canvas, EmployeeBadgeData data, string assetsBasePath, BadgeTemplate root)
        {
            var bmp = new Bitmap(root.WidthPx, root.HeightPx, PixelFormat.Format32bppArgb);
            bmp.SetResolution(root.Dpi, root.Dpi);

            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            g.Clear(ParseColor(canvas.BackgroundColor) ?? Color.White);

            // background image (optional)
            if (!string.IsNullOrWhiteSpace(canvas.BackgroundImage))
            {
                var bgPath = ResolvePath(canvas.BackgroundImage!, assetsBasePath);
                if (File.Exists(bgPath))
                {
                    using var bg = Image.FromFile(bgPath);
                    g.DrawImage(bg, new Rectangle(0, 0, bmp.Width, bmp.Height));
                }
            }

            foreach (var el in canvas.Elements)
            {
                switch (el.Type)
                {
                    case ElementType.Image:
                        DrawImage(g, el, data, assetsBasePath);
                        break;
                    case ElementType.Text:
                        DrawText(g, el, data);
                        break;
                }
            }

            return bmp;
        }

        private static void DrawText(Graphics g, Element el, EmployeeBadgeData data)
        {
            var text = ResolveValue(el, data) ?? "";
            if (string.IsNullOrWhiteSpace(text)) return;

            // Transform
            switch (el.Transform?.ToLowerInvariant())
            {
                case "upper": text = text.ToUpperInvariant(); break;
                case "lower": text = text.ToLowerInvariant(); break;
                case "TitleCase":
                    text = CultureInfo.CurrentCulture.TextInfo
                                .ToTitleCase(text.ToLower(CultureInfo.CurrentCulture));
                    break;
            }

            var fontName = el.Font ?? "Segoe UI";
            var fontSize = el.Size ?? 22f;
            var minSize = Math.Max(6f, el.MinSize ?? 10f);
            var isBold = el.Bold ?? false;
            using var brush = new SolidBrush(ParseColor(el.Color) ?? Color.Black);
            var style = isBold ? FontStyle.Bold : FontStyle.Regular;

            // Draw at a point if no box
            if (el.Width <= 0 || el.Height <= 0)
            {
                using var font = new Font(fontName, fontSize, style, GraphicsUnit.Point);
                g.DrawString(text, font, brush, new PointF(el.X, el.Y));
                return;
            }

            var rect = new RectangleF(el.X, el.Y, el.Width, el.Height);

            // ----- Align from enum (no string ops) -----
            var alignment = (el.Align ?? TextAlign.Left) switch
            {
                TextAlign.Center => StringAlignment.Center,
                TextAlign.Right => StringAlignment.Far,
                _ => StringAlignment.Near
            };

            // IMPORTANT: do NOT set NoClip. Default flags = 0 will clip to the rectangle.
            var format = new StringFormat
            {
                Alignment = alignment,
                LineAlignment = StringAlignment.Near,
                Trimming = StringTrimming.None
            };

            float size = fontSize;

            if (el.ShrinkToFit == true)
            {
                while (size > minSize)
                {
                    using var testFont = new Font(fontName, size, style, GraphicsUnit.Point);

                    var measureArea = new SizeF(rect.Width, 10000f);
                    var measured = g.MeasureString(
                        text, testFont, measureArea, format,
                        out int charsFitted, out int linesFilled);

                    var lineHeight = testFont.GetHeight(g);

                    // Use the larger of measured height and lines*lineHeight, plus a small fudge
                    var drawHeight = Math.Max(measured.Height, linesFilled * lineHeight) + 4f;

                    bool linesOk = !(el.MaxLines is int max) || linesFilled <= max;
                    bool heightOk = drawHeight <= rect.Height;

                    if (linesOk && heightOk) break;
                    size -= 0.5f;
                }
            }
            else
            {
                format.Trimming = StringTrimming.EllipsisWord;
            }

            using var finalFont = new Font(fontName, Math.Max(size, minSize), style, GraphicsUnit.Point);
            g.DrawString(text, finalFont, brush, rect, format);
        }

        private static void DrawImage(Graphics g, Element el, EmployeeBadgeData data, string assetsBasePath)
        {
            var val = ResolveValue(el, data);
            using var img = TryLoadImageFlexible(val, data, assetsBasePath);
            if (img == null) return;

            // --- Background removal selection ---
            Image toDraw = img;
            if (string.Equals(el.RemoveBackgroundMode, "ml", StringComparison.OrdinalIgnoreCase))
            {
                // resolve model path under webroot/assets
                var modelPath = System.IO.Path.Combine(assetsBasePath, "assets", "models", "u2net_human_seg.onnx");
                toDraw = BackgroundMatting.RemoveBackgroundU2Net(img, modelPath);
            }
            else if (string.Equals(el.RemoveBackgroundMode, "fast", StringComparison.OrdinalIgnoreCase) || (el.RemoveBackground ?? false))
            {
                toDraw = RemoveBackgroundFromCorners(img, tolerance: 34); // your fast flood-fill
            }

            try
            {
                var dest = new RectangleF(el.X, el.Y, Math.Max(el.Width, 1), Math.Max(el.Height, 1));

                // --- Decide rotation (auto vs manual) ---
                float rotation = 0f;
                if (el.AutoRotateToFit == true)
                {
                    bool destPortrait = dest.Height >= dest.Width;
                    bool imgPortrait = toDraw.Height >= toDraw.Width;
                    if (destPortrait != imgPortrait) rotation = 90f;
                }
                if (el.RotationDeg.HasValue)
                    rotation = el.RotationDeg.Value; // manual wins

                // --- Rotate the bitmap itself to a right angle (0/90/180/270) ---
                if (Math.Abs(rotation) > 0.01f)
                {
                    // snap to nearest 90°
                    var normalized = (rotation % 360 + 360) % 360;
                    int steps = (int)Math.Round(normalized / 90f) % 4;
                    var rf = steps switch
                    {
                        1 => RotateFlipType.Rotate90FlipNone,
                        2 => RotateFlipType.Rotate180FlipNone,
                        3 => RotateFlipType.Rotate270FlipNone,
                        _ => RotateFlipType.RotateNoneFlipNone
                    };

                    if (rf != RotateFlipType.RotateNoneFlipNone)
                    {
                        // rotate in place; if we created a new bitmap above, it's safe to mutate
                        toDraw.RotateFlip(rf);
                    }
                }

                // --- Compute object-fit (cover/contain) with the rotated dimensions ---
                var fit = (el.ObjectFit ?? "cover").ToLowerInvariant();
                RectangleF drawRect;
                if (fit == "contain")
                {
                    var scale = Math.Min(dest.Width / toDraw.Width, dest.Height / toDraw.Height);
                    var w = toDraw.Width * scale; var h = toDraw.Height * scale;
                    drawRect = new RectangleF(dest.X + (dest.Width - w) / 2f, dest.Y + (dest.Height - h) / 2f, w, h);
                }
                else // "cover"
                {
                    var scale = Math.Max(dest.Width / toDraw.Width, dest.Height / toDraw.Height);
                    var w = toDraw.Width * scale; var h = toDraw.Height * scale;
                    drawRect = new RectangleF(dest.X + (dest.Width - w) / 2f, dest.Y + (dest.Height - h) / 2f, w, h);
                }

                // quality + optional rounded-rect clip
                var state = g.Save();
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;

                if (el.BorderRadius is int br && br > 0)
                    using (var gp = RoundedRect(Rectangle.Round(dest), br))
                        g.SetClip(gp, System.Drawing.Drawing2D.CombineMode.Replace);

                // draw with no further transforms (no skew)
                g.DrawImage(toDraw, drawRect);
                g.Restore(state);
            }
            finally
            {
                if (!ReferenceEquals(toDraw, img)) toDraw.Dispose();
            }
        }

        // ---- value resolution & image loading ----
        private static string? ResolveValue(Element el, EmployeeBadgeData data)
        {
            if (!string.IsNullOrWhiteSpace(el.StaticValue)) return el.StaticValue;
            if (string.IsNullOrWhiteSpace(el.Field)) return null;

            return el.Field switch
            {
                "FullName" => data.FullName,
                "Title" => data.Title,

                "PhotoPath" => data.PhotoPath,
                "PhotoBase64" => data.PhotoBase64,
                "PhotoHex" => data.PhotoHex,

                // "PhotoBytes" is handled directly in loader
                "EmployeeId" => data.EmployeeId.ToString(),
                _ => GetByReflection(data, el.Field)
            };
        }

        private static string? GetByReflection(object obj, string field)
        {
            var pi = obj.GetType().GetProperty(field);
            var val = pi?.GetValue(obj);
            return val?.ToString();
        }

        private static Image? TryLoadImageFlexible(string? value, EmployeeBadgeData data, string assetsBasePath)
        {
            // --- 1) If the element provided a value (path/base64/hex/data URI), try that first ---
            if (!string.IsNullOrWhiteSpace(value))
            {
                // data:image/...;base64,....
                if (value.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
                {
                    var comma = value.IndexOf(',');
                    if (comma >= 0) return ImageFromBase64(value[(comma + 1)..]);
                }

                // hex 0x....
                if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    var bytes = HexToBytes(value);
                    if (bytes is { Length: > 0 }) return ImageFromBytes(bytes);
                }

                // raw base64 heuristic
                bool looksBase64 = value.Length > 100 && value.IndexOfAny(new[] { '\\', '/', ':', '.' }) == -1;
                if (looksBase64)
                {
                    var img = ImageFromBase64(value);
                    if (img != null) return img;
                }

                // file path (relative to assetsBasePath)
                var path = ResolvePath(value, assetsBasePath);
                if (File.Exists(path)) return Image.FromFile(path);
            }

            // --- 2) Fall back to employee photo fields ---
            if (data.PhotoBytes is { Length: > 0 }) return ImageFromBytes(data.PhotoBytes);

            if (!string.IsNullOrWhiteSpace(data.PhotoHex))
            {
                var bytes = HexToBytes(data.PhotoHex);
                if (bytes is { Length: > 0 }) return ImageFromBytes(bytes);
            }

            if (!string.IsNullOrWhiteSpace(data.PhotoBase64))
            {
                var img = ImageFromBase64(data.PhotoBase64);
                if (img != null) return img;
            }

            if (!string.IsNullOrWhiteSpace(data.PhotoPath))
            {
                var path = ResolvePath(data.PhotoPath, assetsBasePath);
                if (File.Exists(path)) return Image.FromFile(path);
            }

            return null;
        }

        private static Image? ImageFromBytes(byte[] bytes)
        {
            try
            {
                var ms = new MemoryStream(bytes, writable: false);
                var img = Image.FromStream(ms, useEmbeddedColorManagement: true, validateImageData: true);
                FixOrientation(img);
                return img;
            }
            catch { return null; }
        }

        private static Image? ImageFromBase64(string base64)
        {
            try
            {
                base64 = base64.Trim().Trim('"');
                var bytes = Convert.FromBase64String(base64);
                return ImageFromBytes(bytes); // already fixes orientation
            }
            catch { return null; }
        }

        private static byte[]? HexToBytes(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
            if (hex.Length % 2 != 0) return null;

            try
            {
                var bytes = new byte[hex.Length / 2];
                for (int i = 0; i < bytes.Length; i++)
                    bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                return bytes;
            }
            catch { return null; }
        }

        // ---- utils ----
        private static string ResolvePath(string path, string baseDir)
        {
            if (Path.IsPathRooted(path)) return path;
            if (string.IsNullOrWhiteSpace(baseDir)) return Path.GetFullPath(path);
            return Path.GetFullPath(Path.Combine(baseDir, path));
        }

        private static Color? ParseColor(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            try { return ColorTranslator.FromHtml(hex); } catch { return null; }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // Handle EXIF orientation (0x0112)
        private static void FixOrientation(Image img)
        {
            const int ExifOrientationId = 0x0112;
            try
            {
                if (!img.PropertyIdList.Contains(ExifOrientationId)) return;
                var prop = img.GetPropertyItem(ExifOrientationId);
                int orientation = BitConverter.ToUInt16(prop.Value, 0);
                var r = orientation switch
                {
                    2 => RotateFlipType.RotateNoneFlipX,
                    3 => RotateFlipType.Rotate180FlipNone,
                    4 => RotateFlipType.Rotate180FlipX,
                    5 => RotateFlipType.Rotate90FlipX,
                    6 => RotateFlipType.Rotate90FlipNone,   // most common from phones
                    7 => RotateFlipType.Rotate270FlipX,
                    8 => RotateFlipType.Rotate270FlipNone,
                    _ => RotateFlipType.RotateNoneFlipNone
                };
                if (r != RotateFlipType.RotateNoneFlipNone)
                {
                    img.RotateFlip(r);
                    try { img.RemovePropertyItem(ExifOrientationId); } catch { /* ignore */ }
                }
            }
            catch { /* ignore */ }
        }

        private static Image RemoveBackgroundFromCorners(Image source, int tolerance = 32)
        {
            // work on a 32bpp copy
            var bmp = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) g.DrawImage(source, 0, 0, bmp.Width, bmp.Height);

            int w = bmp.Width, h = bmp.Height;
            var rect = new Rectangle(0, 0, w, h);
            var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride, bytes = stride * h;
                var buf = new byte[bytes];
                Marshal.Copy(data.Scan0, buf, 0, bytes);

                bool[] visited = new bool[w * h];
                bool[] mask = new bool[w * h]; // true = background
                var q = new Queue<int>();

                // sample four corners as background reference colors
                int[] seeds = { 0, w - 1, (h - 1) * w, (h - 1) * w + (w - 1) };
                (byte r, byte g, byte b)[] refCols = seeds.Select(idx =>
                {
                    int x = idx % w, y = idx / w;
                    int off = y * stride + x * 4;
                    return (buf[off + 2], buf[off + 1], buf[off + 0]); // R,G,B
                }).ToArray();

                int Tol2 = tolerance * tolerance;

                bool IsBg(int x, int y)
                {
                    int off = y * stride + x * 4;
                    int b = buf[off + 0], g2 = buf[off + 1], r = buf[off + 2];
                    foreach (var (rr, gg, bb) in refCols)
                    {
                        int dr = r - rr, dg = g2 - gg, db = b - bb;
                        if (dr * dr + dg * dg + db * db <= Tol2) return true;
                    }
                    return false;
                }

                void EnqueueIfBg(int x, int y)
                {
                    if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
                    int i = y * w + x;
                    if (visited[i]) return;
                    visited[i] = true;
                    if (IsBg(x, y))
                    {
                        mask[i] = true;
                        q.Enqueue(i);
                    }
                }

                // seed from the whole border (more robust than just 4 corners)
                for (int x = 0; x < w; x++) { EnqueueIfBg(x, 0); EnqueueIfBg(x, h - 1); }
                for (int y = 0; y < h; y++) { EnqueueIfBg(0, y); EnqueueIfBg(w - 1, y); }

                // flood fill
                while (q.Count > 0)
                {
                    int i = q.Dequeue();
                    int x = i % w, y = i / w;
                    EnqueueIfBg(x - 1, y);
                    EnqueueIfBg(x + 1, y);
                    EnqueueIfBg(x, y - 1);
                    EnqueueIfBg(x, y + 1);
                }

                // apply mask: bg -> alpha 0, fg -> alpha 255
                for (int y = 0; y < h; y++)
                {
                    int row = y * w, off = y * stride;
                    for (int x = 0; x < w; x++, off += 4)
                        buf[off + 3] = mask[row + x] ? (byte)0 : (byte)255;
                }

                Marshal.Copy(buf, 0, data.Scan0, bytes);
            }
            finally { bmp.UnlockBits(data); }

            return bmp;
        }

    }
}
