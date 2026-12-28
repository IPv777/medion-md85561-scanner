using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

class ProcessSlide
{
    static void Main(string[] args)
    {
        string inPath = args[0];
        string rawOut = args[1];
        string niceOut = args[2];
        int w = 2592, h = 1944;
        int frameSize = w * h;
        byte[] all = File.ReadAllBytes(inPath);
        int off = (all.Length / frameSize - 1) * frameSize;

        // BGGR demosaic
        byte[] rgb = new byte[w * h * 3];
        double rSum = 0, gSum = 0, bSum = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int xl = x > 0 ? x - 1 : x + 1;
                int xr = x < w - 1 ? x + 1 : x - 1;
                int yt = y > 0 ? y - 1 : y + 1;
                int yb = y < h - 1 ? y + 1 : y - 1;
                int p0 = all[off + y * w + x];
                int l = all[off + y * w + xl];
                int ri = all[off + y * w + xr];
                int t = all[off + yt * w + x];
                int bt = all[off + yb * w + x];
                int tl = all[off + yt * w + xl];
                int tr = all[off + yt * w + xr];
                int bl = all[off + yb * w + xl];
                int br = all[off + yb * w + xr];

                int r, g, b;
                int px = x & 1, py = y & 1;
                if (py == 0 && px == 0) { b = p0; g = (l + ri + t + bt) >> 2; r = (tl + tr + bl + br) >> 2; }
                else if (py == 1 && px == 1) { r = p0; g = (l + ri + t + bt) >> 2; b = (tl + tr + bl + br) >> 2; }
                else if (py == 1 && px == 0) { g = p0; r = (l + ri) >> 1; b = (t + bt) >> 1; }
                else { g = p0; b = (l + ri) >> 1; r = (t + bt) >> 1; }

                int i = (y * w + x) * 3;
                rgb[i] = (byte)b;
                rgb[i + 1] = (byte)g;
                rgb[i + 2] = (byte)r;
                rSum += r; gSum += g; bSum += b;
            }
        }

        // Save upright raw demosaiced (rotate 90 CCW)
        SaveBitmap(rgb, w, h, rawOut, true);

        // Build gentle gamma LUT (1/1.75) for natural slide shadow detail
        byte[] lut = new byte[256];
        for (int v = 0; v < 256; v++)
        {
            double x = v / 255.0;
            // Mild shadow lift + soft toe
            double yv = Math.Pow(x, 1.0 / 1.75);
            lut[v] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(yv * 255.0)));
        }

        // Subtle saturation boost on nice version (1.15)
        byte[] nice = new byte[w * h * 3];
        for (int i = 0; i < nice.Length; i += 3)
        {
            double b = lut[rgb[i]];
            double g = lut[rgb[i + 1]];
            double r = lut[rgb[i + 2]];
            double lum = 0.299 * r + 0.587 * g + 0.114 * b;
            double sat = 1.15;
            nice[i] = Clamp(lum + (b - lum) * sat);
            nice[i + 1] = Clamp(lum + (g - lum) * sat);
            nice[i + 2] = Clamp(lum + (r - lum) * sat);
        }
        SaveBitmap(nice, w, h, niceOut, true);
        Console.WriteLine("Saved raw: " + rawOut);
        Console.WriteLine("Saved nice: " + niceOut);
    }

    static byte Clamp(double v)
    {
        if (v < 0) return 0;
        if (v > 255) return 255;
        return (byte)Math.Round(v);
    }

    static void SaveBitmap(byte[] bgr, int w, int h, string path, bool rotate90CCW)
    {
        using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
        {
            var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(bgr, y * w * 3, IntPtr.Add(bd.Scan0, y * bd.Stride), w * 3);
            }
            bmp.UnlockBits(bd);
            if (rotate90CCW) bmp.RotateFlip(RotateFlipType.Rotate270FlipNone);
            bmp.Save(path, ImageFormat.Png);
        }
    }
}
