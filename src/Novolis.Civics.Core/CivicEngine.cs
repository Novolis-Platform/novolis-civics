namespace Novolis.Civics.Core;

/// <summary>
/// Pure civic / fiscal period settlement over <see cref="NationState"/>.
/// No AI, no UI, no territory mutation, no force-domain unit stocks.
/// </summary>
public static class CivicEngine
{
    /// <summary>
    /// Unused for absolute tax base (GDP remains anchor). Kept for host calibration docs /
    /// implied labor ratios in demography-coupling notes.
    /// </summary>
    public const double ReferenceGdpPerCapita = 40.0;

    /// <summary>Apply one period of fiscal + civic dynamics.</summary>
    public static PeriodOutcome ApplyPeriod(NationState nation, PeriodContext ctx)
    {
        ArgumentNullException.ThrowIfNull(nation);
        ArgumentNullException.ThrowIfNull(ctx);

        var policy = nation.Policy;
        var demo = nation.Demography;
        var g = nation.Government;

        var taxRate = Math.Clamp(policy.HouseholdTaxRate, 0, 0.6);
        var milShare = Math.Clamp(policy.MilitaryShare, 0, 0.7);
        var transferShare = Math.Clamp(policy.TransferShare, 0, 0.8);
        var control = Math.Clamp(ctx.ControlRatio, 0.25, 1.25);

        ApplyDemographyInputs(nation, ctx);
        var fiscal = SettleFiscalPeriod(nation, ctx, taxRate, milShare, transferShare, control, g);
        var migration = ComputeMigrationSignals(nation, ctx, fiscal, taxRate, transferShare);
        ApplyCivicIndicators(nation, ctx, fiscal, migration, taxRate, milShare, control);
        ApplyTechnologyAndGdp(nation, ctx, fiscal);
        ApplyTreasuryStress(nation);

        var laborHint = demo.Population > 0
            ? demo.Population * Math.Clamp(demo.WorkingAgeShare, 0.1, 1.0) * (1.0 - demo.Unemployment)
            : 0;

        return new PeriodOutcome
        {
            TaxCollected = fiscal.TaxIncome,
            TransfersPaid = fiscal.TransfersPaid,
            InfrastructureOutlay = fiscal.Infra,
            PropagandaOutlay = fiscal.PropagandaBudget,
            MilitaryOutlay = fiscal.MilSpend,
            ForceCapabilityDemand = fiscal.ForceDemand,
            EmigrationPressure = migration.EmigrationPressure,
            ImmigrationAttractiveness = migration.ImmigrationAttractiveness,
            LaborForceDemandHint = laborHint,
        };
    }


        private readonly record struct FiscalPeriodFlow(
        double TaxIncome,
        double TransfersWanted,
        double TransfersPaid,
        double AfterTransfers,
        double MilSpend,
        double CivPool,
        double Infra,
        double PropagandaBudget,
        double PropagandaEffect,
        double ForceDemand,
        double TransferDelivery,
        double TaxPressure,
        double Gdp,
        double CollectionCapacity,
        double LaborCapacity);

    private static FiscalPeriodFlow SettleFiscalPeriod(
        NationState nation,
        PeriodContext ctx,
        double taxRate,
        double milShare,
        double transferShare,
        double control,
        GovernmentType g)
    {
        var flow = ComputeFiscalPeriodFlow(nation, ctx, taxRate, milShare, transferShare, control, g);
        ApplyFiscalTreasuryOutflows(nation, ctx, flow);
        return flow;
    }

    private static FiscalPeriodFlow ComputeFiscalPeriodFlow(
        NationState nation,
        PeriodContext ctx,
        double taxRate,
        double milShare,
        double transferShare,
        double control,
        GovernmentType g)
    {
        var civic = nation.Civic;
        var collectionCapacity = ComputeCollectionCapacity(civic);
        var laborCapacity = ComputeLaborCapacity(nation.Demography);
        var taxIncome = ComputeTaxIncome(nation, ctx, taxRate, control, collectionCapacity, laborCapacity);
        civic.LastTaxCollected = taxIncome;

        var transfersWanted = taxIncome * transferShare;
        var transfersPaid = ComputeTransfersPaid(nation, ctx, transfersWanted, taxIncome);
        civic.LastTransfersPaid = transfersPaid;

        var afterTransfers = Math.Max(0, taxIncome - transfersPaid);
        var milSpend = afterTransfers * milShare;
        var civPool = Math.Max(0, afterTransfers - milSpend);
        var civSpend = ComputeCivilianAllocation(nation.Policy, civPool, g);
        var forceDemand = ComputeForceDemand(nation, milSpend, g);

        return new FiscalPeriodFlow(
            taxIncome,
            transfersWanted,
            transfersPaid,
            afterTransfers,
            milSpend,
            civPool,
            civSpend.Infra,
            civSpend.PropagandaBudget,
            civSpend.PropagandaEffect,
            forceDemand,
            ComputeTransferDelivery(transfersWanted, transfersPaid),
            taxRate * GovernmentRules.TaxApprovalSensitivity(g),
            Math.Max(1, nation.Gdp),
            collectionCapacity,
            laborCapacity);
    }

