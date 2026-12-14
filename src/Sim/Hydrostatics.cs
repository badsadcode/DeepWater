namespace DeepWater.Sim;

/// <summary>Fixed numbers for the hull. Defaults: a ~14,000 TEU class container ship.</summary>
public sealed record HullParticulars
{
    public double Length { get; init; } = 300;          // m, between perpendiculars
    public double Beam { get; init; } = 48;             // m
    public double Depth { get; init; } = 25;            // m, keel to main deck
    public double DesignDraft { get; init; } = 12.5;    // m: the waterline modelled at y = 0
    public double BlockCoefficient { get; init; } = 0.65;
    public double LightshipTonnes { get; init; } = 48_000;
    public double LightshipKG { get; init; } = 19.0;    // m above keel: tall hull, hatch covers, lashing gear, the house
    public double LightshipLCG { get; init; } = -8;     // m forward of midships (negative = aft: engine and house)
    public double LCB { get; init; } = -2;              // m forward of midships
    public double KM { get; init; } = 21.5;             // m above keel; varies little with draft for this hull

    // Cargo geometry, measured from the keel / midships.
    public double BayLength { get; init; } = 13.6;      // 40 ft box + lashing gap
    public double FirstBayCentre { get; init; } = 118;  // m forward of midships
    public double RowWidth { get; init; } = 2.44;
    public double HoldBottom { get; init; } = 2.0;      // m above keel: top of the double bottom
    public double HatchTop { get; init; } = 26.5;       // m above keel: on-deck tier 0 sits here
}

/// <summary>How the ship floats with its current load.</summary>
public readonly record struct FloatingCondition(
    double DisplacementTonnes,
    double MeanDraft,
    double Trim,          // m, positive = by the stern
    double KG,
    double GM,
    double RollPeriod,    // s
    double LateralWindage,     // m², above the waterline
    double FrontalWindage,     // m²
    double WindageCentre)      // m forward of midships
{
    /// <summary>Sinkage relative to the design waterline the model is built at. Positive = deeper.</summary>
    public double Sinkage(HullParticulars hull) => MeanDraft - hull.DesignDraft;
}

/// <summary>
/// Hand-calculator hydrostatics: good enough to make a top-heavy load roll slowly and lazily,
/// a heavy bow trim by the head, and a full ship sit visibly deeper. Not a class-approved loadicator.
/// </summary>
public static class Hydrostatics
{
    public static FloatingCondition Evaluate(HullParticulars hull, CargoPlan cargo, double consumablesTonnes = 8_000)
    {
        double w = hull.LightshipTonnes + consumablesTonnes;
        double mz = hull.LightshipTonnes * hull.LightshipKG + consumablesTonnes * 4.0; // tanks low in the hull
        double mx = hull.LightshipTonnes * hull.LightshipLCG + consumablesTonnes * -20.0;

        var deckHeight = new double[cargo.Bays];
        foreach (var (slot, box) in cargo.All())
        {
            double z = TierBase(hull, cargo, slot.Tier) + box.Height / 2;
            double x = BayCentre(hull, slot.Bay);
            w += box.WeightTonnes;
            mz += box.WeightTonnes * z;
            mx += box.WeightTonnes * x;
            if (slot.Tier >= cargo.HoldTiers)
                deckHeight[slot.Bay] = Math.Max(deckHeight[slot.Bay], (slot.Tier - cargo.HoldTiers + 1) * 2.896);
        }

        double kg = mz / w;
        double lcg = mx / w;
        double volume = w / (SeaFrame.WaterDensity / 1000.0);
        double draft = volume / (hull.Length * hull.Beam * hull.BlockCoefficient);
        double gm = hull.KM - kg;

        // Longitudinal stability: BM_L = I_L / ∇ with I_L ≈ 0.07·B·L³, MCT1m = Δ·GM_L / L.
        double bml = 0.07 * hull.Beam * Math.Pow(hull.Length, 3) / volume;
        double mct = w * bml / hull.Length;
        double trim = w * (hull.LCB - lcg) / mct;

        // Roll period, IMO approximation T = 2·c·B / √GM with c ≈ 0.38. Negative GM: no period, you have bigger problems.
        double period = gm > 0.05 ? 2 * 0.38 * hull.Beam / Math.Sqrt(gm) : double.PositiveInfinity;

        // Windage: hull freeboard plus on-deck container stacks plus the accommodation block.
        double freeboard = hull.Depth - draft;
        double lateral = hull.Length * freeboard + 22 * 18; // house: 22 m long, 18 m tall above deck
        double lateralMoment = lateral * -5;
        for (int b = 0; b < cargo.Bays; b++)
        {
            double a = deckHeight[b] * hull.BayLength;
            lateral += a;
            lateralMoment += a * BayCentre(hull, b);
        }
        double frontal = hull.Beam * (freeboard + deckHeight.DefaultIfEmpty(0).Max() + 1.5);

        return new FloatingCondition(w, draft, trim, kg, gm, period, lateral, frontal, lateralMoment / lateral);
    }

    public static double BayCentre(HullParticulars hull, int bay) => hull.FirstBayCentre - bay * hull.BayLength;

    public static double RowCentre(HullParticulars hull, CargoPlan cargo, int row) => (row - (cargo.Rows - 1) / 2.0) * hull.RowWidth;

    /// <summary>Height above keel of the bottom of a tier (high-cube boxes assumed for spacing).</summary>
    public static double TierBase(HullParticulars hull, CargoPlan cargo, int tier) =>
        tier < cargo.HoldTiers
            ? hull.HoldBottom + tier * 2.896
            : hull.HatchTop + (tier - cargo.HoldTiers) * 2.896;
}
