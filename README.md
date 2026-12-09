# AlphaChecker

## About

Aplikasi desktop native Windows (WPF .NET 9) untuk memeriksa kamera mirrorless Sony secara offline. Berjalan langsung dalam satu file `AlphaCheck.exe` tanpa server lokal, tanpa browser, dan tanpa ExifTool eksternal.

## Fitur

- Membaca shutter count mekanis asli dari blok MakerNotes Sony `0x9050` (`Tag9050a/b/c/d`) pada file `.ARW`, `.JPG`, dan `.HIF` (mendukung 49 bodi Sony E-Mount: NEX, A3000-A6700, A7/A7R/A7S/A7C, A9, A1, ZV, FX).
- Menampilkan suhu kamera (`0x9403`), status baterai (`0x9406`), audit keaslian metadata EXIF, dan pratinjau JPEG tertanam dari `.ARW`.
- Uji kesehatan sensor (hot/stuck pixel dan debu sensor f/16-f/22 dengan high-pass lokal) langsung di memori bitmap Windows.
- Pemindai perangkat USB Sony (`VID 054C`) dan kartu SD `DCIM`, editor metadata XMP aman untuk salinan JPEG, log servis lokal, serta cetak laporan QC ke PDF.

## Cara Build dan Jalankan

Kebutuhan: Windows 10/11 dengan [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```powershell
# Build AlphaCheck.exe mandiri
powershell -ExecutionPolicy Bypass -File build-exe.ps1

# Jalankan aplikasi
.\AlphaCheck.exe

# Jalankan pengujian otomatis
.\AlphaCheck.exe --self-test --root .
```

## Catatan

Aplikasi ini hanya membaca counter rana asli dari metadata kamera dan tidak mengubah atau mereset shutter count hardware. Jika unit shutter diganti di bengkel, gunakan tab **Log Servis** untuk mencatat riwayat penggantian secara transparan.