    private static double ComputeCollectionCapacity(CivicState civic) =>
        Math.Clamp(
            0.55 + civic.HumanDevelopment * 0.35 - civic.Corruption * 0.25 - civic.WarFatigue * 0.15,
            0.35,
            1.15);

    private static double ComputeTransfersPaid(
        NationState nation,
        PeriodContext ctx,
        double transfersWanted,
        double taxIncome) =>
        ctx.ObservedTransfersPaid ??
        Math.Min(transfersWanted, Math.Max(0, nation.Treasury + taxIncome));

    private readonly record struct CivilianAllocation(
        double Infra,
        double PropagandaBudget,
        double PropagandaEffect);

    private static CivilianAllocation ComputeCivilianAllocation(
        FiscalPolicy policy,
        double afterTransfers,
        GovernmentType g)
    {
        var infraShare = Math.Clamp(policy.InfrastructureShare, 0, 1);
        var propShare = Math.Clamp(policy.PropagandaShare, 0, 1);
        var shareSum = Math.Max(0.01, infraShare + propShare);
        var infra = afterTransfers * (infraShare / shareSum);
        var propagandaBudget = afterTransfers * (propShare / shareSum);
        return new CivilianAllocation(
            infra,
            propagandaBudget,
            propagandaBudget * GovernmentRules.PropagandaEffectiveness(g));
    }

    private static double ComputeForceDemand(NationState nation, double milSpend, GovernmentType g)
    {
        var upkeepFactor = GovernmentRules.MilitaryUpkeepFactor(g);
        return milSpend * 0.65 / 100.0 * (1.0 + nation.TechnologyStock * 0.05) / upkeepFactor;
    }

    private static double ComputeTransferDelivery(double transfersWanted, double transfersPaid) =>
        transfersWanted <= 0 ? 0.5 : transfersPaid / Math.Max(1e-9, transfersWanted);

    private static void ApplyFiscalTreasuryOutflows(
        NationState nation,
        PeriodContext ctx,
        FiscalPeriodFlow flow)
    {
        ApplyObservedTreasuryTaxAndTransfers(nation, ctx, flow.TaxIncome, flow.TransfersPaid);
        if (ctx.ObservedTaxCollected is null)
        {
            nation.Treasury -= flow.Infra + flow.PropagandaBudget;
            var upkeepFactor = GovernmentRules.MilitaryUpkeepFactor(nation.Government);
            nation.Treasury -= flow.MilSpend * 0.35 * upkeepFactor;
            var leak = Math.Min(
                Math.Max(0, nation.Treasury) * 0.02,
                flow.TaxIncome * nation.Civic.Corruption * 0.15);
            nation.Treasury -= leak;
        }
    }

    private static double ComputeLaborCapacity(DemographicState demo)
    {
        if (demo.Population <= 0)
            return 1.0;

        var laborCapacity = 0.75
            + 0.35 * Math.Clamp(demo.WorkingAgeShare, 0.1, 1.0) * (1.0 - demo.Unemployment);
        return Math.Clamp(laborCapacity, 0.55, 1.25);
    }

    private static double ComputeTaxIncome(
        NationState nation,
        PeriodContext ctx,
        double taxRate,
        double control,
        double collectionCapacity,
        double laborCapacity)
    {
        if (ctx.ObservedTaxCollected is { } observed)
            return observed;

        return nation.Gdp * taxRate / 12.0 * control * collectionCapacity * laborCapacity;
    }

