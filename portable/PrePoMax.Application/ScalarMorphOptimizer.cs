namespace PrePoMax.Application;

public sealed record OptimizationCriterionSpec(
    string Kind,          // "von_mises_ip" | "von_mises_nodal" | "displacement_mag" | "displacement_x" | "displacement_y" | "displacement_z" | "strain_energy" | "stiffness_gain_pct" | "volume_delta"
    double TargetValue,
    string ScopeKind,     // "morph_surface" | "elset" | "nset" | "all"
    string? ScopeName = null);

public sealed record MorphEvalMetrics(
    bool Ok,
    double DeltaT,
    double MaxVmIp,
    int MaxVmIpElem,
    double MaxVmNodal,
    int MaxVmNodalNode,
    double MaxUMag,
    int MaxUNode,
    double MaxUx,
    double MaxUy,
    double MaxUz,
    double StrainEnergy,
    double MorphVolume,
    double VolumeDelta,
    double MinXsj,
    double WallSeconds,
    int NewtonIters,
    int Increments,
    int Solves,
    int Factorizations,
    int SymReuses,
    int FgmresHits,
    int FgmresIters,
    string? FrdFileName = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    double[]? DeltaTVec = null);

public sealed record ScalarMorphOptimizationResult(
    bool Feasible,
    bool AlreadySatisfiedAtBaseline,
    double OptimalDeltaT,
    int BestIterationIndex,
    string StatusReason,
    MorphEvalMetrics[] History);

/// <summary>
/// 1D safeguarded secant / Brent-style root finder minimizing uniform scalar thickness Δt >= 0
/// subject to all active engineering criteria g(Δt) <= 0.
/// </summary>
public static class ScalarMorphOptimizer
{
    public static double[] EvaluateConstraintMargins(
        OptimizationCriterionSpec[] criteria,
        MorphEvalMetrics baseline,
        MorphEvalMetrics current)
    {
        var margins = new double[criteria.Length];
        for (int i = 0; i < criteria.Length; i++)
        {
            var c = criteria[i];
            string kind = c.Kind.Trim().ToLowerInvariant();
            double value;
            double target = c.TargetValue;
            switch (kind)
            {
                case "von_mises_ip": value = current.MaxVmIp; break;
                case "von_mises_nodal": value = current.MaxVmNodal; break;
                case "displacement_mag": value = current.MaxUMag; break;
                case "displacement_x": value = current.MaxUx; break;
                case "displacement_y": value = current.MaxUy; break;
                case "displacement_z": value = current.MaxUz; break;
                case "strain_energy": value = current.StrainEnergy; break;
                case "stiffness_gain_pct":
                    value = current.StrainEnergy;
                    target = baseline.StrainEnergy / (1.0 + Math.Max(0.0, c.TargetValue) / 100.0);
                    break;
                case "volume_delta": value = current.VolumeDelta; break;
                default:
                    throw new ArgumentException($"Unsupported optimization criterion '{c.Kind}'.");
            }
            double denom = Math.Max(Math.Abs(target), 1e-12);
            margins[i] = (value - target) / denom;
        }
        return margins;
    }

    public static double EvaluateConstraintMargin(
        OptimizationCriterionSpec[] criteria,
        MorphEvalMetrics baseline,
        MorphEvalMetrics current,
        out Dictionary<string, double> perCriterionValues)
    {
        perCriterionValues = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        double worst = double.NegativeInfinity;

        foreach (var c in criteria)
        {
            string kind = c.Kind.Trim().ToLowerInvariant();
            double value;
            double target = c.TargetValue;

            switch (kind)
            {
                case "von_mises_ip":
                    value = current.MaxVmIp;
                    break;
                case "von_mises_nodal":
                    value = current.MaxVmNodal;
                    break;
                case "displacement_mag":
                    value = current.MaxUMag;
                    break;
                case "displacement_x":
                    value = current.MaxUx;
                    break;
                case "displacement_y":
                    value = current.MaxUy;
                    break;
                case "displacement_z":
                    value = current.MaxUz;
                    break;
                case "strain_energy":
                    value = current.StrainEnergy;
                    break;
                case "stiffness_gain_pct":
                    // Target is % reduction in compliance: W(dt) <= W(0) / (1 + gain/100)
                    value = current.StrainEnergy;
                    target = baseline.StrainEnergy / (1.0 + Math.Max(0.0, c.TargetValue) / 100.0);
                    break;
                case "volume_delta":
                    value = current.VolumeDelta;
                    break;
                default:
                    throw new ArgumentException($"Unsupported optimization criterion '{c.Kind}'.");
            }

            perCriterionValues[kind] = value;
            double denom = Math.Max(Math.Abs(target), 1e-12);
            double margin = (value - target) / denom;
            if (margin > worst) worst = margin;
        }

        return double.IsNegativeInfinity(worst) ? 0.0 : worst;
    }

