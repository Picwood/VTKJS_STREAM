using System.Globalization;

namespace PrePoMax.Application;

public sealed record MultiSurfaceOptimizationResult(
    bool Feasible,
    bool AlreadySatisfiedAtBaseline,
    double[] OptimalDeltaTVec,
    string[] ModeLabels,
    int BestIterationIndex,
    string StatusReason,
    MorphEvalMetrics[] History);

/// <summary>
/// Multi-surface two-way vertex-morphing optimizer minimizing total added volume ΔV(t)
/// over box bounds t_j ∈ [min_j, max_j] subject to all active engineering criteria g_i(t) <= 0.
/// Uses adaptive Trust-Region Sequential Linear Programming (SLP) with exact two-phase simplex
/// subproblem solving over cheap resident CalculiX FGMRES finite-difference sensitivity probes.
/// </summary>
public static class MultiSurfaceMorphOptimizer
{
    public static MultiSurfaceOptimizationResult Optimize(
        OptimizationCriterionSpec[] criteria,
        MorphEvalMetrics baseline,
        string[] modeLabels,
        double[] minBounds,
        double[] maxBounds,
        Func<double[], int, MorphEvalMetrics> evaluate,
        double thicknessTol = 1e-3,
        double marginTol = 5e-3,
        int maxEvaluations = 24)
        => Optimize(
            criteria,
            baseline,
            modeLabels,
            minBounds,
            maxBounds,
            (vec, idx, _) => evaluate(vec, idx),
            thicknessTol,
            marginTol,
            maxEvaluations);

