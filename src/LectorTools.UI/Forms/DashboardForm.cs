using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Schedulers;
using LectorTools.Infrastructure.Excel;
using LectorTools.Infrastructure.Export;
using LectorTools.UI.Assets;
using LectorTools.UI.Controls;

namespace LectorTools.UI.Forms;

/// <summary>
/// Main Dashboard window for Lector Tools displaying the active LOM Calculator card,
/// the active Schedule Generator card, and Settings access.
/// </summary>
internal sealed class DashboardForm : Form
{
    private readonly ISettingsService _settingsService;
    private readonly IWorkbookAttendanceReader _excelReader;
    private readonly IAttendanceReader _csvReader;
    private readonly ILomCalculator _calculator;
    private readonly ExcelReportExporter _excelExporter;
    private readonly CsvReportExporter _csvExporter;
    private readonly ILomTemplateGenerator _templateGenerator;
    private readonly ISchedulerTemplateGenerator _schedulerTemplateGenerator;
    private readonly ISchedulerInputReader _schedulerInputReader;
    private readonly IScheduleGenerator _scheduleGenerator;
    private readonly IScheduleExporter _scheduleExporter;

    private AppSettings _currentSettings = new();
    private LomCalculatorForm? _openCalculatorForm;
    private ScheduleGeneratorForm? _openScheduleGeneratorForm;

