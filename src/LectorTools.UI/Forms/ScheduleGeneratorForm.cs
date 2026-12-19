using System.Globalization;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Schedulers;
using LectorTools.Infrastructure.Export;
using LectorTools.UI.Assets;

namespace LectorTools.UI.Forms;

/// <summary>
/// Presentation form for Module B — Automated Duty Scheduler:
/// template download, two-table .xlsx import, cycle selection, async schedule generation,
/// 6-tab preview (Daily, Weekly, Duty Summary, Availability, Specific Requests, Validation &amp; Warnings),
/// and 4-sheet .xlsx export. Contains zero scheduling or validation logic.
/// </summary>
internal sealed class ScheduleGeneratorForm : Form
{
    private static readonly Color WarningRowTint = Color.FromArgb(254, 243, 199);
    private static readonly Color WarningTextColor = Color.FromArgb(146, 64, 14);
    private static readonly Color InfoRowTint = Color.FromArgb(239, 246, 255);
    private static readonly Color ErrorRowTint = Color.FromArgb(254, 226, 226);
    private static readonly Color ErrorTextColor = Color.FromArgb(153, 27, 27);
    private static readonly Color SuccessTextColor = Color.FromArgb(21, 128, 61);
    private static readonly Color EditedTextColor = Color.FromArgb(29, 78, 216);
    private static readonly Color MutedTextColor = Color.FromArgb(107, 114, 128);
    private static readonly Color MutedRowTint = Color.FromArgb(243, 244, 246);

    private const int DailyReadingTitleColIndex = 5;
    private const int DailyReadingStatusColIndex = 6;
    private const int WeeklyReadingTitleColIndex = 6;
    private const int WeeklyReadingStatusColIndex = 7;

    private readonly ISchedulerTemplateGenerator _templateGenerator;
    private readonly ISchedulerInputReader _inputReader;
    private readonly IScheduleGenerator _scheduleGenerator;
    private readonly IScheduleExporter _scheduleExporter;

    private ScheduleInputBatch? _currentInput;
    private ScheduleGenerationResult? _currentResult;
    private bool _isBusy;

    // Action Bar
    private readonly Button _importButton;
    private readonly Button _downloadTemplateButton;
    private readonly Button _generateButton;
    private readonly Button _exportButton;
    private readonly Label _fileBadgeLabel;

    // Cycle Configuration
    private readonly RadioButton _monthModeRadio;
    private readonly RadioButton _weeksModeRadio;
    private readonly ComboBox _monthComboBox;
    private readonly NumericUpDown _yearNumeric;
    private readonly DateTimePicker _startDatePicker;
    private readonly NumericUpDown _weeksNumeric;

    // Metrics & Banner
    private readonly Label _lectorsMetricLabel;
    private readonly Label _requestsMetricLabel;
    private readonly Label _assignmentsMetricLabel;
    private readonly Label _balanceMetricLabel;
    private readonly Label _statusMetricLabel;
    private readonly Panel _bannerPanel;
    private readonly Label _bannerLabel;
    private readonly Panel _summaryBalancePanel;
    private readonly Label _summaryBalanceLabel;

    // Tabs & Grids
    private readonly TabControl _tabControl;
    private readonly TabPage _dailyTab;
    private readonly TabPage _weeklyTab;
    private readonly TabPage _summaryTab;
    private readonly TabPage _availabilityTab;
    private readonly TabPage _requestsTab;
    private readonly TabPage _diagnosticsTab;
    private readonly DataGridView _dailyGrid;
    private readonly DataGridView _weeklyGrid;
    private readonly DataGridView _summaryGrid;
    private readonly DataGridView _availabilityGrid;
    private readonly DataGridView _requestsGrid;
    private readonly DataGridView _diagnosticsGrid;

    // Status Strip
    private readonly ToolStripStatusLabel _statusLabel;
    private readonly ToolStripProgressBar _progressBar;