    private static void ApplyObservedTreasuryTaxAndTransfers(
        NationState nation,
        PeriodContext ctx,
        double taxIncome,
        double transfersPaid)
    {
        if (ctx.ObservedTaxCollected is null)
            nation.Treasury += taxIncome;

        if (ctx.ObservedTransfersPaid is null)
            nation.Treasury -= transfersPaid;
    }

        private readonly record struct MigrationSignals(
        double EmigrationPressure,
        double ImmigrationAttractiveness,
        double OutMigDrag,
        double InMigStrain);

    private static void ApplyDemographyInputs(NationState nation, PeriodContext ctx)
    {
        var demo = nation.Demography;
        if (ctx.UnemploymentObserved is { } uObs)
            demo.Unemployment = Math.Clamp(uObs, 0, 1);

        var netMigration = ctx.NetMigration ?? 0;
        if (demo.Population > 0)
        {
            demo.Population = Math.Max(0, demo.Population * (1.0 + demo.NaturalGrowthRate) + netMigration);
            demo.LastNetMigration = netMigration;
        }
        else if (ctx.NetMigration is not null)
        {
            demo.LastNetMigration = netMigration;
        }
    }

    private static MigrationSignals ComputeMigrationSignals(
        NationState nation,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal,
        double taxRate,
        double transferShare)
    {
        var civic = nation.Civic;
        var demo = nation.Demography;

        var transferGap = Math.Clamp(0.45 - transferShare, 0, 0.45);
        var hdGap = Math.Clamp(0.55 - civic.HumanDevelopment, 0, 0.55);
        var emigrationPressure = Clamp01(
            0.15
            + 1.1 * Math.Max(0, taxRate - 0.22)
            + 0.55 * transferGap
            + 0.35 * hdGap
            + 0.25 * civic.WarFatigue
            + 0.08 * ctx.ActiveWars
            + 0.12 * demo.Unemployment
            - 0.2 * (fiscal.TransferDelivery - 0.5));

        var immigrationAttractiveness = Clamp01(
            0.35
            + 0.4 * civic.HumanDevelopment
            + 0.25 * (1.0 - taxRate)
            + 0.2 * transferShare
            + 0.15 * civic.Approval
            - 0.25 * civic.WarFatigue
            - 0.1 * ctx.ActiveWars);

        demo.LastEmigrationPressure = emigrationPressure;

        var netMigration = ctx.NetMigration ?? 0;
        var migShare = demo.Population > 0
            ? netMigration / Math.Max(1.0, demo.Population)
            : 0;
        var outMigDrag = migShare < 0 ? -migShare : 0;
        var inMigStrain = migShare > 0 ? migShare : 0;

        return new MigrationSignals(
            emigrationPressure,
            immigrationAttractiveness,
            outMigDrag,
            inMigStrain);
    }

    private static void ApplyCivicIndicators(
        NationState nation,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal,
        MigrationSignals migration,
        double taxRate,
        double milShare,
        double control)
    {
        ApplyHumanDevelopment(nation.Civic, ctx, fiscal, migration);
        ApplyWarFatigue(nation.Civic, ctx);
        ApplyLegitimacyAndApproval(nation.Civic, nation.Demography, ctx, fiscal, migration, taxRate, control);
        ApplyCorruptionDrift(nation.Civic, ctx, fiscal, milShare);
        BlendStability(nation, migration, control);
    }

    private static void ApplyHumanDevelopment(
        CivicState civic,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal,
        MigrationSignals migration)
    {
        civic.HumanDevelopment = Clamp01to2(
            civic.HumanDevelopment
            + fiscal.Infra / fiscal.Gdp * 2.0
            + fiscal.TransfersPaid / fiscal.Gdp * 0.4
            - civic.Corruption * 0.002
            - Math.Min(0.01, ctx.ResourceShortage * 0.00008)
            - migration.InMigStrain * 0.15);
    }

    private static void ApplyWarFatigue(CivicState civic, PeriodContext ctx) =>
        civic.WarFatigue = ctx.ActiveWars > 0
            ? Math.Min(1, civic.WarFatigue + 0.03 * ctx.ActiveWars + (ctx.OccupyingForeignLand ? 0.01 : 0))
            : Math.Max(0, civic.WarFatigue - 0.025);

