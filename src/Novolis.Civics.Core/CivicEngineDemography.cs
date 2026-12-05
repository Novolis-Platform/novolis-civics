namespace Novolis.Civics.Core;

internal static class CivicEngineDemography
{
    internal static void ApplyDemographyInputs(NationState nation, PeriodContext ctx)
    {
        ApplyUnemploymentObserved(nation.Demography, ctx);
        ApplyNetMigration(nation.Demography, ctx);
    }

    private static void ApplyUnemploymentObserved(DemographicState demo, PeriodContext ctx)
    {
        if (ctx.UnemploymentObserved is { } uObs)
            demo.Unemployment = Math.Clamp(uObs, 0, 1);
    }

    private static void ApplyNetMigration(DemographicState demo, PeriodContext ctx)
    {
        var netMigration = ctx.NetMigration ?? 0;
        if (demo.Population > 0)
        {
            demo.Population = Math.Max(0, demo.Population * (1.0 + demo.NaturalGrowthRate) + netMigration);
            demo.LastNetMigration = netMigration;
            return;
        }

        if (ctx.NetMigration is not null)
            demo.LastNetMigration = netMigration;
    }
}