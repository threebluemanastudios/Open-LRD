using System;
using System.Threading;
using Complex = System.Numerics.Complex;

namespace OPEN_LRD.SmokeTests
{
    internal static class Program
    {
        private static int passed;
        private static int failed;

        // Per-test watchdog in seconds. A hung test terminates the process with exit code 1 instead of
        // blocking the run forever. Override with OPEN_LRD_TEST_TIMEOUT_SECONDS.
        private static readonly int TestTimeoutSeconds = ReadTimeoutSeconds();

        private static int ReadTimeoutSeconds()
        {
            string? text = Environment.GetEnvironmentVariable("OPEN_LRD_TEST_TIMEOUT_SECONDS");
            return int.TryParse(text, out int seconds) && seconds > 0 ? seconds : 600;
        }

        private static readonly string[] BenchmarkFlags =
        {
            "--store-bench", "--merge-bench", "--recalc-bench", "--link-path-bench",
            "--layout-bench", "--graphlattice-bench", "--behavior-check", "--dispatch-diag",
        };

        private static void Main(string[] args)
        {
            if (Array.Exists(args, arg => Array.Exists(BenchmarkFlags, flag => string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase))))
            {
                Console.WriteLine("[bench] benchmark/diagnostic mode: timings only, no assertions; the exit code does not indicate correctness.");
            }
            if (Array.Exists(args, arg => string.Equals(arg, "--dispatch-diag", StringComparison.OrdinalIgnoreCase)))
            {
                var caps = OPEN_LRD.Skills.MathFunctionDispatcher.GetFunctionCapabilities();
                var rejected = OPEN_LRD.Skills.MathFunctionDispatcher.GetDiscoveryDiagnostics();
                Console.WriteLine("registered: " + caps.Count);
                Console.WriteLine("rejected: " + rejected.Count);
                foreach (string line in rejected) Console.WriteLine("  " + line);
                Console.WriteLine("scalar expression functions:");
                foreach (string key in OPEN_LRD.Skills.MathFunctionDispatcher.GetScalarExpressionFunctionKeys()) Console.WriteLine("  " + key);
                return;
            }

            int benchmarkIndex = Array.FindIndex(args, arg => string.Equals(arg, "--store-bench", StringComparison.OrdinalIgnoreCase));
            if (benchmarkIndex >= 0)
            {
                int senseCount = args.Length > benchmarkIndex + 1 && int.TryParse(args[benchmarkIndex + 1], out int parsedCount) ? parsedCount : 1_000_000;
                int iterations = args.Length > benchmarkIndex + 2 && int.TryParse(args[benchmarkIndex + 2], out int parsedIterations) ? parsedIterations : 5;
                StoreLoadBenchmark.Run(senseCount, iterations);
                return;
            }

            int mergeIndex = Array.FindIndex(args, arg => string.Equals(arg, "--merge-bench", StringComparison.OrdinalIgnoreCase));
            if (mergeIndex >= 0)
            {
                int senses = args.Length > mergeIndex + 1 && int.TryParse(args[mergeIndex + 1], out int parsedSenses) ? parsedSenses : 500_000;
                int runs = args.Length > mergeIndex + 2 && int.TryParse(args[mergeIndex + 2], out int parsedRuns) ? parsedRuns : 3;
                MergeLoadBenchmark.Run(senses, runs);
                return;
            }

            int recalcIndex = Array.FindIndex(args, arg => string.Equals(arg, "--recalc-bench", StringComparison.OrdinalIgnoreCase));
            if (recalcIndex >= 0)
            {
                int senses = args.Length > recalcIndex + 1 && int.TryParse(args[recalcIndex + 1], out int parsedSenses) ? parsedSenses : 200;
                int perSense = args.Length > recalcIndex + 2 && int.TryParse(args[recalcIndex + 2], out int parsedPer) ? parsedPer : 2;
                int calls = args.Length > recalcIndex + 3 && int.TryParse(args[recalcIndex + 3], out int parsedCalls) ? parsedCalls : 20;
                RecalcBenchmark.Run(senses, perSense, calls);
                return;
            }

            if (Array.Exists(args, arg => string.Equals(arg, "--link-path-bench", StringComparison.OrdinalIgnoreCase)))
            {
                CoreNodeGraphTests.RunLinkPathBenchmark();
                return;
            }

            int layoutIndex = Array.FindIndex(args, arg => string.Equals(arg, "--layout-bench", StringComparison.OrdinalIgnoreCase));
            if (layoutIndex >= 0)
            {
                int nodes = args.Length > layoutIndex + 1 && int.TryParse(args[layoutIndex + 1], out int parsedNodes) ? parsedNodes : 10_000;
                int layoutCalls = args.Length > layoutIndex + 2 && int.TryParse(args[layoutIndex + 2], out int parsedLayoutCalls) ? parsedLayoutCalls : 5;
                LayoutBenchmark.Run(nodes, layoutCalls);
                return;
            }

