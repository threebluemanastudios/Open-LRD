using System;
using System.Collections.Generic;
using System.Threading;

namespace OPEN_LRD.Foundations
{
    /// <summary>Residual-overlap diagnostics reported after the spatial-hash collision solver runs.</summary>
    internal readonly record struct CollisionDiagnostics(
        int OverlapPairCount,
        double WorstOverlapRatio,
        int Iterations);

    /// <summary>
    /// Deterministic spatial-hash node collision solver (sphere-first decision S7). Runs at
    /// every scale, so it replaces the former small-graph-only all-pairs spacing pass.
    /// Bucket membership never changes here: pairs are resolved inside one bucket, moves are
    /// clamped to the bucket sphere, and therefore bucket boundaries are preserved.
    /// </summary>
    internal static class NodeCollisionSolver
    {
        // Pairwise separation required by the layout: 0.55 * (sizeA + sizeB) + 0.4.
        internal const double SpacingFactor = 0.55;
        private const double SpacingMargin = 0.4;

        // Fixed pass budgets; the solver stops early as soon as a scan finds no overlaps.
        // Jacobi passes resolve bulk overlaps, then sequential passes (moves applied
        // immediately) finish off the small residuals Jacobi averaging converges to slowly.
        private const int MaximumPasses = 24;
        private const int MaximumSequentialPasses = 8;

        // A pair counts as resolved once its separation is within this relative tolerance of
        // the requirement; below it, double-precision distance rounding dominates the deficit.
        private const double RelativeTolerance = 1e-9;

        // Once every remaining deficit is below this ratio the bucket is converged for
        // practical purposes; diagnostics still report the true residual pair count.
        private const double ConvergedRatio = 1e-8;

        /// <summary>Returns the required center separation for two nodes of the given sizes.</summary>
        internal static double RequiredSeparation(double sizeA, double sizeB) =>
            SpacingFactor * (sizeA + sizeB) + SpacingMargin;

        /// <summary>
        /// Resolves node-node overlaps inside one bucket. Node identifiers must be in stable
        /// ascending order with sizes aligned by index; displacements are accumulated Jacobi-style
        /// from a per-pass snapshot, then applied and clamped to the bucket sphere.
        /// </summary>
        internal static CollisionDiagnostics ResolveInBucket(
            IReadOnlyList<Guid> nodeIds,
            IReadOnlyList<double> sizes,
            Dictionary<Guid, Vector3> positions,
            Vector3 center,
            double fillRadius,
            Func<Guid, Guid, Vector3> coincidentDirection,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(nodeIds);
            ArgumentNullException.ThrowIfNull(sizes);
            ArgumentNullException.ThrowIfNull(positions);
            ArgumentNullException.ThrowIfNull(coincidentDirection);
            if (nodeIds.Count != sizes.Count)
                throw new ArgumentException("Node identifiers and sizes must align by index.", nameof(sizes));
            if (nodeIds.Count <= 1) return new CollisionDiagnostics(0, 0.0, 0);

            double maximumSize = 0.0;
            foreach (double size in sizes) maximumSize = Math.Max(maximumSize, size);
            double cellSize = RequiredSeparation(maximumSize, maximumSize);
            if (!double.IsFinite(cellSize) || cellSize <= 0.0) cellSize = 1.0;

            var displacements = new Vector3[nodeIds.Count];
            // Pooled across passes: the dictionary and its cell lists are cleared and refilled
            // each scan instead of reallocating per pass (the dominant solver allocation).
            var hash = new Dictionary<(int X, int Y, int Z), List<int>>(nodeIds.Count);
            int iterations = 0;
            int overlapPairs = 0;
            double worstRatio = 0.0;

            bool converged = false;
            for (int pass = 0; pass < MaximumPasses; pass++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                iterations++;
                (overlapPairs, worstRatio) = ScanAndAccumulate(
                    nodeIds, sizes, positions, center, cellSize, coincidentDirection, displacements, hash, apply: true, sequential: false, cancellationToken);
                if (overlapPairs == 0) return new CollisionDiagnostics(0, 0.0, iterations);
                if (worstRatio <= ConvergedRatio)
                {
                    converged = true;
                    break;
                }

                for (int i = 0; i < nodeIds.Count; i++)
                {
                    Vector3 displaced = positions[nodeIds[i]] + displacements[i];
                    positions[nodeIds[i]] = ClampToSphere(displaced, center, fillRadius - sizes[i]);
                }
            }

            if (!converged)
            {
                for (int pass = 0; pass < MaximumSequentialPasses; pass++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    iterations++;
                    (overlapPairs, worstRatio) = ScanAndAccumulate(
                        nodeIds, sizes, positions, center, cellSize, coincidentDirection, displacements, hash, apply: true, sequential: true, cancellationToken, fillRadius);
                    if (overlapPairs == 0) return new CollisionDiagnostics(0, 0.0, iterations);
                    if (worstRatio <= ConvergedRatio) break;
                }
            }

            // Pass budgets exhausted with overlaps remaining: report the true residual state.
            (overlapPairs, worstRatio) = ScanAndAccumulate(
                nodeIds, sizes, positions, center, cellSize, coincidentDirection, displacements, hash, apply: false, sequential: false, cancellationToken);
            return new CollisionDiagnostics(overlapPairs, worstRatio, iterations);
        }