    public static ScalarMorphOptimizationResult Optimize(
        OptimizationCriterionSpec[] criteria,
        MorphEvalMetrics baseline,
        double maxDeltaT,
        Func<double, int, MorphEvalMetrics> evaluate,
        double thicknessTol = 1e-3,
        double marginTol = 5e-3,
        int maxEvaluations = 12,
        double minDeltaT = 0.0)
    {
        if (criteria == null || criteria.Length == 0)
            throw new ArgumentException("Enable at least one optimization criterion.");
        if (!double.IsFinite(minDeltaT) || minDeltaT > 0.0)
            throw new ArgumentException("Minimum thickness Δt_min must be <= 0.");
        if (!double.IsFinite(maxDeltaT) || maxDeltaT < 0.0)
            throw new ArgumentException("Maximum thickness Δt_max must be >= 0.");
        if (maxDeltaT - minDeltaT <= 1e-12)
            throw new ArgumentException("Specify a non-zero thickness range [Δt_min, Δt_max].");

        var history = new List<MorphEvalMetrics> { baseline };
        double g0 = EvaluateConstraintMargin(criteria, baseline, baseline, out _);
        if (g0 <= 0.0)
        {
            if (minDeltaT >= -1e-12)
            {
                return new ScalarMorphOptimizationResult(
                    Feasible: true,
                    AlreadySatisfiedAtBaseline: true,
                    OptimalDeltaT: 0.0,
                    BestIterationIndex: 0,
                    StatusReason: "All criteria are already satisfied at baseline (Δt = 0).",
                    History: history.ToArray());
            }
            // Two-way thinning mode: baseline is feasible and Δt_min < 0 -> minimize volume by thinning toward minDeltaT
            return OptimizeThinning(criteria, baseline, g0, minDeltaT, evaluate, history, thicknessTol, marginTol, maxEvaluations);
        }

        if (maxDeltaT <= 1e-12)
        {
            return new ScalarMorphOptimizationResult(
                Feasible: false,
                AlreadySatisfiedAtBaseline: false,
                OptimalDeltaT: 0.0,
                BestIterationIndex: 0,
                StatusReason: $"Criteria are violated at baseline (margin +{g0 * 100:0.##}%) and thickening is disabled (Δt_max = 0).",
                History: history.ToArray());
        }

        double upperLimit = maxDeltaT;
        double loT = 0.0, loG = g0;
        double? hiT = null;
        double hiG = 0.0;
        int bestFeasibleIdx = -1;
        double bestFeasibleT = double.PositiveInfinity;

        void RecordFeasible(double t, int idx)
        {
            if (t < bestFeasibleT)
            {
                bestFeasibleT = t;
                bestFeasibleIdx = idx;
            }
        }

        // Track last two valid evaluations for secant extrapolation during bracketing
        double prevT = 0.0, prevG = g0;
        double step = Math.Min(0.25 * upperLimit, Math.Max(thicknessTol * 10.0, 0.25 * upperLimit));
        double nextT = step;

        for (int iter = 1; iter <= maxEvaluations; iter++)
        {
            nextT = Math.Clamp(nextT, 0.0, upperLimit);
            // Avoid re-evaluating an already-tested point
            if (history.Any(h => h.Ok && Math.Abs(h.DeltaT - nextT) <= thicknessTol * 0.25))
            {
                if (hiT.HasValue)
                {
                    nextT = 0.5 * (loT + hiT.Value);
                    if (Math.Abs(hiT.Value - loT) <= thicknessTol) break;
                }
                else break;
            }

            var ev = evaluate(nextT, iter);
            history.Add(ev);

            if (!ev.Ok)
            {
                // Back off upper limit on negative Jacobian / continuation failure
                upperLimit = Math.Min(upperLimit, nextT);
                if (hiT.HasValue && hiT.Value > upperLimit) hiT = null;
                double span = upperLimit - loT;
                if (span <= thicknessTol) break;
                nextT = loT + 0.5 * span;
                continue;
            }

            double g = EvaluateConstraintMargin(criteria, baseline, ev, out _);
            if (g <= 0.0)
            {
                RecordFeasible(nextT, history.Count - 1);
                if (!hiT.HasValue || nextT < hiT.Value)
                {
                    hiT = nextT;
                    hiG = g;
                }
                if (Math.Abs(g) <= marginTol && (!hiT.HasValue || hiT.Value - loT <= thicknessTol * 4.0))
                    break;
            }
            else if (nextT > loT && (!hiT.HasValue || nextT < hiT.Value))
            {
                loT = nextT;
                loG = g;
            }

            if (hiT.HasValue)
            {
                // Bracketed: [loT (infeasible), hiT (feasible)] -> safeguarded secant + bisection
                if (hiT.Value - loT <= thicknessTol) break;
                double secant = hiT.Value;
                if (Math.Abs(loG - hiG) > 1e-12)
                {
                    secant = loT - loG * (hiT.Value - loT) / (hiG - loG);
                }
                double marginBand = 0.1 * (hiT.Value - loT);
                if (double.IsFinite(secant) && secant >= loT + marginBand && secant <= hiT.Value - marginBand)
                    nextT = secant;
                else
                    nextT = 0.5 * (loT + hiT.Value);
            }
            else
            {
                // Still expanding upward toward feasibility
                if (Math.Abs(nextT - upperLimit) <= thicknessTol) break;
                double secant = double.NaN;
                if (nextT > prevT && g < prevG - 1e-9)
                {
                    secant = nextT - g * (nextT - prevT) / (g - prevG);
                }
                if (double.IsFinite(secant) && secant > nextT * 1.15 && secant <= upperLimit)
                {
                    nextT = Math.Min(upperLimit, Math.Min(secant, nextT * 2.5));
                }
                else
                {
                    nextT = Math.Min(upperLimit, Math.Max(nextT * 2.0, nextT + 0.25 * upperLimit));
                }
            }

            prevT = ev.DeltaT;
            prevG = g;
        }

        if (bestFeasibleIdx >= 0)
        {
            return new ScalarMorphOptimizationResult(
                Feasible: true,
                AlreadySatisfiedAtBaseline: false,
                OptimalDeltaT: bestFeasibleT,
                BestIterationIndex: bestFeasibleIdx,
                StatusReason: $"Converged to minimum feasible thickness Δt = {bestFeasibleT:0.####} after {history.Count - 1} evaluation(s).",
                History: history.ToArray());
        }

        // Return best (lowest margin) valid point if maxDeltaT could not meet all targets
        int bestInfeasibleIdx = 0;
        double bestMargin = g0;
        for (int i = 1; i < history.Count; i++)
        {
            if (!history[i].Ok) continue;
            double m = EvaluateConstraintMargin(criteria, baseline, history[i], out _);
            if (m < bestMargin) { bestMargin = m; bestInfeasibleIdx = i; }
        }
        return new ScalarMorphOptimizationResult(
            Feasible: false,
            AlreadySatisfiedAtBaseline: false,
            OptimalDeltaT: history[bestInfeasibleIdx].DeltaT,
            BestIterationIndex: bestInfeasibleIdx,
            StatusReason: $"Criteria could not be fully satisfied within Δt ≤ {upperLimit:0.####} (best remaining margin {bestMargin * 100:0.##}% at Δt = {history[bestInfeasibleIdx].DeltaT:0.####}).",
            History: history.ToArray());
    }

