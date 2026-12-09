using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using AlphaCheck.Core;

namespace AlphaCheck;

public partial class MainWindow : Window
{
    private readonly ServiceLogStore _logStore;
    private InspectionResult? _lastInspection;
    private BitmapSource? _sensorSource;
    private string _sensorFileName = string.Empty;
    private bool _sensorShowOriginal;
    private List<ServiceLogEntry> _cachedLogs = [];

    public MainWindow()
    {
        InitializeComponent();
        string logPath = Path.Combine(AppContext.BaseDirectory, "data", "service-log.json");
        _logStore = new ServiceLogStore(logPath);
        TxtEngineMeta.Text = $"{SonyModels.Catalog.Count} model Sony didukung | Native Offline";
        RefreshModelsTable();
        ReloadServiceLogs();
    }

    private void BtnTheme_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)Application.Current;
        bool nextLight = !app.IsLightTheme;
        app.SetTheme(nextLight);
        BtnTheme.Content = nextLight ? "Tema Gelap" : "Tema Terang";
    }

    private void NavTab_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelShutter == null) return;
        PanelShutter.Visibility = NavShutter.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelSensor.Visibility = NavSensor.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelUsb.Visibility = NavUsb.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelLog.Visibility = NavLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelModels.Visibility = NavModels.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavLog.IsChecked == true) ReloadServiceLogs();
        if (NavUsb.IsChecked == true && TxtUsbScanTime.Text.Contains("Klik Pindai"))
            _ = RunUsbScanAsync();
    }

    private void BtnJumpUsb_Click(object sender, RoutedEventArgs e)
    {
        NavUsb.IsChecked = true;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (files == null || files.Length == 0) return;

        if (NavSensor.IsChecked == true)
            LoadSensorFile(files[0]);
        else
        {
            NavShutter.IsChecked = true;
            InspectFile(files[0]);
        }
    }

    // Panel 1: Shutter Count Inspection
    private void BtnPickShutter_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Pilih Foto Kamera Sony (.ARW, .JPG, .HIF)",
            Filter = "Foto Kamera Sony|*.arw;*.jpg;*.jpeg;*.hif;*.tif;*.tiff|Semua File|*.*",
        };
        if (dlg.ShowDialog(this) == true) InspectFile(dlg.FileName);
    }

    private void InspectFile(string path)
    {
        ShutterEmptyBox.Visibility = Visibility.Collapsed;
        ShutterErrorBox.Visibility = Visibility.Collapsed;
        ShutterResultBox.Visibility = Visibility.Collapsed;

        try
        {
            var res = SonyParser.ParseFile(path);
            RenderInspection(res);
        }
        catch (Exception ex)
        {
            TxtShutterError.Text = ex.Message;
            ShutterErrorBox.Visibility = Visibility.Visible;
        }
    }

    private void RenderInspection(InspectionResult r)
    {
        _lastInspection = r;
        ShutterResultBox.Visibility = Visibility.Visible;

        TxtShutterCount.Text = r.ShutterCount.HasValue
            ? r.ShutterCount.Value.ToString("N0")
            : (r.ShutterKind != null && (r.ShutterKind.Contains("Elektronik Saja") || r.ShutterKind.Contains("Global"))
                ? "Elektronik"
                : "Tidak Tersedia");

        TxtModelName.Text = r.FriendlyModel;
        string sizeStr = r.FileSize >= 1024 * 1024 ? $"{r.FileSize / (1024.0 * 1024.0):F1} MB" : $"{r.FileSize / 1024.0:F0} KB";
        TxtModelSub.Text = $"{r.Software ?? "Firmware tidak terbaca"} | {r.Container} | {sizeStr}";

        if (r.WearPercent.HasValue && r.RatedShutter.HasValue)
        {
            double clamped = Math.Clamp(r.WearPercent.Value, 0, 100);
            TxtWearLabel.Text = $"Pemakaian dibanding rating resmi ({r.RatedShutter.Value:N0} jepretan)";
            TxtWearPct.Text = $"{r.WearPercent.Value:F1}%";
            BarWear.Value = clamped;
            TxtWearNote.Text = r.WearPercent.Value < 25
                ? "Pemakaian rana masih rendah."
                : r.WearPercent.Value < 70
                    ? "Pemakaian rana menengah, masih dalam rentang pakai wajar."
                    : "Pemakaian rana tinggi, pertimbangkan inspeksi mekanis lebih ketat.";
        }
        else
        {
            TxtWearLabel.Text = "Rating daya tahan rana resmi Sony";
            TxtWearPct.Text = "Tidak dipublikasikan";
            BarWear.Value = 0;
            TxtWearNote.Text = r.ShutterKind != null
                ? $"Jenis rana model ini: {r.ShutterKind}. Sony tidak memublikasikan angka rating mekanis resmi untuk bodi ini."
                : "Sony tidak memublikasikan angka rating mekanis resmi untuk model ini.";
        }

        TxtMechanism.Text = r.MechanismUsed ?? r.ShutterKind ?? "Tidak terdeteksi";
        TxtTagVariant.Text = r.TagVariant ?? "Tidak ada 0x9050";
        var sec = new List<string>();
        if (r.ShutterCount2.HasValue) sec.Add($"SC2: {r.ShutterCount2.Value:N0}");
        if (r.ShutterCount3.HasValue) sec.Add($"SC3: {r.ShutterCount3.Value:N0}");
        TxtSecondaryCounts.Text = sec.Count > 0 ? string.Join(" / ", sec) : "Tunggal";
        TxtEfcs.Text = r.ElectronicFrontCurtain ?? "Tidak tercatat";

        var exposure = string.Join(" | ", new[] { r.ExposureTime, r.FNumber, r.Iso.HasValue ? $"ISO {r.Iso}" : null }.Where(s => !string.IsNullOrEmpty(s)));
        var focal = r.FocalLength != null ? $"{r.FocalLength}{(r.FocalLength35mm != null ? $" (eq. {r.FocalLength35mm})" : "")}" : "-";
        var batt = r.BatteryLevel.HasValue
            ? $"{r.BatteryLevel}%{(r.BatteryTemperatureC.HasValue ? $" ({r.BatteryTemperatureC:F1} C)" : "")}"
            : "Tidak tercatat";
        var owner = string.Join(" | ", new[] { r.Artist, r.Copyright }.Where(s => !string.IsNullOrEmpty(s)));

        ListSpecs.ItemsSource = new List<KeyValuePair<string, string>>
        {
            new("File", r.FileName),
            new("Kode EXIF Model", r.Model ?? "-"),
            new("Lini & Sensor", string.Join(" | ", new[] { r.Series, r.Sensor }.Where(s => !string.IsNullOrEmpty(s))).DefaultIfEmpty("-")),
            new("Serial Internal (MakerNotes)", r.InternalSerialNumber ?? "Tidak tersedia pada generasi ini"),
            new("Lensa Terpasang", r.LensModel ?? "Manual / Tidak tercatat"),
            new("Eksposur", string.IsNullOrEmpty(exposure) ? "-" : exposure),
            new("Fokal", focal),
            new("Dimensi", r.Dimensions ?? "-"),
            new("Waktu Pemotretan", r.DateTimeOriginal ?? "-"),
            new("Suhu Kamera (Tag 0x9403)", r.CameraTemperatureC.HasValue ? $"{r.CameraTemperatureC} C" : "Tidak tercatat"),
            new("Baterai (Tag 0x9406)", batt),
            new("Mode Fokus", r.FocusMode ?? "-"),
            new("Fotografer / Hak Cipta", string.IsNullOrEmpty(owner) ? "Kosong" : owner),
        };

        if (r.PreviewJpegBytes != null)
        {
            try
            {
                ImgPreview.Source = SensorAnalyzer.DecodeBitmap(r.PreviewJpegBytes);
                ImgPreview.Visibility = Visibility.Visible;
                TxtPreviewEmpty.Visibility = Visibility.Collapsed;
                BtnSendToSensor.IsEnabled = true;
            }
            catch
            {
                ImgPreview.Source = null;
                ImgPreview.Visibility = Visibility.Collapsed;
                TxtPreviewEmpty.Visibility = Visibility.Visible;
                BtnSendToSensor.IsEnabled = false;
            }
        }
        else
        {
            ImgPreview.Source = null;
            ImgPreview.Visibility = Visibility.Collapsed;
            TxtPreviewEmpty.Visibility = Visibility.Visible;
            BtnSendToSensor.IsEnabled = false;
        }

        // Integrity Audit
        TxtIntegrityEmpty.Visibility = Visibility.Collapsed;
        BoxIntegrityBanner.Visibility = Visibility.Visible;
        if (r.IntegrityOverall == "ok")
        {
            BoxIntegrityBanner.SetResourceReference(Border.BackgroundProperty, "OkBgBrush");
            BoxIntegrityBanner.SetResourceReference(Border.BorderBrushProperty, "OkBrush");
            TxtIntegrityBanner.SetResourceReference(TextBlock.ForegroundProperty, "OkBrush");
            TxtIntegrityBanner.Text = "LULUS: Metadata konsisten dengan file asli kamera Sony.";
        }
        else if (r.IntegrityOverall == "warn")
        {
            BoxIntegrityBanner.SetResourceReference(Border.BackgroundProperty, "WarnBgBrush");
            BoxIntegrityBanner.SetResourceReference(Border.BorderBrushProperty, "WarnBrush");
            TxtIntegrityBanner.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
            TxtIntegrityBanner.Text = "PERLU PERHATIAN: Ditemukan catatan ketidakcocokan ringan.";
        }
        else
        {
            BoxIntegrityBanner.SetResourceReference(Border.BackgroundProperty, "AlertBgBrush");
            BoxIntegrityBanner.SetResourceReference(Border.BorderBrushProperty, "AlertBrush");
            TxtIntegrityBanner.SetResourceReference(TextBlock.ForegroundProperty, "AlertBrush");
            TxtIntegrityBanner.Text = "PERINGATAN: Metadata tampak diubah atau tidak lengkap.";
        }
        ListAudit.ItemsSource = r.IntegrityChecks;
    }

    private void BtnSendToSensor_Click(object sender, RoutedEventArgs e)
    {
        if (_lastInspection?.PreviewJpegBytes == null) return;
        _sensorSource = SensorAnalyzer.DecodeBitmap(_lastInspection.PreviewJpegBytes);
        _sensorFileName = _lastInspection.FileName;
        _sensorShowOriginal = false;
        NavSensor.IsChecked = true;
        RunSensorAnalysis();
    }

    private void BtnSaveToLog_Click(object sender, RoutedEventArgs e)
    {
        if (_lastInspection == null) return;
        TxtLogModel.Text = _lastInspection.Model ?? _lastInspection.FriendlyModel;
        TxtLogUnit.Text = _lastInspection.InternalSerialNumber != null ? $"Internal {_lastInspection.InternalSerialNumber}" : "";
        TxtLogCount.Text = _lastInspection.ShutterCount?.ToString() ?? "";
        TxtLogNotes.Text = $"Inspeksi file {_lastInspection.FileName} ({_lastInspection.Software ?? "firmware tidak tercatat"}).";
        NavLog.IsChecked = true;
        TxtLogUnit.Focus();
    }

    // Panel 2: Native Sensor Diagnostics
    private void SensorMode_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtSensorEmptyTitle == null) return;
        bool isHot = RadSensorHot.IsChecked == true;
        TxtSensorEmptyTitle.Text = isHot
            ? "Belum ada foto uji gelap untuk deteksi hot pixel"
            : "Belum ada foto bidang putih untuk deteksi debu sensor";
        TxtSensorEmptyGuide.Text = isHot
            ? "Cara mengambil foto uji: pasang tutup lensa, atur mode Manual, ISO 800 atau 1600, shutter 1 detik, matikan Long Exposure NR, lalu pilih file JPG, PNG, atau ARW di sini."
            : "Cara mengambil foto uji: arahkan kamera ke dinding putih atau langit merata, atur bukaan f/16 hingga f/22, fokus manual ke tak hingga (infinity), lalu pilih file JPG, PNG, atau ARW di sini.";

        if (_sensorSource != null) RunSensorAnalysis();
    }

    private void BtnPickSensor_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Pilih Foto Uji Sensor (.JPG, .PNG, .ARW)",
            Filter = "Foto Uji Sensor|*.jpg;*.jpeg;*.png;*.bmp;*.arw|Semua File|*.*",
        };
        if (dlg.ShowDialog(this) == true) LoadSensorFile(dlg.FileName);
    }

    private void LoadSensorFile(string path)
    {
        try
        {
            byte[] imgBytes;
            if (Path.GetExtension(path).Equals(".arw", StringComparison.OrdinalIgnoreCase))
            {
                var parsed = SonyParser.ParseFile(path);
                imgBytes = parsed.PreviewJpegBytes
                    ?? throw new InvalidOperationException("File ARW ini tidak memuat pratinjau JPEG tertanam untuk uji sensor.");
            }
            else
            {
                imgBytes = File.ReadAllBytes(path);
            }

            _sensorSource = SensorAnalyzer.DecodeBitmap(imgBytes);
            _sensorFileName = Path.GetFileName(path);
            _sensorShowOriginal = false;
            RunSensorAnalysis();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Gagal memuat foto uji sensor:\n{ex.Message}", "AlphaCheck", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RunSensorAnalysis()
    {
        if (_sensorSource == null) return;
        var mode = RadSensorHot.IsChecked == true ? SensorCheckMode.HotPixel : SensorCheckMode.Dust;
        int sens = (int)Math.Round(SliderSens.Value);
        var result = SensorAnalyzer.Analyze(_sensorSource, mode, sens, _sensorShowOriginal);

        SensorEmptyBox.Visibility = Visibility.Collapsed;
        SensorStageBox.Visibility = Visibility.Visible;
        BtnToggleOriginal.IsEnabled = true;
        BtnToggleOriginal.Content = _sensorShowOriginal ? "Tampilkan Mode Kontras Analisa" : "Tampilkan Foto Asli";

        ImgSensorCanvas.Source = result.RenderedBitmap;
        TxtSensorCaption.Text = $"{_sensorFileName} | {(mode == SensorCheckMode.HotPixel ? "Uji Hot Pixel" : "Uji Debu Sensor")} | {(_sensorShowOriginal ? "Tampilan foto asli" : "Tampilan kontras diperkuat")}";
        TxtSensorStatus.Text = result.StatusText;
        TxtSensorDim.Text = result.DimensionsText;
        TxtSensorLuma.Text = result.MeanLumaText;
        TxtSensorCount.Text = result.TotalDetected.ToString("N0");
        GridSensorPoints.ItemsSource = result.TopPoints;
    }

    private void SliderSens_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtSensLabel == null) return;
        TxtSensLabel.Text = $"Sensitivitas deteksi: {(int)Math.Round(SliderSens.Value)}";
        if (_sensorSource != null) RunSensorAnalysis();
    }

    private void BtnSensMinus_Click(object sender, RoutedEventArgs e) =>
        SliderSens.Value = Math.Max(SliderSens.Minimum, SliderSens.Value - 10);

    private void BtnSensPlus_Click(object sender, RoutedEventArgs e) =>
        SliderSens.Value = Math.Min(SliderSens.Maximum, SliderSens.Value + 10);

    private void BtnToggleOriginal_Click(object sender, RoutedEventArgs e)
    {
        _sensorShowOriginal = !_sensorShowOriginal;
        RunSensorAnalysis();
    }

    // Panel 3: USB, SD Card & Safe Metadata Copy
    private async void BtnScanUsb_Click(object sender, RoutedEventArgs e) => await RunUsbScanAsync();

    private async Task RunUsbScanAsync()
    {
        BtnScanUsb.IsEnabled = false;
        TxtUsbScanTime.Text = "Memindai perangkat USB Sony (VID 054C) dan kartu memori DCIM...";
        try
        {
            var scan = await UsbBridge.ScanAsync();
            TxtUsbScanTime.Text = $"Pemindaian terakhir: {scan.ScannedAt:HH:mm:ss}";
            ListUsbCameras.ItemsSource = scan.Cameras;
            TxtNoUsbCam.Visibility = scan.Cameras.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ListCards.ItemsSource = scan.Cards;
            TxtNoCards.Visibility = scan.Cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            BtnScanUsb.IsEnabled = true;
        }
    }

    private void BtnInspectCardPhoto_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string fullPath } && File.Exists(fullPath))
        {
            NavShutter.IsChecked = true;
            InspectFile(fullPath);
        }
    }

    private void BtnPickMetaJpeg_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Pilih File JPEG Sumber",
            Filter = "Foto JPEG|*.jpg;*.jpeg",
        };
        if (dlg.ShowDialog(this) == true) TxtMetaSourcePath.Text = dlg.FileName;
    }

    private void BtnSaveMetaJpeg_Click(object sender, RoutedEventArgs e)
    {
        string src = TxtMetaSourcePath.Text.Trim();
        if (string.IsNullOrEmpty(src) || !File.Exists(src))
        {
            ShowFeedback(TxtMetaFeedback, "Pilih file JPEG sumber terlebih dahulu.", isError: true);
            return;
        }
        if (string.IsNullOrWhiteSpace(TxtMetaArtist.Text) &&
            string.IsNullOrWhiteSpace(TxtMetaCopyright.Text) &&
            string.IsNullOrWhiteSpace(TxtMetaDesc.Text))
        {
            ShowFeedback(TxtMetaFeedback, "Isi minimal satu kolom metadata (Fotografer, Hak Cipta, atau Deskripsi).", isError: true);
            return;
        }

        string baseName = Path.GetFileNameWithoutExtension(src);
        var save = new SaveFileDialog
        {
            Title = "Simpan Salinan JPEG Bermetadata",
            Filter = "Foto JPEG|*.jpg",
            FileName = $"{baseName}_tagged.jpg",
        };
        if (save.ShowDialog(this) != true) return;

        try
        {
            byte[] outBytes = SonyParser.WriteSafeJpegMetadata(
                File.ReadAllBytes(src),
                TxtMetaArtist.Text,
                TxtMetaCopyright.Text,
                TxtMetaDesc.Text
            );
            File.WriteAllBytes(save.FileName, outBytes);
            ShowFeedback(TxtMetaFeedback, $"Tersimpan di {Path.GetFileName(save.FileName)}. Blok EXIF dan MakerNotes 0x9050 asli tetap utuh.", isError: false);
        }
        catch (Exception ex)
        {
            ShowFeedback(TxtMetaFeedback, ex.Message, isError: true);
        }
    }

    // Panel 4: Service Log
    private void ReloadServiceLogs()
    {
        _cachedLogs = _logStore.LoadAll();
        ApplyLogFilter();
    }

    private void ApplyLogFilter()
    {
        string q = (TxtLogSearch?.Text ?? string.Empty).Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _cachedLogs
            : _cachedLogs.Where(x =>
                x.Model.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.UnitLabel.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Notes.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        LogEmptyBox.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GridLogs.Visibility = filtered.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        GridLogs.ItemsSource = filtered;
    }

    private void TxtLogSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyLogFilter();

    private void BtnSaveLogEntry_Click(object sender, RoutedEventArgs e)
    {
        string model = TxtLogModel.Text.Trim();
        if (string.IsNullOrEmpty(model))
        {
            ShowFeedback(TxtLogFeedback, "Model kamera Sony wajib diisi.", isError: true);
            TxtLogModel.Focus();
            return;
        }

        int? count = int.TryParse(TxtLogCount.Text.Trim(), out int cVal) && cVal >= 0 ? cVal : null;
        int? rep = int.TryParse(TxtLogReplacedAt.Text.Trim(), out int rVal) && rVal >= 0 ? rVal : null;
        string evType = (CmbLogType.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "inspection";

        _logStore.Add(model, TxtLogUnit.Text, evType, count, rep, TxtLogSensor.Text, TxtLogNotes.Text);
        TxtLogModel.Clear();
        TxtLogUnit.Clear();
        TxtLogCount.Clear();
        TxtLogReplacedAt.Clear();
        TxtLogSensor.Clear();
        TxtLogNotes.Clear();

        ReloadServiceLogs();
        ShowFeedback(TxtLogFeedback, $"Catatan untuk {model} berhasil disimpan ke log lokal.", isError: false);
    }

    private void BtnDeleteLog_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            _logStore.Remove(id);
            ReloadServiceLogs();
        }
    }

    private void BtnExportLog_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Ekspor Log Servis JSON",
            Filter = "JSON|*.json",
            FileName = $"alphacheck-service-log-{DateTime.Now:yyyy-MM-dd}.json",
        };
        if (dlg.ShowDialog(this) != true) return;
        string json = System.Text.Json.JsonSerializer.Serialize(_cachedLogs, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(dlg.FileName, json);
        ShowFeedback(TxtLogFeedback, $"Log berhasil diekspor ke {Path.GetFileName(dlg.FileName)}.", isError: false);
    }

    // Panel 5: Sony Models Matrix
    private void ModelFilter_Changed(object sender, RoutedEventArgs e) => RefreshModelsTable();

    private void RefreshModelsTable()
    {
        if (GridModels == null) return;
        string q = (TxtModelSearch?.Text ?? string.Empty).Trim();
        string series = (CmbModelSeries?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";

        var filtered = SonyModels.Catalog.Where(m =>
            (series == "all" || m.Series == series) &&
            (string.IsNullOrEmpty(q) ||
             m.Id.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             m.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             m.Sensor.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();

        GridModels.ItemsSource = filtered;
    }

    // Native Windows Print / Save PDF QC Sheet
    private void BtnPrintQc_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;

        var doc = new FlowDocument
        {
            PagePadding = new Thickness(48),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            ColumnWidth = 999999,
        };
        doc.Blocks.Add(new Paragraph(new Run("AlphaCheck | Laporan Inspeksi Kamera Sony")) { FontSize = 18, FontWeight = FontWeights.Bold });
        doc.Blocks.Add(new Paragraph(new Run($"Dicetak pada: {DateTime.Now:dd MMM yyyy HH:mm}")) { Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 14) });

        if (_lastInspection != null)
        {
            var r = _lastInspection;
            doc.Blocks.Add(new Paragraph(new Run($"Model: {r.FriendlyModel} ({r.Model ?? "-"})")) { FontWeight = FontWeights.Bold });
            doc.Blocks.Add(new Paragraph(new Run($"Total Rana Mekanis (Shutter Count): {(r.ShutterCount.HasValue ? r.ShutterCount.Value.ToString("N0") : "Tidak Tersedia")}")));
            doc.Blocks.Add(new Paragraph(new Run($"Firmware / Software: {r.Software ?? "-"}")));
            doc.Blocks.Add(new Paragraph(new Run($"Blok Dekode: {r.TagVariant ?? "-"} | Mode Rana: {r.MechanismUsed ?? "-"}")));
            doc.Blocks.Add(new Paragraph(new Run($"Lensa: {r.LensModel ?? "-"} | Waktu Pemotretan: {r.DateTimeOriginal ?? "-"}")));
            doc.Blocks.Add(new Paragraph(new Run($"Status Audit Keaslian Metadata: {r.IntegrityOverall.ToUpperInvariant()}")));
            foreach (var c in r.IntegrityChecks)
                doc.Blocks.Add(new Paragraph(new Run($"- [{c.StatusLabel}] {c.Label}: {c.Detail}")) { Margin = new Thickness(12, 2, 0, 2) });
        }
        else
        {
            doc.Blocks.Add(new Paragraph(new Run("Belum ada foto kamera yang diperiksa pada sesi ini.")));
        }

        dlg.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, "Laporan QC AlphaCheck");
    }

    private static void ShowFeedback(TextBlock target, string message, bool isError)
    {
        target.Text = message;
        target.Visibility = Visibility.Visible;
        target.SetResourceReference(TextBlock.ForegroundProperty, isError ? "AlertBrush" : "OkBrush");
    }
}

internal static class StringExtensions
{
    public static string DefaultIfEmpty(this string value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}
