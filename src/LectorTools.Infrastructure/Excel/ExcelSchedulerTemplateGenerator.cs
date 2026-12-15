using ClosedXML.Excel;
using LectorTools.Core.Interfaces;

namespace LectorTools.Infrastructure.Excel;

/// <summary>
/// Generates a standardized downloadable Automated Duty Scheduler input template (.xlsx)
/// containing:
/// 1. 'Lectors' (attendance eligibility, Harian &amp; Mingguan general availability, has_specific_request flag)
/// 2. 'Specific Requests' (user-friendly individual request overrides with automatic lector_name dropdown)
/// 3. 'Examples' (reference-only examples, ignored on import)
/// 4. 'Instructions' (Indonesian-guided workflow and column reference, ignored on import)
/// 5. '_Lookup' (hidden classic Excel-compatible helper sheet powering the SpecificRequestLectors dropdown)
/// </summary>
public sealed class ExcelSchedulerTemplateGenerator : ISchedulerTemplateGenerator
{
    public const string LectorsSheetName = "Lectors";
    public const string SpecificRequestsSheetName = "Specific Requests";
    public const string ExamplesSheetName = "Examples";
    public const string InstructionsSheetName = "Instructions";
    public const string LookupSheetName = "_Lookup";

    public const string SpecificRequestLectorsDefinedName = "SpecificRequestLectors";
    public const int ValidationLastRow = 1000;
    public const string SpecificRequestLectorsFormula =
        "OFFSET(_Lookup!$B$2,0,0,MAX(1,COUNT(_Lookup!$A$2:$A$1000)),1)";

    public static readonly DateTime MinValidDate = new(2000, 1, 1);
    public static readonly DateTime MaxValidDate = new(2100, 12, 31);

    private static readonly XLColor RequiredHeaderBackground = XLColor.FromHtml("#DBEAFE");
    private static readonly XLColor RequiredHeaderForeground = XLColor.FromHtml("#1E3A8A");
    private static readonly XLColor RequiredAccentBorder = XLColor.FromHtml("#2563EB");

    private static readonly XLColor AvailabilityHeaderBackground = XLColor.FromHtml("#DCFCE7");
    private static readonly XLColor AvailabilityHeaderForeground = XLColor.FromHtml("#166534");
    private static readonly XLColor AvailabilityAccentBorder = XLColor.FromHtml("#16A34A");

    private static readonly XLColor FlagHeaderBackground = XLColor.FromHtml("#FEF3C7");
    private static readonly XLColor FlagHeaderForeground = XLColor.FromHtml("#92400E");
    private static readonly XLColor FlagAccentBorder = XLColor.FromHtml("#D97706");

    private static readonly XLColor OptionalHeaderBackground = XLColor.FromHtml("#F3F4F6");
    private static readonly XLColor OptionalHeaderForeground = XLColor.FromHtml("#4B5563");
    private static readonly XLColor OptionalHeaderBorder = XLColor.FromHtml("#9CA3AF");

    private static readonly XLColor SectionBannerBackground = XLColor.FromHtml("#1E3A8A");
    private static readonly XLColor SectionBannerForeground = XLColor.White;
    private static readonly XLColor TableHeaderBackground = XLColor.FromHtml("#D9E2F3");
    private static readonly XLColor TableHeaderForeground = XLColor.FromHtml("#1F2937");
    private static readonly XLColor SubtleGridBorder = XLColor.FromHtml("#E5E7EB");
    private static readonly XLColor RequiredBadgeFill = XLColor.FromHtml("#DBEAFE");
    private static readonly XLColor AvailabilityBadgeFill = XLColor.FromHtml("#DCFCE7");
    private static readonly XLColor FlagBadgeFill = XLColor.FromHtml("#FEF3C7");
    private static readonly XLColor OptionalBadgeFill = XLColor.FromHtml("#F3F4F6");

    private enum ColumnTier
    {
        Required,
        Availability,
        Flag,
        Optional
    }

    private sealed record ColumnSpec(
        string SheetName,
        string HeaderName,
        ColumnTier Tier,
        string RequirementLabel,
        string PromptTitle,
        string PromptMessage,
        string AcceptedValues,
        string RuleDescription,
        string ExampleValue,
        double MinWidth,
        string? DropdownListFormula = null,
        string? DropdownErrorTitle = null,
        string? DropdownErrorMessage = null,
        bool IsDateValidated = false,
        string? DateErrorTitle = null,
        string? DateErrorMessage = null);

