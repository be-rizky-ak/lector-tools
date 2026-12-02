using System.ComponentModel;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;

namespace LectorTools.UI.Forms;

/// <summary>
/// Settings dialog backed by local System.Text.Json configuration.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly ISettingsService _settingsService;
    private readonly TextBox _specialGroupsTextBox;
    private readonly CheckBox _ignoreSpecialGroupsCheckBox;
    private readonly ComboBox _defaultSortComboBox;
    private readonly ComboBox _defaultExportComboBox;
    private readonly CheckBox _highlightScoresCheckBox;
    private readonly Button _saveButton;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AppSettings UpdatedSettings { get; private set; }

    public SettingsForm(ISettingsService settingsService, AppSettings currentSettings)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        UpdatedSettings = (currentSettings ?? new AppSettings()).Clone();

        Text = "Settings — Lector Tools";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        BackColor = Color.White;
        ClientSize = new Size(560, 440);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 1,
            RowCount = 4
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Group 1: Special Group Labels
        var groupSpecial = new GroupBox
        {
            Text = "Special Group Labels",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(12, 10, 12, 12),
            Margin = new Padding(0, 0, 0, 14)
        };

        var specialLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 3
        };
        specialLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        specialLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var labelsHint = new Label
        {
            Text = "Comma-separated labels representing liturgy groups rather than individual lectors:",
            AutoSize = true,
            ForeColor = Color.FromArgb(75, 85, 99),
            Margin = new Padding(0, 4, 0, 6)
        };
        specialLayout.SetColumnSpan(labelsHint, 2);

        _specialGroupsTextBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Text = string.Join(", ", UpdatedSettings.SpecialGroupLabels),
            Margin = new Padding(0, 0, 8, 8)
        };

        _ignoreSpecialGroupsCheckBox = new CheckBox
        {
            Text = "Ignore special group labels as individual lector identities in Summary rankings",
            AutoSize = true,
            Checked = UpdatedSettings.IgnoreSpecialGroupLabels,
            Margin = new Padding(0, 2, 0, 0)
        };
        specialLayout.SetColumnSpan(_ignoreSpecialGroupsCheckBox, 2);

        var resetDefaultsBtn = new Button
        {
            Text = "Defaults",
            AutoSize = true,
            MinimumSize = new Size(84, 28),
            Margin = new Padding(0, 0, 0, 8)
        };
        resetDefaultsBtn.Click += (_, _) =>
        {
            _specialGroupsTextBox.Text = string.Join(", ", AppSettings.DefaultSpecialGroupLabels);
            _ignoreSpecialGroupsCheckBox.Checked = true;
        };

        specialLayout.Controls.Add(labelsHint, 0, 0);
        specialLayout.Controls.Add(_specialGroupsTextBox, 0, 1);
        specialLayout.Controls.Add(resetDefaultsBtn, 1, 1);
        specialLayout.Controls.Add(_ignoreSpecialGroupsCheckBox, 0, 2);
        groupSpecial.Controls.Add(specialLayout);

        // Group 2: Calculation & Export Preferences
        var groupPrefs = new GroupBox
        {
            Text = "Display & Export Preferences",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(12, 10, 12, 12),
            Margin = new Padding(0, 0, 0, 14)
        };

        var prefsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 3
        };
        prefsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));
        prefsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));

        var sortLabel = new Label
        {
            Text = "Default Summary Sort:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 8, 10)
        };

        _defaultSortComboBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 2, 0, 10)
        };
        _defaultSortComboBox.Items.AddRange(
        [
            "Total Points (High to Low)",
            "Total Points (Low to High)",
            "Lector Name (A to Z)"
        ]);
        _defaultSortComboBox.SelectedIndex = UpdatedSettings.DefaultSortOrder switch
        {
            LomSortOrder.TotalPointsAscending => 1,
            LomSortOrder.LectorAlphabetical => 2,
            _ => 0
        };

        var exportLabel = new Label
        {
            Text = "Default Export Format:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 8, 10)
        };

        _defaultExportComboBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 2, 0, 10)
        };
        _defaultExportComboBox.Items.AddRange(
        [
            "Excel Workbook (.xlsx)",
            "CSV UTF-8 (.csv)"
        ]);
        _defaultExportComboBox.SelectedIndex =
            UpdatedSettings.DefaultExportFormat == ExportFormatPreference.Csv ? 1 : 0;

        _highlightScoresCheckBox = new CheckBox
        {
            Text = "Highlight highest and lowest total scores in Summary view",
            AutoSize = true,
            Checked = UpdatedSettings.HighlightExtremeScores,
            Margin = new Padding(0, 4, 0, 0)
        };
        prefsLayout.SetColumnSpan(_highlightScoresCheckBox, 2);

        prefsLayout.Controls.Add(sortLabel, 0, 0);
        prefsLayout.Controls.Add(_defaultSortComboBox, 1, 0);
        prefsLayout.Controls.Add(exportLabel, 0, 1);
        prefsLayout.Controls.Add(_defaultExportComboBox, 1, 1);
        prefsLayout.Controls.Add(_highlightScoresCheckBox, 0, 2);
        groupPrefs.Controls.Add(prefsLayout);

        // Config file path note
        var pathInfoLabel = new Label
        {
            Text = $"Configuration file:\n{_settingsService.SettingsFilePath}",
            AutoSize = true,
            ForeColor = Color.FromArgb(107, 114, 128),
            Font = new Font("Segoe UI", 8.25f, FontStyle.Regular),
            Dock = DockStyle.Top
        };

        // Footer buttons
        var footerPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 12, 0, 0)
        };

        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            MinimumSize = new Size(92, 34)
        };

        _saveButton = new Button
        {
            Text = "Save Settings",
            AutoSize = true,
            MinimumSize = new Size(120, 34),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _saveButton.FlatAppearance.BorderSize = 0;
        _saveButton.Click += async (_, _) => await SaveSettingsAsync();

        footerPanel.Controls.Add(cancelBtn);
        footerPanel.Controls.Add(_saveButton);

        root.Controls.Add(groupSpecial, 0, 0);
        root.Controls.Add(groupPrefs, 0, 1);
        root.Controls.Add(pathInfoLabel, 0, 2);
        root.Controls.Add(footerPanel, 0, 3);

        Controls.Add(root);
        AcceptButton = _saveButton;
        CancelButton = cancelBtn;
    }

    private async Task SaveSettingsAsync()
    {
        _saveButton.Enabled = false;
        try
        {
            List<string> parsedLabels = _specialGroupsTextBox.Text
                .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var updated = new AppSettings
            {
                SpecialGroupLabels = parsedLabels,
                IgnoreSpecialGroupLabels = _ignoreSpecialGroupsCheckBox.Checked,
                DefaultSortOrder = _defaultSortComboBox.SelectedIndex switch
                {
                    1 => LomSortOrder.TotalPointsAscending,
                    2 => LomSortOrder.LectorAlphabetical,
                    _ => LomSortOrder.TotalPointsDescending
                },
                DefaultExportFormat = _defaultExportComboBox.SelectedIndex == 1
                    ? ExportFormatPreference.Csv
                    : ExportFormatPreference.ExcelXlsx,
                HighlightExtremeScores = _highlightScoresCheckBox.Checked
            };

            await _settingsService.SaveAsync(updated);
            UpdatedSettings = updated;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Unable to save settings:\n{ex.Message}",
                "Save Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            if (!IsDisposed)
            {
                _saveButton.Enabled = true;
            }
        }
    }
}