    private static ScalarMorphOptimizationResult OptimizeThinning(
        OptimizationCriterionSpec[] criteria,
        MorphEvalMetrics baseline,
        double g0,
        double minDeltaT,
        Func<double, int, MorphEvalMetrics> evaluate,
        List<MorphEvalMetrics> history,
        double thicknessTol,
        double marginTol,
        int maxEvaluations)
    {
        // Search in [minDeltaT, 0.0] for the most negative feasible Δt (maximum safe mass removal)
        double lowerLimit = minDeltaT; // negative
        double hiT = 0.0, hiG = g0;    // feasible (g <= 0)
        double? loT = null;            // infeasible (g > 0)
        double loG = 0.0;
        int bestFeasibleIdx = 0;
        double bestFeasibleT = 0.0;

        double prevT = 0.0, prevG = g0;
        double nextT = 0.25 * lowerLimit;

        for (int iter = 1; iter <= maxEvaluations; iter++)
        {
            nextT = Math.Clamp(nextT, lowerLimit, 0.0);
            if (history.Any(h => h.Ok && Math.Abs(h.DeltaT - nextT) <= thicknessTol * 0.25))
            {
                if (loT.HasValue)
                {
                    nextT = 0.5 * (loT.Value + hiT);
                    if (Math.Abs(hiT - loT.Value) <= thicknessTol) break;
                }
                else break;
            }

            var ev = evaluate(nextT, iter);
            history.Add(ev);

            if (!ev.Ok)
            {
                // Back off lower limit toward 0 on negative Jacobian / divergence
                lowerLimit = Math.Max(lowerLimit, nextT);
                if (loT.HasValue && loT.Value < lowerLimit) loT = null;
                double span = hiT - lowerLimit;
                if (span <= thicknessTol) break;
                nextT = lowerLimit + 0.5 * span;
                continue;
            }

            double g = EvaluateConstraintMargin(criteria, baseline, ev, out _);
            if (g <= 0.0)
            {
                if (nextT < bestFeasibleT)
                {
                    bestFeasibleT = nextT;
                    bestFeasibleIdx = history.Count - 1;
                }
                if (nextT < hiT)
                {
                    hiT = nextT;
                    hiG = g;
                }
                if (Math.Abs(g) <= marginTol && (!loT.HasValue || hiT - loT.Value <= thicknessTol * 4.0))
                    break;
            }
            else if (!loT.HasValue || nextT > loT.Value)
            {
                loT = nextT;
                loG = g;
            }

            if (loT.HasValue)
            {
                // Bracketed: [loT (infeasible), hiT (feasible)]
                if (hiT - loT.Value <= thicknessTol) break;
                double secant = hiT;
                if (Math.Abs(loG - hiG) > 1e-12)
                {
                    secant = loT.Value - loG * (hiT - loT.Value) / (hiG - loG);
                }
                double band = 0.1 * (hiT - loT.Value);
                if (double.IsFinite(secant) && secant >= loT.Value + band && secant <= hiT - band)
                    nextT = secant;
                else
                    nextT = 0.5 * (loT.Value + hiT);
            }
            else
            {
                // Still feasible -> push further negative toward lowerLimit
                if (Math.Abs(nextT - lowerLimit) <= thicknessTol) break;
                double secant = double.NaN;
                if (nextT < prevT && g > prevG + 1e-9)
                {
                    secant = nextT - g * (nextT - prevT) / (g - prevG);
                }
                if (double.IsFinite(secant) && secant < nextT * 1.15 && secant >= lowerLimit)
                {
                    nextT = Math.Max(lowerLimit, Math.Max(secant, nextT * 2.5));
                }
                else
                {
                    nextT = Math.Max(lowerLimit, Math.Min(nextT * 2.0, nextT + 0.25 * lowerLimit));
                }
            }

            prevT = ev.DeltaT;
            prevG = g;
        }

        double savedVol = -history[bestFeasibleIdx].VolumeDelta;
        string reason = bestFeasibleIdx == 0
            ? "Baseline is already at the minimum feasible thickness (Δt = 0)."
            : $"Thinned to minimum feasible Δt = {bestFeasibleT:0.####} (removed ΔV = {savedVol:0.###}) after {history.Count - 1} evaluation(s).";

        return new ScalarMorphOptimizationResult(
            Feasible: true,
            AlreadySatisfiedAtBaseline: bestFeasibleIdx == 0,
            OptimalDeltaT: bestFeasibleT,
            BestIterationIndex: bestFeasibleIdx,
            StatusReason: reason,
            History: history.ToArray());
    }
}