    public ScheduleGeneratorForm(
        ISchedulerTemplateGenerator templateGenerator,
        ISchedulerInputReader inputReader,
        IScheduleGenerator scheduleGenerator,
        IScheduleExporter scheduleExporter)
    {
        _templateGenerator = templateGenerator ?? throw new ArgumentNullException(nameof(templateGenerator));
        _inputReader = inputReader ?? throw new ArgumentNullException(nameof(inputReader));
        _scheduleGenerator = scheduleGenerator ?? throw new ArgumentNullException(nameof(scheduleGenerator));
        _scheduleExporter = scheduleExporter ?? throw new ArgumentNullException(nameof(scheduleExporter));

        Text = "Schedule Generator — Lector Tools";
        Icon = AppIcons.CreateApplicationIcon();
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        BackColor = Color.FromArgb(243, 244, 246);
        MinimumSize = new Size(1020, 660);
        ClientSize = new Size(1180, 760);

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 14, 16, 8),
            ColumnCount = 1,
            RowCount = 5
        };
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // 1. Top Action Bar
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            BackColor = Color.White,
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 0, 0, 10)
        };

        var actionStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };
        actionStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        actionStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var actionFlow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0)
        };
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _importButton = CreatePrimaryButton("Import Input Workbook (.xlsx)", Color.FromArgb(37, 99, 235));
        _importButton.Click += async (_, _) => await HandleImportAsync();

        _downloadTemplateButton = CreateSecondaryButton("Download Excel Template");
        _downloadTemplateButton.Margin = new Padding(8, 2, 0, 2);
        _downloadTemplateButton.Click += async (_, _) => await HandleDownloadTemplateAsync();

        _generateButton = CreatePrimaryButton("Generate Schedule", Color.FromArgb(29, 78, 216));
        _generateButton.Enabled = false;
        _generateButton.Anchor = AnchorStyles.Right;
        _generateButton.Margin = new Padding(0, 2, 8, 2);
        _generateButton.Click += async (_, _) => await HandleGenerateAsync();

        _exportButton = CreatePrimaryButton("Export Schedule (.xlsx)", Color.FromArgb(21, 128, 61));
        _exportButton.Enabled = false;
        _exportButton.Anchor = AnchorStyles.Right;
        _exportButton.Click += async (_, _) => await HandleExportAsync();

        _fileBadgeLabel = new Label
        {
            Text = "No scheduler input workbook loaded. Download the template or import an .xlsx workbook with 'Lectors' and 'Specific Requests' (or legacy 'Requests') sheets.",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.FromArgb(75, 85, 99),
            Margin = new Padding(2, 6, 2, 0)
        };

        actionFlow.Controls.Add(_importButton, 0, 0);
        actionFlow.Controls.Add(_downloadTemplateButton, 1, 0);
        actionFlow.Controls.Add(_generateButton, 3, 0);
        actionFlow.Controls.Add(_exportButton, 4, 0);

        actionStack.Controls.Add(actionFlow, 0, 0);
        actionStack.Controls.Add(_fileBadgeLabel, 0, 1);
        actionBar.Controls.Add(actionStack);

        // 2. Cycle Configuration Bar
        var cycleBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.White,
            Padding = new Padding(14, 8, 14, 8),
            Margin = new Padding(0, 0, 0, 10)
        };

        var cycleTitle = new Label
        {
            Text = "Scheduling Cycle:",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(31, 41, 55),
            Margin = new Padding(0, 6, 12, 4)
        };

        DateTime nextMonth = DateTime.Today.AddMonths(1);

        _monthModeRadio = new RadioButton
        {
            Text = "Month & Year",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 5, 8, 4)
        };
        _monthModeRadio.CheckedChanged += (_, _) => UpdateCycleControlStates();

        _monthComboBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 128,
            Margin = new Padding(0, 2, 6, 2)
        };
        for (int m = 1; m <= 12; m++)
        {
            _monthComboBox.Items.Add(CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m));
        }
        _monthComboBox.SelectedIndex = nextMonth.Month - 1;

        _yearNumeric = new NumericUpDown
        {
            Minimum = 2000,
            Maximum = 2100,
            Value = nextMonth.Year,
            Width = 76,
            Margin = new Padding(0, 3, 20, 2)
        };

        _weeksModeRadio = new RadioButton
        {
            Text = "Start Date + Weeks",
            AutoSize = true,
            Checked = false,
            Margin = new Padding(0, 5, 8, 4)
        };
        _weeksModeRadio.CheckedChanged += (_, _) => UpdateCycleControlStates();

        _startDatePicker = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd",
            Value = GetNextMonday(DateTime.Today),
            Width = 118,
            Enabled = false,
            Margin = new Padding(0, 3, 8, 2)
        };

        var weeksLabel = new Label
        {
            Text = "Weeks:",
            AutoSize = true,
            ForeColor = Color.FromArgb(55, 65, 81),
            Margin = new Padding(4, 6, 4, 4)
        };

        _weeksNumeric = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 52,
            Value = 4,
            Width = 60,
            Enabled = false,
            Margin = new Padding(0, 3, 0, 2)
        };

        cycleBar.Controls.Add(cycleTitle);
        cycleBar.Controls.Add(_monthModeRadio);
        cycleBar.Controls.Add(_monthComboBox);
        cycleBar.Controls.Add(_yearNumeric);
        cycleBar.Controls.Add(_weeksModeRadio);
        cycleBar.Controls.Add(_startDatePicker);
        cycleBar.Controls.Add(weeksLabel);
        cycleBar.Controls.Add(_weeksNumeric);

        // 3. Metrics Summary Bar
        var metricsBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 5,
            RowCount = 1,
            BackColor = Color.White,
            Padding = new Padding(14, 8, 14, 8),
            Margin = new Padding(0, 0, 0, 10)
        };
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        (Panel lectorsCard, Label lectorsVal) = CreateMetricItem("Lectors:", "—");
        _lectorsMetricLabel = lectorsVal;

        (Panel reqsCard, Label reqsVal) = CreateMetricItem("Requests:", "—");
        _requestsMetricLabel = reqsVal;

        (Panel assignCard, Label assignVal) = CreateMetricItem("Coverage:", "—");
        _assignmentsMetricLabel = assignVal;

        (Panel balanceCard, Label balanceVal) = CreateMetricItem("Workload Balance:", "—");
        _balanceMetricLabel = balanceVal;

        (Panel statusCard, Label statusVal) = CreateMetricItem("Status:", "Awaiting Import");
        _statusMetricLabel = statusVal;

        metricsBar.Controls.Add(lectorsCard, 0, 0);
        metricsBar.Controls.Add(reqsCard, 1, 0);
        metricsBar.Controls.Add(assignCard, 2, 0);
        metricsBar.Controls.Add(balanceCard, 3, 0);
        metricsBar.Controls.Add(statusCard, 4, 0);

        // 4. Diagnostics Banner (hidden unless validation errors or warnings exist)
        _bannerPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Visible = false,
            Padding = new Padding(14, 9, 14, 9),
            Margin = new Padding(0, 0, 0, 10)
        };
        _bannerLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold)
        };
        _bannerPanel.Controls.Add(_bannerLabel);

        // 5. Tabbed Preview Grids
        _tabControl = new TabControl
        {
            Dock = DockStyle.Fill
        };

        _dailyTab = new TabPage("Daily Schedule");
        _weeklyTab = new TabPage("Weekly Schedule");
        _summaryTab = new TabPage("Duty Summary");
        _availabilityTab = new TabPage("Availability");
        _requestsTab = new TabPage("Specific Requests");
        _diagnosticsTab = new TabPage("Validation & Warnings");

        _dailyGrid = CreateReadOnlyGrid();
        _dailyGrid.ReadOnly = false;
        _dailyGrid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _dailyGrid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _dailyGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        _dailyGrid.CellEndEdit += HandleDailyGridCellEndEdit;
        _dailyGrid.EditingControlShowing += (_, e) => EnableMultilineReadingEditor(_dailyGrid, DailyReadingTitleColIndex, e);

        _weeklyGrid = CreateReadOnlyGrid();
        _weeklyGrid.ReadOnly = false;
        _weeklyGrid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _weeklyGrid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _weeklyGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        _weeklyGrid.CellEndEdit += HandleWeeklyGridCellEndEdit;
        _weeklyGrid.EditingControlShowing += (_, e) => EnableMultilineReadingEditor(_weeklyGrid, WeeklyReadingTitleColIndex, e);
        _summaryGrid = CreateReadOnlyGrid();
        _availabilityGrid = CreateReadOnlyGrid();
        _requestsGrid = CreateReadOnlyGrid();
        _diagnosticsGrid = CreateReadOnlyGrid();

        ConfigureDailyGrid(_dailyGrid);
        ConfigureWeeklyGrid(_weeklyGrid);
        ConfigureSummaryGrid(_summaryGrid);
        ConfigureAvailabilityGrid(_availabilityGrid);
        ConfigureRequestsGrid(_requestsGrid);
        ConfigureDiagnosticsGrid(_diagnosticsGrid);

        _dailyTab.Controls.Add(_dailyGrid);
        _weeklyTab.Controls.Add(_weeklyGrid);

        var summaryLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        summaryLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        summaryLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _summaryBalancePanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Visible = false,
            Padding = new Padding(12, 8, 12, 8),
            Margin = new Padding(0, 0, 0, 4)
        };
        _summaryBalanceLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI Semibold", 9.25f, FontStyle.Bold)
        };
        _summaryBalancePanel.Controls.Add(_summaryBalanceLabel);

        summaryLayout.Controls.Add(_summaryBalancePanel, 0, 0);
        summaryLayout.Controls.Add(_summaryGrid, 0, 1);
        _summaryTab.Controls.Add(summaryLayout);

        _availabilityTab.Controls.Add(_availabilityGrid);
        _requestsTab.Controls.Add(_requestsGrid);
        _diagnosticsTab.Controls.Add(_diagnosticsGrid);

        _tabControl.TabPages.Add(_dailyTab);
        _tabControl.TabPages.Add(_weeklyTab);
        _tabControl.TabPages.Add(_summaryTab);
        _tabControl.TabPages.Add(_availabilityTab);
        _tabControl.TabPages.Add(_requestsTab);
        _tabControl.TabPages.Add(_diagnosticsTab);

        // Status Strip
        var statusStrip = new StatusStrip
        {
            SizingGrip = false,
            BackColor = Color.White
        };
        _statusLabel = new ToolStripStatusLabel("Ready")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _progressBar = new ToolStripProgressBar
        {
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 25,
            Visible = false,
            Width = 140
        };
        statusStrip.Items.Add(_statusLabel);
        statusStrip.Items.Add(_progressBar);

        rootLayout.Controls.Add(actionBar, 0, 0);
        rootLayout.Controls.Add(cycleBar, 0, 1);
        rootLayout.Controls.Add(metricsBar, 0, 2);
        rootLayout.Controls.Add(_bannerPanel, 0, 3);
        rootLayout.Controls.Add(_tabControl, 0, 4);

        Controls.Add(rootLayout);
        Controls.Add(statusStrip);
    }

    private void UpdateCycleControlStates()
    {
        bool monthMode = _monthModeRadio.Checked;
        _monthComboBox.Enabled = monthMode && !_isBusy;
        _yearNumeric.Enabled = monthMode && !_isBusy;
        _startDatePicker.Enabled = !monthMode && !_isBusy;
        _weeksNumeric.Enabled = !monthMode && !_isBusy;
    }

    private ScheduleCycleConfig BuildCycleConfig()
    {
        if (_monthModeRadio.Checked)
        {
            return ScheduleCycleConfig.ForCalendarMonth(
                (int)_yearNumeric.Value,
                _monthComboBox.SelectedIndex + 1);
        }

        return ScheduleCycleConfig.ForWeeks(
            DateOnly.FromDateTime(_startDatePicker.Value.Date),
            (int)_weeksNumeric.Value);
    }

    private async Task HandleDownloadTemplateAsync()
    {
        if (_isBusy)
        {
            return;
        }

        using var saveDialog = new SaveFileDialog
        {
            Title = "Save Scheduler Input Template",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            DefaultExt = "xlsx",
            FileName = "Scheduler_Input_Template.xlsx",
            OverwritePrompt = true
        };

        if (saveDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        SetBusy(true, "Generating Scheduler Input Template...");
        try
        {
            await _templateGenerator.GenerateTemplateAsync(saveDialog.FileName);
            _statusLabel.Text = $"Template saved: {saveDialog.FileName}";
            MessageBox.Show(
                this,
                $"Scheduler input template saved successfully:\n{saveDialog.FileName}\n\n" +
                "Fill General Availability on 'Lectors' and mark has_specific_request = Ya to auto-populate 'Specific Requests' rows 2-200 (use rows 202-1000 for 2nd/3rd requests; keep Row 1 headers intact).",
                "Template Saved",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Failed to generate scheduler template:\n{ex.Message}",
                "Template Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            _statusLabel.Text = "Template generation failed.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task HandleImportAsync()
    {
        if (_isBusy)
        {
            return;
        }

        using var openDialog = new OpenFileDialog
        {
            Title = "Select Scheduler Input Workbook (.xlsx)",
            Filter = "Excel Workbooks (*.xlsx)|*.xlsx",
            CheckFileExists = true,
            Multiselect = false
        };

        if (openDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        SetBusy(true, $"Reading {Path.GetFileName(openDialog.FileName)}...");
        try
        {
            ScheduleInputBatch batch = await _inputReader.ReadAsync(openDialog.FileName);
            _currentInput = batch;
            _currentResult = null;

            _fileBadgeLabel.Text = $"Loaded: {Path.GetFileName(openDialog.FileName)}  ({openDialog.FileName})";
            _lectorsMetricLabel.Text = batch.LectorRows.Count.ToString(CultureInfo.InvariantCulture);
            _requestsMetricLabel.Text = batch.RequestRows.Count.ToString(CultureInfo.InvariantCulture);
            _assignmentsMetricLabel.Text = "—";
            _balanceMetricLabel.Text = "—";
            _balanceMetricLabel.ForeColor = Color.FromArgb(17, 24, 39);
            _summaryBalancePanel.Visible = false;
            _statusMetricLabel.Text = "Loaded — Click 'Generate Schedule'";
            _statusMetricLabel.ForeColor = Color.FromArgb(37, 99, 235);

            ClearGrids();
            _bannerPanel.Visible = false;
            _generateButton.Enabled = true;
            _exportButton.Enabled = false;

            // Automatically run schedule generation right after import for immediate preview
            await RunGenerateCoreAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Failed to read scheduler input workbook:\n{ex.Message}",
                "Import Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            _statusLabel.Text = "Import failed.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task HandleGenerateAsync()
    {
        if (_isBusy || _currentInput is null)
        {
            return;
        }

        SetBusy(true, "Generating automated duty schedule...");
        try
        {
            await RunGenerateCoreAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Schedule generation failed:\n{ex.Message}",
                "Generation Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            _statusLabel.Text = "Schedule generation failed.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RunGenerateCoreAsync()
    {
        if (_currentInput is null)
        {
            return;
        }

        ScheduleCycleConfig cycleConfig = BuildCycleConfig();
        ScheduleInputBatch batch = _currentInput;

        ScheduleGenerationResult result = await Task.Run(() => _scheduleGenerator.Generate(batch, cycleConfig));
        _currentResult = result;
        BindResultToUi(result);
    }

    private void BindResultToUi(ScheduleGenerationResult result)
    {
        SuspendLayout();
        try
        {
            ClearGrids();

            if (!result.IsValid)
            {
                _lectorsMetricLabel.Text = _currentInput?.LectorRows.Count.ToString(CultureInfo.InvariantCulture) ?? "0";
                _requestsMetricLabel.Text = _currentInput?.RequestRows.Count.ToString(CultureInfo.InvariantCulture) ?? "0";
                _assignmentsMetricLabel.Text = "Blocked";
                _balanceMetricLabel.Text = "Blocked";
                _balanceMetricLabel.ForeColor = ErrorTextColor;
                _summaryBalancePanel.Visible = false;
                _statusMetricLabel.Text = $"{result.ValidationErrors.Count} Validation Error(s)";
                _statusMetricLabel.ForeColor = ErrorTextColor;

                _bannerPanel.BackColor = ErrorRowTint;
                _bannerLabel.ForeColor = ErrorTextColor;
                _bannerLabel.Text = $"Schedule generation blocked: {result.ValidationErrors.Count} validation error(s) found. Resolve all errors in the input workbook and re-import.";
                _bannerPanel.Visible = true;

                foreach (ScheduleValidationError err in result.ValidationErrors)
                {
                    int idx = _diagnosticsGrid.Rows.Add("Error", $"{err.SheetName} (Row {err.SourceRowNumber})", err.Message);
                    _diagnosticsGrid.Rows[idx].DefaultCellStyle.BackColor = ErrorRowTint;
                    _diagnosticsGrid.Rows[idx].DefaultCellStyle.ForeColor = ErrorTextColor;
                }

                _dailyTab.Text = "Daily Schedule (0)";
                _weeklyTab.Text = "Weekly Schedule (0)";
                _summaryTab.Text = "Duty Summary (0)";
                _availabilityTab.Text = "Availability (0)";
                _requestsTab.Text = "Specific Requests (0)";
                _diagnosticsTab.Text = $"Validation & Warnings ({result.ValidationErrors.Count})";
                _tabControl.SelectedTab = _diagnosticsTab;
                _exportButton.Enabled = false;
                _statusLabel.Text = $"Validation failed with {result.ValidationErrors.Count} error(s).";
                return;
            }

            _lectorsMetricLabel.Text = result.OnLeaveLectorCount > 0
                ? $"{result.TotalLectors} ({result.AttendedLectorCount} Attended, {result.ExcusedLectorCount} Excused, {result.OnLeaveLectorCount} On Leave, {result.UnexcusedLectorCount} Unexcused)"
                : $"{result.TotalLectors} ({result.AttendedLectorCount} Attended, {result.ExcusedLectorCount} Excused, {result.UnexcusedLectorCount} Unexcused)";
            _requestsMetricLabel.Text = result.TotalRequestCount.ToString(CultureInfo.InvariantCulture);
            _assignmentsMetricLabel.Text =
                $"Daily {result.FilledDailySlots}/{result.DailyAssignments.Count}  •  Weekly {result.FilledWeeklyPositions}/{result.TotalWeeklyPositions}";

            WorkloadDistributionMetrics wm = result.WorkloadMetrics;
            string dailyRangeText = wm.DailyEligibleLectorCount > 0
                ? $"Daily {wm.DailyMinDuties}-{wm.DailyMaxDuties} (spread {wm.DailySpread})"
                : "Daily N/A";
            string weeklyRangeText = wm.WeeklyEligibleLectorCount > 0
                ? $"Weekly {wm.WeeklyMinDuties}-{wm.WeeklyMaxDuties} (spread {wm.WeeklySpread})"
                : "Weekly N/A";
            _balanceMetricLabel.Text = $"{dailyRangeText}  •  {weeklyRangeText}";
            _balanceMetricLabel.ForeColor = (wm.HasDailyImbalance || wm.HasWeeklyImbalance)
                ? WarningTextColor
                : SuccessTextColor;

            int unmetQuotaCount = result.LectorSummaries.Count(s =>
                s.Eligibility == LectorAttendanceEligibility.Attended && !s.MeetsMinimumQuotas);
            var balanceDetails = new List<string>
            {
                $"Workload Balance (eligible lectors): {dailyRangeText}  |  {weeklyRangeText}",
                $"Seed: {result.RandomSeed.ToString(CultureInfo.InvariantCulture)}"
            };
            if (unmetQuotaCount > 0)
            {
                balanceDetails.Add($"Unmet min quotas: {unmetQuotaCount}");
            }

            if (wm.HasDailyImbalance && !string.IsNullOrWhiteSpace(wm.DailyImbalanceReason))
            {
                balanceDetails.Add($"Daily imbalance {wm.DailyImbalanceReason}");
            }

            if (wm.HasWeeklyImbalance && !string.IsNullOrWhiteSpace(wm.WeeklyImbalanceReason))
            {
                balanceDetails.Add($"Weekly imbalance {wm.WeeklyImbalanceReason}");
            }

            bool hasSummaryAlert = wm.HasDailyImbalance || wm.HasWeeklyImbalance || unmetQuotaCount > 0;
            _summaryBalancePanel.BackColor = hasSummaryAlert ? WarningRowTint : MutedRowTint;
            _summaryBalanceLabel.ForeColor = hasSummaryAlert ? WarningTextColor : SuccessTextColor;
            _summaryBalanceLabel.Text = string.Join("  •  ", balanceDetails);
            _summaryBalancePanel.Visible = result.LectorSummaries.Count > 0;

            foreach (DailyScheduleAssignment daily in result.DailyAssignments)
            {
                int rowIdx = _dailyGrid.Rows.Add(
                    daily.Slot.Week,
                    daily.Slot.DayNameIndonesian,
                    daily.Slot.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    daily.Slot.Time,
                    daily.LectorName ?? "(Unfilled)",
                    daily.ReadingTitle ?? string.Empty,
                    FormatReadingStatus(daily.ReadingStatus),
                    daily.PreferenceScore);

                DataGridViewRow row = _dailyGrid.Rows[rowIdx];
                row.Tag = daily;
                ApplyReadingStatusCellStyle(row.Cells[DailyReadingStatusColIndex], daily.ReadingStatus);

                if (daily.LiturgicalReading is { IsAvailable: true } res)
                {
                    row.Cells[DailyReadingTitleColIndex].ToolTipText = BuildReadingTooltip(res, MassType.Harian);
                }

                if (!daily.IsFilled)
                {
                    row.DefaultCellStyle.BackColor = WarningRowTint;
                    row.DefaultCellStyle.ForeColor = WarningTextColor;
                }
            }

            foreach (WeeklyScheduleAssignment weekly in result.WeeklyAssignments)
            {
                string unfilledLabel = !string.IsNullOrWhiteSpace(weekly.UnfilledReason)
                    ? "(Unfilled — Pairing Conflict)"
                    : "(Unfilled)";
                int rowIdx = _weeklyGrid.Rows.Add(
                    weekly.Slot.Week,
                    weekly.Slot.DayNameIndonesian,
                    weekly.Slot.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    weekly.Slot.Time,
                    weekly.Lector1Name ?? unfilledLabel,
                    weekly.Lector2Name ?? unfilledLabel,
                    weekly.ReadingTitle ?? string.Empty,
                    FormatReadingStatus(weekly.ReadingStatus));

                DataGridViewRow row = _weeklyGrid.Rows[rowIdx];
                row.Tag = weekly;
                ApplyReadingStatusCellStyle(row.Cells[WeeklyReadingStatusColIndex], weekly.ReadingStatus);

                if (weekly.Lector1Gender.HasValue)
                {
                    row.Cells[4].ToolTipText = $"Gender: {LectorProfile.FormatGender(weekly.Lector1Gender.Value)}";
                }

                if (weekly.Lector2Gender.HasValue)
                {
                    row.Cells[5].ToolTipText = $"Gender: {LectorProfile.FormatGender(weekly.Lector2Gender.Value)}";
                }

                if (weekly.LiturgicalReading is { IsAvailable: true } res)
                {
                    row.Cells[WeeklyReadingTitleColIndex].ToolTipText = BuildReadingTooltip(res, MassType.Mingguan);
                }

                if (!weekly.IsFullyFilled)
                {
                    row.DefaultCellStyle.BackColor = WarningRowTint;
                    row.DefaultCellStyle.ForeColor = WarningTextColor;
                    if (!string.IsNullOrWhiteSpace(weekly.UnfilledReason))
                    {
                        string conflictTooltip = $"Gender pairing conflict: {weekly.UnfilledReason}";
                        row.Cells[4].ToolTipText = conflictTooltip;
                        row.Cells[5].ToolTipText = conflictTooltip;
                    }
                }
            }

            foreach (LectorDutySummary summary in result.LectorSummaries)
            {
                string quotaText = summary.Eligibility == LectorAttendanceEligibility.Attended
                    ? (summary.MeetsMinimumQuotas ? "Yes" : "No")
                    : "N/A";

                int rowIdx = _summaryGrid.Rows.Add(
                    summary.LectorId,
                    summary.LectorName,
                    summary.FormatGenderDisplay(),
                    summary.FormatEligibilityDisplay(),
                    summary.DailyDuties,
                    summary.WeeklyDuties,
                    summary.TotalDuties,
                    quotaText,
                    summary.MatchedIncludePreferences);

                if (summary.IsIneligibleForDuty)
                {
                    _summaryGrid.Rows[rowIdx].DefaultCellStyle.BackColor = MutedRowTint;
                    _summaryGrid.Rows[rowIdx].Cells[3].Style.ForeColor = MutedTextColor;
                }
                else if (!summary.MeetsMinimumQuotas)
                {
                    _summaryGrid.Rows[rowIdx].DefaultCellStyle.BackColor = WarningRowTint;
                    _summaryGrid.Rows[rowIdx].DefaultCellStyle.ForeColor = WarningTextColor;
                }
            }

            Dictionary<int, int> requestCountByLector = result.ValidatedRequests
                .GroupBy(r => r.LectorId)
                .ToDictionary(g => g.Key, g => g.Count());

            int incompleteSpecificCount = 0;
            foreach (LectorProfile lector in result.ValidatedLectors)
            {
                int specificCount = requestCountByLector.TryGetValue(lector.LectorId, out int cnt) ? cnt : 0;
                string flagText = result.HasSpecificRequestFlagColumn
                    ? (lector.HasSpecificRequest ? "Ya" : "Tidak")
                    : (specificCount > 0 ? "Legacy" : "—");

                bool isIncomplete = lector.HasSpecificRequest && specificCount == 0;
                bool isFlagMismatch = result.HasSpecificRequestFlagColumn && !lector.HasSpecificRequest && specificCount > 0;
                if (isIncomplete)
                {
                    incompleteSpecificCount++;
                }

                string statusText = isIncomplete
                    ? "Incomplete (Missing Details)"
                    : isFlagMismatch
                        ? "Flag Mismatch (Preserved Entries)"
                        : lector.HasSpecificRequest
                            ? $"Complete ({specificCount})"
                            : specificCount > 0
                                ? $"Legacy ({specificCount})"
                                : "None";

                int rowIdx = _availabilityGrid.Rows.Add(
                    lector.LectorId,
                    lector.Name,
                    lector.FormatGenderDisplay(),
                    lector.FormatEligibilityDisplay(),
                    lector.FormatHarianAvailabilityDisplay(),
                    lector.FormatMingguanAvailabilityDisplay(),
                    flagText,
                    specificCount,
                    statusText);

                DataGridViewRow availRow = _availabilityGrid.Rows[rowIdx];
                if (isIncomplete || isFlagMismatch)
                {
                    availRow.DefaultCellStyle.BackColor = WarningRowTint;
                    availRow.DefaultCellStyle.ForeColor = WarningTextColor;
                }
                else if (lector.IsIneligibleForDuty)
                {
                    availRow.DefaultCellStyle.BackColor = MutedRowTint;
                    availRow.Cells[3].Style.ForeColor = MutedTextColor;
                    availRow.Cells[4].Style.ForeColor = MutedTextColor;
                    availRow.Cells[5].Style.ForeColor = MutedTextColor;
                }
                else if (lector.HasSpecificRequest)
                {
                    availRow.Cells[8].Style.ForeColor = SuccessTextColor;
                }
                else
                {
                    availRow.Cells[8].Style.ForeColor = MutedTextColor;
                }
            }

            int unfulfilledIncludeCount = 0;
            for (int reqIdx = 0; reqIdx < result.ValidatedRequests.Count; reqIdx++)
            {
                LectorRequest req = result.ValidatedRequests[reqIdx];
                RequestFulfillmentReport? fulfillment = reqIdx < result.RequestFulfillments.Count
                    ? result.RequestFulfillments[reqIdx]
                    : null;

                string modeText = req.Mode == RequestMode.Exclude ? "exclude" : "include";
                string priorityText = req.Mode == RequestMode.Exclude
                    ? "—"
                    : fulfillment is not null
                        ? $"{fulfillment.PriorityLabel} ({req.Priority.ToString(CultureInfo.InvariantCulture)})"
                        : req.Priority.ToString(CultureInfo.InvariantCulture);
                string massTypeText = req.MassType.HasValue
                    ? req.MassType.Value.ToString().ToLowerInvariant()
                    : "Any";
                string dayOfWeekText = FormatRequestDayOfWeek(req);
                string specificDateText = req.SpecificDate.HasValue
                    ? req.SpecificDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : "—";
                string periodText = FormatRequestTimePeriod(req);
                string exactTimeText = string.IsNullOrWhiteSpace(req.Time) ? "—" : req.Time;
                string effectiveTimeText = FormatRequestEffectiveTimes(req);
                string otherFiltersText = FormatRequestOtherFilters(req);
                string statusText = fulfillment is not null ? fulfillment.FormatStatusDisplay() : "—";
                string reasonText = fulfillment is not null ? fulfillment.Reason : "—";
                string notesText = string.IsNullOrWhiteSpace(req.Notes) ? "—" : req.Notes;

                if (req.Mode == RequestMode.Include && fulfillment is not null && !fulfillment.IsFulfilled)
                {
                    unfulfilledIncludeCount++;
                }

                int rowIdx = _requestsGrid.Rows.Add(
                    req.SourceRowNumber,
                    req.LectorName,
                    modeText,
                    priorityText,
                    massTypeText,
                    dayOfWeekText,
                    specificDateText,
                    periodText,
                    exactTimeText,
                    effectiveTimeText,
                    otherFiltersText,
                    statusText,
                    reasonText,
                    notesText);

                DataGridViewRow reqRow = _requestsGrid.Rows[rowIdx];
                reqRow.Cells[2].Style.ForeColor = req.Mode == RequestMode.Exclude
                    ? ErrorTextColor
                    : SuccessTextColor;

                if (fulfillment is not null)
                {
                    reqRow.Cells[11].Style.ForeColor = fulfillment.Status switch
                    {
                        RequestFulfillmentStatus.Fulfilled => SuccessTextColor,
                        RequestFulfillmentStatus.NotFulfilledHardEligibility => ErrorTextColor,
                        _ => WarningTextColor
                    };

                    if (!fulfillment.IsFulfilled)
                    {
                        reqRow.DefaultCellStyle.BackColor = fulfillment.Status == RequestFulfillmentStatus.NotFulfilledHardEligibility
                            ? MutedRowTint
                            : WarningRowTint;
                    }

                    reqRow.Cells[11].ToolTipText = fulfillment.Reason;
                    reqRow.Cells[12].ToolTipText = fulfillment.Reason;
                }
            }

            foreach (ScheduleWarning warning in result.Warnings)
            {
                int rowIdx = _diagnosticsGrid.Rows.Add("Warning", warning.Category.ToString(), warning.Message);
                _diagnosticsGrid.Rows[rowIdx].DefaultCellStyle.BackColor = WarningRowTint;
                _diagnosticsGrid.Rows[rowIdx].DefaultCellStyle.ForeColor = WarningTextColor;
            }

            foreach (ConsecutiveDayAssignmentNotice notice in result.ConsecutiveDayAssignments)
            {
                int rowIdx = _diagnosticsGrid.Rows.Add(
                    "Notice",
                    ScheduleWarningCategory.ConsecutiveDayDuty.ToString(),
                    notice.FormatSummaryMessage());
                _diagnosticsGrid.Rows[rowIdx].DefaultCellStyle.BackColor = InfoRowTint;
                _diagnosticsGrid.Rows[rowIdx].DefaultCellStyle.ForeColor = EditedTextColor;
            }

            int totalDiagnosticCount = result.Warnings.Count + result.ConsecutiveDayAssignments.Count;

            _dailyTab.Text = $"Daily Schedule ({result.DailyAssignments.Count})";
            _weeklyTab.Text = $"Weekly Schedule ({result.WeeklyAssignments.Count})";
            _summaryTab.Text = $"Duty Summary ({result.LectorSummaries.Count})";
            _availabilityTab.Text = incompleteSpecificCount > 0
                ? $"Availability ({result.ValidatedLectors.Count} • {incompleteSpecificCount} Incomplete)"
                : $"Availability ({result.ValidatedLectors.Count})";
            _requestsTab.Text = unfulfilledIncludeCount > 0
                ? $"Specific Requests ({result.ValidatedRequests.Count} • {unfulfilledIncludeCount} Unfulfilled)"
                : $"Specific Requests ({result.ValidatedRequests.Count})";
            _diagnosticsTab.Text = $"Validation & Warnings ({totalDiagnosticCount})";

            if (result.Warnings.Count > 0)
            {
                string noticeSuffix = result.ConsecutiveDayAssignments.Count > 0
                    ? $", {result.ConsecutiveDayAssignments.Count} Consecutive-Day Notice(s)"
                    : string.Empty;
                _statusMetricLabel.Text = $"Generated ({result.Warnings.Count} Warning(s){noticeSuffix} • Seed {result.RandomSeed.ToString(CultureInfo.InvariantCulture)})";
                _statusMetricLabel.ForeColor = WarningTextColor;
                _bannerPanel.BackColor = WarningRowTint;
                _bannerLabel.ForeColor = WarningTextColor;
                _bannerLabel.Text = $"Schedule generated with {result.Warnings.Count} feasibility/coverage warning(s){noticeSuffix} (Seed {result.RandomSeed.ToString(CultureInfo.InvariantCulture)}). Review the 'Validation & Warnings' tab before exporting.";
                _bannerPanel.Visible = true;
            }
            else if (result.ConsecutiveDayAssignments.Count > 0)
            {
                _statusMetricLabel.Text = $"Valid ({result.ConsecutiveDayAssignments.Count} Consecutive-Day Notice(s) • Seed {result.RandomSeed.ToString(CultureInfo.InvariantCulture)})";
                _statusMetricLabel.ForeColor = EditedTextColor;
                _bannerPanel.BackColor = InfoRowTint;
                _bannerLabel.ForeColor = EditedTextColor;
                _bannerLabel.Text = $"Schedule is valid with {result.ConsecutiveDayAssignments.Count} retained consecutive-day duty notice(s) (Seed {result.RandomSeed.ToString(CultureInfo.InvariantCulture)}). See the 'Validation & Warnings' tab for details.";
                _bannerPanel.Visible = true;
            }
            else
            {
                _statusMetricLabel.Text = $"Valid & Complete (Seed {result.RandomSeed.ToString(CultureInfo.InvariantCulture)})";
                _statusMetricLabel.ForeColor = SuccessTextColor;
                _bannerPanel.Visible = false;
            }

            _tabControl.SelectedTab = _dailyTab;
            _exportButton.Enabled = true;
            _statusLabel.Text =
                $"Generated schedule for {result.CycleStartDate:yyyy-MM-dd} to {result.CycleEndDate:yyyy-MM-dd} ({result.DailyAssignments.Count} Daily, {result.WeeklyAssignments.Count} Weekly slots)  •  Seed: {result.RandomSeed.ToString(CultureInfo.InvariantCulture)}";
        }
        finally
        {
            ResumeLayout();
        }
    }

    private async Task HandleExportAsync()
    {
        if (_isBusy || _currentResult is null || !_currentResult.IsValid)
        {
            return;
        }

        // Commit any in-progress manual edit in the Daily Schedule grid before exporting
        _dailyGrid.EndEdit();

        string defaultName = _currentResult.CycleConfig.Mode == ScheduleCycleMode.CalendarMonth
            ? $"Duty_Schedule_{_currentResult.CycleConfig.Year:D4}-{_currentResult.CycleConfig.Month:D2}.xlsx"
            : $"Duty_Schedule_{_currentResult.CycleStartDate:yyyy-MM-dd}_{_currentResult.CycleConfig.WeekCount}W.xlsx";

        using var saveDialog = new SaveFileDialog
        {
            Title = "Export Duty Schedule Workbook (.xlsx)",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            DefaultExt = "xlsx",
            FileName = defaultName,
            OverwritePrompt = true
        };

        if (saveDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        if (ExportPathGuard.IsSameFilePath(_currentResult.SourceFilePath, saveDialog.FileName))
        {
            MessageBox.Show(
                this,
                "Cannot overwrite the currently loaded input workbook. Please choose a different filename.",
                "Export Blocked",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        SetBusy(true, "Exporting 4-sheet schedule workbook...");
        try
        {
            await _scheduleExporter.ExportAsync(_currentResult, saveDialog.FileName);
            _statusLabel.Text = $"Schedule exported: {saveDialog.FileName}";
            MessageBox.Show(
                this,
                $"Schedule exported successfully to:\n{saveDialog.FileName}\n\n" +
                "Worksheets created:\n" +
                "• schedule_harian\n" +
                "• schedule_mingguan\n" +
                "• checklist_harian (ready for LOM Calculator)\n" +
                "• checklist_mingguan (ready for LOM Calculator)",
                "Export Complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Failed to export schedule workbook:\n{ex.Message}",
                "Export Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            _statusLabel.Text = "Export failed.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ClearGrids()
    {
        _dailyGrid.Rows.Clear();
        _weeklyGrid.Rows.Clear();
        _summaryGrid.Rows.Clear();
        _availabilityGrid.Rows.Clear();
        _requestsGrid.Rows.Clear();
        _diagnosticsGrid.Rows.Clear();
    }

    private void SetBusy(bool busy, string? statusMessage = null)
    {
        _isBusy = busy;
        _importButton.Enabled = !busy;
        _downloadTemplateButton.Enabled = !busy;
        _generateButton.Enabled = !busy && _currentInput is not null;
        _exportButton.Enabled = !busy && _currentResult is { IsValid: true };
        _monthModeRadio.Enabled = !busy;
        _weeksModeRadio.Enabled = !busy;
        UpdateCycleControlStates();

        _progressBar.Visible = busy;
        if (!string.IsNullOrWhiteSpace(statusMessage))
        {
            _statusLabel.Text = statusMessage;
        }
    }

    private static DateTime GetNextMonday(DateTime fromDate)
    {
        int daysUntilMonday = ((int)DayOfWeek.Monday - (int)fromDate.DayOfWeek + 7) % 7;
        return fromDate.Date.AddDays(daysUntilMonday == 0 ? 7 : daysUntilMonday);
    }

    private static Button CreatePrimaryButton(string text, Color backColor)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(138, 34),
            BackColor = backColor,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            Margin = new Padding(0, 2, 0, 2)
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private static Button CreateSecondaryButton(string text)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(150, 34),
            BackColor = Color.White,
            ForeColor = Color.FromArgb(31, 41, 55),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            Margin = new Padding(0, 2, 0, 2)
        };
        btn.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    private static (Panel Container, Label ValueLabel) CreateMetricItem(string caption, string initialValue)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 0, 22, 0)
        };

        var captionLabel = new Label
        {
            Text = caption,
            AutoSize = true,
            ForeColor = Color.FromArgb(107, 114, 128),
            Margin = new Padding(0, 2, 4, 2)
        };

        var valueLabel = new Label
        {
            Text = initialValue,
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(17, 24, 39),
            Margin = new Padding(0, 2, 0, 2)
        };

        panel.Controls.Add(captionLabel);
        panel.Controls.Add(valueLabel);
        return (panel, valueLabel);
    }

    private static DataGridView CreateReadOnlyGrid()
    {
        return new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            EnableHeadersVisualStyles = false,
            ColumnHeadersHeight = 32,
            ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.FromArgb(217, 226, 243),
                ForeColor = Color.FromArgb(31, 41, 55),
                Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold)
            }
        };
    }

    private void HandleDailyGridCellEndEdit(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != DailyReadingTitleColIndex)
        {
            return;
        }

        DataGridViewRow row = _dailyGrid.Rows[e.RowIndex];
        if (row.Tag is not DailyScheduleAssignment daily)
        {
            return;
        }

        string? editedText = row.Cells[DailyReadingTitleColIndex].Value?.ToString();
        daily.ApplyManualReadingTitle(editedText);

        row.Cells[DailyReadingTitleColIndex].Value = daily.ReadingTitle ?? string.Empty;
        DataGridViewCell statusCell = row.Cells[DailyReadingStatusColIndex];
        statusCell.Value = FormatReadingStatus(daily.ReadingStatus);
        ApplyReadingStatusCellStyle(statusCell, daily.ReadingStatus);
        _dailyGrid.AutoResizeRow(e.RowIndex, DataGridViewAutoSizeRowMode.AllCells);
    }

    private void HandleWeeklyGridCellEndEdit(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != WeeklyReadingTitleColIndex)
        {
            return;
        }

        DataGridViewRow row = _weeklyGrid.Rows[e.RowIndex];
        if (row.Tag is not WeeklyScheduleAssignment weekly)
        {
            return;
        }

        string? editedText = row.Cells[WeeklyReadingTitleColIndex].Value?.ToString();
        weekly.ApplyManualReadingTitle(editedText);

        row.Cells[WeeklyReadingTitleColIndex].Value = weekly.ReadingTitle ?? string.Empty;
        DataGridViewCell statusCell = row.Cells[WeeklyReadingStatusColIndex];
        statusCell.Value = FormatReadingStatus(weekly.ReadingStatus);
        ApplyReadingStatusCellStyle(statusCell, weekly.ReadingStatus);
        _weeklyGrid.AutoResizeRow(e.RowIndex, DataGridViewAutoSizeRowMode.AllCells);
    }

    private static void EnableMultilineReadingEditor(
        DataGridView grid,
        int readingTitleColumnIndex,
        DataGridViewEditingControlShowingEventArgs e)
    {
        if (grid.CurrentCell?.ColumnIndex == readingTitleColumnIndex && e.Control is TextBox textBox)
        {
            textBox.Multiline = true;
            textBox.AcceptsReturn = true;
            textBox.WordWrap = true;
            textBox.ScrollBars = ScrollBars.Vertical;
        }
    }

    private static string BuildReadingTooltip(LiturgicalReadingResolution res, MassType massType)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(res.LiturgicalSeason))
        {
            string cycleInfo = massType == MassType.Mingguan
                ? $"Tahun {res.Context.SundayCycle}" + (res.Context.IsSaturdayVigil ? " (Vigili)" : string.Empty)
                : $"Tahun {res.Context.WeekdayCycle}";
            lines.Add($"{res.LiturgicalSeason} ({cycleInfo})");
        }

        if (!string.IsNullOrWhiteSpace(res.ReadingTitle))
        {
            lines.Add(res.ReadingTitle);
        }

        return string.Join("\n", lines);
    }

    private static string FormatReadingStatus(ReadingTitleStatus status) => status switch
    {
        ReadingTitleStatus.Auto => "Auto",
        ReadingTitleStatus.Edited => "Edited",
        _ => "Unavailable"
    };

    private static void ApplyReadingStatusCellStyle(DataGridViewCell cell, ReadingTitleStatus status)
    {
        cell.Style.ForeColor = status switch
        {
            ReadingTitleStatus.Auto => SuccessTextColor,
            ReadingTitleStatus.Edited => EditedTextColor,
            _ => MutedTextColor
        };
    }

    private static void ConfigureDailyGrid(DataGridView grid)
    {
        grid.Columns.Add("Week", "Week");
        grid.Columns.Add("Day", "Day");
        grid.Columns.Add("Date", "Date");
        grid.Columns.Add("Time", "Time");
        grid.Columns.Add("Lector", "Lector");
        grid.Columns.Add("ReadingTitle", "Reading Title (Editable)");
        grid.Columns.Add("ReadingStatus", "Reading");
        grid.Columns.Add("PrefScore", "Include Score");

        foreach (DataGridViewColumn col in grid.Columns)
        {
            col.ReadOnly = col.Index != DailyReadingTitleColIndex;
        }

        grid.Columns[0].FillWeight = 6;
        grid.Columns[1].FillWeight = 9;
        grid.Columns[2].FillWeight = 11;
        grid.Columns[3].FillWeight = 8;
        grid.Columns[4].FillWeight = 17;
        grid.Columns[5].FillWeight = 33;
        grid.Columns[6].FillWeight = 8;
        grid.Columns[7].FillWeight = 8;

        grid.Columns[DailyReadingTitleColIndex].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
    }

    private static void ConfigureWeeklyGrid(DataGridView grid)
    {
        grid.Columns.Add("Week", "Week");
        grid.Columns.Add("Day", "Day");
        grid.Columns.Add("Date", "Date");
        grid.Columns.Add("Time", "Time");
        grid.Columns.Add("Lector1", "Lector 1");
        grid.Columns.Add("Lector2", "Lector 2");
        grid.Columns.Add("ReadingTitle", "Reading Title (Editable)");
        grid.Columns.Add("ReadingStatus", "Reading");

        foreach (DataGridViewColumn col in grid.Columns)
        {
            col.ReadOnly = col.Index != WeeklyReadingTitleColIndex;
        }

        grid.Columns[0].FillWeight = 6;
        grid.Columns[1].FillWeight = 9;
        grid.Columns[2].FillWeight = 11;
        grid.Columns[3].FillWeight = 7;
        grid.Columns[4].FillWeight = 14;
        grid.Columns[4].ToolTipText = "Weekly Mass pairing allows Laki-laki + Perempuan or Perempuan + Perempuan (Laki-laki + Laki-laki is disallowed).";
        grid.Columns[5].FillWeight = 14;
        grid.Columns[5].ToolTipText = "Weekly Mass pairing allows Laki-laki + Perempuan or Perempuan + Perempuan (Laki-laki + Laki-laki is disallowed).";
        grid.Columns[6].FillWeight = 31;
        grid.Columns[7].FillWeight = 8;

        grid.Columns[WeeklyReadingTitleColIndex].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
    }

    private static void ConfigureSummaryGrid(DataGridView grid)
    {
        grid.Columns.Add("LectorId", "ID");
        grid.Columns.Add("Lector", "Lector");
        grid.Columns.Add("Gender", "Gender");
        grid.Columns.Add("Eligibility", "Eligibility");
        grid.Columns.Add("Daily", "Daily Duties");
        grid.Columns.Add("Weekly", "Weekly Duties");
        grid.Columns.Add("Total", "Total Duties");
        grid.Columns.Add("QuotasMet", "Min Quotas Met");
        grid.Columns.Add("IncludeHits", "Include Hits");

        grid.Columns[0].FillWeight = 6;
        grid.Columns[1].FillWeight = 19;
        grid.Columns[2].FillWeight = 11;
        grid.Columns[3].FillWeight = 16;
        grid.Columns[4].FillWeight = 10;
        grid.Columns[5].FillWeight = 10;
        grid.Columns[6].FillWeight = 10;
        grid.Columns[7].FillWeight = 10;
        grid.Columns[8].FillWeight = 8;
    }

    private static void ConfigureAvailabilityGrid(DataGridView grid)
    {
        grid.Columns.Add("LectorId", "ID");
        grid.Columns.Add("Lector", "Lector");
        grid.Columns.Add("Gender", "Gender");
        grid.Columns.Add("Eligibility", "Eligibility");
        grid.Columns.Add("HarianAvailability", "Harian (Daily) Availability");
        grid.Columns.Add("MingguanAvailability", "Mingguan (Weekly) Availability");
        grid.Columns.Add("HasSpecificRequest", "Specific Req?");
        grid.Columns.Add("SpecificRequestCount", "Entries");
        grid.Columns.Add("RequestStatus", "Specific Request Status");

        grid.Columns[0].FillWeight = 5;
        grid.Columns[1].FillWeight = 14;
        grid.Columns[2].FillWeight = 10;
        grid.Columns[3].FillWeight = 13;
        grid.Columns[4].FillWeight = 17;
        grid.Columns[5].FillWeight = 18;
        grid.Columns[6].FillWeight = 7;
        grid.Columns[7].FillWeight = 5;
        grid.Columns[8].FillWeight = 11;
    }

    private static void ConfigureRequestsGrid(DataGridView grid)
    {
        grid.Columns.Add("Row", "Row");
        grid.Columns.Add("Lector", "Lector");
        grid.Columns.Add("Mode", "Mode");
        grid.Columns.Add("Priority", "Priority");
        grid.Columns.Add("MassType", "Mass Type");
        grid.Columns.Add("DayOfWeek", "Day of Week");
        grid.Columns.Add("SpecificDate", "Specific Date");
        grid.Columns.Add("TimePeriod", "Time Period");
        grid.Columns.Add("Time", "Time");
        grid.Columns.Add("EffectiveTimes", "Effective Time Window");
        grid.Columns.Add("OtherFilters", "Date Range / Weeks");
        grid.Columns.Add("FulfillmentStatus", "Status");
        grid.Columns.Add("FulfillmentReason", "Fulfillment Detail");
        grid.Columns.Add("Notes", "Notes");

        grid.Columns[0].FillWeight = 3;
        grid.Columns[1].FillWeight = 9;
        grid.Columns[2].FillWeight = 5;
        grid.Columns[3].FillWeight = 6;
        grid.Columns[4].FillWeight = 6;
        grid.Columns[5].FillWeight = 6;
        grid.Columns[6].FillWeight = 7;
        grid.Columns[7].FillWeight = 6;
        grid.Columns[8].FillWeight = 5;
        grid.Columns[9].FillWeight = 9;
        grid.Columns[10].FillWeight = 7;
        grid.Columns[11].FillWeight = 11;
        grid.Columns[12].FillWeight = 14;
        grid.Columns[13].FillWeight = 6;
    }

    private static string FormatRequestDayOfWeek(LectorRequest req)
    {
        if (req.DayOfWeek.HasValue)
        {
            return MassSlotGenerator.GetIndonesianDayName(req.DayOfWeek.Value);
        }

        if (req.WeeklyDay.HasValue)
        {
            return req.WeeklyDay.Value == WeeklyMassDay.Sabtu ? "Sabtu" : "Minggu";
        }

        return "—";
    }

    private static string FormatRequestTimePeriod(LectorRequest req)
    {
        if (!req.TimePeriod.HasValue)
        {
            return "—";
        }

        string canonical = MassTimePeriodMapping.ToCanonicalToken(req.TimePeriod.Value);
        if (!string.IsNullOrWhiteSpace(req.RawTimePeriod) &&
            !req.RawTimePeriod.Equals(canonical, StringComparison.OrdinalIgnoreCase))
        {
            return $"{canonical} ({req.RawTimePeriod})";
        }

        return canonical;
    }

    private static string FormatRequestEffectiveTimes(LectorRequest req)
    {
        if (req.Time is not null)
        {
            return req.Time;
        }

        if (req.TimePeriod.HasValue)
        {
            return MassTimePeriodMapping.Default.FormatEffectiveTimes(req.TimePeriod.Value, req.MassType);
        }

        return "Any time";
    }

    private static string FormatRequestOtherFilters(LectorRequest req)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(req.RequestId))
        {
            parts.Add($"ID:{req.RequestId}");
        }

        if (req.DateStart.HasValue || req.DateEnd.HasValue)
        {
            string start = req.DateStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "…";
            string end = req.DateEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "…";
            parts.Add(start == end ? start : $"{start}..{end}");
        }

        if (req.WeekStart.HasValue || req.WeekEnd.HasValue)
        {
            string start = req.WeekStart?.ToString(CultureInfo.InvariantCulture) ?? "…";
            string end = req.WeekEnd?.ToString(CultureInfo.InvariantCulture) ?? "…";
            parts.Add(start == end ? $"W{start}" : $"W{start}..W{end}");
        }

        return parts.Count > 0 ? string.Join(" | ", parts) : "All slots";
    }

    private static void ConfigureDiagnosticsGrid(DataGridView grid)
    {
        grid.Columns.Add("Type", "Type");
        grid.Columns.Add("Source", "Source / Category");
        grid.Columns.Add("Message", "Message");

        grid.Columns[0].FillWeight = 12;
        grid.Columns[1].FillWeight = 24;
        grid.Columns[2].FillWeight = 64;
    }
}
