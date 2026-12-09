using System.IO;
using System.Buffers.Binary;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AlphaCheck.Core;

public static class SelfTest
{
    public static int RunAll(string projectRoot)
    {
        try
        {
            TestCipherRoundTrip();
            TestTag9050Generations();
            TestIntegrityAndSafeMetadata();
            TestNativeSensorAnalyzer();
            TestServiceLogStore();
            TestNoEmDashInUi(projectRoot);
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "alphacheck-selftest-error.txt"), ex.ToString());
            return 1;
        }
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception($"ASSERT FAILED: {msg}");
    }

    private static void TestCipherRoundTrip()
    {
        byte[] all = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        byte[] enc = SonyParser.EncipherSonyBytes(all);
        byte[] dec = SonyParser.DecipherSonyBytes(enc);
        Assert(all.SequenceEqual(dec), "Cipher 256-byte round-trip failed");
    }

    private static void TestTag9050Generations()
    {
        // Tag9050a (ILCE-6000) + Tag9403 + Tag9406 + Embedded Preview
        var t9050a = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(t9050a.AsSpan(0x0020), 120);
        BinaryPrimitives.WriteUInt32LittleEndian(t9050a.AsSpan(0x0032), 14820);
        BinaryPrimitives.WriteUInt32LittleEndian(t9050a.AsSpan(0x004C), 14820);
        var t9403 = new byte[16];
        t9403[0x04] = 19;
        t9403[0x05] = 34;
        var t9406 = new byte[16];
        t9406[0x00] = 2;
        t9406[0x05] = 90;
        t9406[0x07] = 82;

        var resA = SonyParser.ParseBytes(BuildSonyTiff("ILCE-6000", "ILCE-6000 v3.21", t9050a, t9403, t9406, true), "A6000.ARW");
        Assert(resA.TagVariant == "Tag9050a" && resA.ShutterCount == 14820 && resA.ShutterCount2 == 14820, "Tag9050a failed");
        Assert(resA.CameraTemperatureC == 34 && resA.BatteryLevel == 82 && resA.PreviewJpegBytes != null, "Tag9050a telemetry/preview failed");

        // Tag9050b (ILCE-7M3)
        var t9050b = new byte[512];
        BinaryPrimitives.WriteUInt32LittleEndian(t9050b.AsSpan(0x003A), 52310);
        BinaryPrimitives.WriteUInt32LittleEndian(t9050b.AsSpan(0x0052), 52310);
        BinaryPrimitives.WriteUInt32LittleEndian(t9050b.AsSpan(0x019F), 52310);
        var resB = SonyParser.ParseBytes(WrapJpeg(BuildSonyTiff("ILCE-7M3", "ILCE-7M3 v4.01", t9050b)), "A7M3.JPG");
        Assert(resB.TagVariant == "Tag9050b" && resB.ShutterCount == 52310 && resB.ShutterCount3 == 52310, "Tag9050b failed");

        // Tag9050c (ILCE-7M4)
        var t9050c = new byte[256];
        BinaryPrimitives.WriteUInt16LittleEndian(t9050c.AsSpan(0x0026), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(t9050c.AsSpan(0x003A), 18940);
        BinaryPrimitives.WriteUInt32LittleEndian(t9050c.AsSpan(0x0050), 18940);
        Convert.FromHexString("A1B2C3D4E5F6").CopyTo(t9050c, 0x0088);
        var resC = SonyParser.ParseBytes(BuildSonyTiff("ILCE-7M4", "ILCE-7M4 v3.01", t9050c), "A7M4.ARW");
        Assert(resC.TagVariant == "Tag9050c" && resC.ShutterCount == 18940 && resC.InternalSerialNumber == "A1B2C3D4E5F6", "Tag9050c failed");

        // Tag9050d (ILCE-6700)
        var t9050d = new byte[128];
        BinaryPrimitives.WriteUInt32LittleEndian(t9050d.AsSpan(0x000A), 6420);
        Convert.FromHexString("112233445566").CopyTo(t9050d, 0x0038);
        var t9406b = new byte[16];
        t9406b[0x00] = 4; t9406b[0x04] = 3; t9406b[0x05] = 91;
        var resD = SonyParser.ParseBytes(BuildSonyTiff("ILCE-6700", "ILCE-6700 v1.03", t9050d, null, t9406b), "A6700.ARW");
        Assert(resD.TagVariant == "Tag9050d" && resD.ShutterCount == 6420 && resD.BatteryLevel == 91, "Tag9050d failed");
    }

    private static void TestIntegrityAndSafeMetadata()
    {
        var t9050c = new byte[256];
        BinaryPrimitives.WriteUInt32LittleEndian(t9050c.AsSpan(0x003A), 22100);
        BinaryPrimitives.WriteUInt32LittleEndian(t9050c.AsSpan(0x0050), 22100);

        byte[] edited = WrapJpeg(BuildSonyTiff("ILCE-7M4", "Adobe Photoshop Lightroom Classic 13.0", t9050c));
        Assert(SonyParser.ParseBytes(edited, "edit.jpg").IntegrityOverall == "alert", "Lightroom tamper check failed");

        byte[] clean = WrapJpeg(BuildSonyTiff("ILCE-7M4", "ILCE-7M4 v3.01", t9050c));
        byte[] tagged = SonyParser.WriteSafeJpegMetadata(clean, "Studio Alpha", "2026 Studio Alpha", "QC Unit");
        Assert(Encoding.UTF8.GetString(tagged).Contains("Studio Alpha"), "XMP metadata not written");
        var reparsed = SonyParser.ParseBytes(tagged, "tagged.jpg");
        Assert(reparsed.ShutterCount == 22100 && reparsed.IntegrityOverall == "ok", "Safe metadata altered Sony ShutterCount");
    }

    private static void TestNativeSensorAnalyzer()
    {
        // Synthetic dark frame 160x120 with 2 hot pixels
        int w = 160, h = 120, stride = w * 4;
        var dark = new byte[h * stride];
        for (int i = 0; i < dark.Length; i += 4) { dark[i] = 6; dark[i + 1] = 6; dark[i + 2] = 6; dark[i + 3] = 255; }
        int p1 = (40 * w + 50) * 4;
        dark[p1] = 255; dark[p1 + 1] = 255; dark[p1 + 2] = 255;
        var darkBmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, dark, stride);
        var hotRes = SensorAnalyzer.Analyze(darkBmp, SensorCheckMode.HotPixel, 55, false);
        Assert(hotRes.TotalDetected >= 1, "Hot pixel detector missed synthetic bright pixel");

        // Synthetic bright white frame 160x120 with 1 dark 5x5 dust speck
        var bright = new byte[h * stride];
        for (int i = 0; i < bright.Length; i += 4) { bright[i] = 225; bright[i + 1] = 225; bright[i + 2] = 225; bright[i + 3] = 255; }
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                int pd = ((60 + dy) * w + (80 + dx)) * 4;
                bright[pd] = 140; bright[pd + 1] = 140; bright[pd + 2] = 140;
            }
        var brightBmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bright, stride);
        var dustRes = SensorAnalyzer.Analyze(brightBmp, SensorCheckMode.Dust, 55, false);
        Assert(dustRes.TotalDetected >= 1, "Dust detector missed synthetic dark dust speck");
    }

    private static void TestServiceLogStore()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"alphacheck-logtest-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ServiceLogStore(tmp);
            var entry = store.Add("ILCE-7M4", "UNIT-01", "shutter_replacement", 25000, 20000, "Bersih", "SelfTest");
            Assert(entry.ShutterSummary.Contains("5,000") || entry.ShutterSummary.Contains("5.000"), "Post-replacement count calc failed");
            Assert(store.LoadAll().Count == 1, "ServiceLog load failed");
            Assert(store.Remove(entry.Id) && store.LoadAll().Count == 0, "ServiceLog delete failed");
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    private static void TestNoEmDashInUi(string projectRoot)
    {
        if (!Directory.Exists(projectRoot)) return;
        foreach (var file in Directory.EnumerateFiles(projectRoot, "*.*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(file);
            if (ext is not (".xaml" or ".cs")) continue;
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            string text = File.ReadAllText(file);
            Assert(!text.Contains('\u2014'), $"Em dash found in {file}");
        }
    }

    // Binary TIFF/JPEG synthetic builder matching ExifTool Sony.pm layout
    private sealed record TiffField(int Tag, int Type, uint Count, byte[] Data, int? ExplicitPtr = null);

    private static (byte[] Buf, int EndOffset) BuildIfd(List<TiffField> fields, int baseOffset)
    {
        var sorted = fields.OrderBy(f => f.Tag).ToList();
        int ifdSize = 2 + sorted.Count * 12 + 4;
        int cursor = baseOffset + ifdSize;
        var header = new byte[ifdSize];
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0, 2), (ushort)sorted.Count);
        using var extra = new MemoryStream();

        for (int i = 0; i < sorted.Count; i++)
        {
            var f = sorted[i];
            int p = 2 + i * 12;
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(p, 2), (ushort)f.Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(p + 2, 2), (ushort)f.Type);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(p + 4, 4), f.Count);
            if (f.ExplicitPtr.HasValue)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(p + 8, 4), (uint)f.ExplicitPtr.Value);
            }
            else if (f.Data.Length <= 4)
            {
                f.Data.CopyTo(header, p + 8);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(p + 8, 4), (uint)cursor);
                extra.Write(f.Data);
                cursor += f.Data.Length;
                if (cursor % 2 == 1) { extra.WriteByte(0); cursor++; }
            }
        }

        using var outMs = new MemoryStream();
        outMs.Write(header);
        outMs.Write(extra.ToArray());
        return (outMs.ToArray(), cursor);
    }

    private static byte[] U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); return b; }
    private static byte[] U16(ushort v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, v); return b; }
    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s + "\0");

    private static byte[] BuildSonyTiff(string model, string software, byte[]? t9050, byte[]? t9403 = null, byte[]? t9406 = null, bool preview = false)
    {
        var header = new byte[8];
        header[0] = (byte)'I'; header[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2, 2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4, 4), 8);

        byte[]? prevJpg = preview
            ? [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. Enumerable.Repeat((byte)0x42, 1200), 0xFF, 0xD9]
            : null;

        var mnFields = new List<TiffField>
        {
            new(0x201A, 4, 1, U32(1)),
            new(0x201B, 1, 1, [3]),
        };
        if (t9050 != null) { var enc = SonyParser.EncipherSonyBytes(t9050); mnFields.Add(new(0x9050, 7, (uint)enc.Length, enc)); }
        if (t9403 != null) { var enc = SonyParser.EncipherSonyBytes(t9403); mnFields.Add(new(0x9403, 7, (uint)enc.Length, enc)); }
        if (t9406 != null) { var enc = SonyParser.EncipherSonyBytes(t9406); mnFields.Add(new(0x9406, 7, (uint)enc.Length, enc)); }

        var ifd0Fields = new List<TiffField>
        {
            new(0x010F, 2, (uint)Ascii("SONY").Length, Ascii("SONY")),
            new(0x0110, 2, (uint)Ascii(model).Length, Ascii(model)),
            new(0x0131, 2, (uint)Ascii(software).Length, Ascii(software)),
            new(0x0132, 2, (uint)Ascii("2026:12:09 14:20:00").Length, Ascii("2026:12:09 14:20:00")),
            new(0x8769, 4, 1, U32(0)),
        };
        if (prevJpg != null)
        {
            ifd0Fields.Add(new(0x0201, 4, 1, U32(0)));
            ifd0Fields.Add(new(0x0202, 4, 1, U32((uint)prevJpg.Length)));
        }

        int exifStart = BuildIfd(ifd0Fields, 8).EndOffset;
        byte[] dt = Ascii("2026:12:09 14:20:00");
        byte[] lens = Ascii("FE 35mm F1.4 GM");

        int mnProbeSize = BuildIfd(mnFields, 0).Buf.Length;
        int exifIfdSize = 2 + 4 * 12 + 4;
        int mnStart = exifStart + exifIfdSize + dt.Length + (dt.Length % 2) + lens.Length + (lens.Length % 2);
        var mnBuilt = BuildIfd(mnFields, mnStart);

        var exifFields = new List<TiffField>
        {
            new(0x8827, 3, 1, U16(400)),
            new(0x9003, 2, (uint)dt.Length, dt),
            new(0xA434, 2, (uint)lens.Length, lens),
            new(0x927C, 7, (uint)mnProbeSize, [], mnStart),
        };
        var exifBuilt = BuildIfd(exifFields, exifStart);

        int previewOff = mnBuilt.EndOffset;
        var finalIfd0 = ifd0Fields.Select(f =>
            f.Tag == 0x8769 ? f with { Data = U32((uint)exifStart) } :
            f.Tag == 0x0201 ? f with { Data = U32((uint)previewOff) } : f).ToList();
        var ifd0Built = BuildIfd(finalIfd0, 8);

        using var ms = new MemoryStream();
        ms.Write(header);
        ms.Write(ifd0Built.Buf);
        ms.Write(exifBuilt.Buf);
        ms.Write(mnBuilt.Buf);
        if (prevJpg != null) ms.Write(prevJpg);
        return ms.ToArray();
    }

    private static byte[] WrapJpeg(byte[] tiff)
    {
        byte[] payload = [.. "Exif\0\0"u8, .. tiff];
        byte[] app1 = new byte[4 + payload.Length];
        app1[0] = 0xFF; app1[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(app1.AsSpan(2, 2), (ushort)(payload.Length + 2));
        payload.CopyTo(app1, 4);
        byte[] sos = [0xFF, 0xDA, 0x00, 0x08, 0x01, 0x01, 0x00, 0x00, 0x3F, 0x00, 0x11, 0x22, 0xFF, 0xD9];
        return [0xFF, 0xD8, .. app1, .. sos];
    }
}
