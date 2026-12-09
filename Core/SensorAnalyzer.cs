using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AlphaCheck.Core;

public enum SensorCheckMode
{
    HotPixel,
    Dust,
}

public sealed record SensorPoint(int Index, string Coordinates, string Metric, string Note, int DrawX, int DrawY);

public sealed record SensorAnalysisResult(
    string StatusText,
    string DimensionsText,
    string MeanLumaText,
    int TotalDetected,
    IReadOnlyList<SensorPoint> TopPoints,
    BitmapSource RenderedBitmap
);

public static class SensorAnalyzer
{
    public static BitmapSource DecodeBitmap(byte[] imageBytes)
    {
        using var ms = new MemoryStream(imageBytes);
        var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = dec.Frames[0];
        frame.Freeze();
        return frame;
    }

    public static SensorAnalysisResult Analyze(
        BitmapSource source,
        SensorCheckMode mode,
        int sensitivity,
        bool showOriginal)
    {
        int origW = source.PixelWidth;
        int origH = source.PixelHeight;
        double scale = origW > 1200 ? 1200.0 / origW : 1.0;

        BitmapSource working = scale < 1.0
            ? new TransformedBitmap(source, new ScaleTransform(scale, scale))
            : source;

        var bgra = new FormatConvertedBitmap(working, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth;
        int h = bgra.PixelHeight;
        int stride = w * 4;
        byte[] srcPx = new byte[h * stride];
        bgra.CopyPixels(srcPx, stride, 0);

        int total = w * h;
        var luma = new float[total];
        double lumaSum = 0;

        for (int i = 0, p = 0; i < srcPx.Length; i += 4, p++)
        {
            float y = 0.0722f * srcPx[i] + 0.7152f * srcPx[i + 1] + 0.2126f * srcPx[i + 2];
            luma[p] = y;
            lumaSum += y;
        }
        double meanLuma = lumaSum / Math.Max(1, total);

        byte[] outPx = showOriginal ? (byte[])srcPx.Clone() : new byte[srcPx.Length];
        var rawHits = new List<(int X, int Y, int OrigX, int OrigY, string Metric, string Note, double Score)>();

        if (mode == SensorCheckMode.HotPixel)
        {
            double threshold = Math.Max(30, 145 - sensitivity);
            var visited = new bool[total];

            if (!showOriginal)
            {
                for (int i = 0; i < srcPx.Length; i += 4)
                {
                    outPx[i] = (byte)Math.Min(255, srcPx[i] * 3);
                    outPx[i + 1] = (byte)Math.Min(255, srcPx[i + 1] * 3);
                    outPx[i + 2] = (byte)Math.Min(255, srcPx[i + 2] * 3);
                    outPx[i + 3] = 255;
                }
            }

            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    int idx = y * w + x;
                    if (visited[idx]) continue;
                    float val = luma[idx];
                    float bg = (luma[idx - 1] + luma[idx + 1] + luma[idx - w] + luma[idx + w]) * 0.25f;
                    double delta = val - bg;

                    if (delta > threshold && val > meanLuma + threshold * 0.7)
                    {
                        for (int dy = -2; dy <= 2; dy++)
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                int ny = y + dy, nx = x + dx;
                                if (ny >= 0 && ny < h && nx >= 0 && nx < w) visited[ny * w + nx] = true;
                            }

                        int p4 = idx * 4;
                        rawHits.Add((
                            x, y,
                            (int)Math.Round(x / scale),
                            (int)Math.Round(y / scale),
                            $"RGB({srcPx[p4 + 2]},{srcPx[p4 + 1]},{srcPx[p4]})",
                            delta > threshold * 1.8 ? "Hot pixel kuat" : "Piksel terang anomali",
                            delta
                        ));
                    }
                }
            }
        }
        else
        {
            // Local 32px block mean removes lens vignetting cleanly so dust spots isolate accurately.
            const int block = 32;
            int gw = (w + block - 1) / block;
            int gh = (h + block - 1) / block;
            var gridMean = new double[gw * gh];
            var gridCnt = new int[gw * gh];

            for (int y = 0; y < h; y++)
            {
                int gy = y / block;
                for (int x = 0; x < w; x++)
                {
                    int gi = gy * gw + x / block;
                    gridMean[gi] += luma[y * w + x];
                    gridCnt[gi]++;
                }
            }
            for (int i = 0; i < gridMean.Length; i++)
                gridMean[i] = gridCnt[i] > 0 ? gridMean[i] / gridCnt[i] : meanLuma;

            double dustThreshold = Math.Max(8.0, 42.0 - sensitivity * 0.28);
            var visited = new bool[total];

            for (int y = 0; y < h; y++)
            {
                int gy = y / block;
                for (int x = 0; x < w; x++)
                {
                    int idx = y * w + x;
                    double localBg = gridMean[gy * gw + x / block];
                    double diff = localBg - luma[idx];

                    if (!showOriginal)
                    {
                        byte v = (byte)Math.Clamp((int)Math.Round(180.0 - diff * 7.0), 0, 255);
                        int p4 = idx * 4;
                        outPx[p4] = v;
                        outPx[p4 + 1] = v;
                        outPx[p4 + 2] = v;
                        outPx[p4 + 3] = 255;
                    }

                    if (x >= 2 && x < w - 2 && y >= 2 && y < h - 2 && diff > dustThreshold && !visited[idx])
                    {
                        int darkCount = 0;
                        for (int dy = -12; dy <= 12; dy++)
                            for (int dx = -12; dx <= 12; dx++)
                            {
                                int ny = y + dy, nx = x + dx;
                                if (ny >= 0 && ny < h && nx >= 0 && nx < w)
                                {
                                    visited[ny * w + nx] = true;
                                    if (localBg - luma[ny * w + nx] > dustThreshold * 0.7) darkCount++;
                                }
                            }

                        if (darkCount >= 4)
                        {
                            rawHits.Add((
                                x, y,
                                (int)Math.Round(x / scale),
                                (int)Math.Round(y / scale),
                                $"-{diff:F1} luma ({darkCount} px)",
                                darkCount > 35 ? "Bercak debu besar" : "Titik debu sensor",
                                diff * darkCount
                            ));
                        }
                    }
                }
            }
        }

        rawHits.Sort((a, b) => b.Score.CompareTo(a.Score));
        var topPoints = rawHits
            .Take(60)
            .Select((pt, i) => new SensorPoint(i + 1, $"({pt.OrigX}, {pt.OrigY})", pt.Metric, pt.Note, pt.X, pt.Y))
            .ToList();

        // Draw crisp orange crosshair rings directly into the output BGRA buffer
        int radius = Math.Max(8, w / 75);
        foreach (var pt in topPoints)
        {
            DrawRing(outPx, w, h, pt.DrawX, pt.DrawY, radius, 242, 101, 34);
            DrawRing(outPx, w, h, pt.DrawX, pt.DrawY, radius + 1, 242, 101, 34);
        }

        var resultBmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, outPx, stride);
        resultBmp.Freeze();

        string status =
            mode == SensorCheckMode.HotPixel && meanLuma > 60
                ? "Foto terlalu terang untuk uji dark-frame (tutup lensa mungkin belum terpasang)."
                : mode == SensorCheckMode.Dust && meanLuma < 85
                    ? "Foto terlalu gelap untuk uji debu sensor (gunakan bidang putih terang)."
                    : rawHits.Count == 0
                        ? "Bersih pada sensitivitas saat ini."
                        : $"{rawHits.Count} titik terdeteksi (menampilkan {topPoints.Count} terkuat).";

        return new SensorAnalysisResult(
            StatusText: status,
            DimensionsText: $"{origW} x {origH} px",
            MeanLumaText: $"{meanLuma:F1} / 255",
            TotalDetected: rawHits.Count,
            TopPoints: topPoints,
            RenderedBitmap: resultBmp
        );
    }

    private static void DrawRing(byte[] px, int w, int h, int cx, int cy, int r, byte rr, byte gg, byte bb)
    {
        int steps = Math.Max(36, r * 6);
        for (int i = 0; i < steps; i++)
        {
            double ang = (2.0 * Math.PI * i) / steps;
            int x = cx + (int)Math.Round(r * Math.Cos(ang));
            int y = cy + (int)Math.Round(r * Math.Sin(ang));
            if (x < 0 || x >= w || y < 0 || y >= h) continue;
            int p4 = (y * w + x) * 4;
            px[p4] = bb;
            px[p4 + 1] = gg;
            px[p4 + 2] = rr;
            px[p4 + 3] = 255;
        }
    }
}