    private static readonly ColumnSpec[] LectorColumns =
    [
        new(
            LectorsSheetName,
            "name",
            ColumnTier.Required,
            "Wajib / Required",
            "name (Wajib)",
            "Masukkan nama lengkap/unik lektor (tidak peka huruf besar/kecil). Nama kosong atau duplikat ditolak.",
            "Nama unik lektor (contoh: Maria, Andi, Budi).",
            "ID internal dibuat otomatis saat impor. Nama dengan has_specific_request = Ya otomatis muncul di dropdown 'Specific Requests'.",
            "Maria",
            22.0),
        new(
            LectorsSheetName,
            "attended_monthly_meeting",
            ColumnTier.Required,
            "Wajib / Required",
            "attended_monthly_meeting (Wajib)",
            "Pilih Ya jika hadir rapat bulanan, atau Tidak. Tidak boleh keduanya Ya bersama excused_monthly_meeting.",
            "Dropdown: Ya / Tidak (juga menerima Yes/No, true/false, 1/0).",
            "Ya (dengan excused=Tidak) => minimal 1 Misa Harian & 1 Misa Mingguan (tanpa batas atas).",
            "Ya",
            24.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak' (atau Yes/No, true/false)."),
        new(
            LectorsSheetName,
            "excused_monthly_meeting",
            ColumnTier.Required,
            "Wajib / Required",
            "excused_monthly_meeting (Wajib)",
            "Pilih Ya jika izin resmi rapat bulanan, atau Tidak. Tidak boleh keduanya Ya bersama attended_monthly_meeting.",
            "Dropdown: Ya / Tidak (juga menerima Yes/No, true/false, 1/0).",
            "Ya (dengan attended=Tidak) => maksimal 1 Misa Harian, 0 Misa Mingguan. Keduanya Tidak => 0 tugas.",
            "Tidak",
            24.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak' (atau Yes/No, true/false)."),
        new(
            LectorsSheetName,
            "harian_pagi",
            ColumnTier.Availability,
            "Kesanggupan Harian",
            "harian_pagi (Misa Harian Pagi)",
            "Pilih Ya jika bersedia tugas Misa Harian Pagi (05:30 & 06:00). Boleh pilih bersama harian_sore.",
            "Dropdown: Ya / Tidak (kosong dianggap Tidak).",
            "Kesanggupan umum Misa Harian Pagi (05:30, 06:00). Lektor Hadir/Izin wajib memilih minimal satu opsi Harian.",
            "Ya",
            16.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak'."),
        new(
            LectorsSheetName,
            "harian_sore",
            ColumnTier.Availability,
            "Kesanggupan Harian",
            "harian_sore (Misa Harian Sore)",
            "Pilih Ya jika bersedia tugas Misa Harian Sore (17:30). Boleh pilih bersama harian_pagi.",
            "Dropdown: Ya / Tidak (kosong dianggap Tidak).",
            "Kesanggupan umum Misa Harian Sore (17:30). Periode yang tidak dipilih otomatis dikecualikan.",
            "Tidak",
            16.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak'."),
        new(
            LectorsSheetName,
            "harian_kapan_saja",
            ColumnTier.Availability,
            "Kesanggupan Harian",
            "harian_kapan_saja (Harian Kapan Saja)",
            "Pilih Ya jika bersedia semua jam Misa Harian (05:30, 06:00, 17:30).",
            "Dropdown: Ya / Tidak (kosong dianggap Tidak).",
            "Mencakup seluruh jam Misa Harian. Jika dipilih Ya, kolom harian_pagi/harian_sore tidak perlu diisi ulang.",
            "Tidak",
            19.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak'."),
        new(
            LectorsSheetName,
            "mingguan_pagi",
            ColumnTier.Availability,
            "Kesanggupan Mingguan",
            "mingguan_pagi (Misa Mingguan Pagi)",
            "Pilih Ya jika bersedia tugas Misa Mingguan Pagi (07:00 & 09:00). Kosong boleh untuk lektor Izin/Tidak Hadir.",
            "Dropdown: Ya / Tidak (kosong dianggap Tidak).",
            "Kesanggupan umum Misa Mingguan Pagi (07:00, 09:00). Lektor Hadir wajib memilih minimal satu opsi Mingguan.",
            "Ya",
            17.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak'."),
        new(
            LectorsSheetName,
            "mingguan_sore",
            ColumnTier.Availability,
            "Kesanggupan Mingguan",
            "mingguan_sore (Misa Mingguan Sore)",
            "Pilih Ya jika bersedia tugas Misa Mingguan Sore (16:30 & 18:30).",
            "Dropdown: Ya / Tidak (kosong dianggap Tidak).",
            "Kesanggupan umum Misa Mingguan Sore (16:30, 18:30). Periode yang tidak dipilih otomatis dikecualikan.",
            "Tidak",
            17.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak'."),
        new(
            LectorsSheetName,
            "mingguan_kapan_saja",
            ColumnTier.Availability,
            "Kesanggupan Mingguan",
            "mingguan_kapan_saja (Mingguan Kapan Saja)",
            "Pilih Ya jika bersedia semua jam Misa Mingguan (Sabtu 16:30, 18:30 & Minggu 07:00, 09:00, 16:30, 18:30).",
            "Dropdown: Ya / Tidak (kosong dianggap Tidak).",
            "Mencakup seluruh jam Misa Mingguan. Jika dipilih Ya, kolom mingguan_pagi/mingguan_sore tidak perlu diisi ulang.",
            "Tidak",
            21.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak'."),
        new(
            LectorsSheetName,
            "has_specific_request",
            ColumnTier.Flag,
            "Penanda Khusus",
            "has_specific_request (Permintaan Khusus)",
            "Pilih Ya jika lektor memiliki permintaan khusus/tanggal tertentu di sheet 'Specific Requests'.",
            "Dropdown: Ya / Tidak (kosong dianggap Tidak).",
            "Hanya lektor bertanda Ya yang otomatis muncul di dropdown 'Specific Requests.lector_name'.",
            "Ya",
            21.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak'.")
    ];

    private static readonly ColumnSpec[] SpecificRequestColumns =
    [
        new(
            SpecificRequestsSheetName,
            "lector_name",
            ColumnTier.Required,
            "Wajib / Required",
            "lector_name (Wajib)",
            "Pilih nama lektor dari dropdown (otomatis terisi dari sheet 'Lectors' yang bertanda has_specific_request = Ya).",
            "Dropdown otomatis berisi lektor dengan has_specific_request = Ya.",
            "Satu lektor boleh memiliki banyak baris permintaan khusus. Pastikan has_specific_request = Ya di sheet 'Lectors'.",
            "Maria",
            22.0,
            DropdownListFormula: $"={SpecificRequestLectorsDefinedName}",
            DropdownErrorTitle: "Nama Lektor Tidak Ditemukan",
            DropdownErrorMessage: "Pilih nama lektor dari dropdown, atau tandai 'has_specific_request = Ya' di sheet 'Lectors' terlebih dahulu."),
        new(
            SpecificRequestsSheetName,
            "request_mode",
            ColumnTier.Required,
            "Wajib / Required",
            "request_mode (Wajib)",
            "Pilih 'include' (prioritas/preferensi) atau 'exclude' (tidak bisa tugas / pengecualian keras).",
            "Dropdown: include atau exclude.",
            "'exclude' adalah batasan keras (tidak pernah dilanggar). 'include' menambah bobot prioritas pada slot yang memenuhi kesanggupan umum.",
            "exclude",
            16.0,
            DropdownListFormula: "\"include,exclude\"",
            DropdownErrorTitle: "Mode Tidak Valid",
            DropdownErrorMessage: "Pilih 'include' atau 'exclude'."),
        new(
            SpecificRequestsSheetName,
            "mass_type",
            ColumnTier.Optional,
            "Opsional",
            "mass_type (Opsional)",
            "Pilih jenis Misa: 'harian' atau 'mingguan'. Kosongkan jika berlaku untuk keduanya.",
            "Dropdown: harian / mingguan, atau kosong (keduanya).",
            "Membatasi permintaan khusus ke Misa Harian atau Misa Mingguan saja.",
            "mingguan",
            14.0,
            DropdownListFormula: "\"harian,mingguan\"",
            DropdownErrorTitle: "Jenis Misa Tidak Valid",
            DropdownErrorMessage: "Pilih 'harian' atau 'mingguan', atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "time_period",
            ColumnTier.Optional,
            "Opsional",
            "time_period (Opsional)",
            "Pilih periode waktu: 'pagi' atau 'sore'. Kosongkan jika berlaku untuk semua jam.",
            "Dropdown: pagi / sore (juga menerima 'morning'), atau kosong.",
            "Harian: pagi = 05:30, 06:00 | sore = 17:30. Mingguan: pagi = 07:00, 09:00 | sore = 16:30, 18:30.",
            "pagi",
            14.0,
            DropdownListFormula: "\"pagi,sore\"",
            DropdownErrorTitle: "Periode Waktu Tidak Valid",
            DropdownErrorMessage: "Pilih 'pagi' atau 'sore', atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "weekly_day",
            ColumnTier.Optional,
            "Opsional",
            "weekly_day (Opsional — Mingguan)",
            "Pilih hari Misa Mingguan: 'Sabtu' atau 'Minggu'. Hanya berlaku untuk Misa Mingguan ('mingguan').",
            "Dropdown: Sabtu / Minggu, atau kosong.",
            "Tidak boleh digunakan bersamaan dengan mass_type = 'harian'.",
            "Minggu",
            14.0,
            DropdownListFormula: "\"Sabtu,Minggu\"",
            DropdownErrorTitle: "Hari Mingguan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Sabtu' atau 'Minggu', atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "specific_date",
            ColumnTier.Optional,
            "Opsional",
            "specific_date (Opsional — Tanggal Spesifik)",
            "Masukkan satu tanggal pasti dengan format YYYY-MM-DD (kompatibel dengan date-picker Excel). Berlaku untuk Harian & Mingguan.",
            "Tanggal YYYY-MM-DD (2000-01-01 s.d. 2100-12-31), atau kosong.",
            "Mencocokkan slot pada tanggal pasti ini. Jika digabung dengan date_start/date_end, harus berada di dalam rentang tersebut.",
            "2026-12-13",
            15.0,
            IsDateValidated: true,
            DateErrorTitle: "Tanggal Spesifik Tidak Valid",
            DateErrorMessage: "Masukkan tanggal valid berformat YYYY-MM-DD (2000-01-01 s.d. 2100-12-31), atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "date_start",
            ColumnTier.Optional,
            "Opsional",
            "date_start (Opsional — Tanggal Mulai)",
            "Tanggal awal rentang (inklusif) berformat YYYY-MM-DD. Gunakan bersama date_end untuk cuti/izin beberapa hari.",
            "Tanggal YYYY-MM-DD (2000-01-01 s.d. 2100-12-31), atau kosong.",
            "Mencocokkan slot pada atau setelah date_start. Harus <= date_end jika keduanya diisi.",
            "2026-12-20",
            14.0,
            IsDateValidated: true,
            DateErrorTitle: "Tanggal Mulai Tidak Valid",
            DateErrorMessage: "Masukkan tanggal valid berformat YYYY-MM-DD (2000-01-01 s.d. 2100-12-31), atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "date_end",
            ColumnTier.Optional,
            "Opsional",
            "date_end (Opsional — Tanggal Selesai)",
            "Tanggal akhir rentang (inklusif) berformat YYYY-MM-DD.",
            "Tanggal YYYY-MM-DD (2000-01-01 s.d. 2100-12-31), atau kosong.",
            "Mencocokkan slot pada atau sebelum date_end. Harus >= date_start jika keduanya diisi.",
            "2026-12-27",
            14.0,
            IsDateValidated: true,
            DateErrorTitle: "Tanggal Selesai Tidak Valid",
            DateErrorMessage: "Masukkan tanggal valid berformat YYYY-MM-DD (2000-01-01 s.d. 2100-12-31), atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "week_start",
            ColumnTier.Optional,
            "Opsional",
            "week_start (Opsional — Minggu Awal)",
            "Minggu siklus awal (angka 1, 2, 3, dst., inklusif).",
            "Bilangan bulat >= 1, atau kosong.",
            "Mencocokkan slot dengan nomor minggu >= week_start. Harus <= week_end jika keduanya diisi.",
            "1",
            13.0),
        new(
            SpecificRequestsSheetName,
            "week_end",
            ColumnTier.Optional,
            "Opsional",
            "week_end (Opsional — Minggu Akhir)",
            "Minggu siklus akhir (angka 1, 2, 3, dst., inklusif).",
            "Bilangan bulat >= 1, atau kosong.",
            "Mencocokkan slot dengan nomor minggu <= week_end. Harus >= week_start jika keduanya diisi.",
            "2",
            13.0),
        new(
            SpecificRequestsSheetName,
            "priority",
            ColumnTier.Optional,
            "Opsional",
            "priority (Opsional — Prioritas)",
            "Bobot prioritas untuk mode 'include' (angka bulat >= 1, default 1 jika kosong). Semakin besar = semakin diprioritaskan.",
            "Bilangan bulat >= 1, atau kosong (default 1).",
            "Dijumlahkan untuk setiap permintaan 'include' yang cocok pada slot yang memenuhi kesanggupan umum.",
            "3",
            12.0),
        new(
            SpecificRequestsSheetName,
            "notes",
            ColumnTier.Optional,
            "Opsional",
            "notes (Opsional — Catatan)",
            "Catatan bebas untuk menjelaskan alasan permintaan (misalnya: 'Ke luar kota', 'Hanya bisa Minggu pagi').",
            "Teks bebas, atau kosong.",
            "Disimpan untuk penelusuran koordinator dan ditampilkan pada tab preview 'Specific Requests'.",
            "Ke luar kota bersama keluarga",
            28.0)
    ];

    public async Task GenerateTemplateAsync(
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);
        string fullDestPath = Path.GetFullPath(destinationFilePath);

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            string? directory = Path.GetDirectoryName(fullDestPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using var workbook = new XLWorkbook();

            BuildLectorsSheet(workbook.Worksheets.Add(LectorsSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            // Hidden classic Excel-compatible helper sheet powering the dynamic SpecificRequestLectors dropdown
            // (zero dynamic arrays / #SPILL! errors, works across all Excel versions)
            IXLWorksheet lookupWs = workbook.Worksheets.Add(LookupSheetName);
            BuildLookupSheet(lookupWs);
            workbook.DefinedNames.Add(SpecificRequestLectorsDefinedName, SpecificRequestLectorsFormula);
            cancellationToken.ThrowIfCancellationRequested();

            BuildSpecificRequestsSheet(workbook.Worksheets.Add(SpecificRequestsSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            BuildExamplesSheet(workbook.Worksheets.Add(ExamplesSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            BuildInstructionsSheet(workbook.Worksheets.Add(InstructionsSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            // Keep _Lookup hidden and positioned at the end so user-facing tab order is:
            // Lectors | Specific Requests | Examples | Instructions
            lookupWs.Position = workbook.Worksheets.Count;
            lookupWs.Visibility = XLWorksheetVisibility.Hidden;

            workbook.SaveAs(fullDestPath);
        }, cancellationToken);
    }

    private static void BuildLectorsSheet(IXLWorksheet ws)
    {
        for (int col = 2; col <= LectorColumns.Length; col++)
        {
            ws.Column(col).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        WriteTemplateHeaders(ws, LectorColumns);

        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, 1, LectorColumns.Length).SetAutoFilter();

        ApplyReadableColumnWidths(
            ws,
            LectorColumns.Length,
            lastRow: 1,
            LectorColumns.Select(c => c.MinWidth).ToArray(),
            maxWidth: 40.0);
    }

    private static void BuildLookupSheet(IXLWorksheet ws)
    {
        ws.Cell(1, 1).Value = "FlaggedIndex";
        ws.Cell(1, 2).Value = "SpecificRequestLectors";

        for (int r = 2; r <= ValidationLastRow; r++)
        {
            string condition =
                $"AND({LectorsSheetName}!A{r}<>\"\",OR(UPPER(TRIM({LectorsSheetName}!J{r}))=\"YA\",UPPER(TRIM({LectorsSheetName}!J{r}))=\"YES\",UPPER(TRIM({LectorsSheetName}!J{r}))=\"TRUE\",{LectorsSheetName}!J{r}=1))";

            ws.Cell(r, 1).FormulaA1 = r == 2
                ? $"IF({condition},1,\"\")"
                : $"IF({condition},COUNT($A$2:A{r - 1})+1,\"\")";

            ws.Cell(r, 2).FormulaA1 =
                $"IFERROR(INDEX({LectorsSheetName}!$A$2:$A${ValidationLastRow},MATCH(ROW()-1,$A$2:$A${ValidationLastRow},0)),\"\")";
        }
    }

    private static void BuildSpecificRequestsSheet(IXLWorksheet ws)
    {
        ws.Column(2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        // Date columns: specific_date (6), date_start (7), date_end (8)
        for (int dateCol = 6; dateCol <= 8; dateCol++)
        {
            ws.Column(dateCol).Style.DateFormat.Format = "yyyy-MM-dd";
            ws.Column(dateCol).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        ws.Column(9).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(10).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(11).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        WriteTemplateHeaders(ws, SpecificRequestColumns);

        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, 1, SpecificRequestColumns.Length).SetAutoFilter();

        ApplyReadableColumnWidths(
            ws,
            SpecificRequestColumns.Length,
            lastRow: 1,
            SpecificRequestColumns.Select(c => c.MinWidth).ToArray(),
            maxWidth: 42.0);
    }

    private static void WriteTemplateHeaders(IXLWorksheet ws, ColumnSpec[] specs)
    {
        for (int i = 0; i < specs.Length; i++)
        {
            ColumnSpec spec = specs[i];
            int col = i + 1;
            IXLCell cell = ws.Cell(1, col);
            cell.Value = spec.HeaderName;
            cell.Style.Font.Bold = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Border.TopBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.TopBorderColor = OptionalHeaderBorder;
            cell.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.LeftBorderColor = OptionalHeaderBorder;
            cell.Style.Border.RightBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.RightBorderColor = OptionalHeaderBorder;

            switch (spec.Tier)
            {
                case ColumnTier.Required:
                    cell.Style.Fill.BackgroundColor = RequiredHeaderBackground;
                    cell.Style.Font.FontColor = RequiredHeaderForeground;
                    cell.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                    cell.Style.Border.BottomBorderColor = RequiredAccentBorder;
                    break;
                case ColumnTier.Availability:
                    cell.Style.Fill.BackgroundColor = AvailabilityHeaderBackground;
                    cell.Style.Font.FontColor = AvailabilityHeaderForeground;
                    cell.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                    cell.Style.Border.BottomBorderColor = AvailabilityAccentBorder;
                    break;
                case ColumnTier.Flag:
                    cell.Style.Fill.BackgroundColor = FlagHeaderBackground;
                    cell.Style.Font.FontColor = FlagHeaderForeground;
                    cell.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                    cell.Style.Border.BottomBorderColor = FlagAccentBorder;
                    break;
                default:
                    cell.Style.Fill.BackgroundColor = OptionalHeaderBackground;
                    cell.Style.Font.FontColor = OptionalHeaderForeground;
                    cell.Style.Font.Italic = true;
                    cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.BottomBorderColor = OptionalHeaderBorder;
                    break;
            }

            IXLDataValidation validation = ws.Range(2, col, ValidationLastRow, col).CreateDataValidation();
            validation.IgnoreBlanks = true;
            validation.ShowInputMessage = true;
            validation.InputTitle = spec.PromptTitle;
            validation.InputMessage = spec.PromptMessage;

            if (!string.IsNullOrWhiteSpace(spec.DropdownListFormula))
            {
                validation.List(spec.DropdownListFormula, inCellDropdown: true);
                validation.ShowErrorMessage = true;
                validation.ErrorStyle = XLErrorStyle.Warning;
                validation.ErrorTitle = spec.DropdownErrorTitle ?? "Pilihan Tidak Valid";
                validation.ErrorMessage = spec.DropdownErrorMessage ?? "Pilih nilai dari daftar dropdown.";
            }
            else if (spec.IsDateValidated)
            {
                validation.Date.Between(MinValidDate, MaxValidDate);
                validation.ShowErrorMessage = true;
                validation.ErrorStyle = XLErrorStyle.Warning;
                validation.ErrorTitle = spec.DateErrorTitle ?? "Tanggal Tidak Valid";
                validation.ErrorMessage = spec.DateErrorMessage ?? "Masukkan tanggal valid berformat YYYY-MM-DD.";
            }
            else
            {
                validation.AllowedValues = XLAllowedValues.AnyValue;
                validation.ShowErrorMessage = false;
            }
        }

        ws.Row(1).Height = 28;
    }

    private static void BuildExamplesSheet(IXLWorksheet ws)
    {
        IXLRange banner = ws.Range(1, 1, 1, 12);
        banner.Merge();
        ws.Cell(1, 1).Value = "Lector Tools — Contoh Pengisian Kesanggupan & Permintaan Khusus (Referensi Saja)";
        banner.Style.Fill.BackgroundColor = SectionBannerBackground;
        banner.Style.Font.FontColor = SectionBannerForeground;
        banner.Style.Font.Bold = true;
        banner.Style.Font.FontSize = 13;
        banner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 30;

        ws.Range(2, 1, 2, 12).Merge();
        ws.Cell(2, 1).Value = "Contoh ini hanya sebagai panduan. Isi data asli pada sheet 'Lectors' dan 'Specific Requests' (sheet 'Examples' diabaikan saat impor).";
        ws.Cell(2, 1).Style.Font.Italic = true;
        ws.Row(2).Height = 20;

        // Example Lectors table
        ws.Cell(4, 1).Value = "Contoh Tabel 'Lectors' (Kesanggupan Umum)";
        ws.Cell(4, 1).Style.Font.Bold = true;
        ws.Cell(4, 1).Style.Font.FontColor = RequiredHeaderForeground;

        string[] lectorHeaders =
        [
            "name", "attended_monthly_meeting", "excused_monthly_meeting",
            "harian_pagi", "harian_sore", "harian_kapan_saja",
            "mingguan_pagi", "mingguan_sore", "mingguan_kapan_saja",
            "has_specific_request", "Keterangan"
        ];
        for (int c = 0; c < lectorHeaders.Length; c++)
        {
            IXLCell th = ws.Cell(5, c + 1);
            th.Value = lectorHeaders[c];
            th.Style.Font.Bold = true;
            th.Style.Fill.BackgroundColor = TableHeaderBackground;
            th.Style.Font.FontColor = TableHeaderForeground;
        }

        string[][] sampleLectors =
        [
            ["Maria", "Ya", "Tidak", "Ya", "Tidak", "Tidak", "Ya", "Tidak", "Tidak", "Ya", "Hadir: Harian Pagi & Mingguan Pagi + punya permintaan khusus"],
            ["Andi", "Ya", "Tidak", "Tidak", "Tidak", "Ya", "Tidak", "Tidak", "Ya", "Ya", "Hadir: Kapan Saja (Harian & Mingguan) + punya izin tanggal tertentu"],
            ["Budi", "Ya", "Tidak", "Ya", "Ya", "Tidak", "Tidak", "Ya", "Tidak", "Tidak", "Hadir: Harian Pagi & Sore, Mingguan Sore (tanpa permintaan khusus)"],
            ["Siti", "Tidak", "Ya", "Tidak", "Ya", "Tidak", "Tidak", "Tidak", "Tidak", "Tidak", "Izin rapat: maksimal 1 Harian Sore (Mingguan boleh kosong/Tidak)"],
            ["Dedi", "Tidak", "Tidak", "Tidak", "Tidak", "Tidak", "Tidak", "Tidak", "Tidak", "Tidak", "Tidak hadir tanpa izin: 0 tugas (tidak dijadwalkan)"]
        ];

        int row = 6;
        foreach (string[] item in sampleLectors)
        {
            for (int c = 0; c < item.Length; c++)
            {
                ws.Cell(row, c + 1).Value = item[c];
            }

            row++;
        }

        // Example Specific Requests table
        row += 2;
        ws.Cell(row, 1).Value = "Contoh Tabel 'Specific Requests' (Hanya untuk Lektor Bertanda has_specific_request = Ya)";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] reqHeaders =
        [
            "lector_name", "request_mode", "mass_type", "time_period",
            "weekly_day", "specific_date", "date_start", "date_end",
            "week_start", "week_end", "priority", "notes"
        ];
        for (int c = 0; c < reqHeaders.Length; c++)
        {
            IXLCell th = ws.Cell(row, c + 1);
            th.Value = reqHeaders[c];
            th.Style.Font.Bold = true;
            th.Style.Fill.BackgroundColor = TableHeaderBackground;
            th.Style.Font.FontColor = TableHeaderForeground;
        }

        row++;
        object?[][] sampleRequests =
        [
            ["Maria", "include", "mingguan", "pagi", "Minggu", null, null, null, null, null, 3, "Lebih memilih Misa Minggu pagi"],
            ["Maria", "exclude", null, null, null, null, "2026-12-20", "2026-12-27", null, null, 1, "Cuti keluarga ke luar kota"],
            ["Andi", "exclude", "mingguan", null, "Sabtu", "2026-12-12", null, null, null, null, 1, "Ada acara kantor pada Sabtu 12 Des"],
            ["Andi", "include", "harian", "sore", null, null, null, null, 1, 2, 2, "Mengutamakan Harian Sore di Minggu 1-2"]
        ];

        foreach (object?[] req in sampleRequests)
        {
            for (int c = 0; c < req.Length; c++)
            {
                if (req[c] is int intVal)
                {
                    ws.Cell(row, c + 1).Value = intVal;
                }
                else if (req[c] is string strVal)
                {
                    ws.Cell(row, c + 1).Value = strVal;
                }
            }

            row++;
        }

        ApplyReadableColumnWidths(
            ws,
            columnCount: 12,
            lastRow: row - 1,
            minWidths: [20.0, 18.0, 18.0, 14.0, 14.0, 16.0, 14.0, 14.0, 16.0, 18.0, 22.0, 32.0],
            maxWidth: 52.0);
    }

    private static void BuildInstructionsSheet(IXLWorksheet ws)
    {
        IXLRange banner = ws.Range(1, 1, 1, 6);
        banner.Merge();
        ws.Cell(1, 1).Value = "Lector Tools — Panduan Pengisian Kesanggupan & Permintaan Khusus";
        banner.Style.Fill.BackgroundColor = SectionBannerBackground;
        banner.Style.Font.FontColor = SectionBannerForeground;
        banner.Style.Font.Bold = true;
        banner.Style.Font.FontSize = 13;
        banner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 30;

        ws.Cell(3, 1).Value = "Alur Pengisian Cepat (Quick-Start Workflow)";
        ws.Cell(3, 1).Style.Font.Bold = true;
        ws.Cell(3, 1).Style.Font.FontSize = 11;
        ws.Cell(3, 1).Style.Font.FontColor = RequiredHeaderForeground;

        string[] steps =
        [
            "1. Isi tabel 'Lectors' (satu baris per lektor): nama, status rapat bulanan (attended/excused), kesanggupan umum Misa Harian (pagi/sore/kapan_saja) dan Misa Mingguan (pagi/sore/kapan_saja), serta penanda has_specific_request.",
            "2. Jika lektor memiliki kondisi/permintaan khusus (misalnya cuti tanggal tertentu atau preferensi hari Sabtu/Minggu), pilih has_specific_request = Ya di sheet 'Lectors'. Nama lektor tersebut otomatis muncul di dropdown 'Specific Requests.lector_name'.",
            "3. Buka sheet 'Specific Requests' dan tambahkan satu atau beberapa baris permintaan khusus untuk lektor bertanda Ya (gunakan dropdown dan format tanggal YYYY-MM-DD). Isi kolom 'notes' agar alasan mudah ditelusuri.",
            "4. Jangan ubah judul kolom di Baris 1 pada 'Lectors' dan 'Specific Requests'. Sheet 'Examples' dan 'Instructions' boleh dibiarkan (otomatis diabaikan saat impor).",
            "5. Simpan file .xlsx, buka Schedule Generator di Lector Tools, klik 'Import Input Workbook (.xlsx)', periksa tab Availability, Specific Requests, dan Validation & Warnings, lalu ekspor jadwal."
        ];

        int row = 4;
        foreach (string step in steps)
        {
            ws.Range(row, 1, row, 6).Merge();
            ws.Cell(row, 1).Value = step;
            ws.Cell(row, 1).Style.Alignment.WrapText = true;
            ws.Row(row).Height = 24;
            row++;
        }

        row++;
        ws.Cell(row, 1).Value = "Referensi Kolom ('Lectors' & 'Specific Requests')";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 11;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] headers = ["Sheet", "Nama Kolom", "Kategori", "Nilai yang Diterima", "Aturan Penjadwalan", "Contoh"];
        for (int c = 0; c < headers.Length; c++)
        {
            IXLCell th = ws.Cell(row, c + 1);
            th.Value = headers[c];
            th.Style.Font.Bold = true;
            th.Style.Fill.BackgroundColor = TableHeaderBackground;
            th.Style.Font.FontColor = TableHeaderForeground;
            th.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
            th.Style.Border.BottomBorderColor = OptionalHeaderBorder;
        }

        ws.Row(row).Height = 24;
        row++;

        foreach (ColumnSpec spec in LectorColumns.Concat(SpecificRequestColumns))
        {
            ws.Cell(row, 1).Value = spec.SheetName;
            ws.Cell(row, 2).Value = spec.HeaderName;
            ws.Cell(row, 2).Style.Font.Bold = true;

            IXLCell reqCell = ws.Cell(row, 3);
            reqCell.Value = spec.RequirementLabel;
            reqCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            switch (spec.Tier)
            {
                case ColumnTier.Required:
                    reqCell.Style.Font.Bold = true;
                    reqCell.Style.Font.FontColor = RequiredHeaderForeground;
                    reqCell.Style.Fill.BackgroundColor = RequiredBadgeFill;
                    break;
                case ColumnTier.Availability:
                    reqCell.Style.Font.Bold = true;
                    reqCell.Style.Font.FontColor = AvailabilityHeaderForeground;
                    reqCell.Style.Fill.BackgroundColor = AvailabilityBadgeFill;
                    break;
                case ColumnTier.Flag:
                    reqCell.Style.Font.Bold = true;
                    reqCell.Style.Font.FontColor = FlagHeaderForeground;
                    reqCell.Style.Fill.BackgroundColor = FlagBadgeFill;
                    break;
                default:
                    reqCell.Style.Font.Italic = true;
                    reqCell.Style.Font.FontColor = OptionalHeaderForeground;
                    reqCell.Style.Fill.BackgroundColor = OptionalBadgeFill;
                    break;
            }

            ws.Cell(row, 4).Value = spec.AcceptedValues;
            ws.Cell(row, 4).Style.Alignment.WrapText = true;
            ws.Cell(row, 5).Value = spec.RuleDescription;
            ws.Cell(row, 5).Style.Alignment.WrapText = true;
            ws.Cell(row, 6).Value = spec.ExampleValue;

            for (int c = 1; c <= 6; c++)
            {
                IXLCell cell = ws.Cell(row, c);
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.BottomBorderColor = SubtleGridBorder;
            }

            ws.Row(row).Height = 32;
            row++;
        }

        row++;
        ws.Cell(row, 1).Value = "Aturan Kesanggupan Umum, Permintaan Khusus & Jadwal Misa";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 11;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] rules =
        [
            "• Status Rapat Bulanan: Hadir (Ya, Tidak) => min 1 Harian + min 1 Mingguan. Izin (Tidak, Ya) => maks 1 Harian, 0 Mingguan. Tidak Hadir (Tidak, Tidak) => 0 tugas. Keduanya Ya => ditolak.",
            "• Kesanggupan Umum (General Availability): Periode yang TIDAK dipilih pada sheet 'Lectors' dianggap tidak bersedia (batasan keras). Lektor Hadir wajib memilih minimal satu opsi Harian dan satu opsi Mingguan; lektor Izin wajib memilih minimal satu opsi Harian (Mingguan boleh kosong).",
            "• Kapan Saja: Memilih 'harian_kapan_saja = Ya' atau 'mingguan_kapan_saja = Ya' berarti bersedia semua jam untuk jenis Misa tersebut (pemilihan pagi/sore bersamaan tetap sah dan tidak error).",
            "• Interaksi dengan Specific Requests: 'exclude' memperketat pengecualian (batasan keras). 'include' menambah prioritas pada slot yang sesuai Kesanggupan Umum dan tidak menimpa ketidaktersediaan umum (jika bertentangan, sistem menampilkan peringatan diagnostik).",
            "• Penanda has_specific_request: Lektor bertanda Ya yang belum memiliki baris di 'Specific Requests' (atau sebaliknya) akan ditandai sebagai peringatan agar koordinator dapat melengkapinya.",
            "• Jam Misa Paroki: Harian (1 lektor/slot) = Sen-Jum 05:30, 06:00, 17:30 + Sab 05:30, 06:00 (pagi: 05:30, 06:00 | sore: 17:30). Mingguan (2 lektor berbeda/slot) = Sab 16:30, 18:30 + Min 07:00, 09:00, 16:30, 18:30 (pagi: 07:00, 09:00 | sore: 16:30, 18:30)."
        ];

        foreach (string rule in rules)
        {
            ws.Range(row, 1, row, 6).Merge();
            ws.Cell(row, 1).Value = rule;
            ws.Cell(row, 1).Style.Alignment.WrapText = true;
            ws.Row(row).Height = 26;
            row++;
        }

        ApplyReadableColumnWidths(
            ws,
            columnCount: 6,
            lastRow: row - 1,
            minWidths: [16.0, 26.0, 18.0, 38.0, 48.0, 20.0],
            maxWidth: 58.0);
    }

    private static void ApplyReadableColumnWidths(
        IXLWorksheet ws,
        int columnCount,
        int lastRow,
        double[] minWidths,
        double maxWidth)
    {
        for (int col = 1; col <= columnCount; col++)
        {
            double minWidth = col - 1 < minWidths.Length ? minWidths[col - 1] : 12.0;
            IXLColumn xlColumn = ws.Column(col);
            try
            {
                xlColumn.AdjustToContents(1, lastRow, minWidth, maxWidth);
                xlColumn.Width = Math.Clamp(xlColumn.Width + 2.0, minWidth, maxWidth);
            }
            catch
            {
                int maxChars = (int)Math.Ceiling(minWidth);
                for (int r = 1; r <= lastRow; r++)
                {
                    IXLCell cell = ws.Cell(r, col);
                    if (cell.IsMerged())
                    {
                        continue;
                    }

                    string text = cell.GetFormattedString();
                    int firstLineLen = text.Split('\n')[0].Length;
                    if (firstLineLen > maxChars)
                    {
                        maxChars = firstLineLen;
                    }
                }

                xlColumn.Width = Math.Clamp(maxChars * 1.15 + 4.0, minWidth, maxWidth);
            }
        }
    }
}
