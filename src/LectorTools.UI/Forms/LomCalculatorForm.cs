using System.Globalization;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Infrastructure.Excel;
using LectorTools.Infrastructure.Export;
using LectorTools.UI.Assets;

namespace LectorTools.UI.Forms;

/// <summary>
/// Presentation form for the LOM (Lector of the Month) Calculator workflow:
/// async spreadsheet/CSV import, validation inspection, summary &amp; per-slot audit views,
/// and formatted .xlsx / .csv report export. Contains zero scoring logic.
/// </summary>
internal sealed class LomCalculatorForm : Form
{
    private static readonly Color HighestRowTint = Color.FromArgb(230, 244, 234);
    private static readonly Color HighestTextColor = Color.FromArgb(19, 115, 51);
    private static readonly Color LowestRowTint = Color.FromArgb(254, 247, 224);
    private static readonly Color NegativeCellTint = Color.FromArgb(252, 232, 230);
    private static readonly Color NegativeTextColor = Color.FromArgb(165, 14, 14);
    private static readonly Color InvalidSourceRowTint = Color.FromArgb(254, 235, 234);
    private static readonly Color IgnoredSpecialGroupTint = Color.FromArgb(243, 244, 246);

    private readonly IWorkbookAttendanceReader _excelReader;
    private readonly IAttendanceReader _csvReader;
    private readonly ILomCalculator _calculator;
    private readonly ExcelReportExporter _excelExporter;
    private readonly CsvReportExporter _csvExporter;
    private readonly ILomTemplateGenerator _templateGenerator;
    private readonly Func<AppSettings> _settingsAccessor;

    private SlotImportBatch? _currentBatch;
    private LomCalculationResult? _currentResult;
    private IReadOnlyList<LectorSummaryRow> _displayedSummaries = [];
    private HashSet<int> _invalidRowNumbers = [];
    private bool _isBusy;
    private Font? _boldGridFont;

    // UI Controls
    private readonly Button _importButton;
    private readonly Button _downloadTemplateButton;
    private readonly Button _recalculateButton;
    private readonly Button _exportButton;
    private readonly ComboBox _sortComboBox;
    private readonly Label _fileBadgeLabel;
    private readonly Label _totalRecordsValueLabel;
    private readonly Label _uniqueLectorsValueLabel;
    private readonly Label _validationStatusValueLabel;
    private readonly Panel _validationBannerPanel;
    private readonly Label _validationBannerLabel;
    private readonly TabControl _mainTabControl;
    private readonly TabPage _summaryTab;
    private readonly TabPage _detailsTab;
    private readonly TabPage _sourceTab;
    private readonly TabPage _validationTab;
    private readonly DataGridView _summaryGrid;
    private readonly DataGridView _detailsGrid;
    private readonly DataGridView _sourceGrid;
    private readonly DataGridView _validationGrid;
    private readonly ToolStripStatusLabel _statusLabel;
    private readonly ToolStripProgressBar _progressBar;

