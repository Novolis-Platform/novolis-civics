namespace Novolis.Civics.Core;

internal static class CivicEngineTreasury
{
    internal static void ApplyTreasuryStress(NationState nation)
    {
        if (nation.Treasury >= 0)
            return;

        ReduceStabilityForDeficit(nation);
        ReduceLegitimacyForDeficit(nation.Civic);
        ReduceApprovalForDeficit(nation.Civic);
        nation.Treasury *= 0.95;
    }

    private static void ReduceStabilityForDeficit(NationState nation) =>
        nation.Stability = Math.Max(0.05, nation.Stability - 0.04);

    private static void ReduceLegitimacyForDeficit(CivicState civic) =>
        civic.Legitimacy = Math.Max(0.05, civic.Legitimacy - 0.03);

    private static void ReduceApprovalForDeficit(CivicState civic) =>
        civic.Approval = Math.Max(0.05, civic.Approval - 0.03);
}