using ClosedXML.Excel;
using LectorTools.Core.Interfaces;

namespace LectorTools.Infrastructure.Excel;

/// <summary>
/// Generates a standardized downloadable Automated Duty Scheduler input template (.xlsx)
/// containing:
/// 1. 'Lectors' (name, required gender, attendance eligibility, sedang_cuti leave status, Harian &amp; Mingguan general availability, has_specific_request flag)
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
    public const int PrimaryAutoLastRow = 200;
    public const int AdditionalRequestsDividerRow = 201;
    public const int AdditionalRequestsStartRow = 202;
    public const int ValidationLastRow = 1000;
    public const string AdditionalRequestsBannerPrefix = "---";
    public const string AdditionalRequestsBannerText =
        "--- PERMINTAAN TAMBAHAN (Baris 202-1000): Gunakan baris di bawah ini untuk permintaan ke-2, ke-3, dst. bagi lektor bertanda has_specific_request = Ya (pilih nama dari dropdown) ---";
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
            "ID internal dibuat otomatis saat impor. Lektor dengan has_specific_request = Ya otomatis muncul di baris sejajar (baris 2-200) sheet 'Specific Requests' dan di dropdown baris tambahan (202-1000).",
            "Maria",
            22.0),
        new(
            LectorsSheetName,
            "gender",
            ColumnTier.Required,
            "Wajib / Required",
            "gender (Wajib — Laki-laki / Perempuan)",
            "Wajib diisi untuk setiap lektor: pilih 'Laki-laki' atau 'Perempuan' dari dropdown. Sistem tidak pernah menebak gender dari nama. Misa Mingguan menerima Laki-laki + Perempuan atau Perempuan + Perempuan (Laki-laki + Laki-laki tidak diperbolehkan).",
            "Dropdown: Laki-laki / Perempuan (wajib; tidak peka huruf besar/kecil saat impor).",
            "Wajib untuk aturan pasangan Misa Mingguan (menerima Laki-laki + Perempuan atau Perempuan + Perempuan; Laki-laki + Laki-laki tidak diperbolehkan). Tidak memengaruhi Misa Harian. Jika kosong atau tidak valid, baris akan ditolak saat impor.",
            "Perempuan",
            16.0,
            DropdownListFormula: "\"Laki-laki,Perempuan\"",
            DropdownErrorTitle: "Gender Tidak Valid",
            DropdownErrorMessage: "Pilih 'Laki-laki' atau 'Perempuan'."),
        new(
            LectorsSheetName,
            "attended_monthly_meeting",
            ColumnTier.Optional,
            "Opsional (kosong = Tidak)",
            "attended_monthly_meeting (Opsional — kosong = Tidak)",
            "Opsional (biarkan kosong jika Tidak hadir rapat bulanan; sel kosong otomatis dianggap Tidak saat impor). Pilih Ya hanya jika hadir rapat bulanan. Tidak boleh keduanya Ya bersama excused_monthly_meeting.",
            "Dropdown: Ya / Tidak (opsional; kosong dianggap Tidak; juga menerima Yes/No, true/false, 1/0).",
            "Opsional, kosong saat template dibuat dan dianggap Tidak saat impor. Ya (dengan excused kosong/Tidak) => minimal 1 Misa Harian & 1 Misa Mingguan (tanpa batas atas).",
            "Ya",
            24.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong (dianggap Tidak)."),
        new(
            LectorsSheetName,
            "excused_monthly_meeting",
            ColumnTier.Optional,
            "Opsional (kosong = Tidak)",
            "excused_monthly_meeting (Opsional — kosong = Tidak)",
            "Opsional (biarkan kosong jika Tidak izin rapat bulanan; sel kosong otomatis dianggap Tidak saat impor). Pilih Ya hanya jika izin resmi rapat bulanan. Tidak boleh keduanya Ya bersama attended_monthly_meeting.",
            "Dropdown: Ya / Tidak (opsional; kosong dianggap Tidak; juga menerima Yes/No, true/false, 1/0).",
            "Opsional, kosong saat template dibuat dan dianggap Tidak saat impor. Ya (dengan attended kosong/Tidak) => maksimal 1 Misa Harian, 0 Misa Mingguan. Keduanya kosong/Tidak => 0 tugas.",
            "",
            24.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong (dianggap Tidak)."),
        new(
            LectorsSheetName,
            "sedang_cuti",
            ColumnTier.Optional,
            "Opsional (kosong = Tidak)",
            "sedang_cuti (Opsional — kosong = Tidak)",
            "Opsional (biarkan kosong jika Tidak sedang cuti; sel kosong otomatis dianggap Tidak saat impor). Status cuti berdiri sendiri dari kehadiran TB bulanan. Jika Ya, lektor tidak dijadwalkan (0 Harian, 0 Mingguan) meskipun hadir TB.",
            "Dropdown: Ya / Tidak (opsional; kosong dianggap Tidak; juga menerima Yes/No, true/false, 1/0).",
            "Opsional, kosong saat template dibuat dan dianggap Tidak saat impor. Berdiri sendiri dari status kehadiran TB bulanan. Jika Ya => 0 Misa Harian & 0 Misa Mingguan (Tidak Eligible), selalu mengesampingkan kehadiran TB, dan tidak wajib mengisi kesanggupan umum.",
            "",
            18.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong (dianggap Tidak)."),
        new(
            LectorsSheetName,
            "harian_pagi",
            ColumnTier.Availability,
            "Opsional (kosong semua = Kapan Saja)",
            "harian_pagi (Opsional — Misa Harian Pagi)",
            "Opsional. Pilih Ya jika hanya/juga bersedia Misa Harian Pagi (05:30 & 06:00). Jika ketiga kolom Harian dibiarkan kosong semua, otomatis dianggap harian_kapan_saja (semua jam Harian).",
            "Dropdown: Ya / Tidak (opsional; jika ketiga kolom Harian kosong semua => Kapan Saja).",
            "Kesanggupan umum Misa Harian Pagi (05:30, 06:00). Kosongkan seluruh grup Harian jika bersedia semua jam Harian (Kapan Saja); isi Ya hanya pada periode tertentu untuk membatasi.",
            "Ya",
            16.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong."),
        new(
            LectorsSheetName,
            "harian_sore",
            ColumnTier.Availability,
            "Opsional (kosong semua = Kapan Saja)",
            "harian_sore (Opsional — Misa Harian Sore)",
            "Opsional. Pilih Ya jika bersedia Misa Harian Sore (17:30). Jika ketiga kolom Harian dibiarkan kosong semua, otomatis dianggap harian_kapan_saja (semua jam Harian).",
            "Dropdown: Ya / Tidak (opsional; jika ketiga kolom Harian kosong semua => Kapan Saja).",
            "Kesanggupan umum Misa Harian Sore (17:30). Jika minimal satu kolom Harian diisi (bukan kosong semua), hanya periode bertanda Ya yang dianggap bersedia.",
            "",
            16.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong."),
        new(
            LectorsSheetName,
            "harian_kapan_saja",
            ColumnTier.Availability,
            "Opsional (kosong semua = Kapan Saja)",
            "harian_kapan_saja (Opsional — Harian Kapan Saja)",
            "Opsional. Pilih Ya jika bersedia semua jam Misa Harian (05:30, 06:00, 17:30), atau biarkan ketiga kolom Harian kosong semua (otomatis Kapan Saja).",
            "Dropdown: Ya / Tidak (opsional; kosong semua pada grup Harian otomatis berarti Kapan Saja).",
            "Mencakup seluruh jam Misa Harian. Jika diisi Ya, mengesampingkan pilihan pagi/sore. Jika seluruh grup Harian dikosongkan, otomatis diperlakukan sebagai harian_kapan_saja.",
            "",
            19.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong."),
        new(
            LectorsSheetName,
            "mingguan_pagi",
            ColumnTier.Availability,
            "Opsional (kosong semua = Kapan Saja)",
            "mingguan_pagi (Opsional — Misa Mingguan Pagi)",
            "Opsional. Pilih Ya jika bersedia Misa Mingguan Pagi (07:00 & 09:00). Jika ketiga kolom Mingguan dibiarkan kosong semua, otomatis dianggap mingguan_kapan_saja (semua jam Mingguan).",
            "Dropdown: Ya / Tidak (opsional; jika ketiga kolom Mingguan kosong semua => Kapan Saja).",
            "Kesanggupan umum Misa Mingguan Pagi (07:00, 09:00). Kosongkan seluruh grup Mingguan jika bersedia semua jam Mingguan (Kapan Saja); isi Ya hanya pada periode tertentu untuk membatasi.",
            "Ya",
            17.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong."),
        new(
            LectorsSheetName,
            "mingguan_sore",
            ColumnTier.Availability,
            "Opsional (kosong semua = Kapan Saja)",
            "mingguan_sore (Opsional — Misa Mingguan Sore)",
            "Opsional. Pilih Ya jika bersedia Misa Mingguan Sore (16:30 & 18:30). Jika ketiga kolom Mingguan dibiarkan kosong semua, otomatis dianggap mingguan_kapan_saja (semua jam Mingguan).",
            "Dropdown: Ya / Tidak (opsional; jika ketiga kolom Mingguan kosong semua => Kapan Saja).",
            "Kesanggupan umum Misa Mingguan Sore (16:30, 18:30). Jika minimal satu kolom Mingguan diisi (bukan kosong semua), hanya periode bertanda Ya yang dianggap bersedia.",
            "",
            17.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong."),
        new(
            LectorsSheetName,
            "mingguan_kapan_saja",
            ColumnTier.Availability,
            "Opsional (kosong semua = Kapan Saja)",
            "mingguan_kapan_saja (Opsional — Mingguan Kapan Saja)",
            "Opsional. Pilih Ya jika bersedia semua jam Misa Mingguan (Sabtu 16:30, 18:30 & Minggu 07:00, 09:00, 16:30, 18:30), atau biarkan ketiga kolom Mingguan kosong semua (otomatis Kapan Saja).",
            "Dropdown: Ya / Tidak (opsional; kosong semua pada grup Mingguan otomatis berarti Kapan Saja).",
            "Mencakup seluruh jam Misa Mingguan. Jika diisi Ya, mengesampingkan pilihan pagi/sore. Jika seluruh grup Mingguan dikosongkan, otomatis diperlakukan sebagai mingguan_kapan_saja.",
            "",
            21.0,
            DropdownListFormula: "\"Ya,Tidak\"",
            DropdownErrorTitle: "Pilihan Tidak Valid",
            DropdownErrorMessage: "Pilih 'Ya' atau 'Tidak', atau biarkan kosong."),
        new(
            LectorsSheetName,
            "has_specific_request",
            ColumnTier.Flag,
            "Penanda Khusus",
            "has_specific_request (Permintaan Khusus)",
            "Pilih Ya jika lektor memiliki permintaan khusus/tanggal tertentu di sheet 'Specific Requests'.",
            "Dropdown: Ya / Tidak (kosong dianggap Tidak).",
            "Memilih Ya otomatis mengisi nama lektor pada baris sejajar (2-200) di sheet 'Specific Requests' dan menambahkannya ke dropdown baris tambahan (202-1000). Jika diubah kembali ke Tidak saat detail sudah terisi, data detail tetap aman (tidak hilang/bergeser).",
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
            "lector_name (Otomatis / Dropdown)",
            "Baris 2-200 terisi OTOMATIS dari sheet 'Lectors' saat has_specific_request = Ya (sejajar baris). Untuk permintaan ke-2/ke-3, gunakan baris 202-1000 dan pilih dari dropdown.",
            "Baris 2-200: rumus otomatis sejajar 'Lectors'. Baris 202-1000: dropdown =SpecificRequestLectors.",
            "Satu lektor boleh memiliki banyak permintaan khusus (baris utama 2-200 + baris tambahan 202-1000). Jika has_specific_request diubah ke Tidak saat detail sudah ada, nama tetap tampil agar data tidak hilang.",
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
            "day_of_week",
            ColumnTier.Optional,
            "Opsional",
            "day_of_week (Opsional — Hari Senin-Minggu)",
            "Pilih hari dalam seminggu (Senin s.d. Minggu). Berlaku untuk Misa Harian (Senin-Sabtu pagi) maupun Mingguan (Sabtu sore & Minggu). Kosongkan jika berlaku semua hari.",
            "Dropdown: Senin, Selasa, Rabu, Kamis, Jumat, Sabtu, Minggu (tidak peka huruf besar/kecil), atau kosong.",
            "Misa Harian hanya ada pada Senin-Jumat (05:30, 06:00, 17:30) dan Sabtu pagi (05:30, 06:00). Misa Mingguan hanya ada pada Sabtu sore (16:30, 18:30) dan Minggu (07:00, 09:00, 16:30, 18:30). Kombinasi tanpa slot akan ditolak.",
            "Senin",
            14.0,
            DropdownListFormula: "\"Senin,Selasa,Rabu,Kamis,Jumat,Sabtu,Minggu\"",
            DropdownErrorTitle: "Hari Tidak Valid",
            DropdownErrorMessage: "Pilih hari dari daftar: Senin, Selasa, Rabu, Kamis, Jumat, Sabtu, atau Minggu (atau kosongkan)."),
        new(
            SpecificRequestsSheetName,
            "time_period",
            ColumnTier.Optional,
            "Opsional",
            "time_period (Opsional)",
            "Pilih periode waktu: 'pagi' atau 'sore'. Kosongkan jika berlaku untuk semua jam atau gunakan kolom 'time' untuk jam pasti.",
            "Dropdown: pagi / sore (juga menerima 'morning'), atau kosong.",
            "Harian: pagi = 05:30, 06:00 | sore = 17:30 (bukan 16:30; Sabtu Harian hanya pagi). Mingguan: pagi = 07:00, 09:00 (Minggu saja) | sore = 16:30, 18:30.",
            "pagi",
            14.0,
            DropdownListFormula: "\"pagi,sore\"",
            DropdownErrorTitle: "Periode Waktu Tidak Valid",
            DropdownErrorMessage: "Pilih 'pagi' atau 'sore', atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "time",
            ColumnTier.Optional,
            "Opsional",
            "time (Opsional — Jam Pasti HH:mm)",
            "Masukkan jam Misa pasti berformat 24-jam HH:mm (misal: 05:30, 06:00, 17:30 untuk Harian; 07:00, 09:00, 16:30, 18:30 untuk Mingguan). Kosongkan jika tidak membatasi jam pasti.",
            "Format 24-jam HH:mm (contoh: 06:00, 16:30, 18:30), atau kosong.",
            "Mencocokkan hanya jam Misa tersebut. Jika diisi bersama 'time_period' atau 'day_of_week', jam harus cocok dengan jadwal Misa (catatan: Misa Harian sore adalah 17:30, bukan 16:30).",
            "06:00",
            12.0),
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
            "week_start (Opsional — Minggu Awal 1-5)",
            "Minggu siklus awal (pilih 1-5, inklusif).",
            "Dropdown: 1-5 (atau bilangan bulat >= 1), atau kosong.",
            "Mencocokkan slot dengan nomor minggu >= week_start. Harus <= week_end jika keduanya diisi.",
            "1",
            13.0,
            DropdownListFormula: "\"1,2,3,4,5\"",
            DropdownErrorTitle: "Minggu Awal Tidak Valid",
            DropdownErrorMessage: "Pilih angka 1-5 (atau bilangan bulat >= 1), atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "week_end",
            ColumnTier.Optional,
            "Opsional",
            "week_end (Opsional — Minggu Akhir 1-5)",
            "Minggu siklus akhir (pilih 1-5, inklusif).",
            "Dropdown: 1-5 (atau bilangan bulat >= 1), atau kosong.",
            "Mencocokkan slot dengan nomor minggu <= week_end. Harus >= week_start jika keduanya diisi.",
            "2",
            13.0,
            DropdownListFormula: "\"1,2,3,4,5\"",
            DropdownErrorTitle: "Minggu Akhir Tidak Valid",
            DropdownErrorMessage: "Pilih angka 1-5 (atau bilangan bulat >= 1), atau kosongkan."),
        new(
            SpecificRequestsSheetName,
            "priority",
            ColumnTier.Optional,
            "Opsional",
            "priority (Opsional — Prioritas)",
            "Tingkat prioritas untuk mode 'include': pilih 'low' (bobot 1), 'normal' (bobot 1), 'medium' (bobot 2), atau 'high' (bobot 3), atau angka bulat >= 1 (default normal).",
            "Dropdown: low / normal / medium / high (juga menerima bilangan bulat >= 1), atau kosong (default normal).",
            "Dijumlahkan untuk setiap permintaan 'include' yang cocok pada slot yang memenuhi kesanggupan umum. 'high' memiliki bobot terkuat dibandingkan 'medium', 'normal', dan 'low', tanpa pernah melanggar batasan keras.",
            "high",
            12.0,
            DropdownListFormula: "\"low,normal,medium,high\"",
            DropdownErrorTitle: "Prioritas Tidak Valid",
            DropdownErrorMessage: "Pilih 'low', 'normal', 'medium', atau 'high' (atau angka bulat >= 1), atau kosongkan."),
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
                $"AND({LectorsSheetName}!A{r}<>\"\",OR({LectorsSheetName}!L{r}=TRUE,{LectorsSheetName}!L{r}=1,UPPER(TRIM({LectorsSheetName}!L{r}))=\"YA\",UPPER(TRIM({LectorsSheetName}!L{r}))=\"YES\",UPPER(TRIM({LectorsSheetName}!L{r}))=\"TRUE\"))";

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

        // Exact time column (6): HH:mm
        ws.Column(6).Style.NumberFormat.Format = "HH:mm";
        ws.Column(6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        // Date columns: specific_date (7), date_start (8), date_end (9)
        for (int dateCol = 7; dateCol <= 9; dateCol++)
        {
            ws.Column(dateCol).Style.DateFormat.Format = "yyyy-MM-dd";
            ws.Column(dateCol).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        ws.Column(10).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(11).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(12).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        WriteTemplateHeaders(ws, SpecificRequestColumns, applyDataValidations: false);

        // Section 1: Primary Auto-Populated Rows (2..200), 1-to-1 row-aligned with Lectors rows 2..200.
        // Row-safe formula:
        // - Displays Lectors!A{r} immediately when Lectors!L{r} (has_specific_request) is Ya/Yes/TRUE/1
        // - Preserves Lectors!A{r} if Lectors!L{r} is switched to Tidak while detail cells B{r}:M{r} already have data
        // - Returns "" when blank or switched to Tidak with empty detail cells (never shifts any other rows)
        for (int r = 2; r <= PrimaryAutoLastRow; r++)
        {
            ws.Cell(r, 1).FormulaA1 =
                $"IF({LectorsSheetName}!A{r}=\"\",\"\",IF(OR({LectorsSheetName}!L{r}=TRUE,{LectorsSheetName}!L{r}=1,UPPER(TRIM({LectorsSheetName}!L{r}))=\"YA\",UPPER(TRIM({LectorsSheetName}!L{r}))=\"YES\",UPPER(TRIM({LectorsSheetName}!L{r}))=\"TRUE\",COUNTA(B{r}:M{r})>0),{LectorsSheetName}!A{r},\"\"))";
        }

        // Visual divider banner row (row 201, skipped by importer)
        IXLRange dividerBanner = ws.Range(AdditionalRequestsDividerRow, 1, AdditionalRequestsDividerRow, SpecificRequestColumns.Length);
        dividerBanner.Merge();
        ws.Cell(AdditionalRequestsDividerRow, 1).Value = AdditionalRequestsBannerText;
        dividerBanner.Style.Fill.BackgroundColor = RequiredHeaderBackground;
        dividerBanner.Style.Font.FontColor = RequiredHeaderForeground;
        dividerBanner.Style.Font.Bold = true;
        dividerBanner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        dividerBanner.Style.Border.TopBorder = XLBorderStyleValues.Medium;
        dividerBanner.Style.Border.TopBorderColor = RequiredAccentBorder;
        dividerBanner.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
        dividerBanner.Style.Border.BottomBorderColor = RequiredAccentBorder;
        ws.Row(AdditionalRequestsDividerRow).Height = 24;

        // Data validations:
        // - Col 1 (lector_name): informational prompt on Primary rows (2..200); =SpecificRequestLectors dropdown on Additional rows (202..1000)
        IXLDataValidation primaryLectorPrompt = ws.Range(2, 1, PrimaryAutoLastRow, 1).CreateDataValidation();
        primaryLectorPrompt.AllowedValues = XLAllowedValues.AnyValue;
        primaryLectorPrompt.IgnoreBlanks = true;
        primaryLectorPrompt.ShowInputMessage = true;
        primaryLectorPrompt.ShowErrorMessage = false;
        primaryLectorPrompt.InputTitle = "lector_name (Otomatis Baris 2-200)";
        primaryLectorPrompt.InputMessage =
            "Terisi otomatis saat has_specific_request = Ya pada baris sejajar di sheet 'Lectors'. Jangan hapus rumus ini; untuk permintaan ke-2/ke-3 gunakan baris 202 ke bawah.";

        ApplyColumnValidation(ws, SpecificRequestColumns[0], col: 1, startRow: AdditionalRequestsStartRow, endRow: ValidationLastRow);

        // - Cols 2..13: apply validations to both Primary rows (2..200) and Additional rows (202..1000), skipping divider row 201
        for (int i = 1; i < SpecificRequestColumns.Length; i++)
        {
            int col = i + 1;
            ApplyColumnValidation(ws, SpecificRequestColumns[i], col, startRow: 2, endRow: PrimaryAutoLastRow);
            ApplyColumnValidation(ws, SpecificRequestColumns[i], col, startRow: AdditionalRequestsStartRow, endRow: ValidationLastRow);
        }

        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, 1, SpecificRequestColumns.Length).SetAutoFilter();

        ApplyReadableColumnWidths(
            ws,
            SpecificRequestColumns.Length,
            lastRow: 1,
            SpecificRequestColumns.Select(c => c.MinWidth).ToArray(),
            maxWidth: 42.0);
    }

    private static void WriteTemplateHeaders(IXLWorksheet ws, ColumnSpec[] specs, bool applyDataValidations = true)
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

            if (applyDataValidations)
            {
                ApplyColumnValidation(ws, spec, col, startRow: 2, endRow: ValidationLastRow);
            }
        }

        ws.Row(1).Height = 28;
    }

    private static void ApplyColumnValidation(
        IXLWorksheet ws,
        ColumnSpec spec,
        int col,
        int startRow,
        int endRow)
    {
        IXLDataValidation validation = ws.Range(startRow, col, endRow, col).CreateDataValidation();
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

    private static void BuildExamplesSheet(IXLWorksheet ws)
    {
        IXLRange banner = ws.Range(1, 1, 1, 13);
        banner.Merge();
        ws.Cell(1, 1).Value = "Lector Tools — Contoh Pengisian Kesanggupan & Permintaan Khusus (Referensi Saja)";
        banner.Style.Fill.BackgroundColor = SectionBannerBackground;
        banner.Style.Font.FontColor = SectionBannerForeground;
        banner.Style.Font.Bold = true;
        banner.Style.Font.FontSize = 13;
        banner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 30;

        ws.Range(2, 1, 2, 13).Merge();
        ws.Cell(2, 1).Value = "Contoh ini hanya sebagai panduan. Isi data asli pada sheet 'Lectors' dan 'Specific Requests' (sheet 'Examples' diabaikan saat impor).";
        ws.Cell(2, 1).Style.Font.Italic = true;
        ws.Row(2).Height = 20;

        // Example Lectors table
        ws.Cell(4, 1).Value = "Contoh Tabel 'Lectors' (Kesanggupan Umum)";
        ws.Cell(4, 1).Style.Font.Bold = true;
        ws.Cell(4, 1).Style.Font.FontColor = RequiredHeaderForeground;

        string[] lectorHeaders =
        [
            "name", "gender", "attended_monthly_meeting", "excused_monthly_meeting", "sedang_cuti",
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
            ["Maria", "Perempuan", "Ya", "", "", "Ya", "", "", "Ya", "", "", "Ya", "Hadir: Harian Pagi saja & Mingguan Pagi saja + punya beberapa permintaan khusus (baris utama + baris tambahan 202+)"],
            ["Andi", "Laki-laki", "Ya", "", "", "", "", "", "", "", "", "Ya", "Hadir (semua kolom kesanggupan dikosongkan = otomatis Kapan Saja untuk Harian & Mingguan) + permintaan jam pasti 06:00 & rentang tanggal"],
            ["Budi", "Laki-laki", "Ya", "Tidak", "Tidak", "Ya", "Ya", "Tidak", "Tidak", "Ya", "Tidak", "Ya", "Hadir (boleh isi 'Tidak' secara eksplisit): Harian Pagi & Sore, Mingguan Sore + pengecualian Misa Mingguan hari Sabtu"],
            ["Siti", "Perempuan", "", "Ya", "", "", "Ya", "", "", "", "", "", "Izin rapat (attended & sedang_cuti kosong = Tidak): maksimal 1 Harian Sore (Mingguan boleh kosong)"],
            ["Rina", "Perempuan", "Ya", "", "Ya", "", "", "", "", "", "", "", "Hadir TB tetapi sedang_cuti = Ya: 0 tugas (Tidak Eligible — cuti selalu mengesampingkan kehadiran TB, tidak wajib isi kesanggupan)"],
            ["Dedi", "Laki-laki", "", "", "", "", "", "", "", "", "", "", "Tidak hadir tanpa izin (semua kolom status kosong = Tidak): 0 tugas (Tidak Eligible)"]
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

        // Example Specific Requests table (13 columns including exact 'time')
        row += 2;
        ws.Cell(row, 1).Value = "Contoh Tabel 'Specific Requests' (Permintaan ke-1 di Baris Otomatis 2-200; Permintaan ke-2/ke-3 di Baris Tambahan 202-1000)";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] reqHeaders =
        [
            "lector_name", "request_mode", "mass_type", "day_of_week", "time_period",
            "time", "specific_date", "date_start", "date_end",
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
            // 1. Exclude Monday Daily Mass (Maria #1 - primary row)
            ["Maria", "exclude", "harian", "Senin", null, null, null, null, null, null, null, "normal", "Permintaan #1: Tidak bisa tugas Misa Harian hari Senin"],
            // 2. Exclude Thursday Daily Mass (Maria #2 - additional row 202+, multi-request example)
            ["Maria", "exclude", "harian", "Kamis", null, null, null, null, null, null, null, "normal", "Permintaan #2 (baris 202+): Tidak bisa tugas Misa Harian hari Kamis"],
            // 3. Prefer Sunday morning Weekly Mass (Maria #3 - additional row 202+)
            ["Maria", "include", "mingguan", "Minggu", "pagi", null, null, null, null, null, null, "high", "Permintaan #3 (baris 202+): Lebih memilih Misa Mingguan hari Minggu pagi"],
            // 4. Exclude Saturday Weekly Mass (Budi #1 - primary row)
            ["Budi", "exclude", "mingguan", "Sabtu", null, null, null, null, null, null, null, "normal", "Tidak bisa tugas Misa Mingguan hari Sabtu"],
            // 5. Exact 06:00 Daily Mass (Andi #1 - primary row)
            ["Andi", "include", "harian", null, null, "06:00", null, null, null, null, null, "high", "Permintaan #1: Mengutamakan Misa Harian jam pasti 06:00"],
            // 6. Cannot serve during a date range (Andi #2 - additional row 202+, multi-request example)
            ["Andi", "exclude", null, null, null, null, null, "2026-12-20", "2026-12-27", null, null, "normal", "Permintaan #2 (baris 202+): Cuti keluarga ke luar kota"]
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
            columnCount: 13,
            lastRow: row - 1,
            minWidths: [20.0, 16.0, 14.0, 14.0, 14.0, 12.0, 16.0, 14.0, 14.0, 13.0, 13.0, 12.0, 42.0],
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
            "1. Isi tabel 'Lectors' (satu baris per lektor, baris 2-200 untuk auto-populate): nama (wajib), gender (wajib: 'Laki-laki' atau 'Perempuan'), status rapat bulanan & sedang_cuti (semua opsional, kosong = Tidak), kesanggupan umum Misa Harian & Misa Mingguan (opsional: jika seluruh grup Harian atau Mingguan dibiarkan kosong, otomatis dianggap Kapan Saja untuk lektor eligible), serta penanda has_specific_request.",
            "2. Jika lektor memiliki kondisi/permintaan khusus, pilih has_specific_request = Ya di sheet 'Lectors'. Nama lektor tersebut OTOMATIS muncul pada baris sejajar (baris 2-200) di sheet 'Specific Requests' tanpa menggeser baris lektor lain.",
            "3. Buka sheet 'Specific Requests' dan lengkapi detail permintaan (request_mode, mass_type, day_of_week Senin-Minggu, time_period atau jam pasti 'time' HH:mm, specific_date, rentang tanggal, week_start/week_end, priority, notes). Untuk permintaan ke-2, ke-3, dst. bagi lektor yang sama, gunakan bagian 'PERMINTAAN TAMBAHAN' di baris 202-1000 dengan memilih nama dari dropdown.",
            "4. Jangan ubah judul kolom di Baris 1 atau hapus rumus otomatis pada Kolom A (baris 2-200). Jika has_specific_request diubah dari Ya ke Tidak saat detail sudah terisi, nama dan data tetap aman di baris tersebut (tidak bergeser/hilang) dan akan ditandai peringatan saat impor.",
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
            "• Gender Wajib & Pasangan Misa Mingguan (Batasan Keras): Kolom 'gender' wajib diisi ('Laki-laki' atau 'Perempuan') untuk setiap lektor — sistem tidak pernah menebak gender dari nama. Setiap slot Misa Mingguan wajib diisi 2 lektor berbeda dengan pasangan Laki-laki + Perempuan atau Perempuan + Perempuan (hanya Laki-laki + Laki-laki yang tidak diperbolehkan, tidak pernah penugasan parsial 1 lektor, dan tidak mengesampingkan status cuti/kehadiran/exclude). Jika tidak tersedia pasangan valid untuk suatu slot, slot dibiarkan kosong dengan peringatan konflik pasangan yang jelas. Misa Harian tidak terpengaruh oleh gender.",
            "• Status Rapat Bulanan & Cuti (Opsional, kosong = Tidak): Kolom attended_monthly_meeting, excused_monthly_meeting, dan sedang_cuti dibiarkan kosong secara default di template dan sel kosong dianggap 'Tidak' saat impor. sedang_cuti berdiri sendiri dari kehadiran TB bulanan: jika sedang_cuti = Ya, lektor otomatis Tidak Eligible (0 Harian, 0 Mingguan) meskipun hadir TB atau izin, dan tidak wajib mengisi kesanggupan umum. Jika sedang_cuti = Tidak/kosong: Hadir (Ya, kosong/Tidak) => min 1 Harian + min 1 Mingguan; Izin (kosong/Tidak, Ya) => maks 1 Harian, 0 Mingguan; Tidak Hadir (kosong/Tidak, kosong/Tidak) => 0 tugas (Tidak Eligible). attended = Ya & excused = Ya => tetap ditolak.",
            "• Kesanggupan Umum (Opsional — Grup Kosong = Kapan Saja): Keenam kolom kesanggupan bersifat opsional dan tidak error bila dikosongkan. Jika ketiga kolom Harian kosong semua => otomatis dianggap harian_kapan_saja (semua jam Harian). Jika ketiga kolom Mingguan kosong semua => otomatis dianggap mingguan_kapan_saja (semua jam Mingguan). Jika minimal satu kolom dalam grup diisi, sistem menghormati pilihan tersebut (kapan_saja = Ya mengesampingkan pilihan pagi/sore; mengisi semua dengan Tidak secara eksplisit menandakan tidak bersedia untuk jenis Misa tersebut).",
            "• Aturan Jarak Tugas & Pemerataan Beban (Otomatis): (1) Setiap lektor maksimal 1 tugas Misa Mingguan per minggu jadwal (Sabtu & Minggu digabung; setiap slot Mingguan menerima Laki-laki + Perempuan atau Perempuan + Perempuan, menolak Laki-laki + Laki-laki; 6 slot/minggu membutuhkan minimal 6 Perempuan dan 12 lektor eligible secara total). (2) Lektor tidak pernah ditugaskan Misa Harian pada hari yang sama maupun hari berturut-turut (misal Senin & Selasa dilarang; Senin + Rabu + Jumat diperbolehkan). (3) Beban tugas Misa Harian dan Misa Mingguan diseimbangkan secara terpisah di antara lektor yang memenuhi syarat; jika ketidakseimbangan atau slot kosong tak terhindarkan, peringatan ditampilkan sebelum ekspor.",
            "• Tata Letak 2 Bagian di 'Specific Requests': Baris 2-200 sejajar 1-ke-1 dengan 'Lectors' (kapasitas auto-populate hingga 199 lektor). Baris 201 adalah pembatas visual (diabaikan saat impor). Baris 202-1000 memakai dropdown =SpecificRequestLectors untuk permintaan ke-2, ke-3, dst. bagi lektor yang sama.",
            "• Aman Saat Ya -> Tidak & Baris Kosong: Mengubah has_specific_request dari Ya ke Tidak tidak pernah menggeser baris lain; jika detail sudah terisi, nama tetap tampil dan sistem memberi peringatan SpecificRequestFlagMismatch. Jika Ya dipilih namun detail masih kosong, impor tetap berjalan dengan peringatan IncompleteSpecificRequest.",
            "• Hari ('day_of_week' Senin-Minggu): Berlaku untuk Misa Harian maupun Mingguan (atau tanpa mass_type). Kombinasi mustahil seperti mingguan + Senin-Jumat, harian + Minggu, mingguan + Sabtu + pagi, harian + Sabtu + sore, atau ketidaksesuaian dengan specific_date akan ditolak saat impor. File lama yang masih memakai kolom 'weekly_day' (Sabtu/Minggu) tetap didukung secara otomatis.",
            "• Jam Pasti ('time') vs Periode ('time_period') & Catatan 16:30 vs 17:30: Kolom 'time' mencocokkan jam pasti HH:mm (misal 06:00, 16:30, 18:30). Jika keduanya diisi, jam harus konsisten dengan periode. Catatan penting: Misa Harian sore adalah 17:30 (bukan 16:30); 16:30 adalah Misa Mingguan sore (Sabtu/Minggu). Memasangkan harian + sore + 16:30 akan ditolak dengan pesan error yang jelas.",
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
