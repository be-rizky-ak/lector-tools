using LectorTools.Core.Models;

namespace LectorTools.Core.Schedulers;

/// <summary>
/// Generates an automated liturgical duty schedule from validated lector attendance and request inputs.
/// </summary>
public interface IScheduleGenerator
{
    ScheduleGenerationResult Generate(
        ScheduleInputBatch input,
        ScheduleCycleConfig cycleConfig);
}
