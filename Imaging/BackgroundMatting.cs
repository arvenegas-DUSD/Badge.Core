using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Badge.Core.Imaging
{
    internal static class BackgroundMatting
    {
        // Reuse the session (thread-safe for Run)
        private static InferenceSession? _session;
        private static string? _loadedPath;
        private static readonly object _gate = new();

        public static void EnsureModelLoaded(string modelPath)
        {
            if (_session != null && string.Equals(_loadedPath, modelPath, StringComparison.OrdinalIgnoreCase)) return;
            lock (_gate)
            {
                _session?.Dispose();
                var so = new SessionOptions(); // CPU; add EPs if you have CUDA
                _session = new InferenceSession(modelPath, so);
                _loadedPath = modelPath;
            }
        }

        /// <summary>
        /// Runs U2Net / U2Netp (input 1x3x320x320 float [0..1], output 1x1x320x320).
        /// Returns a 32bpp ARGB bitmap where alpha = matte, RGB = original.
        /// </summary>
        public static Bitmap RemoveBackgroundU2Net(Image source, string modelPath)
        {
            EnsureModelLoaded(modelPath);
            if (_session == null) throw new InvalidOperationException("U2Net session not loaded.");

            using var srcBmp = Ensure32bppArgb(source);

            // 1) Preprocess to 320x320 CHW [0..1]
            using var resized = new Bitmap(320, 320, PixelFormat.Format32bppArgb);
            using (var gg = Graphics.FromImage(resized))
            {
                gg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                gg.DrawImage(srcBmp, 0, 0, 320, 320);
            }

            var input = new DenseTensor<float>(new[] { 1, 3, 320, 320 }); // CHW
            var rect = new Rectangle(0, 0, 320, 320);
            var data = resized.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                unsafe
                {
                    byte* basePtr = (byte*)data.Scan0.ToPointer();
                    for (int y = 0; y < 320; y++)
                    {
                        byte* row = basePtr + y * stride;
                        for (int x = 0; x < 320; x++)
                        {
                            int b = row[x * 4 + 0];
                            int g = row[x * 4 + 1];
                            int r = row[x * 4 + 2];

                            // Normalize to [0,1] in RGB order (U2Net is trained on RGB)
                            int idx = y * 320 + x;
                            input[0, 0, y, x] = r / 255f;
                            input[0, 1, y, x] = g / 255f;
                            input[0, 2, y, x] = b / 255f;
                        }
                    }
                }
            }
            finally { resized.UnlockBits(data); }

            // 2) Inference
            var inputName = _session!.InputMetadata.Keys.First();
            using var results = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(inputName, input) });
            var output = results.First().AsTensor<float>(); // 1x1x320x320

            // 3) Convert output matte to a grayscale bitmap (320x320)
            using var matte320 = new Bitmap(320, 320, PixelFormat.Format32bppArgb);
            var rect2 = new Rectangle(0, 0, 320, 320);
            var d2 = matte320.LockBits(rect2, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = d2.Stride;
                unsafe
                {
                    byte* basePtr = (byte*)d2.Scan0.ToPointer();
                    for (int y = 0; y < 320; y++)
                        for (int x = 0; x < 320; x++)
                        {
                            float a = output[0, 0, y, x]; // [0..1]
                            byte v = (byte)Math.Clamp((int)(a * 255f), 0, 255);
                            int off = y * stride + x * 4;
                            basePtr[off + 0] = v; // B
                            basePtr[off + 1] = v; // G
                            basePtr[off + 2] = v; // R
                            basePtr[off + 3] = 255;
                        }
                }
            }
            finally { matte320.UnlockBits(d2); }

            // 4) Upscale matte to source size
            var w = srcBmp.Width; var h = srcBmp.Height;
            using var matte = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g2 = Graphics.FromImage(matte))
            {
                g2.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g2.DrawImage(matte320, 0, 0, w, h);
            }

            // 5) Compose: RGB from source, Alpha from matte.R
            var result = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var sData = srcBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var mData = matte.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var rData = result.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int sStride = sData.Stride, mStride = mData.Stride, rStride = rData.Stride;
                unsafe
                {
                    byte* sBase = (byte*)sData.Scan0.ToPointer();
                    byte* mBase = (byte*)mData.Scan0.ToPointer();
                    byte* rBase = (byte*)rData.Scan0.ToPointer();
                    for (int y = 0; y < h; y++)
                    {
                        byte* sRow = sBase + y * sStride;
                        byte* mRow = mBase + y * mStride;
                        byte* rRow = rBase + y * rStride;
                        for (int x = 0; x < w; x++)
                        {
                            // source: B,G,R,A ; matte: grayscale in R channel
                            byte B = sRow[x * 4 + 0];
                            byte G = sRow[x * 4 + 1];
                            byte R = sRow[x * 4 + 2];
                            byte A = mRow[x * 4 + 2]; // use Red

                            rRow[x * 4 + 0] = B;
                            rRow[x * 4 + 1] = G;
                            rRow[x * 4 + 2] = R;
                            rRow[x * 4 + 3] = A;
                        }
                    }
                }
            }
            finally
            {
                srcBmp.UnlockBits(sData);
                matte.UnlockBits(mData);
                result.UnlockBits(rData);
            }

            return result;
        }

        private static Bitmap Ensure32bppArgb(Image img)
        {
            if (img is Bitmap b && b.PixelFormat == PixelFormat.Format32bppArgb) return (Bitmap)b.Clone();
            var copy = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(copy);
            g.DrawImage(img, 0, 0, img.Width, img.Height);
            return copy;
        }
    }
}