    public DashboardForm(
        ISettingsService settingsService,
        IWorkbookAttendanceReader excelReader,
        IAttendanceReader csvReader,
        ILomCalculator calculator,
        ExcelReportExporter excelExporter,
        CsvReportExporter csvExporter,
        ILomTemplateGenerator? templateGenerator = null,
        ISchedulerTemplateGenerator? schedulerTemplateGenerator = null,
        ISchedulerInputReader? schedulerInputReader = null,
        IScheduleGenerator? scheduleGenerator = null,
        IScheduleExporter? scheduleExporter = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _excelReader = excelReader ?? throw new ArgumentNullException(nameof(excelReader));
        _csvReader = csvReader ?? throw new ArgumentNullException(nameof(csvReader));
        _calculator = calculator ?? throw new ArgumentNullException(nameof(calculator));
        _excelExporter = excelExporter ?? throw new ArgumentNullException(nameof(excelExporter));
        _csvExporter = csvExporter ?? throw new ArgumentNullException(nameof(csvExporter));
        _templateGenerator = templateGenerator ?? new ExcelTemplateGenerator();
        _schedulerTemplateGenerator = schedulerTemplateGenerator ?? new ExcelSchedulerTemplateGenerator();
        _schedulerInputReader = schedulerInputReader ?? new ExcelSchedulerInputReader();
        _scheduleGenerator = scheduleGenerator ?? new DutyScheduleGenerator();
        _scheduleExporter = scheduleExporter ?? new ExcelScheduleExporter();

        Text = "Lector Tools";
        Icon = AppIcons.CreateApplicationIcon();
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        BackColor = Color.FromArgb(243, 244, 246);
        MinimumSize = new Size(780, 480);
        ClientSize = new Size(860, 520);

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(32, 26, 32, 20),
            ColumnCount = 1,
            RowCount = 3
        };
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Header bar with App Title and Settings button
        var headerTable = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, 22)
        };
        headerTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        headerTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var titleLabel = new Label
        {
            Text = "Lector Tools",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 20f, FontStyle.Bold),
            ForeColor = Color.FromArgb(17, 24, 39),
            Margin = new Padding(0, 0, 0, 2)
        };

        var subtitleLabel = new Label
        {
            Text = "Offline ministry utility for church lector attendance tracking and reporting.",
            AutoSize = true,
            Font = new Font("Segoe UI", 10f, FontStyle.Regular),
            ForeColor = Color.FromArgb(107, 114, 128),
            Margin = new Padding(2, 0, 0, 0)
        };

        var settingsButton = new Button
        {
            Text = "⚙  Settings",
            AutoSize = true,
            MinimumSize = new Size(116, 38),
            BackColor = Color.White,
            ForeColor = Color.FromArgb(31, 41, 55),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            Anchor = AnchorStyles.Right | AnchorStyles.Top,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold)
        };
        settingsButton.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
        settingsButton.FlatAppearance.BorderSize = 1;
        settingsButton.Click += (_, _) => OpenSettingsDialog();
        headerTable.SetRowSpan(settingsButton, 2);

        headerTable.Controls.Add(titleLabel, 0, 0);
        headerTable.Controls.Add(subtitleLabel, 0, 1);
        headerTable.Controls.Add(settingsButton, 1, 0);

        // Module cards container
        var cardsTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0)
        };
        cardsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        cardsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        var lomCard = new ModuleCardControl
        {
            Title = "LOM Calculator",
            Subtitle = "Calculate lector attendance and monthly points.",
            ActionPrompt = "Open Module →",
            IconKind = ModuleCardIconKind.Calculator,
            IsModuleEnabled = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 12, 4)
        };
        lomCard.ApplyInteractiveState();
        lomCard.CardActivated += (_, _) => LaunchLomCalculator();

        var scheduleCard = new ModuleCardControl
        {
            Title = "Schedule Generator",
            Subtitle = "Generate monthly lector liturgical schedules.",
            ActionPrompt = "Open Module →",
            IconKind = ModuleCardIconKind.Calendar,
            IsModuleEnabled = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(12, 4, 0, 4)
        };
        scheduleCard.ApplyInteractiveState();
        scheduleCard.CardActivated += (_, _) => LaunchScheduleGenerator();

        cardsTable.Controls.Add(lomCard, 0, 0);
        cardsTable.Controls.Add(scheduleCard, 1, 0);

        // Subtle footer
        var footerLabel = new Label
        {
            Text = "v1.0  •  100% Offline Portable Desktop Edition",
            AutoSize = true,
            ForeColor = Color.FromArgb(156, 163, 175),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
            Margin = new Padding(2, 16, 0, 0)
        };

        rootLayout.Controls.Add(headerTable, 0, 0);
        rootLayout.Controls.Add(cardsTable, 0, 1);
        rootLayout.Controls.Add(footerLabel, 0, 2);

        Controls.Add(rootLayout);
        Shown += async (_, _) => await LoadInitialSettingsAsync();
    }

    private async Task LoadInitialSettingsAsync()
    {
        _currentSettings = await _settingsService.LoadAsync();
    }

    private void LaunchLomCalculator()
    {
        if (_openCalculatorForm is { IsDisposed: false })
        {
            if (_openCalculatorForm.WindowState == FormWindowState.Minimized)
            {
                _openCalculatorForm.WindowState = FormWindowState.Normal;
            }

            _openCalculatorForm.BringToFront();
            _openCalculatorForm.Focus();
            return;
        }

        _openCalculatorForm = new LomCalculatorForm(
            _excelReader,
            _csvReader,
            _calculator,
            _excelExporter,
            _csvExporter,
            () => _currentSettings,
            _templateGenerator);

        _openCalculatorForm.Show(this);
    }

    private void LaunchScheduleGenerator()
    {
        if (_openScheduleGeneratorForm is { IsDisposed: false })
        {
            if (_openScheduleGeneratorForm.WindowState == FormWindowState.Minimized)
            {
                _openScheduleGeneratorForm.WindowState = FormWindowState.Normal;
            }

            _openScheduleGeneratorForm.BringToFront();
            _openScheduleGeneratorForm.Focus();
            return;
        }

        _openScheduleGeneratorForm = new ScheduleGeneratorForm(
            _schedulerTemplateGenerator,
            _schedulerInputReader,
            _scheduleGenerator,
            _scheduleExporter);

        _openScheduleGeneratorForm.Show(this);
    }

    private void OpenSettingsDialog()
    {
        using var dialog = new SettingsForm(_settingsService, _currentSettings);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _currentSettings = dialog.UpdatedSettings;
        }
    }
}
