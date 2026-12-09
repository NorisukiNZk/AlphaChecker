using System.IO;
using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace AlphaCheck.Core;

public sealed record AuditCheck(string Key, string Label, string Status, string Detail)
{
    public string StatusLabel => Status switch
    {
        "ok" => "VALID",
        "warn" => "CATATAN",
        _ => "PERINGATAN",
    };
}

public sealed record InspectionResult(
    string FileName,
    long FileSize,
    string Container,
    bool IsSony,
    string? Make,
    string? Model,
    string FriendlyModel,
    string? Series,
    string? Sensor,
    string? ShutterKind,
    string? Software,
    string? DateTimeOriginal,
    string? ModifyDate,
    string? LensModel,
    string? ExposureTime,
    string? FNumber,
    int? Iso,
    string? FocalLength,
    string? FocalLength35mm,
    string? Dimensions,
    string? Artist,
    string? Copyright,
    string? ImageDescription,
    int? ShutterCount,
    int? ShutterCount2,
    int? ShutterCount3,
    int? RatedShutter,
    double? WearPercent,
    string? TagVariant,
    string? MechanismUsed,
    string? ElectronicFrontCurtain,
    string? InternalSerialNumber,
    int? CameraTemperatureC,
    int? BatteryLevel,
    double? BatteryTemperatureC,
    string? FocusMode,
    string IntegrityOverall,
    IReadOnlyList<AuditCheck> IntegrityChecks,
    byte[]? PreviewJpegBytes
);

public static class SonyParser
{
    private static readonly byte[] EncipherLut = new byte[256];
    private static readonly byte[] DecipherLut = new byte[256];

    private static readonly Dictionary<int, int> TypeSizes = new()
    {
        [1] = 1, [2] = 1, [3] = 2, [4] = 4, [5] = 8,
        [6] = 1, [7] = 1, [8] = 2, [9] = 4, [10] = 8, [11] = 4, [12] = 8,
    };

    static SonyParser()
    {
        // Sony MakerNotes substitution cipher: enc = (plain^3) mod 249 for bytes < 249.
        for (int b = 0; b < 256; b++)
        {
            if (b < 249)
            {
                byte enc = (byte)((b * b * b) % 249);
                EncipherLut[b] = enc;
                DecipherLut[enc] = (byte)b;
            }
            else
            {
                EncipherLut[b] = (byte)b;
                DecipherLut[b] = (byte)b;
            }
        }
    }

    public static byte[] DecipherSonyBytes(ReadOnlySpan<byte> input)
    {
        var outBuf = new byte[input.Length];
        for (int i = 0; i < input.Length; i++) outBuf[i] = DecipherLut[input[i]];
        return outBuf;
    }

    public static byte[] EncipherSonyBytes(ReadOnlySpan<byte> input)
    {
        var outBuf = new byte[input.Length];
        for (int i = 0; i < input.Length; i++) outBuf[i] = EncipherLut[input[i]];
        return outBuf;
    }

    private sealed record IfdEntry(int Tag, int Type, uint Count, int ByteLen, int DataOff);