    public LomCalculatorForm(
        IWorkbookAttendanceReader excelReader,
        IAttendanceReader csvReader,
        ILomCalculator calculator,
        ExcelReportExporter excelExporter,
        CsvReportExporter csvExporter,
        Func<AppSettings> settingsAccessor,
        ILomTemplateGenerator? templateGenerator = null)
    {
        _excelReader = excelReader ?? throw new ArgumentNullException(nameof(excelReader));
        _csvReader = csvReader ?? throw new ArgumentNullException(nameof(csvReader));
        _calculator = calculator ?? throw new ArgumentNullException(nameof(calculator));
        _excelExporter = excelExporter ?? throw new ArgumentNullException(nameof(excelExporter));
        _csvExporter = csvExporter ?? throw new ArgumentNullException(nameof(csvExporter));
        _settingsAccessor = settingsAccessor ?? throw new ArgumentNullException(nameof(settingsAccessor));
        _templateGenerator = templateGenerator ?? new ExcelTemplateGenerator();

        Text = "LOM Calculator — Lector Tools";
        Icon = AppIcons.CreateApplicationIcon();
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        BackColor = Color.FromArgb(243, 244, 246);
        MinimumSize = new Size(980, 640);
        ClientSize = new Size(1160, 740);

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 14, 16, 8),
            ColumnCount = 1,
            RowCount = 4
        };
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // 1. Top action bar
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            BackColor = Color.White,
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 0, 0, 10)
        };

        var actionBarStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };
        actionBarStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        actionBarStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var actionFlow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 7,
            RowCount = 1,
            Margin = new Padding(0)
        };
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionFlow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _importButton = CreatePrimaryButton("Import File (.xlsx / .csv)", Color.FromArgb(37, 99, 235));
        _importButton.Click += async (_, _) => await HandleImportAsync();

        _downloadTemplateButton = CreateSecondaryButton("Download Excel Template");
        _downloadTemplateButton.Margin = new Padding(8, 2, 0, 2);
        _downloadTemplateButton.Click += async (_, _) => await HandleDownloadTemplateAsync();

        _fileBadgeLabel = new Label
        {
            Text = "No attendance file loaded. Click 'Download Excel Template' for a sample sheet, or 'Import File (.xlsx / .csv)' to begin.",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.FromArgb(75, 85, 99),
            Margin = new Padding(2, 6, 2, 0)
        };

        var sortLabel = new Label
        {
            Text = "Sort Summary:",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            ForeColor = Color.FromArgb(55, 65, 81),
            Margin = new Padding(6, 6, 6, 6)
        };

        _sortComboBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 190,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 4, 10, 4)
        };
        _sortComboBox.Items.AddRange(
        [
            "Total Points (High → Low)",
            "Total Points (Low → High)",
            "Lector Name (A → Z)"
        ]);
        _sortComboBox.SelectedIndex = GetSortComboIndex(_settingsAccessor().DefaultSortOrder);
        _sortComboBox.SelectedIndexChanged += (_, _) => ApplySelectedSummarySort();

        _recalculateButton = new Button
        {
            Text = "Recalculate",
            AutoSize = true,
            MinimumSize = new Size(102, 34),
            Enabled = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 2, 8, 2)
        };
        _recalculateButton.Click += async (_, _) => await RecalculateCurrentBatchAsync();

        _exportButton = CreatePrimaryButton("Export Report...", Color.FromArgb(21, 128, 61));
        _exportButton.Enabled = false;
        _exportButton.Anchor = AnchorStyles.Right;
        _exportButton.Click += async (_, _) => await HandleExportAsync();

        actionFlow.Controls.Add(_importButton, 0, 0);
        actionFlow.Controls.Add(_downloadTemplateButton, 1, 0);
        actionFlow.Controls.Add(sortLabel, 3, 0);
        actionFlow.Controls.Add(_sortComboBox, 4, 0);
        actionFlow.Controls.Add(_recalculateButton, 5, 0);
        actionFlow.Controls.Add(_exportButton, 6, 0);

        actionBarStack.Controls.Add(actionFlow, 0, 0);
        actionBarStack.Controls.Add(_fileBadgeLabel, 0, 1);
        actionBar.Controls.Add(actionBarStack);

        // 2. Metrics & color legend bar
        var metricsBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Color.White,
            Padding = new Padding(14, 8, 14, 8),
            Margin = new Padding(0, 0, 0, 10)
        };
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        metricsBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        (Panel totalCard, Label totalVal) = CreateMetricItem("Total Records:", "—");
        _totalRecordsValueLabel = totalVal;

        (Panel uniqueCard, Label uniqueVal) = CreateMetricItem("Active Unique Lectors:", "—");
        _uniqueLectorsValueLabel = uniqueVal;

        (Panel statusCard, Label statusVal) = CreateMetricItem("Validation:", "Awaiting Import");
        _validationStatusValueLabel = statusVal;

        var legendFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0)
        };
        legendFlow.Controls.Add(CreateLegendSwatch("Negative Points", NegativeCellTint, NegativeTextColor));
        legendFlow.Controls.Add(CreateLegendSwatch("Lowest Total", LowestRowTint, Color.FromArgb(146, 64, 14)));
        legendFlow.Controls.Add(CreateLegendSwatch("Highest Total", HighestRowTint, HighestTextColor));

        metricsBar.Controls.Add(totalCard, 0, 0);
        metricsBar.Controls.Add(uniqueCard, 1, 0);
        metricsBar.Controls.Add(statusCard, 2, 0);
        metricsBar.Controls.Add(legendFlow, 3, 0);

        // 3. Validation warning banner (shown only when invalid rows exist)
        _validationBannerPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Visible = false,
            BackColor = Color.FromArgb(254, 226, 226),
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 0, 0, 10)
        };
        _validationBannerLabel = new Label
        {
            AutoSize = true,
            ForeColor = Color.FromArgb(153, 27, 27),
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            Text = string.Empty
        };
        _validationBannerPanel.Controls.Add(_validationBannerLabel);

        // 4. Main TabControl
        _mainTabControl = new TabControl
        {
            Dock = DockStyle.Fill,
            Padding = new Point(14, 6)
        };

        _summaryTab = new TabPage("Summary Ranking") { BackColor = Color.White, Padding = new Padding(6) };
        _detailsTab = new TabPage("Per-Slot Calculation Details") { BackColor = Color.White, Padding = new Padding(6) };
        _sourceTab = new TabPage("Imported Source Preview") { BackColor = Color.White, Padding = new Padding(6) };
        _validationTab = new TabPage("Validation Messages") { BackColor = Color.White, Padding = new Padding(6) };

        _summaryGrid = CreateBaseGrid();
        ConfigureSummaryGrid();
        _summaryTab.Controls.Add(_summaryGrid);

        _detailsGrid = CreateBaseGrid();
        ConfigureDetailsGrid();
        _detailsTab.Controls.Add(_detailsGrid);

        _sourceGrid = CreateBaseGrid();
        _sourceGrid.CellFormatting += OnSourceGridCellFormatting;
        _sourceTab.Controls.Add(_sourceGrid);

        _validationGrid = CreateBaseGrid();
        ConfigureValidationGrid();
        _validationTab.Controls.Add(_validationGrid);

        _mainTabControl.TabPages.AddRange([_summaryTab, _detailsTab, _sourceTab, _validationTab]);

        rootLayout.Controls.Add(actionBar, 0, 0);
        rootLayout.Controls.Add(metricsBar, 0, 1);
        rootLayout.Controls.Add(_validationBannerPanel, 0, 2);
        rootLayout.Controls.Add(_mainTabControl, 0, 3);

        // Bottom StatusStrip
        var statusStrip = new StatusStrip { BackColor = Color.White };
        _statusLabel = new ToolStripStatusLabel("Ready — import an .xlsx or .csv file to calculate monthly LOM points.")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _progressBar = new ToolStripProgressBar
        {
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 25,
            Visible = false,
            Size = new Size(160, 16)
        };
        statusStrip.Items.Add(_statusLabel);
        statusStrip.Items.Add(_progressBar);

        Controls.Add(rootLayout);
        Controls.Add(statusStrip);
    }

    private static Button CreatePrimaryButton(string text, Color backColor)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(138, 36),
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
            MinimumSize = new Size(168, 36),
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
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 2, 24, 2)
        };

        var capLbl = new Label
        {
            Text = caption,
            AutoSize = true,
            ForeColor = Color.FromArgb(107, 114, 128),
            Margin = new Padding(0, 2, 4, 2)
        };

        var valLbl = new Label
        {
            Text = initialValue,
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold),
            ForeColor = Color.FromArgb(17, 24, 39),
            Margin = new Padding(0, 1, 0, 1)
        };

        panel.Controls.Add(capLbl);
        panel.Controls.Add(valLbl);
        return (panel, valLbl);
    }

    private static Label CreateLegendSwatch(string text, Color backColor, Color foreColor) => new()
    {
        Text = text,
        AutoSize = true,
        BackColor = backColor,
        ForeColor = foreColor,
        Padding = new Padding(8, 3, 8, 3),
        Margin = new Padding(6, 2, 0, 2),
        Font = new Font("Segoe UI Semibold", 8.25f, FontStyle.Bold)
    };

    private static DataGridView CreateBaseGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            GridColor = Color.FromArgb(229, 231, 235),
            EnableHeadersVisualStyles = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };

        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(243, 244, 246);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(31, 41, 55);
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.25f, FontStyle.Bold);
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(243, 244, 246);
        grid.ColumnHeadersHeight = 36;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;

        grid.DefaultCellStyle.Font = new Font("Segoe UI", 9.25f, FontStyle.Regular);
        grid.DefaultCellStyle.ForeColor = Color.FromArgb(31, 41, 55);
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(219, 234, 254);
        grid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(17, 24, 39);
        grid.RowTemplate.Height = 30;

        return grid;
    }

    private void ConfigureSummaryGrid()
    {
        _summaryGrid.Columns.Add(CreateGridColumn("Rank", "Rank", 65, DataGridViewContentAlignment.MiddleCenter));
        _summaryGrid.Columns.Add(CreateGridColumn("Lector", "Lector", 180, DataGridViewContentAlignment.MiddleLeft));
        _summaryGrid.Columns.Add(CreateGridColumn("PresentPoints", "Present Points", 110, DataGridViewContentAlignment.MiddleRight));
        _summaryGrid.Columns.Add(CreateGridColumn("SwapPoints", "Swap Points", 100, DataGridViewContentAlignment.MiddleRight));
        _summaryGrid.Columns.Add(CreateGridColumn("SubstitutePoints", "Substitute Points", 120, DataGridViewContentAlignment.MiddleRight));
        _summaryGrid.Columns.Add(CreateGridColumn("EmptyPenalty", "Empty Penalty", 110, DataGridViewContentAlignment.MiddleRight));
        _summaryGrid.Columns.Add(CreateGridColumn("CoverageBonus", "Coverage Bonus", 115, DataGridViewContentAlignment.MiddleRight));
        _summaryGrid.Columns.Add(CreateGridColumn("TotalPoints", "Total Points", 110, DataGridViewContentAlignment.MiddleRight));

        _summaryGrid.ColumnHeaderMouseClick += (_, e) =>
        {
            string colName = _summaryGrid.Columns[e.ColumnIndex].Name;
            if (colName == "Lector")
            {
                _sortComboBox.SelectedIndex = 2;
            }
            else if (colName == "TotalPoints")
            {
                _sortComboBox.SelectedIndex = _sortComboBox.SelectedIndex == 0 ? 1 : 0;
            }
        };

        _summaryGrid.CellFormatting += OnSummaryGridCellFormatting;
    }

    private void ConfigureDetailsGrid()
    {
        _detailsGrid.Columns.Add(CreateGridColumn("Row", "Row", 58, DataGridViewContentAlignment.MiddleCenter));
        _detailsGrid.Columns.Add(CreateGridColumn("Day", "Day", 85, DataGridViewContentAlignment.MiddleLeft));
        _detailsGrid.Columns.Add(CreateGridColumn("Date", "Date", 95, DataGridViewContentAlignment.MiddleCenter));
        _detailsGrid.Columns.Add(CreateGridColumn("Time", "Time", 70, DataGridViewContentAlignment.MiddleCenter));
        _detailsGrid.Columns.Add(CreateGridColumn("AssignedLector", "Assigned Lector", 145, DataGridViewContentAlignment.MiddleLeft));
        _detailsGrid.Columns.Add(CreateGridColumn("Outcome", "Outcome / Rule Applied", 215, DataGridViewContentAlignment.MiddleLeft));
        _detailsGrid.Columns.Add(CreateGridColumn("AssignedPoints", "Assigned Points", 105, DataGridViewContentAlignment.MiddleRight));
        _detailsGrid.Columns.Add(CreateGridColumn("SecondaryLector", "Secondary Lector", 140, DataGridViewContentAlignment.MiddleLeft));
        _detailsGrid.Columns.Add(CreateGridColumn("SecondaryPoints", "Secondary Points", 110, DataGridViewContentAlignment.MiddleRight));
        _detailsGrid.Columns.Add(CreateGridColumn("Notes", "Notes", 180, DataGridViewContentAlignment.MiddleLeft));

        _detailsGrid.CellFormatting += OnDetailsGridCellFormatting;
    }

    private void ConfigureValidationGrid()
    {
        _validationGrid.Columns.Add(CreateGridColumn("Row", "Source Row", 85, DataGridViewContentAlignment.MiddleCenter));
        _validationGrid.Columns.Add(CreateGridColumn("Field", "Field", 110, DataGridViewContentAlignment.MiddleLeft));
        _validationGrid.Columns.Add(CreateGridColumn("Message", "Validation Error", 520, DataGridViewContentAlignment.MiddleLeft));

        _validationGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            if (_validationGrid.Rows[e.RowIndex].Cells[0].Value is int targetRowNum)
            {
                JumpToSourcePreviewRow(targetRowNum);
            }
        };
    }

    private static DataGridViewTextBoxColumn CreateGridColumn(
        string name,
        string headerText,
        float fillWeight,
        DataGridViewContentAlignment alignment) => new()
    {
        Name = name,
        HeaderText = headerText,
        FillWeight = fillWeight,
        SortMode = DataGridViewColumnSortMode.NotSortable,
        DefaultCellStyle = new DataGridViewCellStyle { Alignment = alignment }
    };

    private async Task HandleDownloadTemplateAsync()
    {
        if (_isBusy) return;

        using var saveDialog = new SaveFileDialog
        {
            Title = "Download LOM Excel Template",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FilterIndex = 1,
            DefaultExt = ".xlsx",
            FileName = "LOM_Attendance_Template.xlsx",
            OverwritePrompt = true,
            RestoreDirectory = true
        };

        if (saveDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string destinationPath = saveDialog.FileName;
        if (ExportPathGuard.IsSameFilePath(_currentBatch?.SourceFilePath, destinationPath))
        {
            MessageBox.Show(
                this,
                "Lector Tools never overwrites the currently loaded source file.\n\nPlease choose a different filename or folder for the Excel template.",
                "Source File Protected",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        try
        {
            SetBusy(true, $"Generating Excel template '{Path.GetFileName(destinationPath)}'...");
            await _templateGenerator.GenerateTemplateAsync(destinationPath);
            SetBusy(false, $"Saved Excel template to '{destinationPath}'.");

            MessageBox.Show(
                this,
                $"Excel template saved successfully:\n{destinationPath}\n\nOpen the file in Excel, fill in the 'Attendance' worksheet (refer to the 'Instructions' sheet for guidance), and click 'Import File (.xlsx / .csv)' when ready.",
                "Template Downloaded",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            SetBusy(false, "Template download failed.");
            MessageBox.Show(
                this,
                $"Failed to generate Excel template:\n\n{ex.Message}",
                "Template Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private async Task HandleImportAsync()
    {
        if (_isBusy) return;

        using var openDialog = new OpenFileDialog
        {
            Title = "Import Lector Attendance File",
            Filter = "Supported Attendance Files (*.xlsx;*.csv)|*.xlsx;*.csv|Excel Workbooks (*.xlsx)|*.xlsx|CSV Files (*.csv)|*.csv",
            CheckFileExists = true,
            RestoreDirectory = true
        };

        if (openDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string selectedFile = openDialog.FileName;
        string extension = Path.GetExtension(selectedFile);
        bool isExcel = string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase);
        bool isCsv = string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase);

        if (!isExcel && !isCsv)
        {
            MessageBox.Show(
                this,
                "Please select a valid .xlsx workbook or UTF-8 .csv file.",
                "Unsupported File Format",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        try
        {
            string? selectedWorksheet = null;
            if (isExcel)
            {
                SetBusy(true, $"Inspecting worksheets in '{Path.GetFileName(selectedFile)}'...");
                IReadOnlyList<string> sheets = await _excelReader.GetWorksheetNamesAsync(selectedFile);
                SetBusy(false, "Ready");

                if (sheets.Count > 1)
                {
                    using var picker = new WorksheetSelectorDialog(Path.GetFileName(selectedFile), sheets);
                    if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedWorksheetName is null)
                    {
                        _statusLabel.Text = "Import cancelled.";
                        return;
                    }

                    selectedWorksheet = picker.SelectedWorksheetName;
                }
                else if (sheets.Count == 1)
                {
                    selectedWorksheet = sheets[0];
                }
            }

            SetBusy(true, $"Importing and validating '{Path.GetFileName(selectedFile)}'...");

            SlotImportBatch batch = isExcel
                ? await _excelReader.ReadAsync(selectedFile, selectedWorksheet)
                : await _csvReader.ReadAsync(selectedFile);

            _currentBatch = batch;
            await EvaluateBatchAsync(batch);
        }
        catch (Exception ex)
        {
            SetBusy(false, "Import failed.");
            MessageBox.Show(
                this,
                $"Failed to import '{Path.GetFileName(selectedFile)}':\n\n{ex.Message}",
                "Import Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private async Task RecalculateCurrentBatchAsync()
    {
        if (_isBusy || _currentBatch is null) return;
        await EvaluateBatchAsync(_currentBatch);
    }

    private async Task EvaluateBatchAsync(SlotImportBatch batch)
    {
        SetBusy(true, $"Validating and calculating {batch.Rows.Count} attendance slot(s)...");
        try
        {
            AppSettings settings = _settingsAccessor().Clone();
            LomSortOrder selectedSort = GetSelectedSortOrder();

            LomCalculationResult result = await Task.Run(
                () => _calculator.Calculate(batch, settings, selectedSort));

            _currentResult = result;
            BindCalculationResult(batch, result);
        }
        finally
        {
            string statusMsg = _currentResult switch
            {
                null => "Ready",
                { IsValid: true } r =>
                    $"Calculated {r.TotalRecordCount} slot(s) across {r.ActiveUniqueLectorCount} active lector(s).",
                { IsValid: false } r =>
                    $"Validation blocked calculation: {r.ValidationErrors.Count} error(s) found. Double-click an error to inspect its source row."
            };
            SetBusy(false, statusMsg);
        }
    }

    private void BindCalculationResult(SlotImportBatch batch, LomCalculationResult result)
    {
        string fileName = batch.SourceFilePath is not null
            ? Path.GetFileName(batch.SourceFilePath)
            : "Imported Data";
        _fileBadgeLabel.Text = string.IsNullOrWhiteSpace(batch.WorksheetName)
            ? $"Loaded: {fileName}"
            : $"Loaded: {fileName}  [Sheet: {batch.WorksheetName}]";

        _invalidRowNumbers = result.ValidationErrors
            .Select(e => e.SourceRowNumber)
            .ToHashSet();

        PopulateSourcePreviewGrid(batch);
        PopulateValidationGrid(result.ValidationErrors);

        _recalculateButton.Enabled = true;
        _totalRecordsValueLabel.Text = batch.Rows.Count.ToString(CultureInfo.InvariantCulture);

        if (!result.IsValid)
        {
            _displayedSummaries = [];
            _summaryGrid.Rows.Clear();
            _detailsGrid.Rows.Clear();

            _uniqueLectorsValueLabel.Text = "—";
            _validationStatusValueLabel.Text = $"{result.ValidationErrors.Count} Error(s)";
            _validationStatusValueLabel.ForeColor = NegativeTextColor;

            _validationBannerLabel.Text =
                $"Calculation paused — {result.ValidationErrors.Count} validation error(s) detected in '{fileName}'. " +
                "Please resolve the listed row issues in the source file and re-import so scores are never miscalculated.";
            _validationBannerPanel.Visible = true;

            _validationTab.Text = $"Validation Messages ({result.ValidationErrors.Count})";
            _exportButton.Enabled = false;
            _mainTabControl.SelectedTab = _validationTab;
            return;
        }

        _validationBannerPanel.Visible = false;
        _validationTab.Text = "Validation Messages (0)";
        _validationStatusValueLabel.Text = "Valid (0 Errors)";
        _validationStatusValueLabel.ForeColor = HighestTextColor;
        _uniqueLectorsValueLabel.Text = result.ActiveUniqueLectorCount.ToString(CultureInfo.InvariantCulture);

        _displayedSummaries = result.Summaries;
        PopulateSummaryGrid(_displayedSummaries);
        PopulateDetailsGrid(result.Details);

        _exportButton.Enabled = true;
        _mainTabControl.SelectedTab = _summaryTab;
    }

    private void ApplySelectedSummarySort()
    {
        if (_currentResult is null || !_currentResult.IsValid)
        {
            return;
        }

        LomSortOrder sortOrder = GetSelectedSortOrder();
        _displayedSummaries = _calculator.SortSummaries(_currentResult.Summaries, sortOrder);
        PopulateSummaryGrid(_displayedSummaries);
    }

    private void PopulateSummaryGrid(IReadOnlyList<LectorSummaryRow> summaries)
    {
        _summaryGrid.SuspendLayout();
        try
        {
            _summaryGrid.Rows.Clear();
            foreach (LectorSummaryRow row in summaries)
            {
                int idx = _summaryGrid.Rows.Add(
                    row.Rank,
                    row.Lector,
                    row.PresentPoints,
                    row.SwapPoints,
                    row.SubstitutePoints,
                    row.EmptyPenalty,
                    row.CoverageBonus,
                    row.TotalPoints);
                _summaryGrid.Rows[idx].Tag = row;
            }
        }
        finally
        {
            _summaryGrid.ResumeLayout();
        }
    }

    private void PopulateDetailsGrid(IReadOnlyList<SlotCalculationDetail> details)
    {
        _detailsGrid.SuspendLayout();
        try
        {
            _detailsGrid.Rows.Clear();
            foreach (SlotCalculationDetail detail in details)
            {
                int idx = _detailsGrid.Rows.Add(
                    detail.SourceRowNumber,
                    detail.Day,
                    detail.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    detail.Time,
                    detail.AssignedLector,
                    detail.OutcomeDescription,
                    detail.AssignedPoints,
                    detail.SecondaryLector ?? string.Empty,
                    detail.SecondaryLector is not null
                        ? detail.SecondaryPoints.ToString(CultureInfo.InvariantCulture)
                        : string.Empty,
                    detail.Notes ?? string.Empty);
                _detailsGrid.Rows[idx].Tag = detail;
            }
        }
        finally
        {
            _detailsGrid.ResumeLayout();
        }
    }

    private void PopulateSourcePreviewGrid(SlotImportBatch batch)
    {
        _sourceGrid.SuspendLayout();
        try
        {
            _sourceGrid.Rows.Clear();
            _sourceGrid.Columns.Clear();

            _sourceGrid.Columns.Add(CreateGridColumn("Row", "Row", 55, DataGridViewContentAlignment.MiddleCenter));
            _sourceGrid.Columns.Add(CreateGridColumn("Day", "Day", 85, DataGridViewContentAlignment.MiddleLeft));
            _sourceGrid.Columns.Add(CreateGridColumn("Date", "Date", 95, DataGridViewContentAlignment.MiddleCenter));
            _sourceGrid.Columns.Add(CreateGridColumn("Time", "Time", 75, DataGridViewContentAlignment.MiddleCenter));
            _sourceGrid.Columns.Add(CreateGridColumn("Lector", "Lector", 140, DataGridViewContentAlignment.MiddleLeft));
            _sourceGrid.Columns.Add(CreateGridColumn("IsPresent", "Is Present", 85, DataGridViewContentAlignment.MiddleCenter));
            _sourceGrid.Columns.Add(CreateGridColumn("SwapWith", "Swap With", 120, DataGridViewContentAlignment.MiddleLeft));
            _sourceGrid.Columns.Add(CreateGridColumn("Substitute", "Substitute", 120, DataGridViewContentAlignment.MiddleLeft));
            _sourceGrid.Columns.Add(CreateGridColumn("EmptySlot", "Empty Slot", 110, DataGridViewContentAlignment.MiddleLeft));

            if (batch.HasCoveredByColumn)
            {
                _sourceGrid.Columns.Add(CreateGridColumn("CoveredBy", "Covered By", 115, DataGridViewContentAlignment.MiddleLeft));
            }

            _sourceGrid.Columns.Add(CreateGridColumn("Notes", "Notes", 180, DataGridViewContentAlignment.MiddleLeft));

            foreach (string extraHeader in batch.ExtraColumnHeaders)
            {
                _sourceGrid.Columns.Add(CreateGridColumn($"Extra_{extraHeader}", extraHeader, 115, DataGridViewContentAlignment.MiddleLeft));
            }

            foreach (RawSlotImportRow row in batch.Rows)
            {
                var values = new List<object>
                {
                    row.SourceRowNumber,
                    row.Day ?? string.Empty,
                    row.Date ?? string.Empty,
                    row.Time ?? string.Empty,
                    row.Lector ?? string.Empty,
                    row.IsPresent ?? string.Empty,
                    row.SwapWith ?? string.Empty,
                    row.Substitute ?? string.Empty,
                    row.EmptySlot ?? string.Empty
                };

                if (batch.HasCoveredByColumn)
                {
                    values.Add(row.CoveredBy ?? string.Empty);
                }

                values.Add(row.Notes ?? string.Empty);

                foreach (string extraHeader in batch.ExtraColumnHeaders)
                {
                    values.Add(row.ExtraColumns.TryGetValue(extraHeader, out string? v) ? v : string.Empty);
                }

                int idx = _sourceGrid.Rows.Add(values.ToArray());
                _sourceGrid.Rows[idx].Tag = row;
            }
        }
        finally
        {
            _sourceGrid.ResumeLayout();
        }
    }

    private void PopulateValidationGrid(IReadOnlyList<ValidationError> errors)
    {
        _validationGrid.SuspendLayout();
        try
        {
            _validationGrid.Rows.Clear();
            if (errors.Count == 0)
            {
                _validationGrid.Rows.Add("—", "All Fields", "No validation errors — all imported attendance slots are valid.");
                return;
            }

            foreach (ValidationError err in errors)
            {
                _validationGrid.Rows.Add(err.SourceRowNumber, err.FieldName, err.FormattedMessage);
            }
        }
        finally
        {
            _validationGrid.ResumeLayout();
        }
    }

    private void JumpToSourcePreviewRow(int sourceRowNumber)
    {
        _mainTabControl.SelectedTab = _sourceTab;
        foreach (DataGridViewRow gridRow in _sourceGrid.Rows)
        {
            if (gridRow.Tag is RawSlotImportRow raw && raw.SourceRowNumber == sourceRowNumber)
            {
                gridRow.Selected = true;
                _sourceGrid.FirstDisplayedScrollingRowIndex = gridRow.Index;
                break;
            }
        }
    }

    private async Task HandleExportAsync()
    {
        if (_isBusy || _currentResult is null || !_currentResult.IsValid)
        {
            return;
        }

        AppSettings settings = _settingsAccessor();
        string dateSuffix = _currentResult.NormalizedSourceRecords.Count > 0
            ? _currentResult.NormalizedSourceRecords[0].Date.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        bool preferCsv = settings.DefaultExportFormat == ExportFormatPreference.Csv;
        string defaultExt = preferCsv ? ".csv" : ".xlsx";

        using var saveDialog = new SaveFileDialog
        {
            Title = "Export LOM Report",
            Filter = "Excel Workbook — Summary, Details & Source Data (*.xlsx)|*.xlsx|CSV UTF-8 — Summary Ranking (*.csv)|*.csv|CSV UTF-8 — Per-Slot Details (*.csv)|*.csv",
            FilterIndex = preferCsv ? 2 : 1,
            DefaultExt = defaultExt,
            FileName = $"LOM_Report_{dateSuffix}{defaultExt}",
            OverwritePrompt = true,
            RestoreDirectory = true
        };

        if (saveDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string destinationPath = saveDialog.FileName;
        if (ExportPathGuard.IsSameFilePath(_currentResult.SourceFilePath, destinationPath))
        {
            MessageBox.Show(
                this,
                "Lector Tools never overwrites the currently loaded source file.\n\nPlease choose a different output filename or folder.",
                "Source File Protected",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        // Reflect current Summary sort order in the exported report
        var exportPayload = new LomCalculationResult
        {
            IsValid = _currentResult.IsValid,
            ValidationErrors = _currentResult.ValidationErrors,
            Summaries = _displayedSummaries,
            Details = _currentResult.Details,
            NormalizedSourceRecords = _currentResult.NormalizedSourceRecords,
            RawRows = _currentResult.RawRows,
            ExtraColumnHeaders = _currentResult.ExtraColumnHeaders,
            HasCoveredByColumn = _currentResult.HasCoveredByColumn,
            TotalRecordCount = _currentResult.TotalRecordCount,
            ActiveUniqueLectorCount = _currentResult.ActiveUniqueLectorCount,
            SourceFilePath = _currentResult.SourceFilePath,
            WorksheetName = _currentResult.WorksheetName
        };

        try
        {
            SetBusy(true, $"Exporting report to '{Path.GetFileName(destinationPath)}'...");

            if (saveDialog.FilterIndex == 3)
            {
                await _csvExporter.ExportDetailsAsync(exportPayload, destinationPath);
            }
            else if (saveDialog.FilterIndex == 2 ||
                     string.Equals(Path.GetExtension(destinationPath), ".csv", StringComparison.OrdinalIgnoreCase))
            {
                await _csvExporter.ExportSummaryAsync(exportPayload, destinationPath);
            }
            else
            {
                await _excelExporter.ExportAsync(exportPayload, destinationPath);
            }

            SetBusy(false, $"Exported report to '{destinationPath}'.");
            MessageBox.Show(
                this,
                $"Report exported successfully:\n{destinationPath}",
                "Export Complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            SetBusy(false, "Export failed.");
            MessageBox.Show(
                this,
                $"Failed to export report:\n\n{ex.Message}",
                "Export Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnSummaryGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _summaryGrid.Rows.Count) return;
        if (_summaryGrid.Rows[e.RowIndex].Tag is not LectorSummaryRow summary) return;

        bool highlightExtremes = _settingsAccessor().HighlightExtremeScores;
        string colName = _summaryGrid.Columns[e.ColumnIndex].Name;

        if (highlightExtremes)
        {
            if (summary.IsHighestScore && !summary.HasNegativeScore)
            {
                e.CellStyle.BackColor = HighestRowTint;
            }
            else if (summary.IsLowestScore)
            {
                e.CellStyle.BackColor = LowestRowTint;
            }
        }

        if (colName == "EmptyPenalty" && summary.EmptyPenalty < 0)
        {
            e.CellStyle.BackColor = NegativeCellTint;
            e.CellStyle.ForeColor = NegativeTextColor;
            e.CellStyle.Font = GetBoldGridFont();
        }
        else if (colName == "TotalPoints")
        {
            e.CellStyle.Font = GetBoldGridFont();
            if (summary.TotalPoints < 0)
            {
                e.CellStyle.BackColor = NegativeCellTint;
                e.CellStyle.ForeColor = NegativeTextColor;
            }
            else if (highlightExtremes && summary.IsHighestScore)
            {
                e.CellStyle.ForeColor = HighestTextColor;
            }
        }
    }

    private void OnDetailsGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _detailsGrid.Rows.Count) return;
        if (_detailsGrid.Rows[e.RowIndex].Tag is not SlotCalculationDetail detail) return;

        string colName = _detailsGrid.Columns[e.ColumnIndex].Name;

        if (detail.IsAssignedSpecialGroupIgnored && detail.SecondaryLector is null)
        {
            e.CellStyle.BackColor = IgnoredSpecialGroupTint;
            e.CellStyle.ForeColor = Color.FromArgb(107, 114, 128);
        }

        if ((colName == "AssignedPoints" && detail.AssignedPoints < 0) ||
            (colName == "SecondaryPoints" && detail.SecondaryPoints < 0))
        {
            e.CellStyle.BackColor = NegativeCellTint;
            e.CellStyle.ForeColor = NegativeTextColor;
            e.CellStyle.Font = GetBoldGridFont();
        }
    }

    private Font GetBoldGridFont() =>
        _boldGridFont ??= new Font(_summaryGrid.Font, FontStyle.Bold);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _boldGridFont?.Dispose();
            _boldGridFont = null;
        }

        base.Dispose(disposing);
    }

    private void OnSourceGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _sourceGrid.Rows.Count) return;
        if (_sourceGrid.Rows[e.RowIndex].Tag is RawSlotImportRow raw &&
            _invalidRowNumbers.Contains(raw.SourceRowNumber))
        {
            e.CellStyle.BackColor = InvalidSourceRowTint;
            e.CellStyle.ForeColor = NegativeTextColor;
        }
    }

    private LomSortOrder GetSelectedSortOrder() => _sortComboBox.SelectedIndex switch
    {
        1 => LomSortOrder.TotalPointsAscending,
        2 => LomSortOrder.LectorAlphabetical,
        _ => LomSortOrder.TotalPointsDescending
    };

    private static int GetSortComboIndex(LomSortOrder sortOrder) => sortOrder switch
    {
        LomSortOrder.TotalPointsAscending => 1,
        LomSortOrder.LectorAlphabetical => 2,
        _ => 0
    };

    private void SetBusy(bool busy, string statusMessage)
    {
        _isBusy = busy;
        _progressBar.Visible = busy;
        _statusLabel.Text = statusMessage;
        _importButton.Enabled = !busy;
        _downloadTemplateButton.Enabled = !busy;
        _sortComboBox.Enabled = !busy;
        _recalculateButton.Enabled = !busy && _currentBatch is not null;
        _exportButton.Enabled = !busy && _currentResult is { IsValid: true };
        UseWaitCursor = busy;
    }
}
