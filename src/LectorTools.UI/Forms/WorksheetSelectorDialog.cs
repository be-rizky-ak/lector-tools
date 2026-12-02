using System.ComponentModel;

namespace LectorTools.UI.Forms;

/// <summary>
/// Prompts the user to select a worksheet when importing a multi-sheet .xlsx workbook.
/// </summary>
internal sealed class WorksheetSelectorDialog : Form
{
    private readonly ListBox _worksheetListBox;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? SelectedWorksheetName { get; private set; }

    public WorksheetSelectorDialog(string fileName, IReadOnlyList<string> worksheetNames)
    {
        ArgumentNullException.ThrowIfNull(worksheetNames);

        Text = "Select Worksheet";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        BackColor = Color.White;
        ClientSize = new Size(440, 310);

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            ColumnCount = 1,
            RowCount = 3
        };
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var promptLabel = new Label
        {
            Text = $"'{fileName}' contains multiple worksheets.\nChoose the attendance worksheet to import:",
            AutoSize = true,
            ForeColor = Color.FromArgb(31, 41, 55),
            Margin = new Padding(0, 0, 0, 12)
        };

        _worksheetListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 10f, FontStyle.Regular)
        };

        foreach (string sheet in worksheetNames)
        {
            _worksheetListBox.Items.Add(sheet);
        }

        if (_worksheetListBox.Items.Count > 0)
        {
            int preferredIndex = 0;
            for (int i = 0; i < worksheetNames.Count; i++)
            {
                if (!string.Equals(worksheetNames[i], "Instructions", StringComparison.OrdinalIgnoreCase))
                {
                    preferredIndex = i;
                    break;
                }
            }

            _worksheetListBox.SelectedIndex = preferredIndex;
        }

        _worksheetListBox.DoubleClick += (_, _) => ConfirmSelection();

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 14, 0, 0)
        };

        var cancelButton = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            MinimumSize = new Size(92, 34),
            FlatStyle = FlatStyle.System
        };

        var importButton = new Button
        {
            Text = "Import Sheet",
            AutoSize = true,
            MinimumSize = new Size(110, 34),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        importButton.FlatAppearance.BorderSize = 0;
        importButton.Click += (_, _) => ConfirmSelection();

        buttonPanel.Controls.Add(cancelButton);
        buttonPanel.Controls.Add(importButton);

        rootLayout.Controls.Add(promptLabel, 0, 0);
        rootLayout.Controls.Add(_worksheetListBox, 0, 1);
        rootLayout.Controls.Add(buttonPanel, 0, 2);

        Controls.Add(rootLayout);
        AcceptButton = importButton;
        CancelButton = cancelButton;
    }

    private void ConfirmSelection()
    {
        if (_worksheetListBox.SelectedItem is string selected && !string.IsNullOrWhiteSpace(selected))
        {
            SelectedWorksheetName = selected;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
