using LectorTools.Core.Calculators;
using LectorTools.Core.Validators;
using LectorTools.Infrastructure.Configuration;
using LectorTools.Infrastructure.Csv;
using LectorTools.Infrastructure.Excel;
using LectorTools.Infrastructure.Export;
using LectorTools.UI.Forms;

namespace LectorTools.UI;

internal static class Program
{
    /// <summary>
    /// The main entry point for the Lector Tools Windows desktop application.
    /// </summary>
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        var settingsService = new JsonSettingsService();
        var excelReader = new ExcelAttendanceReader();
        var csvReader = new CsvAttendanceReader();
        var validator = new LomRecordValidator();
        var calculator = new LomCalculator(validator);
        var excelExporter = new ExcelReportExporter();
        var csvExporter = new CsvReportExporter();
        var templateGenerator = new ExcelTemplateGenerator();

        using var dashboard = new DashboardForm(
            settingsService,
            excelReader,
            csvReader,
            calculator,
            excelExporter,
            csvExporter,
            templateGenerator);

        Application.Run(dashboard);
    }
}