        private static (int OverlapPairs, double WorstRatio) ScanAndAccumulate(
            IReadOnlyList<Guid> nodeIds,
            IReadOnlyList<double> sizes,
            Dictionary<Guid, Vector3> positions,
            Vector3 center,
            double cellSize,
            Func<Guid, Guid, Vector3> coincidentDirection,
            Vector3[] displacements,
            Dictionary<(int X, int Y, int Z), List<int>> hash,
            bool apply,
            bool sequential,
            CancellationToken cancellationToken,
            double fillRadius = 0.0)
        {
            if (apply && !sequential) Array.Clear(displacements, 0, displacements.Length);

            foreach (List<int> occupants in hash.Values) occupants.Clear();
            for (int i = 0; i < nodeIds.Count; i++)
            {
                (int X, int Y, int Z) cell = CellOf(positions[nodeIds[i]], center, cellSize);
                if (!hash.TryGetValue(cell, out List<int>? occupants))
                {
                    occupants = new List<int>();
                    hash[cell] = occupants;
                }
                occupants.Add(i);
            }

            int overlapPairs = 0;
            double worstRatio = 0.0;
            for (int i = 0; i < nodeIds.Count; i++)
            {
                if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                Vector3 firstPosition = positions[nodeIds[i]];
                (int cellX, int cellY, int cellZ) = CellOf(firstPosition, center, cellSize);
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!hash.TryGetValue((cellX + dx, cellY + dy, cellZ + dz), out List<int>? occupants)) continue;
                    foreach (int j in occupants)
                    {
                        if (j <= i) continue;
                        double required = RequiredSeparation(sizes[i], sizes[j]);
                        Vector3 delta = sequential
                            ? positions[nodeIds[j]] - positions[nodeIds[i]]
                            : positions[nodeIds[j]] - firstPosition;
                        double distance = delta.Length();
                        if (distance >= required * (1.0 - RelativeTolerance)) continue;
                        overlapPairs++;
                        double ratio = (required - distance) / required;
                        if (ratio > worstRatio) worstRatio = ratio;
                        if (!apply) continue;
                        Vector3 direction = distance > 1e-9
                            ? delta / distance
                            : coincidentDirection(nodeIds[i], nodeIds[j]);
                        double move = (required - distance) / 2.0;
                        if (sequential)
                        {
                            positions[nodeIds[i]] = ClampToSphere(
                                positions[nodeIds[i]] - direction * move, center, fillRadius - sizes[i]);
                            positions[nodeIds[j]] = ClampToSphere(
                                positions[nodeIds[j]] + direction * move, center, fillRadius - sizes[j]);
                        }
                        else
                        {
                            displacements[i] -= direction * move;
                            displacements[j] += direction * move;
                        }
                    }
                }
            }

            return (overlapPairs, worstRatio);
        }

        private static (int X, int Y, int Z) CellOf(Vector3 position, Vector3 center, double cellSize) =>
            ((int)Math.Floor((position.X - center.X) / cellSize),
             (int)Math.Floor((position.Y - center.Y) / cellSize),
             (int)Math.Floor((position.Z - center.Z) / cellSize));

        private static Vector3 ClampToSphere(Vector3 point, Vector3 center, double maximumOffset)
        {
            if (maximumOffset <= 0.0) return center;
            Vector3 offset = point - center;
            double distance = offset.Length();
            if (distance <= maximumOffset) return point;
            return center + offset * (maximumOffset / distance);
        }
    }
}
