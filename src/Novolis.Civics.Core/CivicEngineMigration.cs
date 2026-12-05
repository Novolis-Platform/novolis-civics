namespace Novolis.Civics.Core;

internal static class CivicEngineMigration
{
    internal readonly record struct MigrationSignals(
        double EmigrationPressure,
        double ImmigrationAttractiveness,
        double OutMigDrag,
        double InMigStrain);

    internal static MigrationSignals ComputeMigrationSignals(
        NationState nation,
        PeriodContext ctx,
        double transferDelivery,
        double taxRate,
        double transferShare)
    {
        var civic = nation.Civic;
        var demo = nation.Demography;

        var emigrationPressure = ComputeEmigrationPressure(civic, demo, ctx, transferDelivery, taxRate, transferShare);
        var immigrationAttractiveness = ComputeImmigrationAttractiveness(civic, ctx, taxRate, transferShare);

        demo.LastEmigrationPressure = emigrationPressure;

        var (outMigDrag, inMigStrain) = ComputeMigrationDrags(demo, ctx);

        return new MigrationSignals(
            emigrationPressure,
            immigrationAttractiveness,
            outMigDrag,
            inMigStrain);
    }

    private static double ComputeEmigrationPressure(
        CivicState civic,
        DemographicState demo,
        PeriodContext ctx,
        double transferDelivery,
        double taxRate,
        double transferShare)
    {
        var transferGap = Math.Clamp(0.45 - transferShare, 0, 0.45);
        var hdGap = Math.Clamp(0.55 - civic.HumanDevelopment, 0, 0.55);
        return Clamp01(
            0.15
            + 1.1 * Math.Max(0, taxRate - 0.22)
            + 0.55 * transferGap
            + 0.35 * hdGap
            + 0.25 * civic.WarFatigue
            + 0.08 * ctx.ActiveWars
            + 0.12 * demo.Unemployment
            - 0.2 * (transferDelivery - 0.5));
    }

    private static double ComputeImmigrationAttractiveness(
        CivicState civic,
        PeriodContext ctx,
        double taxRate,
        double transferShare) =>
        Clamp01(
            0.35
            + 0.4 * civic.HumanDevelopment
            + 0.25 * (1.0 - taxRate)
            + 0.2 * transferShare
            + 0.15 * civic.Approval
            - 0.25 * civic.WarFatigue
            - 0.1 * ctx.ActiveWars);

    private static (double OutMigDrag, double InMigStrain) ComputeMigrationDrags(DemographicState demo, PeriodContext ctx)
    {
        var netMigration = ctx.NetMigration ?? 0;
        var migShare = demo.Population > 0
            ? netMigration / Math.Max(1.0, demo.Population)
            : 0;
        var outMigDrag = migShare < 0 ? -migShare : 0;
        var inMigStrain = migShare > 0 ? migShare : 0;
        return (outMigDrag, inMigStrain);
    }

    private static double Clamp01(double x) => Math.Clamp(x, 0, 1);
}