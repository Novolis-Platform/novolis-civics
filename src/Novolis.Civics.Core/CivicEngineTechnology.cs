namespace Novolis.Civics.Core;

internal static class CivicEngineTechnology
{
    internal static void ApplyTechnologyAndGdp(
        NationState nation,
        PeriodContext ctx,
        double infraSpend)
    {
        AdvanceTechnology(nation, ctx, infraSpend);
        ApplyGdpGrowth(nation, ctx);
    }

    private static void AdvanceTechnology(NationState nation, PeriodContext ctx, double infraSpend)
    {
        var civic = nation.Civic;
        var researchMult = (0.85 + civic.HumanDevelopment * 0.35) * Math.Max(1.0, ctx.ResearchMultiplier);
        nation.TechnologyProgress += (infraSpend * 0.02 + nation.Gdp * 0.00001) * nation.Stability * researchMult;
        if (nation.TechnologyProgress < 100.0 * nation.TechnologyStock)
            return;

        nation.TechnologyProgress = 0;
        nation.TechnologyStock += 0.1;
    }

    private static void ApplyGdpGrowth(NationState nation, PeriodContext ctx)
    {
        var civic = nation.Civic;
        var demo = nation.Demography;
        var growth = 0.001 * nation.Stability * nation.TechnologyStock * (0.8 + civic.HumanDevelopment * 0.4) / 12.0;
        growth -= Math.Min(0.002, ctx.ResourceShortage * 0.00005);
        growth -= civic.Corruption * 0.0003;
        if (demo.Population > 0)
            growth += 0.0004 * (demo.LastNetMigration / Math.Max(1.0, demo.Population));
        nation.Gdp *= 1.0 + growth;
    }
}