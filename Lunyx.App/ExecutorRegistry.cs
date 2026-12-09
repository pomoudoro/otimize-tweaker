namespace Lunyx.App;

public static class ExecutorRegistry
{
    public static IReadOnlyDictionary<ChangeKind, IChangeExecutor> CreateDefault() =>
        new IChangeExecutor[]
            {
                new RegistryValueExecutor(), new PowerPlanExecutor(),
                new ServiceStartupExecutor(), new ScheduledTaskExecutor(),
                new TimerResolutionExecutor(), new ProcessPriorityExecutor(),
                new ProcessSuspensionExecutor()
            }
            .ToDictionary(executor => executor.Kind);
}