    private static void ApplyLegitimacyAndApproval(
        CivicState civic,
        DemographicState demo,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal,
        MigrationSignals migration,
        double taxRate,
        double control)
    {
        civic.Legitimacy = Clamp01(
            civic.Legitimacy + ComputeLegitimacyDelta(civic, ctx, fiscal, migration, control));
        civic.Approval = Clamp01(
            civic.Approval + ComputeApprovalDelta(civic, ctx, fiscal, migration, taxRate, demo));
    }

    private static void ApplyCorruptionDrift(
        CivicState civic,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal,
        double milShare) =>
        civic.Corruption = Clamp01(
            civic.Corruption
            + (milShare > 0.4 ? 0.004 : -0.001)
            + (civic.HumanDevelopment < 0.4 ? 0.003 : -0.002)
            + (ctx.OccupyingForeignLand ? 0.002 : 0)
            - fiscal.PropagandaEffect / fiscal.Gdp * 0.3);

    private static void BlendStability(NationState nation, MigrationSignals migration, double control)
    {
        var civic = nation.Civic;
        var targetStability = civic.Legitimacy * 0.45 + civic.Approval * 0.40 + (1.0 - civic.WarFatigue) * 0.15;
        targetStability *= 0.7 + 0.3 * control;
        targetStability *= 1.0 - 0.15 * migration.OutMigDrag;
        nation.Stability = Clamp01(nation.Stability * 0.7 + targetStability * 0.3);
    }

    private static double ComputeLegitimacyDelta(
        CivicState civic,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal,
        MigrationSignals migration,
        double control) =>
        0.02 * (fiscal.TransferDelivery - 0.5)
        + 0.015 * (civic.Approval - 0.5)
        - 0.04 * civic.Corruption
        - 0.03 * civic.WarFatigue
        - (ctx.LostHomeTerritory ? 0.04 : 0)
        - (ctx.OccupyingForeignLand ? 0.01 : 0)
        + fiscal.PropagandaEffect / fiscal.Gdp * 0.8
        + (control < 0.7 ? -0.025 : 0.005)
        - migration.OutMigDrag * 0.35
        - migration.InMigStrain * 0.08;

    private static double ComputeApprovalDelta(
        CivicState civic,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal,
        MigrationSignals migration,
        double taxRate,
        DemographicState demo) =>
        -0.05 * (fiscal.TaxPressure - 0.22)
        + 0.03 * (fiscal.TransferDelivery - 0.4)
        + 0.02 * (civic.Legitimacy - 0.5)
        + fiscal.PropagandaEffect / fiscal.Gdp * 1.2
        - Math.Min(0.05, ctx.ResourceShortage * 0.0004)
        - 0.04 * civic.WarFatigue
        - 0.04 * Math.Max(0, taxRate - 0.28)
        - migration.OutMigDrag * 0.25
        - 0.03 * demo.Unemployment;

    private static void ApplyTechnologyAndGdp(
        NationState nation,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal)
    {
        var civic = nation.Civic;
        var demo = nation.Demography;

        var researchMult = (0.85 + civic.HumanDevelopment * 0.35) * Math.Max(1.0, ctx.ResearchMultiplier);
        nation.TechnologyProgress += (fiscal.Infra * 0.02 + nation.Gdp * 0.00001) * nation.Stability * researchMult;
        if (nation.TechnologyProgress >= 100.0 * nation.TechnologyStock)
        {
            nation.TechnologyProgress = 0;
            nation.TechnologyStock += 0.1;
        }

        var growth = 0.001 * nation.Stability * nation.TechnologyStock * (0.8 + civic.HumanDevelopment * 0.4) / 12.0;
        growth -= Math.Min(0.002, ctx.ResourceShortage * 0.00005);
        growth -= civic.Corruption * 0.0003;
        if (demo.Population > 0)
            growth += 0.0004 * (demo.LastNetMigration / Math.Max(1.0, demo.Population));
        nation.Gdp *= 1.0 + growth;
    }

    private static void ApplyTreasuryStress(NationState nation)
    {
        if (nation.Treasury >= 0)
            return;

        var civic = nation.Civic;
        nation.Stability = Math.Max(0.05, nation.Stability - 0.04);
        civic.Legitimacy = Math.Max(0.05, civic.Legitimacy - 0.03);
        civic.Approval = Math.Max(0.05, civic.Approval - 0.02);
        nation.Treasury *= 0.95;
    }

    private static double Clamp01(double x) => Math.Clamp(x, 0, 1);
    private static double Clamp01to2(double x) => Math.Clamp(x, 0, 2);
}
