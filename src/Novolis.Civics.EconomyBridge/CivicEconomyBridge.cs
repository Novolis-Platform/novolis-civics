using System.Globalization;
using Novolis.Civics.Core;
using Novolis.Economy.Core;
using Novolis.Economy.Primitives;

namespace Novolis.Civics.EconomyBridge;

/// <summary>Adapters between Civics fiscal intent and Economy Core State policy / cash facts.</summary>
public static class CivicEconomyBridge
{
    /// <summary>
    /// Project civic tax/transfer intent into Economy <see cref="StatePolicy"/>.
    /// Firm tax / reserve / insurance / wage remain host-supplied (Economy-specific).
    /// </summary>
    public static StatePolicy ToEconomyStatePolicy(
        FiscalPolicy civic,
        Money transferPerHousehold,
        Money wagePerLaborHour,
        decimal firmTaxRate = 0m,
        decimal depositReserveRequirement = 0m,
        decimal insuranceCapitalRequirement = 0m)
    {
        ArgumentNullException.ThrowIfNull(civic);
        return new StatePolicy(
            HouseholdTaxRate: ClampTaxRate(civic.HouseholdTaxRate),
            FirmTaxRate: firmTaxRate,
            TransferPerHousehold: transferPerHousehold,
            DepositReserveRequirement: depositReserveRequirement,
            InsuranceCapitalRequirement: insuranceCapitalRequirement,
            WagePerLaborHour: wagePerLaborHour);
    }

    private static decimal ClampTaxRate(double rate)
    {
        var asDecimal = decimal.Parse(
            rate.ToString("R", CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
        return Math.Clamp(asDecimal, 0m, 0.6m);
    }

    /// <summary>Bind this nation to an Economy State legal entity.</summary>
    public static void BindEconomyState(NationState nation, LegalEntityId stateEntityId)
    {
        ArgumentNullException.ThrowIfNull(nation);
        nation.EconomyStateEntityId = stateEntityId.Value;
    }

    /// <summary>
    /// Build a civic <see cref="PeriodContext"/> that uses observed Economy delivery
    /// instead of the simplified GDP×rate tax model.
    /// </summary>
    public static PeriodContext PeriodContextFromDelivery(
        double taxCollected,
        double transfersPaid,
        PeriodContext? baseContext = null)
    {
        var b = baseContext ?? PeriodContext.Neutral;
        return new PeriodContext
        {
            ControlRatio = b.ControlRatio,
            ActiveWars = b.ActiveWars,
            ResourceShortage = b.ResourceShortage,
            OccupyingForeignLand = b.OccupyingForeignLand,
            LostHomeTerritory = b.LostHomeTerritory,
            ResearchMultiplier = b.ResearchMultiplier,
            ObservedTaxCollected = Math.Max(0, taxCollected),
            ObservedTransfersPaid = Math.Max(0, transfersPaid),
            NetMigration = b.NetMigration,
            UnemploymentObserved = b.UnemploymentObserved,
        };
    }

    /// <summary>
    /// Sum household counts across cohorts as a nation population hint
    /// (scale by <paramref name="peoplePerHousehold"/> when mapping to Geopolitics people).
    /// </summary>
    public static double PopulationHintFromCohorts(EconomyState economy, double peoplePerHousehold = 2.5)
    {
        ArgumentNullException.ThrowIfNull(economy);
        var households = economy.Cohorts.Values.Sum(c => c.HouseholdCount);
        return households * peoplePerHousehold;
    }

    /// <summary>
    /// Sync demography population from Economy cohorts (does not overwrite WorkingAgeShare).
    /// </summary>
    public static void SyncDemographyFromEconomy(
        NationState nation,
        EconomyState economy,
        double peoplePerHousehold = 2.5,
        double? unemployment = null)
    {
        ArgumentNullException.ThrowIfNull(nation);
        ArgumentNullException.ThrowIfNull(economy);
        nation.Demography.Population = PopulationHintFromCohorts(economy, peoplePerHousehold);
        if (unemployment is { } u)
            nation.Demography.Unemployment = Math.Clamp(u, 0, 1);
    }
}
