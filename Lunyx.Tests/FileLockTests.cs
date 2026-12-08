using Lunyx.App;

namespace Lunyx.Tests;

public class FileLockTests
{
    [Fact]
    public async Task Lock_is_exclusive_until_disposed()
    {
        using var data = new IsolatedDataRoot();

        using (await FileLock.AcquireAsync(TimeSpan.FromSeconds(2)))
        {
            await Assert.ThrowsAsync<IOException>(
                () => FileLock.AcquireAsync(TimeSpan.FromMilliseconds(250)));
        }

        using var again = await FileLock.AcquireAsync(TimeSpan.FromSeconds(2));
    }
}

public class PowerPlanTests
{
    [Fact]
    public async Task Active_power_plan_is_readable()
    {
        var active = await PowerPlanExecutor.ReadActiveAsync();
        Assert.NotEqual(Guid.Empty, active.Id);
    }

    [Fact]
    public async Task Apply_and_restore_with_current_plan_is_end_to_end_safe()
    {
        using var data = new IsolatedDataRoot();
        var active = await PowerPlanExecutor.ReadActiveAsync();

        // Reaplica o plano já ativo: exercita backup, verificação e restore sem mudar o estado visível.
        var tweak = new TweakDefinition("test.power", "Teste energia", "Energia", "teste",
            ChangeKind.PowerPlan, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new PowerPlanTweakPayload(active.Id.ToString()));

        var entry = await new PowerPlanExecutor().ApplyAsync(tweak, "sessao-teste");
        Assert.Equal(ChangeStatus.Verified, entry.State);

        await ChangeLedger.AddAsync(entry);
        var result = await new RestoreService().RestoreAsync(entry.Id);

        Assert.True(result.Success);
        var after = await PowerPlanExecutor.ReadActiveAsync();
        Assert.Equal(active.Id, after.Id);
    }
}
