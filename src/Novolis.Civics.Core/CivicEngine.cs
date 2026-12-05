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

        CivicEngineDemography.ApplyDemographyInputs(nation, ctx);
        var fiscal = SettleFiscalPeriod(nation, ctx, taxRate, milShare, transferShare, control, g);
        var migration = CivicEngineMigration.ComputeMigrationSignals(
            nation,
            ctx,
            fiscal.TransferDelivery,
            taxRate,
            transferShare);
        ApplyCivicIndicators(nation, ctx, fiscal, migration, taxRate, milShare, control);
        CivicEngineTechnology.ApplyTechnologyAndGdp(nation, ctx, fiscal.Infra);
        CivicEngineTreasury.ApplyTreasuryStress(nation);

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
        var taxIncome = RecordPeriodTaxIncome(nation, ctx, taxRate, control, collectionCapacity, laborCapacity, civic);
        var transferLeg = ComputeTransferLeg(nation, ctx, taxIncome, transferShare, civic);
        var spendLeg = ComputeSpendLeg(nation, nation.Policy, transferLeg.AfterTransfers, milShare, g);

        return BuildFiscalPeriodFlow(
            nation,
            taxRate,
            g,
            collectionCapacity,
            laborCapacity,
            taxIncome,
            transferLeg,
            spendLeg);
    }

    private static double RecordPeriodTaxIncome(
        NationState nation,
        PeriodContext ctx,
        double taxRate,
        double control,
        double collectionCapacity,
        double laborCapacity,
        CivicState civic)
    {
        var taxIncome = ComputeTaxIncome(nation, ctx, taxRate, control, collectionCapacity, laborCapacity);
        civic.LastTaxCollected = taxIncome;
        return taxIncome;
    }

    private readonly record struct TransferLeg(
        double TransfersWanted,
        double TransfersPaid,
        double AfterTransfers);

    private static TransferLeg ComputeTransferLeg(
        NationState nation,
        PeriodContext ctx,
        double taxIncome,
        double transferShare,
        CivicState civic)
    {
        var transfersWanted = taxIncome * transferShare;
        var transfersPaid = ComputeTransfersPaid(nation, ctx, transfersWanted, taxIncome);
        civic.LastTransfersPaid = transfersPaid;
        var afterTransfers = Math.Max(0, taxIncome - transfersPaid);
        return new TransferLeg(transfersWanted, transfersPaid, afterTransfers);
    }

    private readonly record struct SpendLeg(
        double MilSpend,
        CivilianAllocation CivSpend,
        double ForceDemand);

    private static SpendLeg ComputeSpendLeg(
        NationState nation,
        FiscalPolicy policy,
        double afterTransfers,
        double milShare,
        GovernmentType g)
    {
        var milSpend = afterTransfers * milShare;
        var civPool = Math.Max(0, afterTransfers - milSpend);
        var civSpend = ComputeCivilianAllocation(policy, civPool, g);
        var forceDemand = ComputeForceDemand(nation, milSpend, g);
        return new SpendLeg(milSpend, civSpend, forceDemand);
    }

    private static FiscalPeriodFlow BuildFiscalPeriodFlow(
        NationState nation,
        double taxRate,
        GovernmentType g,
        double collectionCapacity,
        double laborCapacity,
        double taxIncome,
        TransferLeg transferLeg,
        SpendLeg spendLeg)
    {
        var civPool = Math.Max(0, transferLeg.AfterTransfers - spendLeg.MilSpend);
        return new FiscalPeriodFlow(
            taxIncome,
            transferLeg.TransfersWanted,
            transferLeg.TransfersPaid,
            transferLeg.AfterTransfers,
            spendLeg.MilSpend,
            civPool,
            spendLeg.CivSpend.Infra,
            spendLeg.CivSpend.PropagandaBudget,
            spendLeg.CivSpend.PropagandaEffect,
            spendLeg.ForceDemand,
            ComputeTransferDelivery(transferLeg.TransfersWanted, transferLeg.TransfersPaid),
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

    private static void ApplyCivicIndicators(
        NationState nation,
        PeriodContext ctx,
        FiscalPeriodFlow fiscal,
        CivicEngineMigration.MigrationSignals migration,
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
        CivicEngineMigration.MigrationSignals migration)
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
        CivicEngineMigration.MigrationSignals migration,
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

    private static void BlendStability(NationState nation, CivicEngineMigration.MigrationSignals migration, double control)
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
        CivicEngineMigration.MigrationSignals migration,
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
        CivicEngineMigration.MigrationSignals migration,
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

    private static double Clamp01(double x) => Math.Clamp(x, 0, 1);
    private static double Clamp01to2(double x) => Math.Clamp(x, 0, 2);
}