    public static MultiSurfaceOptimizationResult Optimize(
        OptimizationCriterionSpec[] criteria,
        MorphEvalMetrics baseline,
        string[] modeLabels,
        double[] minBounds,
        double[] maxBounds,
        Func<double[], int, bool, MorphEvalMetrics> evaluate,
        double thicknessTol = 1e-3,
        double marginTol = 5e-3,
        int maxEvaluations = 24)
    {
        if (criteria == null || criteria.Length == 0)
            throw new ArgumentException("Enable at least one optimization criterion.");
        int m = modeLabels.Length;
        if (m < 1 || minBounds.Length != m || maxBounds.Length != m)
            throw new ArgumentException("Mode labels and bounds arrays must match in length (>= 1).");

        var baseVec = new double[m];
        var baseRecord = baseline.DeltaTVec is { Length: > 0 } ? baseline : baseline with { DeltaTVec = baseVec };
        var history = new List<MorphEvalMetrics> { baseRecord };

        // Single-mode shortcut delegates cleanly to exact 1D safeguarded secant/bisection
        if (m == 1)
        {
            var r1 = ScalarMorphOptimizer.Optimize(
                criteria,
                baseRecord,
                maxBounds[0],
                (dt, idx) =>
                {
                    var ev = evaluate([dt], idx, true);
                    return ev.DeltaTVec is { Length: > 0 } ? ev : ev with { DeltaTVec = [dt] };
                },
                thicknessTol,
                marginTol,
                maxEvaluations,
                minBounds[0]);
            return new MultiSurfaceOptimizationResult(
                Feasible: r1.Feasible,
                AlreadySatisfiedAtBaseline: r1.AlreadySatisfiedAtBaseline,
                OptimalDeltaTVec: [r1.OptimalDeltaT],
                ModeLabels: modeLabels,
                BestIterationIndex: r1.BestIterationIndex,
                StatusReason: r1.StatusReason,
                History: r1.History);
        }

        double[] gBase = ScalarMorphOptimizer.EvaluateConstraintMargins(criteria, baseRecord, baseRecord);
        double maxGBase = gBase.Max();

        // Check if baseline is already optimal (feasible and no thinning allowed on any surface)
        if (maxGBase <= 0.0 && minBounds.All(v => v >= -1e-12))
        {
            return new MultiSurfaceOptimizationResult(
                Feasible: true,
                AlreadySatisfiedAtBaseline: true,
                OptimalDeltaTVec: baseVec,
                ModeLabels: modeLabels,
                BestIterationIndex: 0,
                StatusReason: "All criteria are already satisfied at baseline (Δt = 0).",
                History: history.ToArray());
        }

        var tCur = new double[m];
        var evalCur = baseRecord;
        var gCur = gBase;
        double maxGCur = maxGBase;

        int bestFeasIdx = maxGBase <= 0.0 ? 0 : -1;
        double bestFeasVol = maxGBase <= 0.0 ? baseRecord.VolumeDelta : double.PositiveInfinity;
        int bestInfeasIdx = 0;
        double bestInfeasMargin = maxGBase;

        void ConsiderCandidate(MorphEvalMetrics ev, int idx, double[] gVec)
        {
            if (!ev.Ok) return;
            double mg = gVec.Max();
            if (mg <= 0.0)
            {
                if (bestFeasIdx < 0 || ev.VolumeDelta < bestFeasVol - 1e-9)
                {
                    bestFeasVol = ev.VolumeDelta;
                    bestFeasIdx = idx;
                }
            }
            else if (mg < bestInfeasMargin)
            {
                bestInfeasMargin = mg;
                bestInfeasIdx = idx;
            }
        }

        var span = new double[m];
        var trust = new double[m];
        for (int j = 0; j < m; j++)
        {
            span[j] = Math.Max(maxBounds[j] - minBounds[j], 1e-6);
            trust[j] = 0.40 * span[j];
        }

        int evalCount = 0;
        double volScale = Math.Max(Math.Abs(baseRecord.MorphVolume), 1.0);

        while (evalCount < maxEvaluations)
        {
            // Stop if trust region is already smaller than tolerance
            if (trust.Max() <= thicknessTol * 0.5) break;
            // Need budget for at least m probes + 1 trial step (unless only 1 eval remains)
            if (evalCount + m + 1 > maxEvaluations) break;

            // 1. Estimate constraint Jacobian J[i, j] and volume gradient vGrad[j] via tiny continuation probes
            int cCount = criteria.Length;
            var jac = new double[cCount, m];
            var vGrad = new double[m];
            bool anyProbeOk = false;

            for (int j = 0; j < m && evalCount < maxEvaluations; j++)
            {
                if (maxBounds[j] - minBounds[j] <= 1e-12)
                {
                    vGrad[j] = 1.0;
                    continue;
                }
                double hMag = Math.Clamp(0.03 * span[j], Math.Max(thicknessTol * 0.5, 1e-4), 0.25 * trust[j]);
                // Prefer positive probe if room, otherwise negative probe
                double stepJ = (tCur[j] + hMag <= maxBounds[j]) ? hMag : -Math.Min(hMag, tCur[j] - minBounds[j]);
                if (Math.Abs(stepJ) <= 1e-12) continue;

                var tProbe = (double[])tCur.Clone();
                tProbe[j] += stepJ;
                evalCount++;
                // Skip writing large .frd snapshots on throwaway finite-difference sensitivity probes
                var evP = evaluate(tProbe, evalCount, false);
                if (evP.DeltaTVec is not { Length: > 0 }) evP = evP with { DeltaTVec = tProbe };
                history.Add(evP);

                if (!evP.Ok)
                {
                    // Shrink box bound on negative Jacobian
                    if (stepJ > 0) maxBounds[j] = Math.Min(maxBounds[j], tProbe[j]);
                    else minBounds[j] = Math.Max(minBounds[j], tProbe[j]);
                    trust[j] *= 0.5;
                    continue;
                }

                anyProbeOk = true;
                double[] gP = ScalarMorphOptimizer.EvaluateConstraintMargins(criteria, baseRecord, evP);
                ConsiderCandidate(evP, history.Count - 1, gP);

                for (int i = 0; i < cCount; i++)
                    jac[i, j] = (gP[i] - gCur[i]) / stepJ;
                vGrad[j] = (evP.VolumeDelta - evalCur.VolumeDelta) / stepJ;
                if (Math.Abs(vGrad[j]) > 1e-12)
                    volScale = Math.Max(volScale, Math.Abs(vGrad[j]) * span[j]);
            }

            if (!anyProbeOk || evalCount >= maxEvaluations) break;

            // 2. Solve m-variable Trust-Region Elastic LP for optimal step Δt
            var lower = new double[m];
            var upper = new double[m];
            for (int j = 0; j < m; j++)
            {
                lower[j] = Math.Max(minBounds[j] - tCur[j], -trust[j]);
                upper[j] = Math.Min(maxBounds[j] - tCur[j], trust[j]);
            }

            double[] step = SolveTrustRegionElasticLp(gCur, jac, vGrad, lower, upper, volScale);
            double stepNorm = step.Max(Math.Abs);
            if (stepNorm <= thicknessTol * 0.5)
            {
                if (maxGCur <= marginTol) break;
                // If still infeasible and LP returned tiny step, shrink trust & try next or stop
                break;
            }

            // 3. Evaluate trial step with backtracking on negative Jacobian or poor merit
            bool accepted = false;
            double alpha = 1.0;
            for (int bt = 0; bt < 3 && evalCount < maxEvaluations; bt++)
            {
                var tTrial = new double[m];
                for (int j = 0; j < m; j++)
                    tTrial[j] = Math.Clamp(tCur[j] + alpha * step[j], minBounds[j], maxBounds[j]);

                evalCount++;
                var evT = evaluate(tTrial, evalCount, true);
                if (evT.DeltaTVec is not { Length: > 0 }) evT = evT with { DeltaTVec = tTrial };
                history.Add(evT);

                if (!evT.Ok)
                {
                    alpha *= 0.5;
                    for (int j = 0; j < m; j++) trust[j] *= 0.5;
                    continue;
                }

                double[] gT = ScalarMorphOptimizer.EvaluateConstraintMargins(criteria, baseRecord, evT);
                ConsiderCandidate(evT, history.Count - 1, gT);
                double maxGT = gT.Max();

                bool improved = false;
                if (maxGCur > 0.0)
                {
                    // Currently infeasible: accept any feasible point or strict constraint reduction
                    improved = maxGT <= 0.0 || maxGT < maxGCur - 1e-4;
                }
                else
                {
                    // Currently feasible: accept feasible point with lower volume (or tiny feasibility tolerance if volume drops notably)
                    improved = (maxGT <= 0.0 && evT.VolumeDelta < evalCur.VolumeDelta - 1e-9)
                        || (maxGT <= marginTol * 0.5 && evT.VolumeDelta < evalCur.VolumeDelta - 1e-6);
                }

                if (improved)
                {
                    tCur = tTrial;
                    evalCur = evT;
                    gCur = gT;
                    maxGCur = maxGT;
                    accepted = true;
                    // Gently expand trust region if full step accepted
                    if (bt == 0)
                    {
                        for (int j = 0; j < m; j++)
                            trust[j] = Math.Min(0.60 * span[j], trust[j] * 1.25);
                    }
                    break;
                }

                alpha *= 0.5;
            }

            if (!accepted)
            {
                for (int j = 0; j < m; j++) trust[j] *= 0.45;
            }
            else if (maxGCur <= 0.0 && stepNorm <= thicknessTol * 2.0)
            {
                break;
            }
        }

        if (bestFeasIdx >= 0)
        {
            var best = history[bestFeasIdx];
            double[] optVec = best.DeltaTVec ?? new double[m];
            // If the best feasible point came from a probe that skipped writing an .frd, snapshot it once for 3D viewing
            if (bestFeasIdx > 0 && string.IsNullOrWhiteSpace(best.FrdFileName))
            {
                evalCount++;
                var snap = evaluate(optVec, evalCount, true);
                if (snap.Ok)
                {
                    if (snap.DeltaTVec is not { Length: > 0 }) snap = snap with { DeltaTVec = optVec };
                    history.Add(snap);
                    bestFeasIdx = history.Count - 1;
                    best = snap;
                }
            }
            string vecStr = string.Join(", ", optVec.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)));
            return new MultiSurfaceOptimizationResult(
                Feasible: true,
                AlreadySatisfiedAtBaseline: bestFeasIdx == 0,
                OptimalDeltaTVec: optVec,
                ModeLabels: modeLabels,
                BestIterationIndex: bestFeasIdx,
                StatusReason: $"Converged across {m} surfaces to Δt = [{vecStr}] (ΔV = {best.VolumeDelta:0.###}) in {history.Count - 1} evaluation(s).",
                History: history.ToArray());
        }

        var fallback = history[bestInfeasIdx];
        double[] fbVec = fallback.DeltaTVec ?? new double[m];
        string fbStr = string.Join(", ", fbVec.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)));
        return new MultiSurfaceOptimizationResult(
            Feasible: false,
            AlreadySatisfiedAtBaseline: false,
            OptimalDeltaTVec: fbVec,
            ModeLabels: modeLabels,
            BestIterationIndex: bestInfeasIdx,
            StatusReason: $"Criteria could not be fully satisfied within safe bounds (best remaining margin {bestInfeasMargin * 100:0.##}% at Δt = [{fbStr}]).",
            History: history.ToArray());
    }

    /// <summary>
    /// Solves: min_{Δt, s>=0} (vGrad/volScale)·Δt + M·s
    ///   s.t.  g[i] + Σ_j J[i,j]·Δt_j - s <= 0   (i = 0..c-1)
    ///         lower[j] <= Δt_j <= upper[j]       (j = 0..m-1, lower[j] <= 0 <= upper[j])
    /// Splits Δt_j = p_j - q_j (0 <= p_j <= upper[j], 0 <= q_j <= -lower[j]) so (p=0, q=0, s=max(0,g))
    /// is an immediate exact basic feasible vertex for standard Simplex (Bland's rule).
    /// </summary>
    internal static double[] SolveTrustRegionElasticLp(
        double[] g,
        double[,] jac,
        double[] vGrad,
        double[] lower,
        double[] upper,
        double volScale)
    {
        int c = g.Length;
        int m = vGrad.Length;
        // Decision variables: p_0..p_{m-1}, q_0..q_{m-1}, s (total nDec = 2*m + 1)
        // Constraints:
        //   0..c-1        : Σ J[i,j]*p_j - Σ J[i,j]*q_j - s + sl_i = -g[i]
        //   c..c+m-1      : p_j + sl_p_j = upper[j]
        //   c+m..c+2m-1   : q_j + sl_q_j = -lower[j]
        int nDec = 2 * m + 1;
        int nRows = c + 2 * m;
        int nCols = nDec + nRows; // +1 for RHS at column nCols
        var tab = new double[nRows + 1, nCols + 1];
        var basis = new int[nRows];

        double invScale = 1.0 / Math.Max(volScale, 1e-12);
        const double penaltyM = 1e4;

        // Objective row at index nRows: minimize c^T x => standard form z - c^T x = 0 (store c_k; pivot negative reduced cost)
        for (int j = 0; j < m; j++)
        {
            tab[nRows, j] = vGrad[j] * invScale;
            tab[nRows, m + j] = -vGrad[j] * invScale;
        }
        tab[nRows, 2 * m] = penaltyM;

        // Criteria rows
        int worstRow = -1;
        double worstG = 0.0;
        for (int i = 0; i < c; i++)
        {
            for (int j = 0; j < m; j++)
            {
                tab[i, j] = jac[i, j];
                tab[i, m + j] = -jac[i, j];
            }
            tab[i, 2 * m] = -1.0; // -s
            tab[i, nDec + i] = 1.0; // slack_i
            tab[i, nCols] = -g[i];
            basis[i] = nDec + i;
            if (g[i] > worstG) { worstG = g[i]; worstRow = i; }
        }

        // Upper/lower box bound rows
        for (int j = 0; j < m; j++)
        {
            int rp = c + j;
            tab[rp, j] = 1.0;
            tab[rp, nDec + rp] = 1.0;
            tab[rp, nCols] = Math.Max(0.0, upper[j]);
            basis[rp] = nDec + rp;

            int rq = c + m + j;
            tab[rq, m + j] = 1.0;
            tab[rq, nDec + rq] = 1.0;
            tab[rq, nCols] = Math.Max(0.0, -lower[j]);
            basis[rq] = nDec + rq;
        }

        static void Pivot(double[,] t, int[] bas, int pRow, int pCol, int rows, int cols)
        {
            double piv = t[pRow, pCol];
            for (int k = 0; k <= cols; k++) t[pRow, k] /= piv;
            for (int r = 0; r <= rows; r++)
            {
                if (r == pRow) continue;
                double factor = t[r, pCol];
                if (Math.Abs(factor) <= 1e-18) continue;
                for (int k = 0; k <= cols; k++) t[r, k] -= factor * t[pRow, k];
            }
            bas[pRow] = pCol;
        }

        // If any g[i] > 0, RHS = -g[i] < 0 -> pivot elastic variable s (col 2*m) into worstRow!
        // That makes ALL RHS >= 0 immediately (exact basic feasible vertex at p=0, q=0, s=worstG)!
        if (worstRow >= 0 && worstG > 1e-12)
        {
            Pivot(tab, basis, worstRow, 2 * m, nRows, nCols);
        }

        // Primal Simplex iterations (Bland's rule for guaranteed finite termination)
        int maxPivots = 4 * (nRows + nCols);
        for (int iter = 0; iter < maxPivots; iter++)
        {
            int enter = -1;
            for (int col = 0; col < nCols; col++)
            {
                if (tab[nRows, col] < -1e-10)
                {
                    enter = col;
                    break;
                }
            }
            if (enter < 0) break; // Optimal!

            int leave = -1;
            double bestRatio = double.PositiveInfinity;
            for (int r = 0; r < nRows; r++)
            {
                double a = tab[r, enter];
                if (a > 1e-12)
                {
                    double ratio = Math.Max(0.0, tab[r, nCols]) / a;
                    if (ratio < bestRatio - 1e-12 || (Math.Abs(ratio - bestRatio) <= 1e-12 && leave >= 0 && basis[r] < basis[leave]))
                    {
                        bestRatio = ratio;
                        leave = r;
                    }
                }
            }
            if (leave < 0) break;
            Pivot(tab, basis, leave, enter, nRows, nCols);
        }

        // Extract Δt_j = p_j - q_j
        var x = new double[nDec];
        for (int r = 0; r < nRows; r++)
        {
            int b = basis[r];
            if (b >= 0 && b < nDec) x[b] = Math.Max(0.0, tab[r, nCols]);
        }
        var dt = new double[m];
        for (int j = 0; j < m; j++)
            dt[j] = Math.Clamp(x[j] - x[m + j], lower[j], upper[j]);
        return dt;
    }
}