    private sealed class TiffReader(byte[] buf, int baseOffset, bool littleEndian)
    {
        public ushort? U16(int off)
        {
            int p = baseOffset + off;
            if (p < 0 || p + 2 > buf.Length) return null;
            return littleEndian
                ? BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(p, 2))
                : BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(p, 2));
        }

        public uint? U32(int off)
        {
            int p = baseOffset + off;
            if (p < 0 || p + 4 > buf.Length) return null;
            return littleEndian
                ? BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(p, 4))
                : BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(p, 4));
        }

        public int? I32(int off)
        {
            int p = baseOffset + off;
            if (p < 0 || p + 4 > buf.Length) return null;
            return littleEndian
                ? BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(p, 4))
                : BinaryPrimitives.ReadInt32BigEndian(buf.AsSpan(p, 4));
        }

        public ReadOnlySpan<byte> Slice(int off, int len, out bool ok)
        {
            int p = baseOffset + off;
            if (p < 0 || len < 0 || p + len > buf.Length)
            {
                ok = false;
                return ReadOnlySpan<byte>.Empty;
            }
            ok = true;
            return buf.AsSpan(p, len);
        }
    }

    private static (Dictionary<int, IfdEntry> Entries, int NextOffset) ParseIfd(TiffReader r, int ifdOffset)
    {
        var map = new Dictionary<int, IfdEntry>();
        var count = r.U16(ifdOffset);
        if (!count.HasValue || count.Value > 2000) return (map, 0);

        for (int i = 0; i < count.Value; i++)
        {
            int entryOff = ifdOffset + 2 + i * 12;
            var tag = r.U16(entryOff);
            var type = r.U16(entryOff + 2);
            var num = r.U32(entryOff + 4);
            if (!tag.HasValue || !type.HasValue || !num.HasValue) break;

            int unitSize = TypeSizes.GetValueOrDefault(type.Value, 1);
            long byteLenLong = (long)num.Value * unitSize;
            if (byteLenLong > int.MaxValue) continue;
            int byteLen = (int)byteLenLong;

            int valFieldOff = entryOff + 8;
            int? dataOff = byteLen <= 4 ? valFieldOff : (int?)r.U32(valFieldOff);
            if (!dataOff.HasValue) continue;

            map[tag.Value] = new IfdEntry(tag.Value, type.Value, num.Value, byteLen, dataOff.Value);
        }

        int next = (int)(r.U32(ifdOffset + 2 + count.Value * 12) ?? 0);
        return (map, next);
    }

    private static string? ReadAscii(TiffReader r, Dictionary<int, IfdEntry> map, int tag)
    {
        if (!map.TryGetValue(tag, out var e)) return null;
        var span = r.Slice(e.DataOff, e.ByteLen, out bool ok);
        if (!ok) return null;
        int nul = span.IndexOf((byte)0);
        var clean = nul >= 0 ? span[..nul] : span;
        var str = Encoding.UTF8.GetString(clean).Trim();
        return string.IsNullOrEmpty(str) ? null : str;
    }

    private static int? ReadUint(TiffReader r, Dictionary<int, IfdEntry> map, int tag)
    {
        if (!map.TryGetValue(tag, out var e)) return null;
        if (e.Type == 3) return r.U16(e.DataOff);
        if (e.Type == 4) return (int?)r.U32(e.DataOff);
        if (e.Type == 1)
        {
            var s = r.Slice(e.DataOff, 1, out bool ok);
            return ok ? s[0] : null;
        }
        return (int?)r.U32(e.DataOff);
    }

    private static double? ReadRational(TiffReader r, Dictionary<int, IfdEntry> map, int tag)
    {
        if (!map.TryGetValue(tag, out var e) || e.ByteLen < 8) return null;
        double? num = e.Type == 10 ? r.I32(e.DataOff) : r.U32(e.DataOff);
        double? den = e.Type == 10 ? r.I32(e.DataOff + 4) : r.U32(e.DataOff + 4);
        if (!num.HasValue || !den.HasValue || den.Value == 0) return null;
        return num.Value / den.Value;
    }

    private static (string Kind, int? TiffStart)? LocateTiffHeader(byte[] buf)
    {
        if (buf.Length < 12) return null;

        if ((buf[0] == 0x49 && buf[1] == 0x49 && BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(2, 2)) == 42) ||
            (buf[0] == 0x4D && buf[1] == 0x4D && BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(2, 2)) == 42))
        {
            return ("ARW/TIFF", 0);
        }

        if (buf[0] == 0xFF && buf[1] == 0xD8)
        {
            int pos = 2;
            while (pos + 4 <= buf.Length)
            {
                if (buf[pos] != 0xFF) break;
                while (pos < buf.Length && buf[pos] == 0xFF) pos++;
                if (pos >= buf.Length) break;
                byte marker = buf[pos++];
                if (marker == 0xDA || marker == 0xD9) break;
                if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue;
                if (pos + 2 > buf.Length) break;
                int segLen = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(pos, 2));
                if (segLen < 2 || pos + segLen > buf.Length) break;
                if (marker == 0xE1 && segLen > 8 &&
                    buf.AsSpan(pos + 2, 6).SequenceEqual("Exif\0\0"u8))
                {
                    return ("JPEG", pos + 8);
                }
                pos += segLen;
            }
            return ("JPEG", null);
        }

        if (buf.Length > 16 && buf.AsSpan(4, 4).SequenceEqual("ftyp"u8))
        {
            int idx = buf.AsSpan().IndexOf("Exif\0\0"u8);
            if (idx >= 0 && idx + 14 < buf.Length)
            {
                int t = idx + 6;
                if ((buf[t] == 0x49 && buf[t + 1] == 0x49 && BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(t + 2, 2)) == 42) ||
                    (buf[t] == 0x4D && buf[t + 1] == 0x4D && BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(t + 2, 2)) == 42))
                {
                    return ("HEIF/HIF", t);
                }
            }
            return ("HEIF/HIF", null);
        }

        return null;
    }

    private static string? DetectTag9050Variant(string? model, string? software)
    {
        var m = (model ?? string.Empty).Trim();
        if (Regex.IsMatch(m, @"^(ILCE-(6700|7CM2|7CR|1M2|7M5|7RM6)|ILME-FX2|ZV-(E1|E10M2))\b", RegexOptions.IgnoreCase)) return "d";
        if (Regex.IsMatch(m, @"^(ILCE-(1\b|7M4|7RM5|7SM3)|ILME-FX3)", RegexOptions.IgnoreCase)) return "c";
        if (Regex.IsMatch(m, @"^(ILCE-(6100A?|6300|6400A?|6500|6600|7C|7M3|7RM2|7RM3A?|7RM4A?|7SM2|9|9M2)|ILCA-99M2|ZV-E10)\b", RegexOptions.IgnoreCase)) return "b";
        if (Regex.IsMatch(m, @"^(ILCA-(68|77M2)|ILCE-(3000|3500|5000|5100|6000|7|7M2|7R|7S|QX1)|NEX-(3N|5N|5R|5T|6|7|F3|VG20E|VG30E|VG900)|SLT-(A37|A57|A58|A65|A65V|A77|A77V|A99|A99V))\b", RegexOptions.IgnoreCase)) return "a";

        var known = SonyModels.Find(m);
        if (known != null && known.Tag9050 is "a" or "b" or "c" or "d") return known.Tag9050;
        if (!string.IsNullOrEmpty(software) && Regex.IsMatch(software, @"ILCE-", RegexOptions.IgnoreCase)) return "b";
        return null;
    }

    private static int? ReadU32Masked(byte[] buf, int off) =>
        off + 4 <= buf.Length ? (int)(BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(off, 4)) & 0x00FFFFFF) : null;

    private static int? ReadU32Full(byte[] buf, int off)
    {
        if (off + 4 > buf.Length) return null;
        uint v = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(off, 4));
        return v == 0 ? null : (int)v;
    }

    private sealed record Tag9050Decoded(
        string Variant,
        int? ShutterCount,
        int? ShutterCount2,
        int? ShutterCount3,
        string? MechanismUsed,
        bool FlashFired,
        string? InternalSerialNumber
    );

    private static Tag9050Decoded? DecodeTag9050(ReadOnlySpan<byte> raw9050, string? model, string? software)
    {
        var variant = DetectTag9050Variant(model, software);
        if (variant == null) return null;

        byte[] dec = DecipherSonyBytes(raw9050);
        string m = (model ?? string.Empty).Trim();
        string sw = (software ?? string.Empty).Trim();

        int? sc = null, sc2 = null, sc3 = null;
        string? mech = null;
        bool flashFired = false;
        string? serial = null;

        if (variant == "a")
        {
            sc = ReadU32Masked(dec, 0x0032);
            flashFired = dec.Length > 0x0031 && (dec[0x0031] & 0x01) == 1;
            if (!flashFired && Regex.IsMatch(m, @"^(ILCE-(7(R|S|M2)?|[56]000|5100|QX1))\b", RegexOptions.IgnoreCase))
                sc2 = ReadU32Masked(dec, 0x004C);

            if (dec.Length >= 0x0026)
            {
                ushort s0 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x0020, 2));
                ushort s1 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x0022, 2));
                ushort s2 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x0024, 2));
                mech = (s0 == 0 && s1 == 0 && s2 == 0) ? "Silent / Elektronik" : "Mekanis";
            }

            if (Regex.IsMatch(m, @"^(ILCE-(5100|QX1)|ILCA-(68|77M2))", RegexOptions.IgnoreCase))
                sc3 = ReadU32Full(dec, 0x01A0);
            else if (Regex.IsMatch(m, @"^(SLT-A(58|99V?)|NEX-(3N|5R|5T|6|VG900|VG30E)|ILCE-([35]000|3500))\b", RegexOptions.IgnoreCase))
                sc3 = ReadU32Full(dec, 0x01AA);
            else if (Regex.IsMatch(m, @"^(SLT-A(37|57|65|77)V?|NEX-(F3|5N|7|VG20E))", RegexOptions.IgnoreCase))
                sc3 = ReadU32Full(dec, 0x01BD);
        }
        else if (variant == "b")
        {
            sc = ReadU32Masked(dec, 0x003A);
            flashFired = dec.Length > 0x0039 && (dec[0x0039] & 0x01) == 1;
            if (dec.Length >= 0x002C)
            {
                ushort s0 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x0026, 2));
                ushort s1 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x0028, 2));
                ushort s2 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x002A, 2));
                mech = (s0 == 0 && s1 == 0 && s2 == 0) ? "Silent / Elektronik" : "Mekanis";
            }
            if (!flashFired)
            {
                if (Regex.IsMatch(m, @"^(ILCE-(6100A?|6400A?|6600|7C|7RM4A?|9M2)|ZV-E10)", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(sw, @"^ILCE-9 (v5\.0|v6\.0)", RegexOptions.IgnoreCase))
                    sc2 = ReadU32Masked(dec, 0x0050);
                else if (Regex.IsMatch(m, @"^(ILCE-(7M3|7RM3A?))", RegexOptions.IgnoreCase))
                    sc2 = ReadU32Masked(dec, 0x0052);
                else if (!Regex.IsMatch(m, @"^ILCA-99M2", RegexOptions.IgnoreCase))
                    sc2 = ReadU32Masked(dec, 0x0058);
            }
            if (Regex.IsMatch(m, @"^(ILCE-(6100A?|6400A?|6600|7C|7M3|7RM3A?|7RM4A?|9|9M2)|ZV-E10)\b", RegexOptions.IgnoreCase))
                sc3 = ReadU32Full(dec, 0x019F);
            else if (Regex.IsMatch(m, @"^(ILCE-(7RM2|7SM2))", RegexOptions.IgnoreCase))
                sc3 = ReadU32Full(dec, 0x01CB);
            else if (Regex.IsMatch(m, @"^(ILCE-(6300|6500)|ILCA-99M2)", RegexOptions.IgnoreCase))
                sc3 = ReadU32Full(dec, 0x01CD);
        }
        else if (variant == "c")
        {
            sc = ReadU32Masked(dec, 0x003A);
            flashFired = dec.Length > 0x0039 && (dec[0x0039] & 0x01) == 1;
            if (dec.Length >= 0x002C)
            {
                ushort s0 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x0026, 2));
                ushort s1 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x0028, 2));
                ushort s2 = BinaryPrimitives.ReadUInt16LittleEndian(dec.AsSpan(0x002A, 2));
                mech = (s0 == 0 && s1 == 0 && s2 == 0) ? "Silent / Elektronik" : "Mekanis";
            }
            if (!flashFired) sc2 = ReadU32Masked(dec, 0x0050);

            if (Regex.IsMatch(m, @"^(ILCE-(7M4|7RM5|7SM3)|ILME-FX3)", RegexOptions.IgnoreCase) && dec.Length >= 0x008E)
                serial = Convert.ToHexString(dec.AsSpan(0x0088, 6));
            else if (Regex.IsMatch(m, @"^ILCE-1\b", RegexOptions.IgnoreCase) && dec.Length >= 0x0090)
                serial = Convert.ToHexString(dec.AsSpan(0x008A, 6));
        }
        else if (variant == "d")
        {
            if (Regex.IsMatch(m, @"^(ILCE-(1M2|6700|7CM2|7CR|7M5|7RM6)|ILME-FX2)", RegexOptions.IgnoreCase))
                sc = ReadU32Masked(dec, 0x000A);
            if (!Regex.IsMatch(m, @"^ZV-E10M2", RegexOptions.IgnoreCase) && dec.Length >= 0x003E)
            {
                string hex = Convert.ToHexString(dec.AsSpan(0x0038, 6));
                if (hex.Any(ch => ch != '0')) serial = hex;
            }
        }

        return new Tag9050Decoded($"Tag9050{variant}", sc, sc2, sc3, mech, flashFired, serial);
    }

    private static int? DecodeTag9403(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 6) return null;
        byte[] dec = DecipherSonyBytes(raw);
        byte flag = dec[0x04];
        return flag > 0 && flag < 100 ? (sbyte)dec[0x05] : null;
    }

    private static (int? Level, double? TempC) DecodeTag9406(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 8) return (null, null);
        byte[] dec = DecipherSonyBytes(raw);
        if (dec[0] == 4)
        {
            int? lvl = dec[0x04] != 5 && dec[0x05] <= 105 ? dec[0x05] : null;
            return (lvl, null);
        }
        byte tempF = dec[0x05];
        double? tempC = tempF is >= 40 and <= 160 ? Math.Round((tempF - 32.0) / 1.8, 1) : null;
        int? level = dec[0x07] is > 0 and <= 105 ? dec[0x07] : null;
        return (level, tempC);
    }

    private static string? FormatExposure(double? seconds)
    {
        if (!seconds.HasValue || seconds.Value <= 0) return null;
        if (seconds.Value >= 1.0) return $"{Math.Round(seconds.Value, 1)} dtk";
        return $"1/{Math.Round(1.0 / seconds.Value)} dtk";
    }

    private static byte[]? ExtractEmbeddedPreview(TiffReader r, List<Dictionary<int, IfdEntry>> ifds)
    {
        byte[]? best = null;
        foreach (var ifd in ifds)
        {
            int? off = ReadUint(r, ifd, 0x0201);
            int? len = ReadUint(r, ifd, 0x0202);
            if (!off.HasValue || !len.HasValue || len.Value < 1024) continue;
            var slice = r.Slice(off.Value, len.Value, out bool ok);
            if (!ok || slice.Length < 4) continue;
            if (slice[0] == 0xFF && slice[1] == 0xD8 && (best == null || slice.Length > best.Length))
            {
                best = slice.ToArray();
            }
        }
        return best;
    }

    private static (string Overall, List<AuditCheck> Checks) BuildIntegrityAudit(
        string? software,
        string? dateOrig,
        string? modifyDate,
        Tag9050Decoded? decoded,
        bool hasRaw9050)
    {
        var checks = new List<AuditCheck>();
        string sw = software ?? string.Empty;
        var editorRegex = new Regex(@"(photoshop|lightroom|gimp|exiftool|acdsee|capture one|darktable|snapseed|canva|luminar|dxo|affinity|rawtherapee)", RegexOptions.IgnoreCase);

        if (string.IsNullOrWhiteSpace(sw))
        {
            checks.Add(new("software", "Tag Software / Firmware", "warn",
                "Tag Software kosong; tidak dapat mengonfirmasi string firmware asli Sony."));
        }
        else if (editorRegex.IsMatch(sw))
        {
            checks.Add(new("software", "Tag Software / Firmware", "alert",
                $"File pernah diproses ulang oleh \"{sw}\". Metadata atau EXIF bisa berubah; gunakan file ARW/JPG asli langsung dari kartu SD."));
        }
        else if (Regex.IsMatch(sw, @"^(ILCE|ILME|ILCA|NEX|ZV|DSC|SLT)-", RegexOptions.IgnoreCase) || Regex.IsMatch(sw, @"v\d+\.\d+", RegexOptions.IgnoreCase))
        {
            checks.Add(new("software", "Tag Software / Firmware", "ok",
                $"Cocok dengan pola firmware asli Sony ({sw})."));
        }
        else
        {
            checks.Add(new("software", "Tag Software / Firmware", "warn",
                $"Nilai Software tidak standar Sony: \"{sw}\"."));
        }

        if (hasRaw9050 && decoded?.ShutterCount != null)
        {
            checks.Add(new("makernotes", "Blok MakerNotes Sony (0x9050)", "ok",
                $"Blok terenkripsi 0x9050 utuh dan berhasil didekode ({decoded.Variant})."));
        }
        else if (hasRaw9050)
        {
            checks.Add(new("makernotes", "Blok MakerNotes Sony (0x9050)", "warn",
                "Blok 0x9050 ada, tetapi model ini belum memiliki pemetaan shutter mekanis (misal kamera electronic-only)."));
        }
        else
        {
            checks.Add(new("makernotes", "Blok MakerNotes Sony (0x9050)", "alert",
                "MakerNotes 0x9050 tidak ditemukan. Kemungkinan file bukan asli dari kamera Sony atau EXIF telah dihapus/dikompresi."));
        }

        if (decoded?.ShutterCount != null)
        {
            var sec = new List<int>();
            if (decoded.ShutterCount2.HasValue) sec.Add(decoded.ShutterCount2.Value);
            if (decoded.ShutterCount3.HasValue) sec.Add(decoded.ShutterCount3.Value);
            if (sec.Count > 0)
            {
                int maxDiff = sec.Max(v => Math.Abs(v - decoded.ShutterCount.Value));
                checks.Add(maxDiff <= 2
                    ? new("counter", "Konsistensi Counter Redundan", "ok",
                        $"ShutterCount ({decoded.ShutterCount.Value:N0}) selaras dengan counter cadangan ({string.Join(", ", sec.Select(v => v.ToString("N0")))}).")
                    : new("counter", "Konsistensi Counter Redundan", "warn",
                        $"Ada selisih antara ShutterCount ({decoded.ShutterCount.Value:N0}) dan counter cadangan ({string.Join(", ", sec.Select(v => v.ToString("N0")))})."));
            }
            else
            {
                checks.Add(new("counter", "Konsistensi Counter Redundan", "ok",
                    decoded.FlashFired
                        ? "Flash aktif saat memotret sehingga counter cadangan tidak dihitung Sony (normal)."
                        : "Model ini hanya mencatat satu counter primer pada Tag 0x9050."));
            }
        }

        if (!string.IsNullOrEmpty(dateOrig) && !string.IsNullOrEmpty(modifyDate))
        {
            checks.Add(dateOrig == modifyDate
                ? new("timestamp", "Keselarasan Waktu Pemotretan", "ok",
                    $"DateTimeOriginal dan ModifyDate identik ({dateOrig}).")
                : new("timestamp", "Keselarasan Waktu Pemotretan", "warn",
                    $"ModifyDate ({modifyDate}) berbeda dari DateTimeOriginal ({dateOrig}); file mungkin pernah disimpan ulang."));
        }

        string overall = checks.Any(c => c.Status == "alert") ? "alert" : checks.Any(c => c.Status == "warn") ? "warn" : "ok";
        return (overall, checks);
    }

    public static InspectionResult ParseFile(string filePath)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists) throw new FileNotFoundException("File tidak ditemukan.", filePath);
        if (fi.Length > 150L * 1024 * 1024) throw new InvalidOperationException("Ukuran file melebihi batas 150 MB.");
        return ParseBytes(File.ReadAllBytes(filePath), fi.Name);
    }

    public static InspectionResult ParseBytes(byte[] buffer, string fileName)
    {
        if (buffer.Length < 16) throw new InvalidOperationException("File terlalu kecil atau rusak untuk dibaca.");
        var loc = LocateTiffHeader(buffer)
            ?? throw new InvalidOperationException("Format file tidak dikenali. Gunakan file Sony .ARW, .JPG, atau .HIF asli.");
        if (!loc.TiffStart.HasValue)
            throw new InvalidOperationException($"File {loc.Kind} tidak memiliki segmen EXIF. Foto yang dikirim lewat WhatsApp atau media sosial biasanya menghapus metadata kamera.");

        int t = loc.TiffStart.Value;
        bool littleEndian = buffer[t] == 0x49 && buffer[t + 1] == 0x49;
        if (!littleEndian && !(buffer[t] == 0x4D && buffer[t + 1] == 0x4D))
            throw new InvalidOperationException("Header TIFF EXIF tidak valid.");

        var r = new TiffReader(buffer, t, littleEndian);
        int firstIfdOff = (int)(r.U32(4) ?? 0);
        if (firstIfdOff == 0) throw new InvalidOperationException("Direktori IFD0 EXIF tidak ditemukan.");

        var (ifd0, next0) = ParseIfd(r, firstIfdOff);
        var ifdList = new List<Dictionary<int, IfdEntry>> { ifd0 };
        if (next0 > 0) ifdList.Add(ParseIfd(r, next0).Entries);
        int? subOff = ReadUint(r, ifd0, 0x014A);
        if (subOff is > 0) ifdList.Add(ParseIfd(r, subOff.Value).Entries);

        int? exifPtr = ReadUint(r, ifd0, 0x8769);
        var exifIfd = exifPtr is > 0 ? ParseIfd(r, exifPtr.Value).Entries : new Dictionary<int, IfdEntry>();

        string? make = ReadAscii(r, ifd0, 0x010F);
        string? model = ReadAscii(r, ifd0, 0x0110);
        string? software = ReadAscii(r, ifd0, 0x0131);
        string? modifyDate = ReadAscii(r, ifd0, 0x0132);
        string? artist = ReadAscii(r, ifd0, 0x013B);
        string? copyright = ReadAscii(r, ifd0, 0x8298);
        string? desc = ReadAscii(r, ifd0, 0x010E);

        string? dateOrig = ReadAscii(r, exifIfd, 0x9003);
        double? expSec = ReadRational(r, exifIfd, 0x829A);
        double? fNum = ReadRational(r, exifIfd, 0x829D);
        int? iso = ReadUint(r, exifIfd, 0x8827);
        double? focal = ReadRational(r, exifIfd, 0x920A);
        int? focal35 = ReadUint(r, exifIfd, 0xA405);
        string? lensModel = ReadAscii(r, exifIfd, 0xA434);
        int? pxW = ReadUint(r, exifIfd, 0xA002) ?? ReadUint(r, ifd0, 0x0100);
        int? pxH = ReadUint(r, exifIfd, 0xA003) ?? ReadUint(r, ifd0, 0x0101);

        var makerIfd = new Dictionary<int, IfdEntry>();
        if (exifIfd.TryGetValue(0x927C, out var mn) && mn.ByteLen > 12)
        {
            var mnHead = r.Slice(mn.DataOff, Math.Min(16, mn.ByteLen), out bool okHead);
            int mnStart = mn.DataOff;
            if (okHead && mnHead.Length >= 12 && mnHead[..12].SequenceEqual("SONY DSC \0\0\0"u8))
                mnStart += 12;
            makerIfd = ParseIfd(r, mnStart).Entries;
        }

        bool hasRaw9050 = false;
        Tag9050Decoded? decoded9050 = null;
        if (makerIfd.TryGetValue(0x9050, out var t9050))
        {
            var raw = r.Slice(t9050.DataOff, t9050.ByteLen, out bool ok9050);
            if (ok9050 && raw.Length > 0)
            {
                hasRaw9050 = true;
                decoded9050 = DecodeTag9050(raw, model, software);
            }
        }

        int? camTempC = null;
        if (makerIfd.TryGetValue(0x9403, out var t9403))
        {
            var raw = r.Slice(t9403.DataOff, t9403.ByteLen, out bool ok);
            if (ok) camTempC = DecodeTag9403(raw);
        }

        int? battLvl = null;
        double? battTempC = null;
        if (makerIfd.TryGetValue(0x9406, out var t9406))
        {
            var raw = r.Slice(t9406.DataOff, t9406.ByteLen, out bool ok);
            if (ok) (battLvl, battTempC) = DecodeTag9406(raw);
        }

        int? efcsVal = ReadUint(r, makerIfd, 0x201A);
        string? efcs = efcsVal == 1 ? "Aktif (On)" : efcsVal == 0 ? "Nonaktif (Off)" : null;

        int? focusVal = ReadUint(r, makerIfd, 0x201B);
        string? focusMode = focusVal switch
        {
            0 => "Manual (MF)",
            2 => "AF-S",
            3 => "AF-C",
            4 => "AF-A",
            6 => "DMF",
            _ => null,
        };

        var catalog = SonyModels.Find(model);
        bool isSony = (make != null && make.Contains("sony", StringComparison.OrdinalIgnoreCase)) || catalog != null || hasRaw9050;
        byte[]? previewBytes = loc.Kind == "JPEG" ? buffer : ExtractEmbeddedPreview(r, ifdList);

        int? rated = catalog?.RatedShutter;
        int? sc = decoded9050?.ShutterCount;
        double? wearPct = sc.HasValue && rated.HasValue && rated.Value > 0
            ? Math.Round(sc.Value * 100.0 / rated.Value, 1)
            : null;

        var (overall, checks) = BuildIntegrityAudit(software, dateOrig, modifyDate, decoded9050, hasRaw9050);

        return new InspectionResult(
            FileName: fileName,
            FileSize: buffer.Length,
            Container: loc.Kind,
            IsSony: isSony,
            Make: make,
            Model: model,
            FriendlyModel: catalog?.Name ?? model ?? "Model Tidak Dikenal",
            Series: catalog?.Series,
            Sensor: catalog?.Sensor,
            ShutterKind: catalog?.ShutterKind,
            Software: software,
            DateTimeOriginal: dateOrig,
            ModifyDate: modifyDate,
            LensModel: lensModel,
            ExposureTime: FormatExposure(expSec),
            FNumber: fNum.HasValue ? $"f/{Math.Round(fNum.Value, 1)}" : null,
            Iso: iso,
            FocalLength: focal.HasValue ? $"{Math.Round(focal.Value)} mm" : null,
            FocalLength35mm: focal35.HasValue ? $"{focal35.Value} mm" : null,
            Dimensions: pxW.HasValue && pxH.HasValue ? $"{pxW.Value} x {pxH.Value}" : null,
            Artist: artist,
            Copyright: copyright,
            ImageDescription: desc,
            ShutterCount: sc,
            ShutterCount2: decoded9050?.ShutterCount2,
            ShutterCount3: decoded9050?.ShutterCount3,
            RatedShutter: rated,
            WearPercent: wearPct,
            TagVariant: decoded9050?.Variant,
            MechanismUsed: decoded9050?.MechanismUsed,
            ElectronicFrontCurtain: efcs,
            InternalSerialNumber: decoded9050?.InternalSerialNumber,
            CameraTemperatureC: camTempC,
            BatteryLevel: battLvl,
            BatteryTemperatureC: battTempC,
            FocusMode: focusMode,
            IntegrityOverall: overall,
            IntegrityChecks: checks,
            PreviewJpegBytes: previewBytes
        );
    }

    // Writes ONLY standard XMP Artist/Copyright/Description to a new JPEG copy.
    // Never modifies EXIF APP1 or Sony MakerNotes 0x9050.
    public static byte[] WriteSafeJpegMetadata(byte[] jpegBytes, string? artist, string? copyright, string? description)
    {
        if (jpegBytes.Length < 4 || jpegBytes[0] != 0xFF || jpegBytes[1] != 0xD8)
            throw new InvalidOperationException("Editor metadata aman hanya mendukung file JPEG (.JPG/.JPEG).");

        static string Esc(string? s) =>
            System.Security.SecurityElement.Escape((s ?? string.Empty).Trim().Length > 240
                ? (s ?? string.Empty).Trim()[..240]
                : (s ?? string.Empty).Trim()) ?? string.Empty;

        string a = Esc(artist), c = Esc(copyright), d = Esc(description);
        var sb = new StringBuilder();
        sb.Append("<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>");
        sb.Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">");
        sb.Append("<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\">");
        if (!string.IsNullOrEmpty(a)) sb.Append($"<dc:creator><rdf:Seq><rdf:li>{a}</rdf:li></rdf:Seq></dc:creator>");
        if (!string.IsNullOrEmpty(c)) sb.Append($"<dc:rights><rdf:Alt><rdf:li xml:lang=\"x-default\">{c}</rdf:li></rdf:Alt></dc:rights>");
        if (!string.IsNullOrEmpty(d)) sb.Append($"<dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">{d}</rdf:li></rdf:Alt></dc:description>");
        sb.Append("</rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>");

        byte[] xmpHeader = "http://ns.adobe.com/xap/1.0/\0"u8.ToArray();
        byte[] xmpXml = Encoding.UTF8.GetBytes(sb.ToString());
        byte[] xmpSeg = new byte[4 + xmpHeader.Length + xmpXml.Length];
        xmpSeg[0] = 0xFF;
        xmpSeg[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(xmpSeg.AsSpan(2, 2), (ushort)(xmpHeader.Length + xmpXml.Length + 2));
        xmpHeader.CopyTo(xmpSeg, 4);
        xmpXml.CopyTo(xmpSeg, 4 + xmpHeader.Length);

        using var ms = new MemoryStream(jpegBytes.Length + xmpSeg.Length);
        ms.Write(jpegBytes, 0, 2);
        int pos = 2;
        bool inserted = false;

        while (pos + 4 <= jpegBytes.Length && jpegBytes[pos] == 0xFF)
        {
            int markerStart = pos;
            pos++;
            byte marker = jpegBytes[pos++];
            if (marker == 0xDA || marker == 0xD9)
            {
                if (!inserted) { ms.Write(xmpSeg); inserted = true; }
                ms.Write(jpegBytes, markerStart, jpegBytes.Length - markerStart);
                return ms.ToArray();
            }

            int segLen = BinaryPrimitives.ReadUInt16BigEndian(jpegBytes.AsSpan(pos, 2));
            int segEnd = pos + segLen;
            if (segLen < 2 || segEnd > jpegBytes.Length) break;

            bool isOldXmp = marker == 0xE1 && segLen > xmpHeader.Length + 2 &&
                            jpegBytes.AsSpan(pos + 2, xmpHeader.Length).SequenceEqual(xmpHeader);

            if (!isOldXmp)
            {
                ms.Write(jpegBytes, markerStart, segEnd - markerStart);
                if (marker == 0xE1 && !inserted) { ms.Write(xmpSeg); inserted = true; }
            }
            pos = segEnd;
        }

        if (!inserted) ms.Write(xmpSeg);
        if (pos < jpegBytes.Length) ms.Write(jpegBytes, pos, jpegBytes.Length - pos);
        return ms.ToArray();
    }
}
