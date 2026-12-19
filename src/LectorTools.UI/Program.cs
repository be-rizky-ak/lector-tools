using LectorTools.Core.Calculators;
using LectorTools.Core.Liturgical;
using LectorTools.Core.Schedulers;
using LectorTools.Core.Validators;
using LectorTools.Infrastructure.Configuration;
using LectorTools.Infrastructure.Csv;
using LectorTools.Infrastructure.Excel;
using LectorTools.Infrastructure.Export;
using LectorTools.Infrastructure.Liturgical;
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

        var liturgicalRepository = new JsonLiturgicalReadingRepository();
        var liturgicalReadingService = new LiturgicalReadingService(liturgicalRepository);
        var schedulerValidator = new ScheduleInputValidator();
        var scheduleGenerator = new DutyScheduleGenerator(schedulerValidator, liturgicalReadingService);
        var schedulerTemplateGenerator = new ExcelSchedulerTemplateGenerator();
        var schedulerInputReader = new ExcelSchedulerInputReader();
        var scheduleExporter = new ExcelScheduleExporter();

        using var dashboard = new DashboardForm(
            settingsService,
            excelReader,
            csvReader,
            calculator,
            excelExporter,
            csvExporter,
            templateGenerator,
            schedulerTemplateGenerator,
            schedulerInputReader,
            scheduleGenerator,
            scheduleExporter);

        Application.Run(dashboard);
    }
}