            if (Array.Exists(args, arg => string.Equals(arg, "--graphlattice-bench", StringComparison.OrdinalIgnoreCase)))
            {
                GraphLatticeBenchmark.Run();
                return;
            }

            if (Array.Exists(args, arg => string.Equals(arg, "--behavior-check", StringComparison.OrdinalIgnoreCase)))
            {
                string? behaviorModel = Environment.GetEnvironmentVariable("REAL_MODEL_A12");
                if (string.IsNullOrWhiteSpace(behaviorModel)) throw new InvalidOperationException("Set REAL_MODEL_A12 for --behavior-check.");
                BehaviorComparison.Run(behaviorModel);
                return;
            }

            if (Array.Exists(args, arg => string.Equals(arg, "--real-model-only", StringComparison.OrdinalIgnoreCase)))
            {
                RealModelTests.RunAll();
                Console.WriteLine($"{passed} passed, {failed} failed");
                // A skipped real-model run (missing env vars) must not read as a pass.
                Environment.ExitCode = failed == 0 && passed > 0 ? 0 : 1;
                return;
            }

            bool runScaleGate = Array.Exists(args, arg =>
                string.Equals(arg, "--scale-gate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "--scale", StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(Environment.GetEnvironmentVariable("OPEN_LRD_RUN_SCALE_GATE"), "1", StringComparison.OrdinalIgnoreCase);

            CoreIdentityTests.RunAll();
            StageTrustedTextTests.RunAll();
            GraphSynchronizationStressTests.RunAll();
            CoreNodeGraphTests.RunAll(runScaleGate);
            NodeDerivationTests.RunAll();
            CoreDiskStreamingTests.RunAll();
            CheckpointExportTests.RunAll();
            FoundationHardeningTests.RunAll();
            Pass2Step8Tests.RunAll();
            SmokeHarnessTests.RunAll();
            ToolFileParsingTests.RunAll();
            AlgebraTests.RunAll();
            MathEdgeCaseTests.RunAll();
            AdvancedExpressionTests.RunAll();
            ExpressionAllowlistTests.RunAll();
            ExpressionExtensionTests.RunAll();
            MathHelperReuseTests.RunAll();
            MathFunctionDispatcherTests.RunAll();
            TimeAndDateTests.RunAll();
            ProbabilityAndStatisticsTests.RunAll();
            NumericalMethodsTests.RunAll();
            OptimizationTests.RunAll();
            DiscreteMathTests.RunAll();
            InformationTheoryAndMLMathTests.RunAll();
            Geometry3DAndGraphicsTests.RunAll();
            TransformsAndSignalsTests.RunAll();
            FinancialMathTests.RunAll();
            UnitsAndMeasurementTests.RunAll();
            DefiniteIntegralTests.RunAll();
            BasicPhysicsTests.RunAll();
            ThermodynamicsTests.RunAll();
            FluidMechanicsTests.RunAll();
            ElectromagnetismTests.RunAll();
            CondensedMatterTests.RunAll();
            ManyBodyInteractionsTests.RunAll();
            CurvedSpacetimeTests.RunAll();
            ExtremeScalarsTests.RunAll();
            GraphAlgorithmsTests.RunAll();
            LinearAlgebraAdvancedTests.RunAll();
            LinkLearningTests.RunAll();
            PhysicsSimTests.RunAll();
            PhysicsSimHeadlessTests.RunAll();
            PhysicsSimGraphLatticeTests.RunAll();
            PhysicsSimGraphLatticePhase3Tests.RunAll();
            PhysicsSimGraphLatticeSnapshotTests.RunAll();
            PhysicsSimGraphLatticeVisualizationTests.RunAll();
            PhysicsSimGraphLatticeImportTests.RunAll();
            PhysicsSimGraphLatticeEmergenceTests.RunAll();
            PhysicsSimGraphLatticeRefinementTests.RunAll();
            PhysicsSimQuantumTests.RunAll();
            SimIsolationTests.RunAll();
            SkillsIntegrationTests.RunAll();
            ToolUseTests.RunAll();
            DictionaryToolTests.RunAll();
            ConsensusTests.RunAll();
            TrustPathTests.RunAll();
            InferenceShapeTests.RunAll();
            BatchRopeTests.RunAll();
            BatchSequenceValidationTests.RunAll();
            PagedKvSequenceTests.RunAll();
            PrefixCacheLeakTests.RunAll();
            WeightFileBoundsTests.RunAll();
            WeightFileTests.RunAll();
            ModelWeightInspectorTests.RunAll();
            A12VocabImporterTests.RunAll();
            A12ImportFacadeTests.RunAll();
            GcideA12CrossLinkerTests.RunAll();
            RealModelTests.RunAll();
            ReasoningInferenceTests.RunAll();
            IncrementalReferenceTests.RunAll();
            C10GradientTests.RunAll();
            C10OptimizerTests.RunAll();
            C9Tests.RunAll();
            PromptTemplatesTests.RunAll();
            NormalizeTests.RunAll();
            PromptRenderingTests.RunAll();
            RcDecoderTests.RunAll();
            RepetitionGuardTests.RunAll();
            CodingToolTests.RunAll();
            ScratchpadToolTests.RunAll();
            StopSequenceTests.RunAll();
            OutputGateTests.RunAll();
            TokenStepSessionTests.RunAll();
            StepInterventionTests.RunAll();

            Console.WriteLine($"{passed} passed, {failed} failed");
            Environment.ExitCode = failed == 0 ? 0 : 1;
        }

        internal static void Run(string name, Action test)
        {
            using var watchdog = new Timer(_ =>
            {
                Console.WriteLine($"FAIL {name}: timed out after {TestTimeoutSeconds} s");
                Console.Out.Flush();
                Environment.Exit(1);
            }, null, TimeSpan.FromSeconds(TestTimeoutSeconds), Timeout.InfiniteTimeSpan);
            try
            {
                test();
                passed++;
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                failed++;
                Console.WriteLine($"FAIL {name}: {exception.Message}");
                Console.WriteLine(exception.StackTrace);
            }
            finally
            {
                watchdog.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }

        internal static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        internal static void AssertEqual(double actual, double expected, string message, double tolerance = 1e-8)
        {
            if (double.IsNaN(actual) || double.IsNaN(expected))
            {
                throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
            }
            if (double.IsInfinity(actual) || double.IsInfinity(expected))
            {
                if (actual != expected)
                {
                    throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
                }
                return;
            }
            double scale = 1.0 + Math.Max(Math.Abs(actual), Math.Abs(expected));
            if (Math.Abs(actual - expected) > tolerance * scale)
            {
                throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
            }
        }

        internal static void AssertComplexEqual(Complex actual, Complex expected, string message, double tolerance = 1e-8)
        {
            // NaN components must fail (Abs(NaN diff) > tolerance is false, which would
            // otherwise wave NaN-producing bugs through). Matching infinities pass, as in
            // AssertEqual(double).
            if (double.IsNaN(actual.Real) || double.IsNaN(actual.Imaginary) ||
                double.IsNaN(expected.Real) || double.IsNaN(expected.Imaginary))
            {
                throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
            }
            if ((double.IsInfinity(actual.Real) || double.IsInfinity(actual.Imaginary) ||
                 double.IsInfinity(expected.Real) || double.IsInfinity(expected.Imaginary)) &&
                actual != expected)
            {
                throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
            }
            if (Complex.Abs(actual - expected) > tolerance * (1.0 + Complex.Abs(expected)))
            {
                throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
            }
        }

        internal static void AssertMatrixEqual(double[,] actual, double[,] expected, string message, double tolerance = 1e-8)
        {
            if (actual.GetLength(0) != expected.GetLength(0) || actual.GetLength(1) != expected.GetLength(1))
            {
                throw new InvalidOperationException(
                    $"{message}: expected {expected.GetLength(0)}x{expected.GetLength(1)}, got {actual.GetLength(0)}x{actual.GetLength(1)}");
            }
            double maximum = 0.0;
            for (int row = 0; row < actual.GetLength(0); row++)
            {
                for (int column = 0; column < actual.GetLength(1); column++)
                {
                    double actualValue = actual[row, column];
                    double expectedValue = expected[row, column];
                    // NaN must fail: Math.Max propagates NaN and NaN > tolerance is false.
                    if (double.IsNaN(actualValue) || double.IsNaN(expectedValue))
                    {
                        throw new InvalidOperationException(
                            $"{message}: NaN entry at [{row},{column}]: expected {expectedValue}, got {actualValue}");
                    }
                    maximum = Math.Max(maximum, Math.Abs(actualValue - expectedValue));
                }
            }
            if (maximum > tolerance)
            {
                throw new InvalidOperationException($"{message}: maximum difference {maximum}");
            }
        }

        internal static void AssertThrows<T>(Action action, string message)
            where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                return;
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"{message}: wrong exception {exception.GetType().Name}");
            }
            throw new InvalidOperationException($"{message}: no exception thrown");
        }

        internal static bool ContainsRoot(Complex[] values, Complex expected, double tolerance = 1e-7)
        {
            foreach (Complex value in values)
            {
                if (Complex.Abs(value - expected) <= tolerance * (1.0 + Complex.Abs(expected)))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
